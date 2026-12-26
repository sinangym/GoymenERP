using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Lots;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>
/// SENTETIK data only. YOL-D144: the Inventory read behind the "Hazır stok" report reuses the stock-position
/// screen's capture and component rule, so the same records give the same numbers on both; base-unit labels (metres, pieces)
/// are listed in their own unit with cards per unit.
/// </summary>
public sealed class InventoryReadyStockReportReadPortTests
{
    private static readonly Guid Company = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Other = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private static readonly Guid Order = Guid.Parse("20000000-0000-4000-8000-000000000001");
    private static readonly Guid OrderLine = Guid.Parse("20000000-0000-4000-8000-000000000002");

    [Fact]
    public async Task The_report_rows_equal_the_stock_position_screen_for_the_same_capture_and_the_cards_are_their_sums()
    {
        var reader = new WindowReader(
            Record("SYN-RS-002", freeKg: 10.125m, blockedKg: 2m, allocations: [Allocation(4.5m, demand: InventoryAllocationDemandKindsV1.SalesOrderLine)]),
            Record("SYN-RS-001", freeKg: 7m));
        var screen = await new InventoryStockPositionService(new Context(), new User(), new Authority(), reader).SearchAsync(new());
        var report = await Port(reader).ReadAsync(Company);

        Assert.Equal(InventoryReadyStockReportOutcomeV1.Found, report.Outcome);
        Assert.Equal(screen.Items, report.Labels.Select(label => label.Position).ToArray());
        var allocated = report.Labels.Single(label => label.Position.LabelCode == "SYN-RS-002");
        Assert.Equal(("12.125", "2", "4.5", "5.625"), (allocated.Position.PhysicalKg, allocated.Position.BlockedPhysicalKg,
            allocated.Position.ActiveAllocationKg, allocated.Position.AvailableKg));
        Assert.Equal(new InventoryReadyStockTotalsV1("19.125", "2", "4.5", "12.625", 0, 0, 0, 0, 0, 0), report.Totals);
        Assert.Equal(new InventoryReadyStockTotalsV1("0", "0", "0", "0", 0, 0, 0, 0, 0, 0), report.ThirdPartyTotals);
        Assert.All(report.Labels, label => Assert.Equal(InventoryReadyStockOwnershipsV1.Own, label.Ownership));
        Assert.Empty(report.BaseUnitLabels);
        Assert.Empty(report.BaseUnitTotals);
    }

    [Fact]
    public async Task A_sales_allocation_names_its_order_and_line_and_another_demand_names_only_its_kind()
    {
        var plan = Guid.NewGuid();
        var labelId = Guid.NewGuid();
        var reader = new WindowReader(Record("SYN-RS-001", freeKg: 10m, labelId: labelId, allocations:
        [
            Allocation(2m, demand: InventoryAllocationDemandKindsV1.SalesOrderLine),
            Allocation(1m, demand: InventoryAllocationDemandKindsV1.ManufacturingPlanInput, demandId: plan, demandLineId: labelId),
            Allocation(0.5m),
        ]));
        var label = Assert.Single((await Port(reader).ReadAsync(Company)).Labels);

        Assert.Equal(new (string?, Guid?, Guid?)[]
        {
            (InventoryAllocationDemandKindsV1.SalesOrderLine, Order, OrderLine),
            (InventoryAllocationDemandKindsV1.ManufacturingPlanInput, null, null),
            (null, null, null),
        }, label.Allocations.Select(allocation => (allocation.DemandKind, allocation.SalesOrderId, allocation.SalesOrderLineId)).ToArray());
        Assert.Equal(new[] { "2", "1", "0.5" }, label.Allocations.Select(allocation => allocation.RemainingKg).ToArray());
        Assert.Equal("6.5", label.Position.AvailableKg);
    }

