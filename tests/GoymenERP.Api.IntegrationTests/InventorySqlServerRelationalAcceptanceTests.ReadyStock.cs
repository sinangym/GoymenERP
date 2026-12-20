using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    // YOL-D144 (Sinan, S-18 / E-23): the "Hazır stok" report read on real SQL — the stock-position capture with its components,
    // recorded pieces (KLN-D119) and the sales order of each active allocation; a finished label is not listed (KLN-D146); a
    // base-unit label is counted, never shown as zero; another company is refused before any read.
    [SqlServerFact]
    public async Task Ready_stock_lists_stocked_labels_with_components_pieces_and_the_sales_order_of_each_allocation_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var counted = await SeedPieceSourceAsync(run, "SYN-RS-PIECES", 100m, 10);
        var plain = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-RS-KG", 25m);
        var create = AllocationRequest(counted, "40") with { PieceCount = 4 };
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.CreateAsync(create, AllocationMetadata(run));
        }

        // A finished label: received and issued to zero.
        var location = await run.LocationOfAsync(CompanyA);
        var finished = NewLabel(CompanyA, "SYN-RS-DONE");
        var place = Position(CompanyA, location, finished, BlockState.Free);
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Labels.SaveLabelAsync(finished, Metadata(run));
            await owner.Movements.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Receipt, In(place, 5m)), Metadata(run));
            await owner.Movements.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Issue, Out(place, 5m)), Metadata(run));
        }

        // A base-unit label (pieces/metres): outside the kilogram rule, counted.
        var baseUnit = NewLabel(CompanyA, "SYN-RS-BASE");
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Labels.SaveLabelAsync(baseUnit, Metadata(run));
        }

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
        var reader = new SqlInventoryStockPositionReader(context);
        var port = new InventoryReadyStockReportReadPortV1(company, reader, reader);
        var answer = await port.ReadAsync(CompanyA);

        Assert.Equal((InventoryReadyStockReportOutcomeV1.Found, CompanyA, 1), (answer.Outcome, answer.CompanyId, answer.BaseUnitLabelsNotListed));
        Assert.All(answer.Labels, label => Assert.Equal(CompanyA, label.Position.CompanyId));
        var ours = answer.Labels.Where(label => label.Position.LabelCode.StartsWith("SYN-RS-", StringComparison.Ordinal)).ToArray();
        Assert.Equal(new[] { "SYN-RS-KG", "SYN-RS-PIECES" }, ours.Select(label => label.Position.LabelCode).ToArray());
        var kilogramOnly = ours[0];
        Assert.Equal((plain.LabelId, "25", "0", "0", "25", InventoryReadyStockPieceStatesV1.NotTracked, 0),
            (kilogramOnly.Position.LabelId, kilogramOnly.Position.PhysicalKg, kilogramOnly.Position.BlockedPhysicalKg,
                kilogramOnly.Position.ActiveAllocationKg, kilogramOnly.Position.AvailableKg, kilogramOnly.PieceState, kilogramOnly.Allocations.Count));
        var pieces = ours[1];
        Assert.Equal(("100", "0", "40", "60"), (pieces.Position.PhysicalKg, pieces.Position.BlockedPhysicalKg, pieces.Position.ActiveAllocationKg,
            pieces.Position.AvailableKg));
        Assert.Equal((InventoryReadyStockPieceStatesV1.Tracked, (int?)10, (int?)0, (int?)4, (int?)6), (pieces.PieceState, pieces.PhysicalPieces,
            pieces.BlockedPieces, pieces.AllocatedPieces, pieces.AvailablePieces));
        var allocation = Assert.Single(pieces.Allocations);
        Assert.Equal((create.AllocationId, "40", (int?)4, InventoryAllocationDemandKindsV1.SalesOrderLine, (Guid?)create.SalesOrderId,
            (Guid?)create.SalesOrderLineId), (allocation.AllocationId, allocation.RemainingKg, allocation.RemainingPieces, allocation.DemandKind,
            allocation.SalesOrderId, allocation.SalesOrderLineId));
        Assert.DoesNotContain(answer.Labels, label => label.Position.LabelId == finished.Id || label.Position.LabelId == baseUnit.Id);
        Assert.True(answer.Totals!.PieceTrackedLabels >= 1);

        // Another company is refused before any read.
        var foreign = await port.ReadAsync(CompanyB);
        Assert.Equal((InventoryReadyStockReportOutcomeV1.Denied, 0), (foreign.Outcome, foreign.Labels.Count));
    }
}
