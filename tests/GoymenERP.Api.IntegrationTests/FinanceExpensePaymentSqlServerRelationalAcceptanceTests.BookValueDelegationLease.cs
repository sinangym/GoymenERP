using GoymenERP.Api.Shell;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Native_cash_exchange_book_value_delegation_locks_both_actors_through_owned_commit_and_replays_original_decisions() => CashExchangeBookValueLeaseScenario("locks");

    [SqlServerFact]
    public Task Native_cash_exchange_book_value_delegation_expiry_after_save_rolls_back_then_same_key_retries() => CashExchangeBookValueLeaseScenario("save");

    [SqlServerFact]
    public Task Native_cash_exchange_book_value_delegation_expiry_after_commit_withholds_response_and_preserves_original_replay() => CashExchangeBookValueLeaseScenario("commit");

    private async Task CashExchangeBookValueLeaseScenario(string phase)
    {
        foreach (var approve in new[] { true, false })
        {
            await using var run = await Run.StartAsync();
            var transfer = await run.RecordBookValueExchangeAsync();
            CashExchangeBookValueViewV1 pending;
            await using (var maker = run.OpenBookValue("SENTETIK-book-maker"))
                pending = (await maker.Service.ProposeAsync(maker.Context, Key("book-lease-propose"), BookRequest(transfer), default)).Resource!;
            var id = pending.Id;
            await using var proof = await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,
                CompanyA, WorkDecisionHostV1.CashExchangeBookValue, CashExchangeBookValuePermissionsV1.Approve);
            var before = proof.Clock.Now; var commits = 0;
            var saved = new FinanceDelegationLeaseSaved(() => proof.Clock.Now = before.AddHours(2));
            var committed = new FinanceDelegationLeaseCommitted(async () =>
            {
                await proof.AssertNativeLocksAsync(); commits++;
                if (phase == "commit") proof.Clock.Now = before.AddHours(2);
            });
            var request = new WorkDecisionRequestV1("1", approve, approve ? null : "SENTETIK literal ret", proof.Id);
            var key = "native-cash_exchange_book_value-" + phase;
            WorkDecisionResultV1? first = null;
            await using (var owner = new CashExchangeBookValueLeaseScope(run, proof, phase == "save" ? saved : committed))
            {
                if (phase == "locks")
                {
                    first = await owner.Host.DecideAsync(proof.Kind, id, request, key, default);
                    Assert.False(first.Replayed); Assert.Equal(approve ? "Approved" : "Rejected", first.State);
                }
                else
                    Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
                        owner.Host.DecideAsync(proof.Kind, id, request, key, default))).Status);
                Assert.Null(owner.Database.Database.CurrentTransaction);
                Assert.False(owner.Database.ChangeTracker.HasChanges()); Assert.False(owner.Writer.HasPendingDrafts);
            }
            if (phase == "save") Assert.True(saved.Saved); else Assert.Equal(1, commits);
            await CashExchangeBookValueLeaseDurable(run, id, approve, phase != "save");
            proof.Clock.Now = before;
            await using (var retry = new CashExchangeBookValueLeaseScope(run, proof))
            {
                if (phase == "save")
                {
                    first = await retry.Host.DecideAsync(proof.Kind, id, request, key, default);
                    Assert.False(first.Replayed);
                }
                var replay = await retry.Host.DecideAsync(proof.Kind, id, request, key, default);
                Assert.True(replay.Replayed); Assert.Equal(approve ? "Approved" : "Rejected", replay.State);
                if (first is not null) Assert.Equal(first with { Replayed = true }, replay);
                Assert.Equal(first?.OriginalCorrelationId ?? CashExchangeBookValueLeaseScope.Correlation, replay.OriginalCorrelationId);
                Assert.Null(retry.Database.Database.CurrentTransaction); Assert.False(retry.Writer.HasPendingDrafts);
            }
            await CashExchangeBookValueLeaseDurable(run, id, approve, true);
        }
    }

    private static async Task CashExchangeBookValueLeaseDurable(Run run, Guid id, bool approve, bool completed)
    {
        Assert.Equal(completed ? 1 : 0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashExchangeBookValueDecisions"));
        Assert.Equal(completed ? 2 : 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashExchangeBookValueCommands"));
        Assert.Equal(completed ? 2 : 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Finance.CashExchangeBookValue'"));
        Assert.Equal(completed && approve ? 1 : 0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType=N'finance.cash-exchange.book-value-approved.v1'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransfers"));
    }

    // Actual Work and Identity source rows, native Finance owner and scoped Audit writer.
    // External document/customer/transfer evidence remains the existing controlled fixture.
    private sealed class CashExchangeBookValueLeaseScope : IAsyncDisposable
    {
        public const string Correlation = "SENTETIK-native-delegation-original";
        private readonly IServiceScope auditScope;
        public FinanceDbContext Database { get; }
        public IAuditTransactionWriterV1 Writer { get; }
        public WorkDecisionHostV1 Host { get; }
        public CashExchangeBookValueLeaseScope(Run run, NativeFinanceDelegationProofV1 proof, params IInterceptor[] extra)
        {
            auditScope = run.Factory.Services.CreateScope();
            var company = auditScope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
            var user = new WorkInventoryTransferLossDecisionHostTests.LossUser(CompanyA, proof.Target.ToString("D"));
            var execution = new WorkDecisionExecutionFenceV1();
            var authority = new WorkDecisionAuthorityV1(proof.Authority, execution);
            var collector = auditScope.ServiceProvider.GetRequiredService<AuditEventCollector>();
            Writer = auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            var options = new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema));
            options.AddInterceptors(new AuditSaveChangesInterceptor(collector, company));
            if (extra.Length > 0) options.AddInterceptors(extra);
            Database = new(options.Options, company);
            var correlation = new CorrelationContext(); correlation.Set(Correlation, null, "Web", null, null);
            var service = new CashExchangeBookValueServiceV1(Database, company, user, authority, new SyntheticBookEvidence(ReadOutcome.Found),
                collector, Writer, correlation, TimeProvider.System);
            var source = new FinanceCashExchangeBookValueWorkInboxSourceV1(Database, new(company, user, authority), service);
            var hostCorrelation = new CorrelationContext(); hostCorrelation.Set(Correlation, null, "Web", null, null);
            Host = new(company, user, hostCorrelation, authority, [source], proof, execution, null!, null!,
                cashExchangeBookValues: service, delegationLeases: proof.Factory(company, user, hostCorrelation, Database));
        }
        public async ValueTask DisposeAsync() { try { await Database.DisposeAsync(); } finally { auditScope.Dispose(); } }
    }
}