    [Fact]
    public async Task Pieces_are_the_recorded_counts_with_the_allocation_create_rule_and_never_guessed()
    {
        var reader = new WindowReader(
            Record("SYN-RS-001", freeKg: 8m, blockedKg: 2m, freePieces: 8, blockedPieces: 2, allocations: [Allocation(3m, pieces: 3)]),
            Record("SYN-RS-002", freeKg: 8m, freePieces: 8, allocations: [Allocation(3m)]),
            Record("SYN-RS-003", freeKg: 8m, blockedKg: 1m, freePieces: 8),
            Record("SYN-RS-004", freeKg: 8m));
        var report = await Port(reader).ReadAsync(Company);

        Assert.Equal(new (string, int?, int?, int?, int?)[]
        {
            (InventoryReadyStockPieceStatesV1.Tracked, 10, 2, 3, 5),
            // An allocation holding no piece count: allocated and available pieces are unknown.
            (InventoryReadyStockPieceStatesV1.Incomplete, 8, 0, null, null),
            // Pieces recorded on one balance only: no piece figure at all.
            (InventoryReadyStockPieceStatesV1.Incomplete, null, null, null, null),
            (InventoryReadyStockPieceStatesV1.NotTracked, null, null, null, null),
        }, report.Labels.Select(label => (label.PieceState, label.PhysicalPieces, label.BlockedPieces, label.AllocatedPieces,
            label.AvailablePieces)).ToArray());
        Assert.Equal((1, 2, 10, 2, 3, 5), (report.Totals!.PieceTrackedLabels, report.Totals.PieceIncompleteLabels, report.Totals.PhysicalPieces,
            report.Totals.BlockedPieces, report.Totals.AllocatedPieces, report.Totals.AvailablePieces));
    }

    [Fact]
    public async Task Another_company_or_no_context_is_denied_before_any_read_and_a_broken_capture_is_unavailable_never_a_partial_list()
    {
        var reader = new WindowReader(Record("SYN-RS-001", freeKg: 7m));
        Assert.Equal(InventoryReadyStockReportOutcomeV1.Denied, (await Port(reader).ReadAsync(Other)).Outcome);
        Assert.Equal(InventoryReadyStockReportOutcomeV1.Denied,
            (await new InventoryReadyStockReportReadPortV1(new Context { CompanyId = Guid.Empty }, reader, reader, Units).ReadAsync(Company)).Outcome);
        Assert.Equal(0, reader.Reads);

        // A record of another company, a label with no stock left (KLN-D146 lists only stocked labels), a capture without
        // piece counts, an over-allocated label, a store failure: the whole answer is Unavailable.
        foreach (var broken in new[]
        {
            Record("SYN-RS-009", freeKg: 7m, company: Other),
            Record("SYN-RS-009", freeKg: 0m),
            Record("SYN-RS-009", freeKg: 7m) with { BalancePieceCounts = null },
            Record("SYN-RS-009", freeKg: 7m, allocations: [Allocation(8m)]),
        })
        {
            var answer = await Port(new WindowReader(Record("SYN-RS-001", freeKg: 7m), broken)).ReadAsync(Company);
            Assert.Equal((InventoryReadyStockReportOutcomeV1.Unavailable, 0, null), (answer.Outcome, answer.Labels.Count, answer.Totals));
        }

        Assert.Equal(InventoryReadyStockReportOutcomeV1.Unavailable,
            (await Port(new WindowReader(Record("SYN-RS-001", freeKg: 7m)) { Fail = true }).ReadAsync(Company)).Outcome);
        Assert.Equal(InventoryReadyStockReportOutcomeV1.Unavailable,
            (await new InventoryReadyStockReportReadPortV1(new Context(), null, null, Units).ReadAsync(Company)).Outcome);
    }

