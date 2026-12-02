using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using H = GoymenERP.Api.IntegrationTests.WorkInventoryTransferLossDecisionHostTests;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Inventory_count_and_scrap_native_delegation_holds_thirteen_locks_through_commit_and_disposal_then_replays() =>
        InventoryDelegationBoundaryAsync("commit");

    [SqlServerFact]
    public Task Inventory_count_and_scrap_native_delegation_save_expiry_rolls_back_effect_audit_and_receipt_then_same_key_succeeds() =>
        InventoryDelegationBoundaryAsync("save-expiry");

    [SqlServerFact]
    public Task Inventory_count_and_scrap_native_delegation_commit_expiry_withholds_response_and_keeps_original_receipt() =>
        InventoryDelegationBoundaryAsync("commit-expiry");

    [SqlServerFact]
    public Task Inventory_count_and_scrap_native_delegation_disposal_expiry_withholds_response_and_keeps_original_receipt() =>
        InventoryDelegationBoundaryAsync("dispose-expiry");

    private static async Task InventoryDelegationBoundaryAsync(string boundary)
    {
        // Two native kinds; the scrap kind includes both existing KG and typed base-unit commands.
        foreach (var variant in new[] { "count", "scrap", "base-scrap" })
        foreach (var approve in new[] { true, false })
        {
            await using var run = await Run.StartAsync();
            Guid id, label;
            if (variant == "base-scrap")
            {
                var receipt = await NativeBaseReceiptAsync(run, "LEASE-BASE-SCRAP");
                label = receipt.Request.LabelId;
                var request = new RecordInventoryStockScrapV2(Guid.NewGuid(), label, receipt.Result.LabelVersion,
                    "1", BaseReceiptTime.AddHours(1), "SENTETIK native typed scrap");
                id = request.ScrapId;
                await using var seed = run.Store(CompanyA);
                await seed.Store.RecordBaseStockScrapAsync(request, Metadata(run), _ => Task.CompletedTask);
            }
            else
            {
                var source = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-LEASE-" + Guid.NewGuid().ToString("N"), 100m);
                label = source.LabelId;
                await using var seed = run.Store(CompanyA);
                if (variant == "count")
                {
                    var request = Count(label, source.LabelVersion, "101"); id = request.CountId;
                    await seed.Store.RecordStockCountAsync(request, Metadata(run), _ => Task.CompletedTask);
                }
                else
                {
                    var request = Scrap(label, source.LabelVersion, "1"); id = request.ScrapId;
                    await seed.Store.RecordStockScrapAsync(request, Metadata(run), _ => Task.CompletedTask);
                }
            }
            var count = variant == "count";
            var kind = count ? WorkDecisionHostV1.InventoryStockCount : WorkDecisionHostV1.InventoryStockScrap;
            var permission = count ? InventoryPermissionManifestV1.StockCountApprove : InventoryPermissionManifestV1.StockScrapApprove;
            await using var proof = await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString, CompanyA, kind, permission);
            var before = proof.Clock.Now;
            var baseline = await Effects();
            var commits = 0; var disposed = false;
            var saved = new FinanceDelegationLeaseSaved(() => proof.Clock.Now = before.AddHours(2)) { Enabled = boundary == "save-expiry" };
            var committed = new FinanceDelegationLeaseCommitted(async () =>
            {
                await proof.AssertNativeLocksAsync(); commits++;
                if (boundary == "commit-expiry") proof.Clock.Now = before.AddHours(2);
            });
            void Disposed()
            {
                if (commits == 0) return;
                // EF's disposal diagnostic callback is synchronous. Finish each independent-session
                // lock probe before allowing the native owner/host to release its authority lease.
                proof.AssertNativeLocksAsync().GetAwaiter().GetResult();
                disposed = true;
                if (boundary == "dispose-expiry") proof.Clock.Now = before.AddHours(2);
            }
            var body = new WorkDecisionRequestV1("1", approve, "SENTETIK physical decision", proof.Id);
            const string key = "SENTETIK-inventory-native-lease";
            await using (var owner = new InventoryNativeLeaseScope(run, proof, count, InventoryLeaseCorrelation, Disposed, saved, committed))
            {
                if (boundary == "commit")
                {
                    var answer = await owner.Host.DecideAsync(kind, id, body, key, default);
                    Assert.Equal((approve ? "Approved" : "Rejected", false), (answer.State, answer.Replayed));
                    Assert.Equal(InventoryLeaseCorrelation, answer.OriginalCorrelationId);
                }
                else
                    Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => owner.Host.DecideAsync(kind, id, body, key, default))).Status);
                Assert.True(saved.Saved); owner.AssertClean();
            }
            Assert.Equal(boundary == "save-expiry" ? 0 : 1, commits);
            Assert.Equal(boundary != "save-expiry", disposed);
            if (boundary == "save-expiry") Assert.Equal(baseline, await Effects());
            await Durable(boundary != "save-expiry");
            var afterFirst = await Effects();
            proof.Clock.Now = before;
            const string laterCorrelation = "SENTETIK-inventory-later-correlation";
            await using (var restarted = new InventoryNativeLeaseScope(run, proof, count, laterCorrelation))
            {
                var first = await restarted.Host.DecideAsync(kind, id, body, key, default);
                Assert.Equal((approve ? "Approved" : "Rejected", boundary != "save-expiry"), (first.State, first.Replayed));
                Assert.Equal(boundary == "save-expiry" ? laterCorrelation : InventoryLeaseCorrelation, first.OriginalCorrelationId);
                Assert.Equal(first with { Replayed = true }, await restarted.Host.DecideAsync(kind, id, body, key, default));
                restarted.AssertClean();
            }
            if (boundary != "save-expiry") Assert.Equal(afterFirst, await Effects());
            await Durable(true);

            async Task<object> Effects()
            {
                if (count) return await CountEffectsAsync(run, label);
                if (variant == "scrap") return await ScrapEffectsAsync(run, label);
                return (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.StockScrapDecisions"),
                    await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands"),
                    await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"),
                    await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OutboxMessages"),
                    await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents"),
                    await run.ScalarAsync<decimal>("SELECT SUM(BaseQuantity) FROM inventory.Balances WHERE LabelId=@id", ("@id", label)),
                    await LabelVersionAsync(run, label));
            }
            async Task Durable(bool effect)
            {
                var table = count ? "inventory.StockCountDecisions WHERE CountId=@id" : "inventory.StockScrapDecisions WHERE ScrapId=@id";
                Assert.Equal(effect ? 1 : 0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM " + table, ("@id", id)));
                var command = count ? InventoryStore.DecideStockCountCommand : variant == "base-scrap" ? "inventory.stock-scrap.decide.v2" : InventoryStore.DecideStockScrapCommand;
                Assert.Equal(effect ? 1 : 0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE TargetId=@id AND CommandName=@command", ("@id", id), ("@command", command)));
                var eventType = "inventory.stock-" + (count ? "count" : "scrap") + (approve ? ".approved.v1" : ".rejected.v1");
                Assert.Equal(effect ? 1 : 0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id AND EventType=@event", ("@id", id.ToString("D")), ("@event", eventType)));
                if (variant == "base-scrap")
                {
                    Assert.Equal(effect && approve ? 2m : 3m, await run.ScalarAsync<decimal>("SELECT SUM(BaseQuantity) FROM inventory.Balances WHERE LabelId=@id", ("@id", label)));
                    Assert.Equal(effect && approve ? 1 : 0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.MovementLines l JOIN inventory.Movements m ON l.MovementId=m.Id WHERE m.SourceId=@id AND l.QuantityKind=2 AND l.QuantityKg IS NULL", ("@id", id)));
                }
                else Assert.Equal(effect && approve ? count ? 101m : 99m : 100m, await LabelKgAsync(run, label));
            }
        }
    }

    private const string InventoryLeaseCorrelation = "SENTETIK-inventory-native-lease-correlation";

    private static WorkDecisionHostV1 InventoryNativeLeaseHost(StoreScope scope, NativeFinanceDelegationProofV1 proof, bool count)
        => InventoryNativeLeaseHost(scope.DbContext, scope.Store, scope.CompanyContext, proof, count);

    private static WorkDecisionHostV1 InventoryNativeLeaseHost(InventoryDbContext database, InventoryStore store,
        GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext company, NativeFinanceDelegationProofV1 proof, bool count,
        string correlationId = InventoryLeaseCorrelation)
    {
        var user = new H.LossUser(CompanyA, proof.Target.ToString("D"));
        var execution = new WorkDecisionExecutionFenceV1(); var authority = new WorkDecisionAuthorityV1(proof.Authority, execution);
        var correlation = new CorrelationContext(); correlation.Set(correlationId, null, SourceChannels.Integration, null, null);
        var fence = new InventoryWorkInboxFence(company, user, authority);
        IWorkInboxSourceV1 source = count ? new InventoryStockCountWorkInboxSourceV1(database, fence) : new InventoryStockScrapWorkInboxSourceV1(database, fence);
        return new(company, user, correlation, authority, [source], proof, execution, null!, null!,
            stockCounts: count ? new InventoryStockCountCommandService(company, user, authority, store) : null,
            stockScraps: count ? null : new InventoryStockScrapCommandService(company, user, authority, store),
            delegationLeases: proof.Factory(company, user, correlation, database));
    }

    // Native Inventory owner construction mirrors Run.Store; only boundary observation differs.
    private sealed class InventoryNativeLeaseScope : IAsyncDisposable
    {
        private readonly StoreScope audit;
        public InventoryDbContext Database { get; }
        public WorkDecisionHostV1 Host { get; }
        public InventoryNativeLeaseScope(Run run, NativeFinanceDelegationProofV1 proof, bool count, string correlationId, Action? disposed = null, params IInterceptor[] extra)
        {
            audit = run.Store(CompanyA);
            var options = new DbContextOptionsBuilder<InventoryDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", InventoryDbContext.Schema));
            options.AddInterceptors(new AuditSaveChangesInterceptor(audit.AuditCollector, audit.CompanyContext));
            if (extra.Length > 0) options.AddInterceptors(extra);
            if (disposed is not null) options.LogTo(_ => disposed(), [RelationalEventId.TransactionDisposed]);
            Database = new(options.Options, audit.CompanyContext);
            var store = new InventoryStore(Database, audit.CompanyContext, audit.AuditCollector, new InventoryKilogramScale(Settings(run, CompanyA)),
                TimeProvider.System, lossDecisionAuditWriter: audit.AuditWriter);
            Host = InventoryNativeLeaseHost(Database, store, audit.CompanyContext, proof, count, correlationId);
        }
        public void AssertClean()
        {
            Assert.False(Database.ChangeTracker.HasChanges()); Assert.Null(Database.Database.CurrentTransaction);
            Assert.False(audit.AuditWriter.HasPendingDrafts);
        }
        public async ValueTask DisposeAsync() { try { await Database.DisposeAsync(); } finally { await audit.DisposeAsync(); } }
    }
}
