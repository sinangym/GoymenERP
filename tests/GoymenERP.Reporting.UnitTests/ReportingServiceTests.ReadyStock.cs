using System.Text;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure;

namespace GoymenERP.Reporting.UnitTests;

/// <summary>SENTETIK data only. YOL-D144 (Sinan, S-18 / E-23): the read-only "Hazır stok" report.</summary>
public sealed partial class ReportingServiceTests
{
    private static readonly string[] ReadyStockRead = [ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead];
    private static readonly Guid ReadyProduct = Guid.Parse("f0000000-0000-4000-8000-000000000401");
    private static readonly Guid ReadyLocation = Guid.Parse("f1000000-0000-4000-8000-000000000401");
    private static readonly Guid ReadyOrder = Guid.Parse("f2000000-0000-4000-8000-000000000401");
    private static readonly Guid ReadyOrderLine = Guid.Parse("f3000000-0000-4000-8000-000000000401");

    private static Guid ReadyLabel(int number) => Guid.Parse($"f4000000-0000-4000-8000-{400 + number:D12}");

    private static Guid ReadyAllocation(int number) => Guid.Parse($"f5000000-0000-4000-8000-{400 + number:D12}");

    private static ReportingReadyStockSourceLabelV1 ReadyLabelRow(int number, string code, string physical, string allocated, string available,
        string blocked, string pieceState = "NotTracked", int? physicalPieces = null, int? allocatedPieces = null, int? availablePieces = null,
        int? blockedPieces = null, params ReportingReadyStockSourceAllocationV1[] allocations) =>
        new(ReadyLabel(number), code, ReadyProduct, ReadyLocation, physical, blocked, allocated, available, pieceState, physicalPieces, blockedPieces,
            allocatedPieces, availablePieces, allocations);

    private static ReportingHarness WithReadyStock()
    {
        var harness = new ReportingHarness();
        // Owner order is not the report order: the report orders by label code.
        harness.ReadyStock.Labels.Add(ReadyLabelRow(2, "SYN-RS-002", "12.125", "4.5", "5.625", "2", "Tracked", 10, 3, 5, 2,
            new ReportingReadyStockSourceAllocationV1(ReadyAllocation(1), "4.5", 3, "sales.order-line", ReadyOrder, ReadyOrderLine)));
        harness.ReadyStock.Labels.Add(ReadyLabelRow(1, "SYN-RS-001", "7", "0", "7", "0"));
        harness.ReadyStock.Labels.Add(ReadyLabelRow(3, "SYN-RS-003", "3", "1", "2", "0", "Incomplete", 5, null, null, 0,
            new ReportingReadyStockSourceAllocationV1(ReadyAllocation(2), "1", null, "manufacturing.plan-input", null, null)));
        harness.ReadyStock.Totals = new("22.125", "2", "5.5", "14.625", 1, 1, 10, 2, 3, 5);
        harness.ReadyStock.BaseUnitLabelsNotListed = 2;
        return harness;
    }

    private static Task<ReportingTableV1> RunReadyStock(ReportingHarness harness, int? page = null, int? pageSize = null) =>
        harness.Service(Reader, ReadyStockRead).RunAsync("ready-stock", new Dictionary<string, string?>(), page, pageSize);

