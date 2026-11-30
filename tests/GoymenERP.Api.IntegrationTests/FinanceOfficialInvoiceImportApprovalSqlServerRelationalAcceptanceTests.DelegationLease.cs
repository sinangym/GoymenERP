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

public sealed partial class FinanceOfficialInvoiceImportApprovalSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Native_official_invoice_import_delegation_locks_both_actors_through_owned_commit_and_replays_original_decisions() => OfficialInvoiceImportLeaseScenario("locks");

    [SqlServerFact]
    public Task Native_official_invoice_import_delegation_expiry_after_save_rolls_back_then_same_key_retries() => OfficialInvoiceImportLeaseScenario("save");

    [SqlServerFact]
    public Task Native_official_invoice_import_delegation_expiry_after_commit_withholds_response_and_preserves_original_replay() => OfficialInvoiceImportLeaseScenario("commit");

    private async Task OfficialInvoiceImportLeaseScenario(string phase)
    {
        foreach (var approve in new[] { true })
        {
            await using var run = await Run.StartAsync();
            await UploadForSafety(run); var id = Batch;
            await using var proof = await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,
                Company, WorkDecisionHostV1.OfficialInvoiceImport, FinanceOfficialInvoiceImportPermissionNamesV1.Approve);
            var before = proof.Clock.Now; var commits = 0;
            var saved = new FinanceDelegationLeaseSaved(() => proof.Clock.Now = before.AddHours(2));
            var committed = new FinanceDelegationLeaseCommitted(async () =>
            {
                await proof.AssertNativeLocksAsync(); commits++;
                if (phase == "commit") proof.Clock.Now = before.AddHours(2);
            });
            var request = new WorkDecisionRequestV1("1", approve, approve ? null : "SENTETIK literal ret", proof.Id);
            var key = "native-official_invoice_import-" + phase;
            WorkDecisionResultV1? first = null;
            await using (var owner = new OfficialInvoiceImportLeaseScope(run, proof, phase == "save" ? saved : committed))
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
            await OfficialInvoiceImportLeaseDurable(run, id, approve, phase != "save");
            proof.Clock.Now = before;
            await using (var retry = new OfficialInvoiceImportLeaseScope(run, proof))
            {
                if (phase == "save")
                {
                    first = await retry.Host.DecideAsync(proof.Kind, id, request, key, default);
                    Assert.False(first.Replayed);
                }
                var replay = await retry.Host.DecideAsync(proof.Kind, id, request, key, default);
                Assert.True(replay.Replayed); Assert.Equal(approve ? "Approved" : "Rejected", replay.State);
                if (first is not null) Assert.Equal(first with { Replayed = true }, replay);
                Assert.Equal(first?.OriginalCorrelationId ?? OfficialInvoiceImportLeaseScope.Correlation, replay.OriginalCorrelationId);
                Assert.Null(retry.Database.Database.CurrentTransaction); Assert.False(retry.Writer.HasPendingDrafts);
            }
            await OfficialInvoiceImportLeaseDurable(run, id, approve, true);
        }
    }

    private static async Task OfficialInvoiceImportLeaseDurable(Run run, Guid id, bool approve, bool completed)
    {
        if (completed) await AssertOneApproval(run); else await AssertOnlyUpload(run);
    }

    // Actual Work and Identity source rows, native Finance owner and scoped Audit writer.
    // External document/customer/transfer evidence remains the existing controlled fixture.
    private sealed class OfficialInvoiceImportLeaseScope : IAsyncDisposable
    {
        public const string Correlation = "SENTETIK-native-delegation-original";
        private readonly IServiceScope auditScope;
        public FinanceDbContext Database { get; }
        public IAuditTransactionWriterV1 Writer { get; }
        public WorkDecisionHostV1 Host { get; }
        public OfficialInvoiceImportLeaseScope(Run run, NativeFinanceDelegationProofV1 proof, params IInterceptor[] extra)
        {
            auditScope = run.Factory.Services.CreateScope();
            var company = auditScope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(Company);
            var user = new WorkInventoryTransferLossDecisionHostTests.LossUser(Company, proof.Target.ToString("D"));
            var execution = new WorkDecisionExecutionFenceV1();
            var authority = new WorkDecisionAuthorityV1(proof.Authority, execution);
            var collector = auditScope.ServiceProvider.GetRequiredService<AuditEventCollector>();
            Writer = auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            var options = new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema));
            options.AddInterceptors(new AuditSaveChangesInterceptor(collector, company));
            if (extra.Length > 0) options.AddInterceptors(extra);
            Database = new(options.Options, company);
            var nativeAuthority = new FinanceOfficialInvoiceImportAuthority(authority, new FinancePermissionPort(authority, company, user), company, user);
            var parser = new FinanceOfficialInvoiceImportParserV1();
            var envelope = new FinanceAuditEnvelope(FinanceOfficialInvoiceImportPermissionNamesV1.Approve, [], "Web");
            var service = new FinanceOfficialInvoiceImportApprovalServiceV1(Database, company, user, parser, nativeAuthority,
                new ReadAuthority(), collector, new(envelope, envelope), TimeProvider.System, Writer);
            var reads = new FinanceOfficialInvoiceImportPendingApprovalReadServiceV1(Database, company, user, parser,
                new FinanceOfficialInvoiceImportPendingApprovalAuthority(nativeAuthority));
            var source = new NativeApprovalWorkInboxSourceV1(new FinanceInvoiceImportPendingApprovalAdapterV1(reads));
            var hostCorrelation = new CorrelationContext(); hostCorrelation.Set(Correlation, null, "Web", null, null);
            Host = new(company, user, hostCorrelation, authority, [source], proof, execution, null!, null!,
                officialInvoiceImports: service, officialInvoiceImportReads: reads, delegationLeases: proof.Factory(company, user, hostCorrelation, Database));
        }
        public async ValueTask DisposeAsync() { try { await Database.DisposeAsync(); } finally { auditScope.Dispose(); } }
    }
}
