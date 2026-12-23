using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
namespace GoymenERP.Api.IntegrationTests;
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_base_scrap_requires_another_approver_and_posts_one_same_ledger_effect_with_replay()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
            new GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations.AddInventoryBaseUnitStockScraps().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var receipt = await NativeBaseReceiptAsync(run, "SCRAP");
        var request = new RecordInventoryStockScrapV2(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion,
            "1", BaseReceiptTime.AddHours(1), "Hasarlı malzeme");
        var record = Metadata(run) with { PermissionCode = InventoryPermissionManifestV1.StockScrapRecord };
        var decision = new DecideInventoryStockScrapV1(InventoryStockScrapDecisionKindV1.Approve, "Fiziksel hurda doğrulandı");
        var approve = Metadata(run) with { ActorId = Guid.NewGuid().ToString("D"), PermissionCode = InventoryPermissionManifestV1.StockScrapApprove };
        await using (var scope = run.Store(CompanyA))
        {
            var saved = await scope.Store.RecordBaseStockScrapAsync(request, record, _ => Task.CompletedTask);
            Assert.Equal("PendingApproval", saved.Scrap.Status); Assert.Equal("3", saved.Scrap.BookQuantity);
            Assert.Equal("2", saved.Scrap.RemainingQuantity);
            // The approver sees the request in its own unit; it is never projected as kilograms.
            var listed = Assert.Single(await scope.Store.ReadStockScrapsAsync(approve.ActorId, null, null, 20, CancellationToken.None));
            Assert.Equal((null, null, null), (listed.BookKg, listed.ScrapKg, listed.RemainingKg));
            Assert.Equal(("3", "1", "2"), (listed.BaseQuantity!.BookQuantity, listed.BaseQuantity.ScrapQuantity, listed.BaseQuantity.RemainingQuantity));
            Assert.Equal(listed, await scope.Store.ReadStockScrapAsync(request.ScrapId, approve.ActorId, CancellationToken.None));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.StockScraps WHERE QuantityKind=2 AND BookKg IS NULL AND ScrapKg IS NULL"));
        Assert.Equal(52377, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.StockScraps WHERE QuantityKind=2 AND BookKg IS NULL AND ScrapKg IS NULL"));
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        await using (var scope = run.Store(CompanyA))
        {
            var self = await Assert.ThrowsAsync<InventoryStockScrapException>(() => scope.Store.DecideBaseStockScrapAsync(request.ScrapId, decision, record, _ => Task.CompletedTask));
            Assert.Equal(InventoryStockScrapCodesV1.SelfApproval, self.Code);
        }
        await using (var scope = run.Store(CompanyA))
        {
            var applied = await scope.Store.DecideBaseStockScrapAsync(request.ScrapId, decision, approve, _ => Task.CompletedTask);
            Assert.Equal("Approved", applied.Scrap.Status); Assert.True(applied.CommandReceiptProven);
            var replay = await scope.Store.DecideBaseStockScrapAsync(request.ScrapId, decision, approve, _ => Task.CompletedTask);
            Assert.True(replay.IsReplay); Assert.Equal(applied.Scrap, replay.Scrap);
        }
        Assert.Equal(2m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.MovementLines l JOIN inventory.Movements m ON l.MovementId=m.Id WHERE m.SourceId=@id AND l.QuantityKind=2 AND l.QuantityKg IS NULL", ("@id", request.ScrapId)));
        await using (var scope = run.Store(CompanyA))
        {
            var historical = await scope.Store.RecordBaseStockScrapAsync(request, record, _ => Task.CompletedTask);
            Assert.True(historical.IsReplay); Assert.Equal("PendingApproval", historical.Scrap.Status);
            var wrong = await Assert.ThrowsAsync<InventoryStockScrapException>(() => scope.Store.RecordBaseStockScrapAsync(request with { ScrapQuantity = "2" }, record, _ => Task.CompletedTask));
            Assert.Equal(InventoryStockScrapCodesV1.IdempotencyConflict, wrong.Code);
        }
        await using (var foreign = run.Store(CompanyB)) Assert.Null(await foreign.Store.ReadBaseStockScrapsAsync(request.LabelId));
    }
    [SqlServerFact]
    public async Task Native_base_scrap_audit_save_failure_rolls_back_decision_movement_and_physical_quantity()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "SCRAP-ROLLBACK");
        var request = new RecordInventoryStockScrapV2(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion,
            "1", BaseReceiptTime.AddHours(1), "Hasarlı malzeme");
        await using (var scope = run.Store(CompanyA)) await scope.Store.RecordBaseStockScrapAsync(request, Metadata(run), _ => Task.CompletedTask);
        await using (var scope = run.Store(CompanyA, new RejectBaseScrapDecisionSave()))
            await Assert.ThrowsAsync<IOException>(() => scope.Store.DecideBaseStockScrapAsync(request.ScrapId,
                new(InventoryStockScrapDecisionKindV1.Approve, "Kontrol edildi"), Metadata(run) with { ActorId = Guid.NewGuid().ToString("D") }, _ => Task.CompletedTask));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.StockScrapDecisions WHERE ScrapId=@id", ("@id", request.ScrapId)));
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", request.LabelId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceId=@id", ("@id", request.ScrapId)));
    }
    private sealed class RejectBaseScrapDecisionSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken token = default)
        {
            if (data.Context!.ChangeTracker.Entries<StockScrapDecisionRow>().Any(x => x.State == EntityState.Added)) throw new IOException("SENTETIK native base scrap save refusal after audit flush");
            return ValueTask.FromResult(result);
        }
    }
}
