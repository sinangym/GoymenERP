using System.Text;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure;

namespace GoymenERP.Reporting.UnitTests;

/// <summary>
/// SENTETIK data only. YOL-D143 / S-22 (H-8, E-31): the read-only "Sevkiyat raporu". S17 (Sinan, 20 Dec 2026, KARARLAR.md on
/// claude/pano-kararlar-20261219 @ 3fa2db1f): "Hazır miktar tahsisin kendi birimiyle gösterilir; adet, metre ve kg ayrı kalır,
/// birimler toplanmaz." — the "hazır" cell lists each unit apart; only kilograms enter the kilogram total.
/// </summary>
public sealed partial class ReportingServiceTests
{
    private static readonly string[] ShipmentRead = [ErpPermissions.SalesReportsRead, ErpPermissions.CounterpartyPartiesRead];
    private static readonly Guid ShipParty = Guid.Parse("e0000000-0000-4000-8000-000000000501");
    private static readonly Guid ShipAccount = Guid.Parse("e1000000-0000-4000-8000-000000000501");
    private static readonly Guid ShipProduct = Guid.Parse("e2000000-0000-4000-8000-000000000501");

    private static Guid ShipOrder(int number) => Guid.Parse($"e3000000-0000-4000-8000-{500 + number:D12}");

    private static Guid ShipLine(int number) => Guid.Parse($"e4000000-0000-4000-8000-{500 + number:D12}");

    private static ReportingShipmentSourceLineV1 ShipmentLine(int order, string orderNumber, int line, int lineNumber, string unit,
        string? ordered, string? shipped, string? remaining, string ready, IReadOnlyList<ReportingShipmentReadyQuantityV1>? quantities,
        string measure = "Measured",
        string? awaiting = "0", bool completed = false) =>
        new(ShipOrder(order), orderNumber, measure == "Measured" ? new DateOnly(2026, 12, 1) : null, new DateOnly(2026, 12, 20), ShipParty,
            ShipAccount, "CAR-SYN-1", "SENTETIK Müşteri A.Ş.", ShipLine(line), lineNumber, ShipProduct, "SYN-PRD", "SENTETIK profil", unit, measure,
            ordered, shipped, remaining, measure == "Measured" ? awaiting : null, completed, ready, quantities);

    private static ReportingShipmentReadyQuantityV1 Kg(string quantity, int count) => new("kg", true, quantity, count);

    private static ReportingHarness WithShipments()
    {
        var harness = new ReportingHarness();
        // Owner order (by group) is not the report order: the report orders by order number and line number.
        // The adet line holds kilograms and pieces: two units side by side, never summed.
        harness.Shipments.Lines.Add(ShipmentLine(2, "SS-2026-000002", 3, 1, "adet", "40", "10", "30", "Allocated",
            [Kg("125.5", 2), new("adet", false, "12.0", 1)]));
        harness.Shipments.Lines.Add(ShipmentLine(1, "SS-2026-000001", 2, 2, "kg", "2.25", "1", "1.25", "None", []));
        harness.Shipments.Lines.Add(ShipmentLine(1, "SS-2026-000001", 1, 1, "kg", "10.000", "0", "10", "Allocated", [Kg("4.5", 1)], awaiting: "5"));
        harness.Shipments.Lines.Add(ShipmentLine(3, "SS-2026-000003", 4, 1, "kg", null, null, null, "Unreadable", null,
            measure: "TolerancePolicyUnavailable"));
        return harness;
    }

    private static Task<ReportingTableV1> RunShipments(ReportingHarness harness, int? page = null, int? pageSize = null) =>
        harness.Service(Reader, ShipmentRead).RunAsync("shipments", new Dictionary<string, string?>(), page, pageSize);

