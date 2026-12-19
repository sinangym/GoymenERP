using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Lots;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>
/// SENTETIK data only. YOL-D144 (Sinan, S-18 / E-23): the Inventory read behind the "Hazır stok" report reuses the stock-position
/// screen's capture and component rule, so the same records give the same numbers on both.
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
        Assert.Equal(3, report.BaseUnitLabelsNotListed);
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
            (await new InventoryReadyStockReportReadPortV1(new Context { CompanyId = Guid.Empty }, reader, reader).ReadAsync(Company)).Outcome);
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
            (await new InventoryReadyStockReportReadPortV1(new Context(), null, null).ReadAsync(Company)).Outcome);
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
    }

    private static InventoryReadyStockReportReadPortV1 Port(WindowReader reader) => new(new Context(), reader, reader);

    private static InventoryActiveAllocationRecord Allocation(decimal kg, int? pieces = null, string? demand = null, Guid? demandId = null,
        Guid? demandLineId = null) =>
        new("Company", Company, "Company", Company, Guid.Empty, "Free", kg, Guid.NewGuid(), demand,
            demand is null ? null : demandId ?? Order, demand is null ? null : demandLineId ?? OrderLine, pieces);

    private static InventoryStockPositionRecord Record(string code, decimal freeKg = 0m, decimal blockedKg = 0m, int? freePieces = null,
        int? blockedPieces = null, InventoryActiveAllocationRecord[]? allocations = null, Guid? company = null, Guid? labelId = null)
    {
        var owningCompany = company ?? Company;
        var productId = Guid.NewGuid();
        var lot = new MaterialLot(Guid.NewGuid(), owningCompany, productId, "HEAT-1", null);
        var label = new MaterialLabel(labelId ?? Guid.NewGuid(), owningCompany, code, productId, lot.Id, (string?)null);
        var owner = new StockOwner(StockPartyKind.Company, owningCompany);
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
            (allocations ?? []).Select(allocation => allocation with { OwnerId = owningCompany, CustodianId = owningCompany, LocationId = locationId })
                .ToArray(),
            pieces);
    }

    /// <summary>The capture in label-code order, answered window by window after the last position (as the SQL reader pages).</summary>
    private sealed class WindowReader(params InventoryStockPositionRecord[] records) : IInventoryStockPositionReader, IInventoryBaseUnitStockLabelCounter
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

        public Task<int> CountBaseUnitStockLabelsAsync(Guid companyId, CancellationToken cancellationToken) => Task.FromResult(3);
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
