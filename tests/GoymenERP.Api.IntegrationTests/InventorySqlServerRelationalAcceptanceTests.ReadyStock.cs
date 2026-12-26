using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    // YOL-D144: the "Hazır stok" report read on real SQL — the stock-position capture with its components,
    // recorded pieces (KLN-D119) and the sales order of each active allocation; a finished label is not listed (KLN-D146); base-unit
    // labels (metres, pieces) are listed in their own unit with cards per unit; company B's labels (kg and base-unit) stay out of
    // A's rows and counts; the cross-window fingerprint moves with a write of A only; another company is refused before any read.
    // AG-038 (DEC-STK-001, URT-D22): a customer-owned (Counterparty) kilogram label and base-unit label in A are marked third-party,
    // never enter A's own cards and are totalled apart; B's answer holds none of them.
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

        // Base-unit labels: one held in metres (scale 2) with an active sales allocation made by the native base-unit allocation
        // writer, and one held in pieces (scale 0).
        var metre = await SeedBaseUnitLabelAsync(run, CompanyA, "SYN-RS-BASE-M", SettingsUnitIdentitiesV1.Metre, 2, 7.5m);
        var piece = await SeedBaseUnitLabelAsync(run, CompanyA, "SYN-RS-BASE-P", SettingsUnitIdentitiesV1.Piece, 0, 5m);
        var currentVersion = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", metre));
        var baseRequest = new CreatePhysicalSalesAllocationV2(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Product, "product-v1", metre,
            currentVersion.ToString(CultureInfo.InvariantCulture), "2.25", "SENTETIK hazır stok tahsisi", null);
        await using (var scope = run.Store(CompanyA))
        {
            await BaseAllocationWriter(scope.Store, scope.DbContext, baseRequest, SettingsUnitIdentitiesV1.Metre, "7.5").CreateBaseAsync(baseRequest,
                Metadata(run) with { PermissionCode = InventoryPermissionManifestV1.PhysicalAllocationWrite }, _ => Task.CompletedTask);
        }

        // AG-038: a customer's (emanet) goods kept in A — 400 kg and 3 m — owned by a Counterparty, not by A.
        var customer = Guid.Parse("5a038000-0000-4000-8000-000000000001");
        var customerLabel = NewLabel(CompanyA, "SYN-RS-CUS-KG");
        var customerPlace = new StockPosition(CompanyA, new(StockPartyKind.Counterparty, customer), new(StockPartyKind.Company, CompanyA), location,
            customerLabel, BlockState.Free);
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Labels.SaveLabelAsync(customerLabel, Metadata(run));
            await owner.Movements.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Receipt, In(customerPlace, 400m)), Metadata(run));
        }

        var customerBase = await SeedBaseUnitLabelAsync(run, CompanyA, "SYN-RS-CUS-M", SettingsUnitIdentitiesV1.Metre, 2, 3m,
            ownerKind: (int)StockPartyKind.Counterparty, ownerId: customer);

        // Company B: a stocked kilogram label and a base-unit label that must stay out of A's rows, cards and counts.
        var foreignKg = await SeedFreePhysicalSourceAsync(run, CompanyB, "SYN-RS-B-KG", 9m);
        var foreignBase = await SeedBaseUnitLabelAsync(run, CompanyB, "SYN-RS-B-BASE", SettingsUnitIdentitiesV1.Metre, 2, 4m);

        await using var context = run.Context(CompanyA);
        var company = new CompanyContext(); company.Set(CompanyA);
        var units = new ApprovedSettingsUnitIdentityCatalog();
        var reader = new SqlInventoryStockPositionReader(context);
        var port = new InventoryReadyStockReportReadPortV1(company, reader, reader, units);
        var answer = await port.ReadAsync(CompanyA);

        Assert.Equal((InventoryReadyStockReportOutcomeV1.Found, CompanyA), (answer.Outcome, answer.CompanyId));
        Assert.All(answer.Labels, label => Assert.Equal(CompanyA, label.Position.CompanyId));
        Assert.All(answer.BaseUnitLabels, label => Assert.Equal(CompanyA, label.CompanyId));
        var ours = answer.Labels.Where(label => label.Position.LabelCode.StartsWith("SYN-RS-", StringComparison.Ordinal)).ToArray();
        Assert.Equal(new[] { "SYN-RS-CUS-KG", "SYN-RS-KG", "SYN-RS-PIECES" }, ours.Select(label => label.Position.LabelCode).ToArray());
        // AG-038: the customer's label is third-party with its owner; A's own labels are own.
        Assert.Equal((InventoryReadyStockOwnershipsV1.ThirdParty, "Counterparty", customer, "400"), (ours[0].Ownership, ours[0].Position.OwnerKind,
            ours[0].Position.OwnerId, ours[0].Position.PhysicalKg));
        Assert.All(ours.Skip(1), label => Assert.Equal((InventoryReadyStockOwnershipsV1.Own, "Company", CompanyA),
            (label.Ownership, label.Position.OwnerKind, label.Position.OwnerId)));
        ours = ours.Skip(1).ToArray();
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
        Assert.DoesNotContain(answer.Labels, label => label.Position.LabelId == finished.Id || label.Position.LabelId == metre
            || label.Position.LabelId == piece);
        Assert.True(answer.Totals!.PieceTrackedLabels >= 1);

        // Base-unit labels in their own unit (Settings' unit code), never converted to kilograms; cards per unit.
        var customerMetre = answer.BaseUnitLabels.Single(label => label.LabelId == customerBase);
        Assert.Equal(("m", "3", InventoryReadyStockOwnershipsV1.ThirdParty, "Counterparty", customer), (customerMetre.UnitCode, customerMetre.Physical,
            customerMetre.Ownership, customerMetre.OwnerKind, customerMetre.OwnerId));
        Assert.Equal(new (Guid, string, string, string, string, string, int)[]
        {
            (piece, "adet", "5", "0", "0", "5", 0),
            (metre, "m", "7.5", "0", "2.25", "5.25", 1),
        }, answer.BaseUnitLabels.Where(label => label.Ownership == InventoryReadyStockOwnershipsV1.Own).OrderBy(label => label.UnitCode, StringComparer.Ordinal)
            .Select(label => (label.LabelId, label.UnitCode, label.Physical, label.Blocked, label.Allocated, label.Available, label.Allocations.Count))
            .ToArray());
        var baseAllocation = answer.BaseUnitLabels.Single(label => label.LabelId == metre).Allocations.Single();
        Assert.Equal((baseRequest.AllocationId, "2.25", InventoryAllocationDemandKindsV1.SalesOrderLine, (Guid?)baseRequest.SalesOrderId,
            (Guid?)baseRequest.SalesOrderLineId), (baseAllocation.AllocationId, baseAllocation.RemainingQuantity, baseAllocation.DemandKind,
            baseAllocation.SalesOrderId, baseAllocation.SalesOrderLineId));
        Assert.Equal(new InventoryReadyStockBaseUnitTotalsV1[]
        {
            new(SettingsUnitIdentitiesV1.Piece, "adet", 1, "5", "0", "0", "5"),
            new(SettingsUnitIdentitiesV1.Metre, "m", 1, "7.5", "0", "2.25", "5.25"),
        }, answer.BaseUnitTotals.ToArray());
        // AG-038: the customer's metres are a third-party card of their own, never added to A's 7.5 m.
        Assert.Equal(new InventoryReadyStockBaseUnitTotalsV1(SettingsUnitIdentitiesV1.Metre, "m", 1, "3", "0", "0", "3"),
            Assert.Single(answer.ThirdPartyBaseUnitTotals));

        // Company B's labels stay out of A's rows, cards and counts.
        Assert.DoesNotContain(answer.Labels, label => label.Position.LabelId == foreignKg.LabelId);
        Assert.DoesNotContain(answer.BaseUnitLabels, label => label.LabelId == foreignBase);
        // AG-038: A's own cards are A's own labels only; the customer's 400 kg is in the third-party cards only (never "1,400").
        Assert.Equal(answer.Labels.Where(label => label.Ownership == InventoryReadyStockOwnershipsV1.Own)
                .Sum(label => decimal.Parse(label.Position.PhysicalKg, CultureInfo.InvariantCulture)),
            decimal.Parse(answer.Totals.PhysicalKg, CultureInfo.InvariantCulture));
        Assert.Equal(answer.Labels.Where(label => label.Ownership == InventoryReadyStockOwnershipsV1.ThirdParty)
                .Sum(label => decimal.Parse(label.Position.PhysicalKg, CultureInfo.InvariantCulture)),
            decimal.Parse(answer.ThirdPartyTotals!.PhysicalKg, CultureInfo.InvariantCulture));
        Assert.Equal("400", answer.ThirdPartyTotals.PhysicalKg);
        Assert.All(answer.Labels.Where(label => label.Ownership == InventoryReadyStockOwnershipsV1.Own),
            label => Assert.Equal(("Company", CompanyA), (label.Position.OwnerKind, label.Position.OwnerId)));
        await using (var other = run.Context(CompanyB))
        {
            var companyB = new CompanyContext(); companyB.Set(CompanyB);
            var readerB = new SqlInventoryStockPositionReader(other);
            var answerB = await new InventoryReadyStockReportReadPortV1(companyB, readerB, readerB, units).ReadAsync(CompanyB);
            Assert.Equal(InventoryReadyStockReportOutcomeV1.Found, answerB.Outcome);
            Assert.Contains(answerB.Labels, label => label.Position.LabelId == foreignKg.LabelId);
            Assert.Equal(foreignBase, Assert.Single(answerB.BaseUnitLabels).LabelId);
            Assert.Equal(new InventoryReadyStockBaseUnitTotalsV1(SettingsUnitIdentitiesV1.Metre, "m", 1, "4", "0", "0", "4"),
                Assert.Single(answerB.BaseUnitTotals));
            Assert.DoesNotContain(answerB.Labels, label => ours.Any(own => own.Position.LabelId == label.Position.LabelId));
            // A's customer goods are neither in B's rows nor in B's third-party cards.
            Assert.DoesNotContain(answerB.Labels, label => label.Position.LabelId == customerLabel.Id);
            Assert.Equal(("0", 0), (answerB.ThirdPartyTotals!.PhysicalKg, answerB.ThirdPartyBaseUnitTotals.Count));
            Assert.All(answerB.Labels, label => Assert.Equal(InventoryReadyStockOwnershipsV1.Own, label.Ownership));
        }

        // The reader's own company predicate holds even under another company's tenant filter: nothing of B is read for A.
        await using (var crossed = run.Context(CompanyB))
        {
            var crossedReader = new SqlInventoryStockPositionReader(crossed);
            var none = await new InventoryReadyStockReportReadPortV1(company, crossedReader, crossedReader, units).ReadAsync(CompanyA);
            Assert.Equal((InventoryReadyStockReportOutcomeV1.Found, 0, 0), (none.Outcome, none.Labels.Count, none.BaseUnitLabels.Count));
            // The fingerprint likewise counts only the asked company's labels.
            Assert.Equal(new InventoryReadyStockFingerprint(0, 0), await crossedReader.ReadStockFingerprintAsync(CompanyA, CancellationToken.None));
        }

        // The cross-window guard: a stock write moves A's fingerprint; a write in B does not.
        var before = await reader.ReadStockFingerprintAsync(CompanyA, CancellationToken.None);
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Movements.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Receipt, In(place, 1m)), Metadata(run));
        }

        var moved = await reader.ReadStockFingerprintAsync(CompanyA, CancellationToken.None);
        Assert.Equal(before.Labels, moved.Labels);
        Assert.True(moved.VersionSum > before.VersionSum);
        await SeedFreePhysicalSourceAsync(run, CompanyB, "SYN-RS-B-NEW", 3m);

        Assert.Equal(moved, await reader.ReadStockFingerprintAsync(CompanyA, CancellationToken.None));

        // Another company is refused before any read.
        var foreign = await port.ReadAsync(CompanyB);
        Assert.Equal((InventoryReadyStockReportOutcomeV1.Denied, 0), (foreign.Outcome, foreign.Labels.Count));
    }

    /// <summary>A stocked base-unit label seeded directly: the label's unit binding and one free balance in that unit.</summary>
    private static async Task<Guid> SeedBaseUnitLabelAsync(Run run, Guid companyId, string code, Guid unit, int scale, decimal quantity,
        int ownerKind = 1, Guid? ownerId = null)
    {
        var location = await run.LocationOfAsync(companyId);
        var label = NewLabel(companyId, code);
        await using (var owner = run.Store(companyId))
        {
            await owner.Labels.SaveLabelAsync(label, Metadata(run));
        }

        var profile = Guid.NewGuid();
        await run.ExecuteAsync("UPDATE inventory.Labels SET StockQuantityKind = 2, StockUnitId = @unit, StockUnitProfileId = @profile, StockUnitProfileVersion = 1, StockQuantityScale = @scale WHERE Id = @id",
            ("@unit", unit), ("@profile", profile), ("@scale", scale), ("@id", label.Id));
        await run.ExecuteAsync("""
            INSERT INTO inventory.Balances (Id, CompanyId, OwnerKind, OwnerId, CustodianKind, CustodianId, LocationId, LabelId, ProductId,
                Block, QuantityKind, BaseQuantity, UnitId, UnitProfileId, UnitProfileVersion, QuantityScale)
            VALUES (NEWID(), @company, @ownerKind, @owner, 1, @company, @location, @label, @product, 1, 2, @quantity, @unit, @profile, 1, @scale)
            """, ("@company", companyId), ("@ownerKind", ownerKind), ("@owner", ownerId ?? companyId), ("@location", location), ("@label", label.Id), ("@product", Product), ("@quantity", quantity),
            ("@unit", unit), ("@profile", profile), ("@scale", scale));
        return label.Id;
    }
}