    [Fact]
    public async Task The_shipment_report_is_listed_only_for_the_sales_report_and_party_reads_and_asks_nothing_without_them()
    {
        var harness = WithShipments();
        foreach (var missing in ShipmentRead)
        {
            var held = ShipmentRead.Where(permission => permission != missing).ToArray();
            Assert.DoesNotContain((await harness.Service(Reader, held).ListReportsAsync()).Reports, report => report.Id == "shipments");
            Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
                harness.Service(Reader, held).RunAsync("shipments", new Dictionary<string, string?>(), null, null))).StatusCode);
        }

        Assert.Empty(harness.Shipments.Asked);
        var listed = (await harness.Service(Reader, ShipmentRead).ListReportsAsync()).Reports.Single(report => report.Id == "shipments");
        Assert.Equal(("sales", false), (listed.OwnerModule, listed.CanExport));
    }

    [Fact]
    public async Task The_shipment_report_lists_every_open_line_in_order_number_order_with_its_ready_shipped_and_remaining_figures()
    {
        var harness = WithShipments();
        var table = await RunShipments(harness);
        Assert.Equal(new[] { ReportingHarness.Company }, harness.Shipments.Asked.ToArray());
        Assert.Equal(ReportingCatalogV1.Find("shipments")!.Columns.Select(column => column.Id), table.Columns);
        Assert.Equal(new[] { ("SS-2026-000001", "1"), ("SS-2026-000001", "2"), ("SS-2026-000002", "1"), ("SS-2026-000003", "1") },
            table.Rows.Select(row => (row[0]!, row[8]!)).ToArray());
        // A measured kg line with stock allocated: the order unit's figures (owner text normalised, never converted) and the kg apart.
        Assert.Equal(new string?[]
        {
            "SS-2026-000001", ShipOrder(1).ToString("D"), "2026-12-01", "2026-12-20", "CAR-SYN-1", "SENTETIK Müşteri A.Ş.", ShipParty.ToString("D"),
            ShipAccount.ToString("D"), "1", ShipLine(1).ToString("D"), "SYN-PRD", "SENTETIK profil", ShipProduct.ToString("D"), "kg", "10", "0", "10",
            "4.5 kg", "1", "Allocated", "5", "false", "Measured",
        }, table.Rows[0].ToArray());
        // No active allocation: "0", never empty. The kilogram total adds kilograms only (4.5 + 125.5; the 12 adet are not added).
        Assert.Equal(new string?[] { "2.25", "1", "1.25", "0", "0", "None" }, table.Rows[1].Skip(14).Take(6).ToArray());
        // An adet line: the order quantities in adet; the allocated stock in each of its own units (kg and adet listed apart, never
        // converted or summed); the allocation count is the number of allocations.
        Assert.Equal(new string?[] { "adet", "40", "10", "30", "125.5 kg · 12 adet", "3", "Allocated" }, table.Rows[2].Skip(13).Take(7).ToArray());
        // An unmeasured line: its reason, no quantity (never zero); the allocation owner did not answer for its order: no figure.
        Assert.Equal(new string?[] { null, null, null, null, null, "Unreadable", null, "false", "TolerancePolicyUnavailable" },
            table.Rows[3].Skip(14).ToArray());
        Assert.Null(table.Rows[3][2]);
        Assert.Equal(new[]
        {
            new ReportingSummaryItemV1("shipmentOrders", "3"), new ReportingSummaryItemV1("shipmentLines", "4"),
            new ReportingSummaryItemV1("unmeasuredLines", "1"), new ReportingSummaryItemV1("readyLines", "2"),
            new ReportingSummaryItemV1("readyKgTotal", "130"), new ReportingSummaryItemV1("readyUnreadableLines", "1"),
            new ReportingSummaryItemV1("pageRows", "4"),
        }, table.Summary.ToArray());
        Assert.Empty(table.SourceStatuses);

        // A page is a slice of the whole ordered list; the summary stays the whole list's.
        var second = await RunShipments(harness, 2, 3);
        Assert.Equal(new[] { "SS-2026-000003" }, second.Rows.Select(row => row[0]).ToArray());
        Assert.False(second.HasMore);
        Assert.Contains(new ReportingSummaryItemV1("readyKgTotal", "130"), second.Summary);
        Assert.Contains(new ReportingSummaryItemV1("pageRows", "1"), second.Summary);

        // No open line: a recorded empty report.
        var empty = new ReportingHarness();
        var none = await RunShipments(empty);
        Assert.Empty(none.Rows);
        Assert.Contains(new ReportingSummaryItemV1("shipmentLines", "0"), none.Summary);
    }

    [Fact]
    public async Task A_company_over_the_shipment_line_bound_is_refused_and_never_shown_as_a_cut_list()
    {
        var harness = WithShipments();
        harness.Shipments.TooManyLines = true;
        Assert.Equal((503, ReportingProblemCodesV1.SourceTooManyLines), await Code(() => RunShipments(harness)));
    }

    [Fact]
    public async Task A_malformed_shipment_owner_answer_fails_the_whole_report_closed()
    {
        async Task<(int, string)> RunWith(Action<FakeShipments> arrange)
        {
            var harness = WithShipments();
            arrange(harness.Shipments);
            return await Code(() => RunShipments(harness));
        }

        var unavailable = (503, ReportingProblemCodesV1.SourceUnavailable);
        Assert.Equal(unavailable, await RunWith(source => source.AnswerAs = ReportingHarness.OtherCompany));
        Assert.Equal(unavailable, await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.Unavailable));
        Assert.Equal((403, "forbidden"), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.Denied));
        Assert.Equal((503, ReportingProblemCodesV1.SourceNotConnected), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.NotConnected));
        // The same line twice; an empty id; no customer name; a non-invariant quantity; a negative one.
        Assert.Equal(unavailable, await RunWith(source => source.Lines.Add(source.Lines[0])));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { OrderId = Guid.Empty }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { PartyName = " " }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { ShippedQuantity = "10,0" }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { ShippedQuantity = "-1" }));
        // A remainder that is neither zero nor ordered − shipped; "completed within the tolerance" with something remaining.
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { RemainingQuantity = "29" }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { CompletedWithinTolerance = true }));
        // A measured line without a figure; an unmeasured one with one; an unknown measurement state.
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { OrderedQuantity = null }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[3] = source.Lines[3] with { OrderedQuantity = "1" }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[3] = source.Lines[3] with { MeasureState = "Estimated" }));
        // Allocation states that disagree with their figures.
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { Ready = [Kg("0", 1)] }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { Ready = [] }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { Ready = null }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[1] = source.Lines[1] with { Ready = [Kg("1", 1)] }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[1] = source.Lines[1] with { Ready = null }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[3] = source.Lines[3] with { Ready = [] }));
        // S17: a unit listed twice, two kilogram entries, a blank unit, no allocation, a non-invariant or negative quantity.
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with
            { Ready = [new("adet", false, "1", 1), new("adet", false, "2", 1)] }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { Ready = [Kg("1", 1), new("t", true, "2", 1)] }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { Ready = [new(" ", false, "1", 1)] }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { Ready = [Kg("1", 0)] }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { Ready = [Kg("4,5", 1)] }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { Ready = [new("m", false, "-1", 1)] }));
        Assert.Equal(unavailable, await RunWith(source => source.Lines[0] = source.Lines[0] with { ReadyState = "Reserved" }));
        // Two lines of one order under two customers.
        Assert.Equal(unavailable, await RunWith(source => source.Lines[1] = source.Lines[1] with { PartyId = Guid.NewGuid() }));
    }

    [Fact]
    public async Task A_permission_revoked_while_the_shipment_owner_read_ran_releases_nothing()
    {
        var harness = WithShipments();
        var authority = new FakeAuthority(ShipmentRead) { RevokeAfter = ShipmentRead.Length };
        var refused = await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ReportingHarness.Company, authority).RunAsync("shipments", new Dictionary<string, string?>(), null, null));
        Assert.Equal(403, refused.StatusCode);
        Assert.Single(harness.Shipments.Asked);
    }

    [Fact]
    public async Task A_shipment_export_keeps_the_order_and_line_and_writes_the_screen_texts()
    {
        var harness = WithShipments();
        var request = new ReportingExportRequestV1("xlsx", new Dictionary<string, string?>(), 1, 100,
            ["orderNumber", "remainingQuantity", "readyQuantities", "readyState", "measureState"]);
        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ShipmentRead).ExportAsync("shipments", request))).StatusCode);
        var csv = await harness.Service(Reader, [.. ShipmentRead, ErpPermissions.ReportingExport]).ExportAsync("shipments",
            request with { Format = "csv" });
        var lines = Encoding.UTF8.GetString(csv.Content, 3, csv.Content.Length - 3).Split("\r\n");
        Assert.Equal("Sipariş no,Kalan miktar,Hazır (tahsis),Hazır bilgisi,Ölçüm durumu,Sipariş kimliği,Sipariş satırı kimliği", lines[0]);
        Assert.Equal($"SS-2026-000001,10,4.5 kg,Tahsisli stok var,Ölçüldü,{ShipOrder(1):D},{ShipLine(1):D}", lines[1]);
        // The export writes the "hazır" cell exactly as the screen shows it (each unit apart).
        Assert.Equal($"SS-2026-000002,30,125.5 kg · 12 adet,Tahsisli stok var,Ölçüldü,{ShipOrder(2):D},{ShipLine(3):D}", lines[3]);
        Assert.Equal($"SS-2026-000003,,,Okunamadı (tahsis bilgisi alınamadı),Ölçülemedi (teslim toleransı okunamadı),{ShipOrder(3):D},{ShipLine(4):D}",
            lines[4]);
        Assert.Equal(4, csv.RowCount);
        var xlsx = await harness.Service(Reader, [.. ShipmentRead, ErpPermissions.ReportingExport]).ExportAsync("shipments", request);
        Assert.Equal(4, xlsx.RowCount);
    }
}
