using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
namespace GoymenERP.Api.IntegrationTests;
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_base_cost_read_uses_real_pool_and_physical_binding_without_pricing_a_pending_receipt_or_foreign_company()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "READ-COST");
        await using (var context = run.Context(CompanyA))
        {
            var reader = new SqlInventoryLabelDetailReader(context);
            var physical = Assert.IsType<GoymenERP.Modules.Inventory.Infrastructure.InventoryLabelPhysicalRecordV2>(
                await reader.ReadPhysicalAsync(CompanyA, receipt.Request.LabelId, default));
            Assert.Null(await reader.ReadBaseUnitCostsAsync(physical, default));
        }
        await ApplyInvoiceCostCore(run, BaseReceiptCostEvent(receipt.Request, receipt.Result), new FirstCostPrerequisites());
        await using (var context = run.Context(CompanyA))
        {
            var reader = new SqlInventoryLabelDetailReader(context);
            var physical = Assert.IsType<GoymenERP.Modules.Inventory.Infrastructure.InventoryLabelPhysicalRecordV2>(
                await reader.ReadPhysicalAsync(CompanyA, receipt.Request.LabelId, default));
            var cost = Assert.Single((await reader.ReadBaseUnitCostsAsync(physical, default))!);
            Assert.Equal("33.3367", cost.AverageCostPerBaseUnit); Assert.Equal("3", cost.PoolQuantity); Assert.Equal("2", cost.PoolVersion);
            Assert.Equal(physical.Label.BaseUnitBinding!.UnitId, cost.UnitId);
        }
        await using (var context = run.Context(CompanyB))
            Assert.Null(await new SqlInventoryLabelDetailReader(context).ReadPhysicalAsync(CompanyB, receipt.Request.LabelId, default));
    }
}