    [Fact]
    public async Task The_whole_stock_is_read_window_after_window_and_more_than_the_bound_is_refused_never_cut()
    {
        var bound = IInventoryReadyStockReportReadPortV1.MaximumLabels;
        var exact = new WindowReader(Enumerable.Range(0, bound).Select(index => Record($"SYN-RS-{index:D5}", freeKg: 1m)).ToArray());
        var whole = await Port(exact).ReadAsync(Company);
        Assert.Equal((InventoryReadyStockReportOutcomeV1.Found, bound), (whole.Outcome, whole.Labels.Count));
        Assert.Equal((bound + InventoryReadyStockReportReadPortV1.WindowSize - 1) / InventoryReadyStockReportReadPortV1.WindowSize + 0, exact.Reads);
        Assert.All(exact.Queries, query => Assert.Equal(InventoryReadyStockReportReadPortV1.WindowSize, query.Limit));

        var over = new WindowReader(Enumerable.Range(0, bound + 1).Select(index => Record($"SYN-RS-{index:D5}", freeKg: 1m)).ToArray());
        var refused = await Port(over).ReadAsync(Company);
        Assert.Equal((InventoryReadyStockReportOutcomeV1.TooManyLabels, 0, null), (refused.Outcome, refused.Labels.Count, refused.Totals));

        // The bound counts kilogram and base-unit labels together.
        var mixed = new WindowReader(Enumerable.Range(0, bound - 1).Select(index => Record($"SYN-RS-{index:D5}", freeKg: 1m)).ToArray())
        {
            BaseRecords = [BaseRecord("SYN-RS-M-1", SettingsUnitIdentitiesV1.Metre, 2, free: 1m), BaseRecord("SYN-RS-M-2", SettingsUnitIdentitiesV1.Metre, 2, free: 1m)],
        };
        var mixedAnswer = await Port(mixed).ReadAsync(Company);
        Assert.Equal((InventoryReadyStockReportOutcomeV1.TooManyLabels, 0, 0), (mixedAnswer.Outcome, mixedAnswer.Labels.Count, mixedAnswer.BaseUnitLabels.Count));
    }

    [Fact]
    public async Task Releasing_a_40_kg_block_raises_free_by_40_and_an_overlapping_block_is_deducted_once()
    {
        // Card acceptance: "40 kg blok kalkınca serbest miktar 40 artar; örtüşen blok iki kez düşülmez". 100 kg with two block
        // actions on the same label and place (25 + 15 kg) and a 20 kg sales allocation on the free part.
        async Task<InventoryReadyStockLabelV1> Read(decimal free, decimal blocked)
        {
            var report = await Port(new WindowReader(Record("SYN-RS-BLK", freeKg: free, blockedKg: blocked,
                allocations: [Allocation(20m, demand: InventoryAllocationDemandKindsV1.SalesOrderLine)]))).ReadAsync(Company);
            Assert.Equal(InventoryReadyStockOwnershipsV1.Own, Assert.Single(report.Labels).Ownership);
            Assert.Equal((report.Labels[0].Position.PhysicalKg, report.Labels[0].Position.BlockedPhysicalKg, report.Labels[0].Position.AvailableKg),
                (report.Totals!.PhysicalKg, report.Totals.BlockedKg, report.Totals.AvailableKg));
            return report.Labels[0];
        }

        // The two overlapping block actions are one blocked bucket of 40 kg: free is 60, not 100 - 25 - 15 - 40.
        var label = Assert.Single(MaterialLabelOf(100m, 25m, 15m));
        var blocked = await Read(label.Free, label.Blocked);
        Assert.Equal(("100", "40", "20", "40"), (blocked.Position.PhysicalKg, blocked.Position.BlockedPhysicalKg,
            blocked.Position.ActiveAllocationKg, blocked.Position.AvailableKg));
        // Physical = available + allocated + blocked: the block is deducted once.
        Assert.Equal(100m, decimal.Parse(blocked.Position.AvailableKg) + decimal.Parse(blocked.Position.ActiveAllocationKg)
            + decimal.Parse(blocked.Position.BlockedPhysicalKg));

        // Releasing the 40 kg block: free (and available) rises by exactly 40; the physical total does not move.
        var released = await Read(100m, 0m);
        Assert.Equal(("100", "0", "20", "80"), (released.Position.PhysicalKg, released.Position.BlockedPhysicalKg,
            released.Position.ActiveAllocationKg, released.Position.AvailableKg));
        Assert.Equal(40m, decimal.Parse(released.Position.FreePhysicalKg) - decimal.Parse(blocked.Position.FreePhysicalKg));
    }

