using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Logistics_native_delegation_holds_thirteen_Work_Identity_locks_through_actual_approval_commit_and_replays_original_receipt() =>
        LogisticsDelegationBoundaryAsync("commit");

    [SqlServerFact]
    public Task Logistics_native_delegation_commit_expiry_withholds_response_preserves_native_effect_and_original_receipt_replay() =>
        LogisticsDelegationBoundaryAsync("commit-expiry");

    // Also called by the existing late-delegation SQL test, replacing its boolean reader with real native expiry.
    private static async Task LogisticsDelegationBoundaryAsync(string boundary)
    {
        foreach (var plan in new[] { false, true })
        {
            await using var run = await Run.StartAsync();
            Guid instruction, item;
            if (plan)
            {
                await using var preparation = OwnedPlanExcessFrame(run);
                (instruction, item) = await SeedOwnedPlanException(run, preparation);
            }
            else
            {
                var ids = await DraftedInstructionAsync(run, Owners.For(CompanyA));
                instruction = ids.Id; item = ids.Note;
            }
            var before = await run.CountsAsync(instruction);
            var kind = plan ? WorkDecisionHostV1.LogisticsPlanExcess : WorkDecisionHostV1.LogisticsDispatchNote;
            var permission = plan ? LogisticsPlanExcessV1.ApprovePermission : LogisticsPermissionManifestV1.DispatchNotesApprove;
            await using var proof = await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString, CompanyA, kind, permission);
            var initialClock = proof.Clock.Now; var approvalCommits = 0;
            var saved = new FinanceDelegationLeaseSaved(() => proof.Clock.Now = initialClock.AddHours(2)) { Enabled = boundary == "save-expiry" };
            var committed = new FinanceDelegationLeaseCommitted(async () =>
            {
                // Dispatch first commits its native read-only replay lookup. Expiry must target the actual saved approval commit.
                if (!saved.Saved) return;
                await proof.AssertNativeLocksAsync(); approvalCommits++;
                if (boundary == "commit-expiry") proof.Clock.Now = initialClock.AddHours(2);
            });
            var expected = plan ? "1" : before.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var request = new WorkDecisionRequestV1(expected, true, null, proof.Id, LogisticsPlanExcess: plan ? new("3") : null);
            const string key = "SENTETIK-logistics-native-lease";
            const string correlation = "SENTETIK-logistics-native-lease-original";
            await using (var owner = new LogisticsNativeLeaseScope(run, proof, plan, saved, committed))
            {
                if (boundary == "commit")
                {
                    var first = await owner.Host.DecideAsync(kind, item, request, key, default);
                    Assert.Equal(("Approved", false, correlation), (first.State, first.Replayed, first.OriginalCorrelationId));
                }
                else
                    Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => owner.Host.DecideAsync(kind, item, request, key, default))).Status);
                Assert.True(saved.Saved); owner.AssertClean();
            }
            Assert.Equal(boundary == "save-expiry" ? 0 : 1, approvalCommits);
            await Durable(boundary != "save-expiry");
            proof.Clock.Now = initialClock;
            await using (var owner = new LogisticsNativeLeaseScope(run, proof, plan))
            {
                var first = await owner.Host.DecideAsync(kind, item, request, key, default);
                Assert.Equal(("Approved", boundary != "save-expiry", correlation), (first.State, first.Replayed, first.OriginalCorrelationId));
                var replay = await owner.Host.DecideAsync(kind, item, request, key, default);
                Assert.Equal(first with { Replayed = true }, replay); owner.AssertClean();
            }
            await Durable(true);

            async Task Durable(bool effect)
            {
                var after = await run.CountsAsync(instruction);
                if (!effect) Assert.Equal(before, after);
                else
                {
                    Assert.Equal(before.Attempts + 1, after.Attempts); Assert.Equal(before.AuditEvents + 1, after.AuditEvents);
                    Assert.Equal(before.Version + (plan ? 0 : 1), after.Version);
                }
                var readCompany = new CompanyContext(); readCompany.Set(CompanyA);
                await using var read = new LogisticsDbContext(new DbContextOptionsBuilder<LogisticsDbContext>()
                    .UseSqlServer(run.Factory.DatabaseConnectionString).Options, readCompany);
                if (plan)
                {
                    var row = await read.PlanExcessExceptions.AsNoTracking().SingleAsync(value => value.ExceptionId == item);
                    Assert.Equal(effect ? 2 : 1, row.Status); Assert.Equal(effect ? 2L : 1L, row.Version);
                    Assert.Equal(effect ? 20m : 0m, await read.Lines.Where(value => value.InstructionId == instruction)
                        .Select(value => value.ApprovedPlanExcess).SingleAsync());
                }
                else if (!effect) await AssertNoDispatchApprovalEffects(run, instruction);
                else
                {
                    Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.LoadingAttempts WHERE InstructionId=@id AND CommandName=@command",
                        ("@id", instruction), ("@command", LogisticsCommands.ApproveDispatchNoteV1)));
                    Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id AND EventType=N'logistics.loading-instruction.dispatch-note-approved.v1'",
                        ("@id", instruction.ToString("D"))));
                }
            }
        }
    }

    [CounterpartySqlServerTheory]
    [InlineData("commit")]
    [InlineData("save-expiry")]
    [InlineData("commit-expiry")]
    public async Task Weighing_native_delegation_holds_authority_locks_through_owner_commit_and_restores_only_original_receipt(string boundary)
    {
        await using var run = await Run.StartAsync(); var note = await KilogramNoteAsync(run);
        Guid id;
        await using (var preparation = KilogramStore(run, CompanyA))
        {
            var source = (await preparation.Store.ReadSourceAsync(note))!;
            var record = WeighingPurposePendingRecord(run, source); id = record.RecordId;
            await preparation.Store.StoreAsync(run.Envelope("weigh-native-lease-record"), Hash("weigh-native-lease-record"), record, source, _ => Task.CompletedTask);
        }
        await using var proof = await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString, CompanyA,
            WorkDecisionHostV1.LogisticsWeighingDifference, LogisticsPermissionManifestV1.WeighingDifferencesApprove);
        var initialClock = proof.Clock.Now; var approvalCommits = 0;
        var saved = new FinanceDelegationLeaseSaved(() => proof.Clock.Now = initialClock.AddHours(2)) { Enabled = boundary == "save-expiry" };
        var committed = new FinanceDelegationLeaseCommitted(async () =>
        {
            if (!saved.Saved) return;
            await proof.AssertNativeLocksAsync(); approvalCommits++;
            if (boundary == "commit-expiry") proof.Clock.Now = initialClock.AddHours(2);
        });
        var request = new WorkDecisionRequestV1("1", true, null, proof.Id);
        const string key = "SENTETIK-weighing-native-lease", correlation = "SENTETIK-logistics-native-lease-original";
        await using (var owner = new LogisticsNativeLeaseScope(run, proof, false, true, saved, committed))
        {
            if (boundary == "commit")
                Assert.Equal(("Approved", false, correlation), Result(await owner.Host.DecideAsync(WorkDecisionHostV1.LogisticsWeighingDifference, id, request, key, default)));
            else Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => owner.Host.DecideAsync(WorkDecisionHostV1.LogisticsWeighingDifference, id, request, key, default))).Status);
            Assert.True(saved.Saved); owner.AssertClean();
        }
        Assert.Equal(boundary == "save-expiry" ? 0 : 1, approvalCommits);
        await Durable(boundary != "save-expiry");
        proof.Clock.Now = initialClock;
        await using (var restarted = new LogisticsNativeLeaseScope(run, proof, false, true))
        {
            var first = await restarted.Host.DecideAsync(WorkDecisionHostV1.LogisticsWeighingDifference, id, request, key, default);
            Assert.Equal(("Approved", boundary != "save-expiry", correlation), Result(first));
            Assert.Equal(first with { Replayed = true }, await restarted.Host.DecideAsync(WorkDecisionHostV1.LogisticsWeighingDifference, id, request, key, default));
            restarted.AssertClean();
        }
        await Durable(true);
        static (string, bool, string) Result(WorkDecisionResultV1 result) => (result.State, result.Replayed, result.OriginalCorrelationId);
        async Task Durable(bool effect)
        {
            Assert.Equal(effect ? 2 : 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.WeighingDifferenceAttempts WHERE RecordId=@id", ("@id", id)));
            Assert.Equal(effect ? 2 : 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Logistics.WeighingDifference' AND EntityId=@id", ("@id", id.ToString("D"))));
            Assert.Equal(effect ? 2 : 1, await run.ScalarAsync<int>("SELECT Version FROM logistics.WeighingDifferences WHERE RecordId=@id", ("@id", id)));
        }
    }

    private sealed class LogisticsNativeLeaseScope : IAsyncDisposable
    {
        private readonly IServiceScope auditScope;
        public LogisticsDbContext Database { get; }
        public IAuditTransactionWriterV1 Writer { get; }
        public WorkDecisionHostV1 Host { get; }
        public LogisticsNativeLeaseScope(Run run, NativeFinanceDelegationProofV1 proof, bool plan, params IInterceptor[] extra)
            : this(run, proof, plan, false, extra) { }
        public LogisticsNativeLeaseScope(Run run, NativeFinanceDelegationProofV1 proof, bool plan, bool weighing, params IInterceptor[] extra)
        {
            auditScope = run.Factory.Services.CreateScope();
            var company = auditScope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
            var user = new PlanExcessWorkUser { UserId = proof.Target.ToString("D") };
            var execution = new WorkDecisionExecutionFenceV1(); var authority = new WorkDecisionAuthorityV1(proof.Authority, execution);
            var collector = auditScope.ServiceProvider.GetRequiredService<AuditEventCollector>();
            Writer = auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            var options = new DbContextOptionsBuilder<LogisticsDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", LogisticsDbContext.Schema));
            options.AddInterceptors(new AuditSaveChangesInterceptor(collector, company));
            if (extra.Length > 0) options.AddInterceptors(extra);
            Database = new(options.Options, company);
            var store = new LogisticsStore(Database, company, collector, TimeProvider.System, Writer);
            var runner = new LogisticsRealizationTransactionRunner(Database, auditScope.ServiceProvider, TimeProvider.System);
            var correlation = new CorrelationContext(); correlation.Set("SENTETIK-logistics-native-lease-original", null, "Web", null, null);
            var service = new LogisticsInstructionService(company, user, authority, correlation, null!, null!, null!, store, new(), TimeProvider.System, runner);
            var weighingService = weighing ? new LogisticsWeighingDifferenceService(new LogisticsWeighingDifferenceScope(company, user, authority),
                new LogisticsWeighingDifferenceStore(Database, company, collector, TimeProvider.System, Writer),
                new(LogisticsPermissionManifestV1.WeighingDifferencesRecord, LogisticsPermissionManifestV1.WeighingDifferencesApprove, LogisticsPermissionManifestV1.WeighingDifferencesRead),
                new UnavailableLogisticsWeighingDifferencePolicyReadPort(), new UnavailableLogisticsWeighingDifferenceStockReadPort(), correlation, TimeProvider.System) : null;
            IWorkInboxSourceV1 source = weighing ? new LogisticsWeighingDifferenceWorkInboxSourceV1(Database, new LogisticsWorkInboxFence(company, user, authority)) : plan
                ? new LogisticsPlanExcessWorkInboxSourceV1(Database, new LogisticsWorkInboxFence(company, user, authority))
                : new LogisticsDispatchNoteWorkInboxSourceV1(Database, new LogisticsWorkInboxFence(company, user, authority));
            Host = new(company, user, correlation, authority, [source], proof, execution, null!, null!,
                logisticsInstructions: plan || weighing ? null : service, logisticsPlanExcess: plan ? service : null, logisticsWeighingDifferences: weighingService,
                delegationLeases: proof.Factory(company, user, correlation, Database));
        }
        public void AssertClean()
        { Assert.False(Database.ChangeTracker.HasChanges()); Assert.Null(Database.Database.CurrentTransaction); Assert.False(Writer.HasPendingDrafts); }
        public async ValueTask DisposeAsync() { try { await Database.DisposeAsync(); } finally { auditScope.Dispose(); } }
    }
}
