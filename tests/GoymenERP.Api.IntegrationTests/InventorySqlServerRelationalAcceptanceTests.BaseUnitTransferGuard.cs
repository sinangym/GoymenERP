using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
namespace GoymenERP.Api.IntegrationTests;
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Kilogram_transfer_plan_refuses_a_real_base_label_without_plan_command_audit_or_stock_effect()
    {
        // A product/location cost pool holds one quantity kind, so the base label lives at its own location (offset 2)
        // while the kilogram source below keeps the company's first location; the database still mixes both kinds.
        await using var run = await Run.StartAsync();
        var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-GUARD", locationId: await TransferLocationAsync(run, CompanyA, 2));
        var sourceLocation = receipt.Request.LocationId; var destination = await TransferLocationAsync(run, CompanyA, 1);
        var plan = new PlanInventoryTransferV1(Guid.NewGuid(), sourceLocation, "Company", CompanyA, destination, "Company", CompanyA, At,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        await using (var scope = run.Store(CompanyA))
        {
            var error = await Assert.ThrowsAsync<InventoryTransferException>(() => scope.Store.PlanAsync(plan, Metadata(run), Authorized));
            Assert.Equal((503, InventoryTransferCodesV1.Unavailable), (error.Status, error.Code));
            Assert.False(scope.DbContext.ChangeTracker.HasChanges());
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Transfers WHERE Id=@id", ("@id", plan.TransferId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE TargetId=@id", ("@id", plan.TransferId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Inventory.Transfer' AND EntityId=@id", ("@id", plan.TransferId.ToString("D"))));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceId=@id", ("@id", plan.TransferId)));
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(long.Parse(receipt.Result.LabelVersion, System.Globalization.CultureInfo.InvariantCulture),
            await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
        // The exact existing KG plan/hash/key replay continues on the same mixed-unit database.
        var kg = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-KG-PLAN-GUARD", 5m);
        var kgPlan = TransferPlan(kg, await run.LocationOfAsync(CompanyA), destination, "5"); var metadata = Metadata(run);
        await using (var scope = run.Store(CompanyA))
        {
            var saved = await scope.Store.PlanAsync(kgPlan, metadata, Authorized);
            Assert.False(saved.IsReplay); Assert.Equal("5", Assert.Single(saved.Transfer.Lines).PlannedKg);
            var replay = await scope.Store.PlanAsync(kgPlan, metadata, Authorized);
            Assert.True(replay.IsReplay); Assert.Equal(JsonSerializer.Serialize(saved.Transfer), JsonSerializer.Serialize(replay.Transfer)); Assert.Equal(saved.OriginalCorrelationId, replay.OriginalCorrelationId);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Transfers WHERE Id=@id", ("@id", kgPlan.TransferId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE TargetId=@id", ("@id", kgPlan.TransferId)));
    }
}