    /// <summary>The free and blocked kilograms the stock ledger keeps after a receipt and two block actions on one place.</summary>
    private static (decimal Free, decimal Blocked)[] MaterialLabelOf(decimal received, params decimal[] blocks)
    {
        var label = new MaterialLabel(Guid.NewGuid(), Company, "SYN-RS-LEDGER", Guid.NewGuid(), Guid.NewGuid(), (string?)null);
        var free = new StockPosition(Company, new StockOwner(StockPartyKind.Company, Company), new StockCustodian(StockPartyKind.Company, Company),
            BaseLocation, label, BlockState.Free);
        var blocked = free.WithBlock(BlockState.Blocked);
        var ledger = new StockLedger();
        ledger.Apply(new StockMovement(Guid.NewGuid(), Company, StockMovementKind.Receipt, DateTimeOffset.UnixEpoch, new StockSourceReference("synthetic.source", Guid.NewGuid()),
            [new StockMovementLine(free, StockDirection.In, Kilograms.Positive(received))]));
        foreach (var block in blocks)
            ledger.Apply(new StockMovement(Guid.NewGuid(), Company, StockMovementKind.Block, DateTimeOffset.UnixEpoch, new StockSourceReference("synthetic.source", Guid.NewGuid()),
                [new StockMovementLine(free, StockDirection.Out, Kilograms.Positive(block)), new StockMovementLine(blocked, StockDirection.In, Kilograms.Positive(block))]));
        return [(ledger.QuantityAt(free).Value, ledger.QuantityAt(blocked).Value)];
    }

    [Fact]
    public async Task Customer_fason_and_emanet_stock_is_marked_third_party_and_totalled_apart_never_added_to_our_own_stock()
    {
        // AG-038 (DEC-STK-001, URT-D22): company 1,000 kg + customer 400 kg = own 1,000 and emanet 400 — never "serbest 1,400".
        var customer = Guid.Parse("50000000-0000-4000-8000-000000000001");
        var reader = new WindowReader(
            Record("SYN-RS-OWN", freeKg: 1000m),
            Record("SYN-RS-CUS", freeKg: 300m, blockedKg: 100m, stockOwner: new StockOwner(StockPartyKind.Counterparty, customer),
                allocations: [Allocation(50m, demand: InventoryAllocationDemandKindsV1.SubcontractServiceOrderLine)]),
            Record("SYN-RS-GRP", freeKg: 25m, stockOwner: new StockOwner(StockPartyKind.Company, Other)))
        {
            BaseRecords =
            [
                BaseRecord("SYN-RS-M-OWN", SettingsUnitIdentitiesV1.Metre, 2, free: 12m),
                BaseRecord("SYN-RS-M-CUS", SettingsUnitIdentitiesV1.Metre, 2, free: 8m,
                    stockOwner: new StockOwner(StockPartyKind.Counterparty, customer)),
            ],
        };
        var report = await Port(reader).ReadAsync(Company);

        Assert.Equal(InventoryReadyStockReportOutcomeV1.Found, report.Outcome);
        Assert.Equal(new (string, string, string, Guid)[]
        {
            ("SYN-RS-CUS", InventoryReadyStockOwnershipsV1.ThirdParty, "Counterparty", customer),
            ("SYN-RS-GRP", InventoryReadyStockOwnershipsV1.ThirdParty, "Company", Other),
            ("SYN-RS-OWN", InventoryReadyStockOwnershipsV1.Own, "Company", Company),
        }, report.Labels.Select(label => (label.Position.LabelCode, label.Ownership, label.Position.OwnerKind, label.Position.OwnerId)).ToArray());
        Assert.Equal(new InventoryReadyStockTotalsV1("1000", "0", "0", "1000", 0, 0, 0, 0, 0, 0), report.Totals);
        Assert.Equal(new InventoryReadyStockTotalsV1("425", "100", "50", "275", 0, 0, 0, 0, 0, 0), report.ThirdPartyTotals);
        Assert.Equal(new (string, string, string, Guid)[]
        {
            ("SYN-RS-M-CUS", InventoryReadyStockOwnershipsV1.ThirdParty, "Counterparty", customer),
            ("SYN-RS-M-OWN", InventoryReadyStockOwnershipsV1.Own, "Company", Company),
        }, report.BaseUnitLabels.Select(label => (label.LabelCode, label.Ownership, label.OwnerKind, label.OwnerId)).ToArray());
        Assert.Equal(new InventoryReadyStockBaseUnitTotalsV1[] { new(SettingsUnitIdentitiesV1.Metre, "m", 1, "12", "0", "0", "12") },
            report.BaseUnitTotals.ToArray());
        Assert.Equal(new InventoryReadyStockBaseUnitTotalsV1[] { new(SettingsUnitIdentitiesV1.Metre, "m", 1, "8", "0", "0", "8") },
            report.ThirdPartyBaseUnitTotals.ToArray());

        // URT-D22: a broken sales order allocation on customer goods is reported as stored (the report centre marks it), never
        // dropped and never a failed answer for the whole company.
        var broken = await Port(new WindowReader(Record("SYN-RS-OWN", freeKg: 1000m),
            Record("SYN-RS-CUS", freeKg: 400m, stockOwner: new StockOwner(StockPartyKind.Counterparty, customer),
                allocations: [Allocation(50m, demand: InventoryAllocationDemandKindsV1.SalesOrderLine)]))).ReadAsync(Company);
        Assert.Equal(InventoryReadyStockReportOutcomeV1.Found, broken.Outcome);
        var held = broken.Labels.Single(label => label.Ownership == InventoryReadyStockOwnershipsV1.ThirdParty);
        Assert.Equal((InventoryAllocationDemandKindsV1.SalesOrderLine, "50", "350"), (held.Allocations.Single().DemandKind,
            held.Position.ActiveAllocationKg, held.Position.AvailableKg));
        Assert.Equal(("1000", "1000"), (broken.Totals!.PhysicalKg, broken.Totals.AvailableKg));
        Assert.Equal(("400", "50"), (broken.ThirdPartyTotals!.PhysicalKg, broken.ThirdPartyTotals.AllocatedKg));
    }

