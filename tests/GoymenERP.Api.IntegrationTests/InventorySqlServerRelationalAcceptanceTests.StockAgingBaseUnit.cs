using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    // YOL-D45 (Sinan 2026-11-30): unverifiable sources are never shown as full or zero; missing data is shown explicitly.
    // A base-unit position (pieces, metres…) is not aged in kilograms; the owner names how many such positions it left out.
    [SqlServerFact]
    public async Task Stock_aging_ages_kilogram_positions_and_counts_base_unit_positions_it_leaves_out_instead_of_hiding_them()
    {
        await using var run = await Run.StartAsync(); var location = await run.LocationOfAsync(CompanyA);
        var kilogram = NewLabel(CompanyA, "SYN-AGING-KG");
        var receipt = Movement(CompanyA, StockMovementKind.Receipt, In(Position(CompanyA, location, kilogram, BlockState.Free), 4.5m));
        var baseUnit = NewLabel(CompanyA, "SYN-AGING-BASE");
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Labels.SaveLabelAsync(kilogram, Metadata(run));
            await owner.Movements.RecordMovementAsync(receipt, Metadata(run));
            await owner.Labels.SaveLabelAsync(baseUnit, Metadata(run));
        }
        // Synthetic base-unit stock on the same product and location: the label binding and a balance in its own unit.
        var unit = Guid.NewGuid(); var profile = Guid.NewGuid();
        await run.ExecuteAsync("UPDATE inventory.Labels SET StockQuantityKind = 2, StockUnitId = @unit, StockUnitProfileId = @profile, StockUnitProfileVersion = 1, StockQuantityScale = 0 WHERE Id = @id",
            ("@unit", unit), ("@profile", profile), ("@id", baseUnit.Id));
        await run.ExecuteAsync("""
            INSERT INTO inventory.Balances (Id, CompanyId, OwnerKind, OwnerId, CustodianKind, CustodianId, LocationId, LabelId, ProductId,
                Block, QuantityKind, BaseQuantity, UnitId, UnitProfileId, UnitProfileVersion, QuantityScale)
            VALUES (NEWID(), @company, 1, @company, 1, @company, @location, @label, @product, 1, 2, 7, @unit, @profile, 1, 0)
            """, ("@company", CompanyA), ("@location", location), ("@label", baseUnit.Id), ("@product", Product), ("@unit", unit), ("@profile", profile));

        await using var context = run.Context(CompanyA);
        var company = new CompanyContext(); company.Set(CompanyA);
        var port = new SqlInventoryStockAgingReadPortV1(context, company);
        foreach (var query in new[]
        {
            new InventoryStockAgingQueryV1(CompanyA, 1, 50, null, null),
            new InventoryStockAgingQueryV1(CompanyA, 1, 50, Product, location),
        })
        {
            var page = await port.ReadAsync(query);
            Assert.Equal((InventoryStockAgingOutcomeV1.Found, false, 1), (page.Outcome, page.HasMore, page.BaseUnitPositionsNotAged));
            var aged = Assert.Single(page.Items);
            Assert.Equal((kilogram.Id, "4.5"), (aged.LabelId, aged.PhysicalKg));
            Assert.DoesNotContain(page.Items, item => item.LabelId == baseUnit.Id);
        }

        // Another location has neither position: an empty recorded page that leaves nothing out.
        var elsewhere = await port.ReadAsync(new InventoryStockAgingQueryV1(CompanyA, 1, 50, null, Guid.NewGuid()));
        Assert.Equal((InventoryStockAgingOutcomeV1.Found, 0, 0), (elsewhere.Outcome, elsewhere.Items.Count, elsewhere.BaseUnitPositionsNotAged));
        // Another company is refused before any read.
        var foreign = await port.ReadAsync(new InventoryStockAgingQueryV1(CompanyB, 1, 50, null, null));
        Assert.Equal((InventoryStockAgingOutcomeV1.Denied, 0), (foreign.Outcome, foreign.BaseUnitPositionsNotAged));
    }
}
