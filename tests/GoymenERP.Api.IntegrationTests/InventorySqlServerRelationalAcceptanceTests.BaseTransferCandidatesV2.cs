using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_base_transfer_discovery_uses_actual_typed_balance_window_and_never_crosses_company()
    {
        await using var run = await Run.StartAsync();
        var first = await NativeBaseReceiptAsync(run, "CANDIDATE-V2-A");
        var second = await NativeBaseReceiptAsync(run, "CANDIDATE-V2-B");
        await using (var context = run.Context(CompanyA))
        {
            var source = new SqlInventoryLabelDetailReader(context);
            var page = await source.SearchBaseAsync(CompanyA, "CANDIDATE-V2", 1, default);
            Assert.True(page.HasMore);
            var record = Assert.Single(page.Records).Physical;
            Assert.Contains(record.Label.Id, new[] { first.Request.LabelId, second.Request.LabelId });
            Assert.NotNull(record.Label.BaseUnitBinding);
            var physical = InventoryLabelDetailService.PhysicalView(record, CompanyA, record.Label.Id);
            Assert.Equal("BaseUnit", physical.QuantityKind); Assert.Null(physical.QuantityKg);
            Assert.Equal(record.Label.BaseUnitBinding!.ProfileVersion, physical.UnitProfileVersion);
            var exact = await source.ReadPhysicalAsync(CompanyA, record.Label.Id, default);
            Assert.Equal(exact!.Version, record.Version);
            Assert.Equal(exact.Label.BaseUnitBinding, record.Label.BaseUnitBinding);
        }
        await using (var foreign = run.Context(CompanyB))
        {
            var page = await new SqlInventoryLabelDetailReader(foreign).SearchBaseAsync(CompanyB, "CANDIDATE-V2", 25, default);
            Assert.Empty(page.Records); Assert.False(page.HasMore);
        }
    }
}