    [Fact]
    public async Task Base_unit_labels_are_listed_in_their_own_unit_with_allocations_and_cards_per_unit_never_converted_or_added()
    {
        var reader = new WindowReader(Record("SYN-RS-001", freeKg: 7m))
        {
            BaseRecords =
            [
                BaseRecord("SYN-RS-M-1", SettingsUnitIdentitiesV1.Metre, 2, free: 12.5m, blocked: 2.5m,
                    allocations: [BaseAllocation(4m, InventoryAllocationDemandKindsV1.SalesOrderLine)]),
                BaseRecord("SYN-RS-P-1", SettingsUnitIdentitiesV1.Piece, 0, free: 10m, allocations: [BaseAllocation(3m, InventoryAllocationDemandKindsV1.SalesOrderLine)]),
                BaseRecord("SYN-RS-M-2", SettingsUnitIdentitiesV1.Metre, 2, free: 5.25m),
                BaseRecord("SYN-RS-M-3", SettingsUnitIdentitiesV1.Metre, 2, blocked: 1m),
            ],
        };
        var report = await Port(reader).ReadAsync(Company);

        Assert.Equal(InventoryReadyStockReportOutcomeV1.Found, report.Outcome);
        Assert.Equal(new (string, string, string, string, string, string, int)[]
        {
            ("SYN-RS-M-1", "m", "15", "2.5", "4", "8.5", 1),
            ("SYN-RS-M-2", "m", "5.25", "0", "0", "5.25", 0),
            ("SYN-RS-M-3", "m", "1", "1", "0", "0", 0),
            ("SYN-RS-P-1", "adet", "10", "0", "3", "7", 1),
        }, report.BaseUnitLabels.Select(label => (label.LabelCode, label.UnitCode, label.Physical, label.Blocked, label.Allocated, label.Available,
            label.Allocations.Count)).ToArray());
        Assert.All(report.BaseUnitLabels, label => Assert.Equal(Company, label.CompanyId));
        var allocation = report.BaseUnitLabels[0].Allocations.Single();
        Assert.Equal(("4", InventoryAllocationDemandKindsV1.SalesOrderLine, (Guid?)Order, (Guid?)OrderLine),
            (allocation.RemainingQuantity, allocation.DemandKind, allocation.SalesOrderId, allocation.SalesOrderLineId));
        // Cards per unit, in unit-code order; metres and pieces are never added together, and nothing reaches the kilogram cards.
        Assert.Equal(new InventoryReadyStockBaseUnitTotalsV1[]
        {
            new(SettingsUnitIdentitiesV1.Piece, "adet", 1, "10", "0", "3", "7"),
            new(SettingsUnitIdentitiesV1.Metre, "m", 3, "21.25", "3.5", "4", "13.75"),
        }, report.BaseUnitTotals.ToArray());
        Assert.Equal(new InventoryReadyStockTotalsV1("7", "0", "0", "7", 0, 0, 0, 0, 0, 0), report.Totals);
        Assert.Equal(new[] { "SYN-RS-001" }, report.Labels.Select(label => label.Position.LabelCode).ToArray());
    }