    [Fact]
    public async Task The_ready_stock_report_is_listed_only_for_the_stock_position_reads_and_asks_nothing_without_them()
    {
        var harness = WithReadyStock();
        foreach (var missing in ReadyStockRead)
        {
            var held = ReadyStockRead.Where(permission => permission != missing).ToArray();
            Assert.DoesNotContain((await harness.Service(Reader, held).ListReportsAsync()).Reports, report => report.Id == "ready-stock");
            Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
                harness.Service(Reader, held).RunAsync("ready-stock", new Dictionary<string, string?>(), null, null))).StatusCode);
        }

        Assert.Empty(harness.ReadyStock.Asked);
        var listed = (await harness.Service(Reader, ReadyStockRead).ListReportsAsync()).Reports.Single(report => report.Id == "ready-stock");
        Assert.Equal(("inventory", false), (listed.OwnerModule, listed.CanExport));
    }

    [Fact]
    public async Task The_ready_stock_report_lists_labels_in_code_order_with_their_allocation_rows_and_the_owners_four_cards()
    {
        var harness = WithReadyStock();
        var table = await RunReadyStock(harness);
        Assert.Equal(new[] { ReportingHarness.Company }, harness.ReadyStock.Asked.ToArray());
        Assert.Equal(ReportingCatalogV1.Find("ready-stock")!.Columns.Select(column => column.Id), table.Columns);
        Assert.Equal(new[] { "Label", "Label", "Allocation", "Label", "Allocation" }, table.Rows.Select(row => row[0]).ToArray());
        Assert.Equal(new[] { "SYN-RS-001", "SYN-RS-002", "SYN-RS-002", "SYN-RS-003", "SYN-RS-003" }, table.Rows.Select(row => row[1]).ToArray());
        // A free label: not highlighted, kilograms only (kg-only label: no piece figure).
        Assert.Equal(new string?[] { "Label", "SYN-RS-001", ReadyLabel(1).ToString("D"), ReadyProduct.ToString("D"), ReadyLocation.ToString("D"),
            "false", "7", "0", "7", "0", "NotTracked", null, null, null, null, null, null, null, null }, table.Rows[0].ToArray());
        // An allocated piece-tracking label and its sales allocation row with the order link.
        Assert.Equal(new string?[] { "true", "12.125", "4.5", "5.625", "2", "Tracked", "10", "3", "5", "2", null, null, null, null },
            table.Rows[1].Skip(5).ToArray());
        Assert.Equal(new string?[] { "Allocation", "SYN-RS-002", ReadyLabel(2).ToString("D"), ReadyProduct.ToString("D"), ReadyLocation.ToString("D"),
            "true", null, "4.5", null, null, null, null, "3", null, null, "sales.order-line", ReadyOrder.ToString("D"), ReadyOrderLine.ToString("D"),
            ReadyAllocation(1).ToString("D") }, table.Rows[2].ToArray());
        // Another demand keeps only its kind (no order link); unknown pieces stay unknown.
        Assert.Equal(new string?[] { "true", "3", "1", "2", "0", "Incomplete", "5", null, null, "0" }, table.Rows[3].Skip(5).Take(10).ToArray());
        Assert.Equal(new string?[] { "manufacturing.plan-input", null, null, ReadyAllocation(2).ToString("D") }, table.Rows[4].Skip(15).ToArray());
        Assert.Equal(new[]
        {
            new ReportingSummaryItemV1("readyPhysicalKg", "22.125"), new ReportingSummaryItemV1("readyAllocatedKg", "5.5"),
            new ReportingSummaryItemV1("readyAvailableKg", "14.625"), new ReportingSummaryItemV1("readyBlockedKg", "2"),
            new ReportingSummaryItemV1("readyPhysicalPieces", "10"), new ReportingSummaryItemV1("readyAllocatedPieces", "3"),
            new ReportingSummaryItemV1("readyAvailablePieces", "5"), new ReportingSummaryItemV1("readyBlockedPieces", "2"),
            new ReportingSummaryItemV1("labels", "3"), new ReportingSummaryItemV1("allocatedLabels", "2"),
            new ReportingSummaryItemV1("pieceTrackedLabels", "1"), new ReportingSummaryItemV1("pieceIncompleteLabels", "1"),
            new ReportingSummaryItemV1("pageRows", "5"),
        }, table.Summary.ToArray());
        Assert.Equal(new[] { new ReportingSummaryItemV1("baseUnitLabelsNotListed", "2") }, table.SourceStatuses.ToArray());

        // A page is a slice of the whole ordered list; the cards stay the whole list's.
        var second = await RunReadyStock(harness, 2, 2);
        Assert.Equal(new[] { "Allocation", "Label" }, second.Rows.Select(row => row[0]).ToArray());
        Assert.True(second.HasMore);
        Assert.Contains(new ReportingSummaryItemV1("readyPhysicalKg", "22.125"), second.Summary);
    }

    [Fact]
    public async Task Piece_cards_appear_only_when_a_label_records_pieces_and_an_empty_stock_is_a_recorded_empty_report()
    {
        var harness = new ReportingHarness();
        harness.ReadyStock.Labels.Add(ReadyLabelRow(1, "SYN-RS-001", "7", "0", "7", "0"));
        harness.ReadyStock.Totals = new("7", "0", "0", "7", 0, 0, 0, 0, 0, 0);
        var table = await RunReadyStock(harness);
        Assert.DoesNotContain(table.Summary, item => item.Id.EndsWith("Pieces", StringComparison.Ordinal));
        Assert.Empty(table.SourceStatuses);

        var empty = new ReportingHarness();
        empty.ReadyStock.Totals = new("0", "0", "0", "0", 0, 0, 0, 0, 0, 0);
        var none = await RunReadyStock(empty);
        Assert.Empty(none.Rows);
        Assert.Contains(new ReportingSummaryItemV1("readyPhysicalKg", "0"), none.Summary);
    }

    [Fact]
    public async Task A_company_over_the_label_bound_is_refused_and_never_shown_as_a_cut_list()
    {
        var harness = WithReadyStock();
        harness.ReadyStock.TooManyLabels = true;
        Assert.Equal((503, ReportingProblemCodesV1.SourceTooManyLabels), await Code(() => RunReadyStock(harness)));
    }

    [Fact]
    public async Task A_malformed_ready_stock_owner_answer_fails_the_whole_report_closed()
    {
        async Task<(int, string)> RunWith(Action<FakeReadyStock> arrange)
        {
            var harness = WithReadyStock();
            arrange(harness.ReadyStock);
            return await Code(() => RunReadyStock(harness));
        }

        var unavailable = (503, ReportingProblemCodesV1.SourceUnavailable);
        Assert.Equal(unavailable, await RunWith(source => source.AnswerAs = ReportingHarness.OtherCompany));
        Assert.Equal(unavailable, await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.Unavailable));
        Assert.Equal((403, "forbidden"), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.Denied));
        Assert.Equal((503, ReportingProblemCodesV1.SourceNotConnected), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.NotConnected));
        Assert.Equal(unavailable, await RunWith(source => source.Totals = null));
        // The same label twice; a label without stock (KLN-D146); the screen's identity broken; a non-invariant amount.
        Assert.Equal(unavailable, await RunWith(source => source.Labels.Add(source.Labels[1])));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { PhysicalKg = "0", AvailableKg = "0" }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { AvailableKg = "6" }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { PhysicalKg = "7,0" }));
        // Allocations that do not add up to the allocated part, an allocation without its order, an order on another demand.
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with
        {
            Allocations = [source.Labels[0].Allocations[0] with { RemainingKg = "4" }],
        }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with
        {
            Allocations = [source.Labels[0].Allocations[0] with { SalesOrderId = null }],
        }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[2] = source.Labels[2] with
        {
            Allocations = [source.Labels[2].Allocations[0] with { SalesOrderId = ReadyOrder, SalesOrderLineId = ReadyOrderLine }],
        }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { Allocations = source.Labels[0].Allocations }));
        // Piece figures that do not fit their state, and cards that are not the sums of the rows.
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { PhysicalPieces = 4 }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with { AvailablePieces = 6 }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[2] = source.Labels[2] with { AllocatedPieces = 1 }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with { PieceState = "Estimated" }));
        Assert.Equal(unavailable, await RunWith(source => source.Totals = source.Totals! with { AvailableKg = "14.6" }));
        Assert.Equal(unavailable, await RunWith(source => source.Totals = source.Totals! with { PhysicalPieces = 15 }));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitLabelsNotListed = -1));
    }

    [Fact]
    public async Task A_permission_revoked_while_the_ready_stock_owner_read_ran_releases_nothing()
    {
        var harness = WithReadyStock();
        var authority = new FakeAuthority(ReadyStockRead) { RevokeAfter = ReadyStockRead.Length };
        var refused = await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ReportingHarness.Company, authority).RunAsync("ready-stock", new Dictionary<string, string?>(), null, null));
        Assert.Equal(403, refused.StatusCode);
        Assert.Single(harness.ReadyStock.Asked);
    }

    [Fact]
    public async Task A_ready_stock_export_keeps_row_kind_label_and_allocation_and_writes_the_screen_texts()
    {
        var harness = WithReadyStock();
        var request = new ReportingExportRequestV1("xlsx", new Dictionary<string, string?>(), 1, 100, ["labelCode", "allocatedKg", "salesOrderId"]);
        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ReadyStockRead).ExportAsync("ready-stock", request))).StatusCode);
        var csv = await harness.Service(Reader, [.. ReadyStockRead, ErpPermissions.ReportingExport]).ExportAsync("ready-stock",
            request with { Format = "csv" });
        var lines = Encoding.UTF8.GetString(csv.Content, 3, csv.Content.Length - 3).Split("\r\n");
        Assert.Equal("Etiket,Tahsisli kg,Sipariş kimliği,Satır türü,Etiket kimliği,Tahsis kimliği", lines[0]);
        Assert.Equal($"SYN-RS-002,4.5,{ReadyOrder:D},Tahsis,{ReadyLabel(2):D},{ReadyAllocation(1):D}", lines[3]);
        Assert.Equal(5, csv.RowCount);
        var xlsx = await harness.Service(Reader, [.. ReadyStockRead, ErpPermissions.ReportingExport]).ExportAsync("ready-stock", request);
        Assert.Equal(5, xlsx.RowCount);
    }
}
