using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Net;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Delegations;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class ManufacturingApiSqlServerRelationalAcceptanceTests
{
    // Real Work/Identity rows, native deferred factory and owner + Inventory transaction.
    // These are source-ready SQL probes, not public capability or executed acceptance evidence.
    [SqlServerFact]
    public Task Manufacturing_native_delegation_holds_thirteen_authority_locks_through_first_approval_and_reapproval_commit() =>
        ManufacturingNativeLeaseBoundaryAsync("commit");

    [SqlServerFact]
    public Task Manufacturing_native_delegation_save_expiry_rolls_back_both_owners_then_original_key_retries_and_replays() =>
        ManufacturingNativeLeaseBoundaryAsync("save-expiry");

    [SqlServerFact]
    public Task Manufacturing_native_delegation_commit_expiry_withholds_response_but_preserves_original_receipt_for_replay() =>
        ManufacturingNativeLeaseBoundaryAsync("commit-expiry");

    [SqlServerFact]
    public Task Manufacturing_native_delegation_revocation_refuses_first_approval_and_reapproval_without_owner_effects() =>
        ManufacturingNativeLeaseBoundaryAsync("revoked");

    private static async Task ManufacturingNativeLeaseBoundaryAsync(string boundary)
    {
        foreach (var reapproval in new[] { false, true })
        {
            await using var run = await Run.StartAsync();
            var maker = await run.GrantAsync(TestUsers.CompanyA, CompanyA,
                [.. AllWrites, ErpPermissions.ManufacturingOrdersCancel]);
            using var creator = run.ClientFor(maker, CompanyA);
            var roll = await run.StockedLabelAsync($"SYN-NATIVE-PLAN-LEASE-{Guid.NewGuid():N}");
            var planId = Guid.NewGuid();
            using (var response = await creator.PostWithKeyAsync($"{Base}/plans", new SavePlanRequestV1(planId,
                await run.WorkCenterOfAsync(CompanyA), [new PlannedInputRequestV1(roll.Id, "600.125", roll.Version)], null)))
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            await run.EnterTerminAsync(planId);
            // A plan approver's native command reads label versions/usability as that user, like AllWrites approvers.
            await using var proof = await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,
                CompanyA, WorkDecisionHostV1.ManufacturingPlan, ManufacturingPermissionManifestV1.PlansApprove,
                ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead);
            var now = proof.Clock.Now;
            var saved = new FirstPurposeApprovalSaved(() => proof.Clock.Now = now.AddHours(2)) { Armed = false };
            var committed = new ManufacturingLeaseCommitProbe(async () =>
            {
                await proof.AssertNativeLocksAsync();
                if (boundary == "commit-expiry") proof.Clock.Now = now.AddHours(2);
            });
            await using var native = run.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ICurrentUser>(); services.AddScoped<ICurrentUser>(_ => new FirstPurposeActor(proof.Target));
                // An instance registration: the test owns the proof; a factory registration would let the first
                // request scope dispose it (and its Identity context) before the later decisions.
                services.RemoveAll<IWorkDelegationReaderV1>(); services.AddSingleton<IWorkDelegationReaderV1>(proof);
                services.RemoveAll<IErpAuthorityRevalidationService>();
                services.AddScoped<IErpAuthorityRevalidationService>(provider => new WorkDecisionAuthorityV1(proof.Authority,
                    provider.GetRequiredService<WorkDecisionExecutionFenceV1>()));
                services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(proof.Clock);
                services.PostConfigure<WorkDelegationOptionsV1>(options => options.Enabled = true);
                services.AddDbContext<ManufacturingDbContext>((_, options) => options.AddInterceptors(saved, committed));
                // Deliberately retain the production deferred lease factory, including native owner resolution.
            }));
            async Task<WorkDecisionResultV1> Decide(WorkDecisionRequestV1 request, string key, string correlation)
            {
                await using var scope = native.Services.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
                scope.ServiceProvider.GetRequiredService<ICorrelationContext>().Set(correlation, null, "Web", null, null);
                var database = scope.ServiceProvider.GetRequiredService<ManufacturingDbContext>();
                try
                {
                    return await scope.ServiceProvider.GetRequiredService<WorkDecisionHostV1>()
                        .DecideAsync(WorkDecisionHostV1.ManufacturingPlan, planId, request, key, default);
                }
                finally
                {
                    Assert.Null(database.Database.CurrentTransaction); Assert.False(database.ChangeTracker.HasChanges());
                    Assert.False(scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>().HasPendingDrafts);
                }
            }
            if (reapproval)
            {
                Assert.Equal("Approved", (await Decide(new("1", true, null, proof.Id), "native-plan-initial", "SENTETIK-initial")).State);
                var orderId = Guid.NewGuid();
                using (var response = await creator.PostWithKeyAsync($"{Base}/orders", new CreateOrderRequestV1(orderId, planId)))
                    Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                using (var response = await creator.PostWithKeyAsync($"{Base}/orders/{orderId}/cancellation",
                    new CancelOrderRequestV1(1, "SENTETIK release before native reapproval")))
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
            // Force host composition while commit probe is still disarmed, before measuring the owner command.
            _ = native.Services;
            var version = await run.ScalarAsync<long>("SELECT Version FROM manufacturing.Plans WHERE Id=@p", ("@p", planId));
            var command = reapproval ? ManufacturingCommandNames.ReapprovePlan : ManufacturingCommandNames.ApprovePlan;
            var eventType = reapproval ? "manufacturing.plan.reapproved.v1" : "manufacturing.plan.approved.v1";
            var baseline = await Counts();
            var request = new WorkDecisionRequestV1(version.ToString(CultureInfo.InvariantCulture), true, null, proof.Id,
                reapproval ? new([roll.Id]) : null);
            const string key = "SENTETIK-native-plan-lease";
            const string original = "SENTETIK-native-plan-original";
            if (boundary == "revoked")
            {
                var company = new CompanyContext(); company.Set(CompanyA);
                await using var work = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>()
                    .UseSqlServer(run.Factory.DatabaseConnectionString).Options, company);
                var row = await work.Delegations.SingleAsync(row => row.Id == proof.Id);
                row.Version++; row.RevokedAtUtc = now; row.RevokedByUserId = proof.Sender; row.RevocationReason = "SENTETIK revoked";
                await work.SaveChangesAsync();
                Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => Decide(request, key, original))).Status);
                Assert.Equal(baseline, await Counts());
                Assert.Equal(version, await run.ScalarAsync<long>("SELECT Version FROM manufacturing.Plans WHERE Id=@p", ("@p", planId)));
                continue;
            }
            saved.Armed = boundary == "save-expiry"; saved.Fired = false; committed.Armed = true;
            if (boundary == "commit")
            {
                var result = await Decide(request, key, original);
                Assert.Equal(("Approved", false, original), (result.State, result.Replayed, result.OriginalCorrelationId));
            }
            else
                Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => Decide(request, key, original))).Status);
            var durable = boundary != "save-expiry";
            Assert.Equal(durable ? 1 : 0, committed.Commits);
            if (!durable) Assert.True(saved.Fired);
            await AssertDurable(durable);
            saved.Armed = false; committed.Armed = false; proof.Clock.Now = now;
            var retried = await Decide(request, key, "SENTETIK-native-plan-retry");
            Assert.Equal(durable, retried.Replayed);
            Assert.Equal(durable ? original : "SENTETIK-native-plan-retry", retried.OriginalCorrelationId);
            var replay = await Decide(request, key, "SENTETIK-native-plan-replay");
            Assert.Equal(("Approved", true, retried.OriginalCorrelationId), (replay.State, replay.Replayed, replay.OriginalCorrelationId));
            await AssertDurable(true);

            async Task<(int Commands, int Audits, int Allocations, int Generations)> Counts() =>
                (await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.Commands WHERE CommandName=@n", ("@n", command)),
                 await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@n AND EntityId=@p", ("@n", eventType), ("@p", planId.ToString("D"))),
                 await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE DemandId=@p", ("@p", planId)),
                 await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.PlanInputAllocations WHERE PlanId=@p", ("@p", planId)));
            async Task AssertDurable(bool effect)
            {
                var delta = effect ? 1 : 0;
                Assert.Equal((baseline.Commands + delta, baseline.Audits + delta, baseline.Allocations + delta, baseline.Generations + delta), await Counts());
                Assert.Equal(version + delta, await run.ScalarAsync<long>("SELECT Version FROM manufacturing.Plans WHERE Id=@p", ("@p", planId)));
            }
        }
    }

    private sealed class ManufacturingLeaseCommitProbe(Func<Task> afterCommit) : DbTransactionInterceptor
    {
        public bool Armed; public int Commits;
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData data,
            InterceptionResult result, CancellationToken token = default)
        {
            if (Armed) Assert.Equal(IsolationLevel.ReadCommitted, transaction.IsolationLevel);
            return ValueTask.FromResult(result);
        }
        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData data,
            CancellationToken token = default)
        {
            if (!Armed) return;
            await afterCommit(); Commits++;
        }
    }
}