    [Fact]
    public async Task A_broken_base_unit_capture_an_unknown_unit_or_another_company_is_unavailable_never_a_partial_list()
    {
        var good = BaseRecord("SYN-RS-M-1", SettingsUnitIdentitiesV1.Metre, 2, free: 5m);
        foreach (var broken in new[]
        {
            BaseRecord("SYN-RS-M-9", SettingsUnitIdentitiesV1.Metre, 2, free: 5m, company: Other),
            BaseRecord("SYN-RS-M-9", SettingsUnitIdentitiesV1.Metre, 2),
            BaseRecord("SYN-RS-M-9", Guid.NewGuid(), 2, free: 5m),
            BaseRecord("SYN-RS-M-9", SettingsUnitIdentitiesV1.Kilogram, 3, free: 5m),
            BaseRecord("SYN-RS-M-9", SettingsUnitIdentitiesV1.Metre, 2, free: 5m, allocations: [BaseAllocation(6m)]),
            BaseRecord("SYN-RS-M-9", SettingsUnitIdentitiesV1.Metre, 2, free: 5m, allocations: [BaseAllocation(1m) with { Block = "Blocked" }]),
            BaseRecord("SYN-RS-M-9", SettingsUnitIdentitiesV1.Metre, 2, free: 5m, allocations: [BaseAllocation(1m) with { UnitProfileVersion = 9 }]),
            BaseRecord("SYN-RS-M-9", SettingsUnitIdentitiesV1.Metre, 2, free: 5m, allocations: [BaseAllocation(1.005m)]),
            BaseRecord("SYN-RS-M-9", SettingsUnitIdentitiesV1.Metre, 2, free: 5m, allocations: [BaseAllocation(1m) with { LocationId = Guid.NewGuid() }]),
            BaseRecord("SYN-RS-M-9", SettingsUnitIdentitiesV1.Metre, 2, free: 5m,
                allocations: [BaseAllocation(1m, InventoryAllocationDemandKindsV1.SalesOrderLine) with { DemandLineId = null }]),
        })
        {
            var answer = await Port(new WindowReader(Record("SYN-RS-001", freeKg: 7m)) { BaseRecords = [good, broken] }).ReadAsync(Company);
            Assert.Equal((InventoryReadyStockReportOutcomeV1.Unavailable, 0, 0, null),
                (answer.Outcome, answer.Labels.Count, answer.BaseUnitLabels.Count, answer.Totals));
        }

        // A label listed as both kilogram and base-unit stock, or base-unit stock without Settings' unit identities.
        var twice = new WindowReader(Record("SYN-RS-M-1", freeKg: 7m, labelId: good.Physical.Label.Id)) { BaseRecords = [good] };
        Assert.Equal(InventoryReadyStockReportOutcomeV1.Unavailable, (await Port(twice).ReadAsync(Company)).Outcome);
        var noUnits = new WindowReader { BaseRecords = [good] };
        Assert.Equal(InventoryReadyStockReportOutcomeV1.Unavailable,
            (await new InventoryReadyStockReportReadPortV1(new Context(), noUnits, noUnits, null).ReadAsync(Company)).Outcome);
        Assert.Equal(InventoryReadyStockReportOutcomeV1.Found,
            (await new InventoryReadyStockReportReadPortV1(new Context(), new WindowReader(), new WindowReader(), null).ReadAsync(Company)).Outcome);
    }

    [Fact]
    public async Task A_label_written_between_the_first_and_the_last_window_makes_the_whole_answer_unavailable()
    {
        var steady = new WindowReader(Record("SYN-RS-001", freeKg: 7m)) { BaseRecords = [BaseRecord("SYN-RS-M-1", SettingsUnitIdentitiesV1.Metre, 2, free: 5m)] };
        Assert.Equal(InventoryReadyStockReportOutcomeV1.Found, (await Port(steady).ReadAsync(Company)).Outcome);
        Assert.Equal(2, steady.FingerprintReads);

        // A write between the windows bumps a label version (or adds a label): the fingerprint after differs from the one before.
        foreach (var moved in new[] { new InventoryReadyStockFingerprint(5, 41), new InventoryReadyStockFingerprint(6, 40) })
        {
            var changing = new WindowReader(Record("SYN-RS-001", freeKg: 7m)) { Fingerprints = [new(5, 40), moved] };
            var answer = await Port(changing).ReadAsync(Company);
            Assert.Equal((InventoryReadyStockReportOutcomeV1.Unavailable, 0, null), (answer.Outcome, answer.Labels.Count, answer.Totals));
        }
    }

    private static InventoryReadyStockReportReadPortV1 Port(WindowReader reader) => new(new Context(), reader, reader, Units);

    private static InventoryActiveAllocationRecord Allocation(decimal kg, int? pieces = null, string? demand = null, Guid? demandId = null,
        Guid? demandLineId = null) =>
        new("Company", Company, "Company", Company, Guid.Empty, "Free", kg, Guid.NewGuid(), demand,
            demand is null ? null : demandId ?? Order, demand is null ? null : demandLineId ?? OrderLine, pieces);

    private static InventoryStockPositionRecord Record(string code, decimal freeKg = 0m, decimal blockedKg = 0m, int? freePieces = null,
        int? blockedPieces = null, InventoryActiveAllocationRecord[]? allocations = null, Guid? company = null, Guid? labelId = null,
        StockOwner? stockOwner = null)
    {
        var owningCompany = company ?? Company;
        var productId = Guid.NewGuid();
        var lot = new MaterialLot(Guid.NewGuid(), owningCompany, productId, "HEAT-1", null);
        var label = new MaterialLabel(labelId ?? Guid.NewGuid(), owningCompany, code, productId, lot.Id, (string?)null);
        var owner = stockOwner ?? new StockOwner(StockPartyKind.Company, owningCompany);
        var custodian = new StockCustodian(StockPartyKind.Company, owningCompany);
        var locationId = Guid.NewGuid();
        var balances = new List<StockBalance>();
        var pieces = new List<int?>();
        if (freeKg > 0m || blockedKg == 0m)
        {
            balances.Add(new StockBalance(new StockPosition(owningCompany, owner, custodian, locationId, label, BlockState.Free), Kilograms.Of(freeKg)));
            pieces.Add(freePieces);
        }

        if (blockedKg > 0m)
        {
            balances.Add(new StockBalance(new StockPosition(owningCompany, owner, custodian, locationId, label, BlockState.Blocked),
                Kilograms.Positive(blockedKg)));
            pieces.Add(blockedPieces);
        }

        return new InventoryStockPositionRecord(3, label, lot, balances,
            (allocations ?? []).Select(allocation => allocation with
            {
                OwnerKind = owner.Kind.ToString(), OwnerId = owner.Id, CustodianId = owningCompany, LocationId = locationId,
            })
                .ToArray(),
            pieces);
    }

    private static readonly ISettingsUnitIdentityCatalogV1 Units = new ApprovedSettingsUnitIdentityCatalog();
    private static readonly Guid BaseLocation = Guid.Parse("30000000-0000-4000-8000-000000000001");

    private static InventoryBaseUnitActiveAllocationRecord BaseAllocation(decimal quantity, string? demand = null) =>
        new(Guid.NewGuid(), "Company", Company, "Company", Company, BaseLocation, "Free", Guid.Empty, Guid.Empty, 0, 0, quantity, demand,
            demand is null ? null : Order, demand is null ? null : OrderLine);

    private static InventoryBaseUnitStockRecord BaseRecord(string code, Guid unit, int scale, decimal free = 0m, decimal blocked = 0m,
        InventoryBaseUnitActiveAllocationRecord[]? allocations = null, Guid? company = null, StockOwner? stockOwner = null)
    {
        var owningCompany = company ?? Company;
        var binding = new StockBaseUnitBindingV1(owningCompany, unit, Guid.Parse("40000000-0000-4000-8000-000000000001"), 1, scale);
        var label = MaterialLabel.InBaseUnit(Guid.NewGuid(), owningCompany, code, Guid.NewGuid(), Guid.NewGuid(), "1", binding);
        var owner = stockOwner ?? new StockOwner(StockPartyKind.Company, owningCompany);
        var custodian = new StockCustodian(StockPartyKind.Company, owningCompany);
        var balances = new List<StockBalance>();
        if (free > 0m || blocked == 0m) balances.Add(StockBalance.InBaseUnit(new StockPosition(owningCompany, owner, custodian, BaseLocation, label, BlockState.Free), binding, free));
        if (blocked > 0m) balances.Add(StockBalance.InBaseUnit(new StockPosition(owningCompany, owner, custodian, BaseLocation, label, BlockState.Blocked), binding, blocked));
        return new InventoryBaseUnitStockRecord(new InventoryLabelPhysicalRecordV2(3, label, balances),
            (allocations ?? []).Select(allocation => allocation with
            {
                OwnerKind = owner.Kind.ToString(), OwnerId = owner.Id, CustodianId = owningCompany,
                UnitId = allocation.UnitId == Guid.Empty ? unit : allocation.UnitId,
                UnitProfileId = allocation.UnitProfileId == Guid.Empty ? binding.ProfileId : allocation.UnitProfileId,
                UnitProfileVersion = allocation.UnitProfileVersion == 0 ? 1 : allocation.UnitProfileVersion,
                QuantityScale = scale,
            }).ToArray());
    }

    /// <summary>The capture in label-code order, answered window by window after the last position (as the SQL reader pages).</summary>
    private sealed class WindowReader(params InventoryStockPositionRecord[] records) : IInventoryStockPositionReader, IInventoryReadyStockReader
    {
        private readonly InventoryStockPositionRecord[] ordered = records.OrderBy(record => record.Label.Code, StringComparer.Ordinal)
            .ThenBy(record => record.Label.Id).ToArray();

        public int Reads { get; private set; }
        public bool Fail { get; init; }
        public List<InventoryStockPositionReadQuery> Queries { get; } = [];

        public Task<InventoryStockPositionWindow> SearchAsync(Guid companyId, InventoryStockPositionReadQuery query,
            CancellationToken cancellationToken)
        {
            Reads++;
            Queries.Add(query);
            if (Fail) throw new InvalidOperationException("SENTETIK provider failure");
            var after = query.After;
            var rest = ordered.Where(record => after is null || string.CompareOrdinal(record.Label.Code, after.LabelCode) > 0
                || (record.Label.Code == after.LabelCode && record.Label.Id.CompareTo(after.LabelId) > 0)).ToArray();
            var page = rest.Take(query.Limit).ToArray();
            return Task.FromResult(new InventoryStockPositionWindow(page, rest.Length > query.Limit,
                page.Length == 0 ? null : new(page[^1].Label.Code, page[^1].Label.Id)));
        }

        public IReadOnlyList<InventoryBaseUnitStockRecord> BaseRecords { get; init; } = [];
        public IReadOnlyList<InventoryReadyStockFingerprint> Fingerprints { get; init; } = [];
        public int FingerprintReads { get; private set; }

        public Task<InventoryBaseUnitStockWindow> SearchBaseUnitStockAsync(Guid companyId, InventoryStockPositionPosition? after, int limit,
            CancellationToken cancellationToken)
        {
            var rest = BaseRecords.OrderBy(record => record.Physical.Label.Code, StringComparer.Ordinal).ThenBy(record => record.Physical.Label.Id)
                .Where(record => after is null || string.CompareOrdinal(record.Physical.Label.Code, after.LabelCode) > 0
                    || (record.Physical.Label.Code == after.LabelCode && record.Physical.Label.Id.CompareTo(after.LabelId) > 0)).ToArray();
            var page = rest.Take(limit).ToArray();
            return Task.FromResult(new InventoryBaseUnitStockWindow(page, rest.Length > limit,
                page.Length == 0 ? null : new(page[^1].Physical.Label.Code, page[^1].Physical.Label.Id)));
        }

        public Task<InventoryReadyStockFingerprint> ReadStockFingerprintAsync(Guid companyId, CancellationToken cancellationToken)
        {
            var read = FingerprintReads++;
            return Task.FromResult(Fingerprints.Count == 0 ? new InventoryReadyStockFingerprint(1, 1) : Fingerprints[Math.Min(read, Fingerprints.Count - 1)]);
        }
    }

    private sealed class Context : ICompanyContext
    {
        public bool IsResolved => CompanyId != Guid.Empty;
        public Guid CompanyId { get; init; } = Company;
        public void Set(Guid companyId) => throw new InvalidOperationException("SENTETIK: the context is fixed.");
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "SENTETIK-user";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }

    private sealed class Authority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
    }
}
