using System.Text;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure;

namespace GoymenERP.Reporting.UnitTests;

/// <summary>
/// SENTETIK data only. YOL-D143 / S-22 (E-31): the read-only "İrsaliye satış/alış/fark" matrix; #1189 7874171352: customer returns
/// and supplier returns in their own columns, deducted from net sales and net purchase; the difference is net purchase − net sales
/// (#1189 7874171352 / 7875190992); a supplier return without a quantity in its line's unit is its own kilogram row (7875190992).
/// </summary>
public sealed partial class ReportingServiceTests
{
    private static readonly string[] DispatchRead = [ErpPermissions.SalesReportsRead, ErpPermissions.PurchasingOrdersRead];
    private static readonly Guid TonneUnit = Guid.Parse("e5000000-0000-4000-8000-000000000004");
    private static readonly DateOnly DispatchFrom = new(2026, 12, 1);
    private static readonly DateOnly DispatchTo = new(2026, 12, 31);

    private static Guid DispatchDocument(int number) => Guid.Parse($"e6000000-0000-4000-8000-{700 + number:D12}");

    private static Dictionary<string, string?> DispatchPeriod() => new() { ["from"] = "2026-12-01", ["to"] = "2026-12-31" };

    private static ReportingDispatchDifferenceFactV1 DispatchFact(string side, int document, int line, Guid unit, string? quantity, string? kg = null,
        DateOnly? day = null) =>
        new(side, DispatchDocument(document), line, day ?? new DateOnly(2026, 12, 10), unit, quantity, kg);

    private static ReportingHarness WithDispatchFacts()
    {
        var harness = new ReportingHarness();
        var source = harness.DispatchDifference;
        // Sales: one note with a kg line and a piece line (its weighed kg recorded), a second note with a piece line without kg.
        source.Facts.Add(DispatchFact("Sales", 1, 1, FakeDispatchDifference.Kilogram, "1250.5", day: DispatchFrom));
        source.Facts.Add(DispatchFact("Sales", 1, 2, FakeDispatchDifference.Piece, "40", "812.25"));
        source.Facts.Add(DispatchFact("Sales", 2, 1, FakeDispatchDifference.Piece, "10", day: DispatchTo));
        // Purchase: two kg receipts, a correction that took 100 kg back, a piece receipt with its weighed kg, a tonne receipt.
        source.Facts.Add(DispatchFact("PurchaseAccepted", 3, 1, FakeDispatchDifference.Kilogram, "1000"));
        source.Facts.Add(DispatchFact("PurchaseAccepted", 4, 1, FakeDispatchDifference.Kilogram, "500.000"));
        source.Facts.Add(DispatchFact("PurchaseCorrected", 5, 1, FakeDispatchDifference.Kilogram, "100"));
        source.Facts.Add(DispatchFact("PurchaseAccepted", 6, 1, FakeDispatchDifference.Piece, "30", "600"));
        source.Facts.Add(DispatchFact("PurchaseAccepted", 7, 1, TonneUnit, "2"));
        source.Units.Add(new ReportingDispatchDifferenceUnitV1(TonneUnit, "t", "Other"));
        // Returns (#1189 7874171352): a kg and a piece customer return; a kg and a piece supplier return; a metre supplier return that
        // recorded no metres (a non-adjusting return: only its stock kilograms) — shown apart in kilograms, never converted (7875190992).
        source.Facts.Add(DispatchFact("CustomerReturn", 8, 1, FakeDispatchDifference.Kilogram, "50.5", day: DispatchTo));
        source.Facts.Add(DispatchFact("SupplierReturn", 9, 1, FakeDispatchDifference.Kilogram, "150"));
        source.Facts.Add(DispatchFact("SupplierReturn", 10, 1, FakeDispatchDifference.Piece, "5", day: DispatchFrom));
        source.Facts.Add(DispatchFact("SupplierReturn", 11, 1, FakeDispatchDifference.Metre, null, "12.5"));
        source.Facts.Add(DispatchFact("CustomerReturn", 12, 1, FakeDispatchDifference.Piece, "4"));
        return harness;
    }

    private static Task<ReportingTableV1> RunDispatchDifference(ReportingHarness harness, int? page = null, int? pageSize = null) =>
        harness.Service(Reader, DispatchRead).RunAsync("dispatch-difference", DispatchPeriod(), page, pageSize);

    [Fact]
    public async Task The_dispatch_matrix_is_listed_only_for_the_sales_report_and_purchase_order_reads_and_asks_nothing_without_them()
    {
        var harness = WithDispatchFacts();
        foreach (var missing in DispatchRead)
        {
            var held = DispatchRead.Where(permission => permission != missing).ToArray();
            Assert.DoesNotContain((await harness.Service(Reader, held).ListReportsAsync()).Reports, report => report.Id == "dispatch-difference");
            Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
                harness.Service(Reader, held).RunAsync("dispatch-difference", DispatchPeriod(), null, null))).StatusCode);
        }

        Assert.Empty(harness.DispatchDifference.Asked);
        var listed = (await harness.Service(Reader, DispatchRead).ListReportsAsync()).Reports.Single(report => report.Id == "dispatch-difference");
        Assert.Equal(("logistics", false), (listed.OwnerModule, listed.CanExport));
        Assert.Equal(new[] { "from", "to" }, listed.Parameters.Select(parameter => parameter.Id).ToArray());
    }

    [Fact]
    public async Task The_dispatch_matrix_sums_each_unit_apart_nets_corrections_and_returns_and_shows_net_purchase_minus_net_sales_never_converted()
    {
        var harness = WithDispatchFacts();
        var table = await RunDispatchDifference(harness);
        Assert.Equal(new[] { (ReportingHarness.Company, DispatchFrom, DispatchTo) }, harness.DispatchDifference.Asked.ToArray());
        Assert.Equal(ReportingCatalogV1.Find("dispatch-difference")!.Columns.Select(column => column.Id), table.Columns);
        // KG, Adet, Metre always and in that order; another recorded unit after them as its own row.
        // #1189 7875190992: the supplier returns without a quantity in their line's unit follow the unit rows as their own kg row.
        Assert.Equal(new[] { "Kilogram", "Piece", "Metre", "Other", "UnmeasuredSupplierReturn" }, table.Rows.Select(row => row[0]).ToArray());
        // KG: sales 1250.5 − customer return 50.5 = net sales 1200; receipts 1500 − correction 100 − supplier return 150 = net purchase
        // 1250; difference (net purchase − net sales) 50. The recorded kg stays gross (returns and corrections are not deducted).
        Assert.Equal(new string?[]
        {
            "Kilogram", "kg", FakeDispatchDifference.Kilogram.ToString("D"), "1250.5", "50.5", "1200", "1500", "100", "150", "1250", "50", "1", "1",
            "2", "1", "1", "1250.5", "0", "1500", "0",
        }, table.Rows[0].ToArray());
        // Adet: the piece quantities only (never the kilograms): 50 − 4 = 46 net sales, 30 − 5 = 25 net purchase, difference −21; the
        // recorded kg apart, the line without kg counted, not guessed.
        Assert.Equal(new string?[]
        {
            "Piece", "adet", FakeDispatchDifference.Piece.ToString("D"), "50", "4", "46", "30", "0", "5", "25", "-21", "2", "1", "1", "0", "1",
            "812.25", "1", "600", "0",
        }, table.Rows[1].ToArray());
        // Metre: nothing measured in metres — zeros; the supplier return without a metre quantity deducts nothing from this row.
        Assert.Equal("Metre", table.Rows[2][0]);
        Assert.All(table.Rows[2].Skip(3), cell => Assert.Equal("0", cell));
        // A tonne receipt stays in tonnes in its own row (never added to KG); without a recorded kg it is counted as missing.
        Assert.Equal(new string?[]
        {
            "Other", "t", TonneUnit.ToString("D"), "0", "0", "0", "2", "0", "0", "2", "2", "0", "0", "1", "0", "0", "0", "0", "0", "1",
        }, table.Rows[3].ToArray());
        // The unmeasured supplier returns' row (in the KG unit's identity): their exact recorded kg in the supplier return column and
        // their count; every other figure empty, never zero, and in no net or difference.
        Assert.Equal(new string?[]
        {
            "UnmeasuredSupplierReturn", "kg", FakeDispatchDifference.Kilogram.ToString("D"), null, null, null, null, null, "12.5", null, null, null,
            null, null, null, "1", null, null, null, null,
        }, table.Rows[4].ToArray());
        Assert.Equal(new[]
        {
            new ReportingSummaryItemV1("salesNotes", "2"), new ReportingSummaryItemV1("salesLines", "3"),
            new ReportingSummaryItemV1("purchaseReceiptLines", "4"), new ReportingSummaryItemV1("purchaseCorrectionLines", "1"),
            new ReportingSummaryItemV1("customerReturnLines", "2"), new ReportingSummaryItemV1("supplierReturnLines", "3"),
            new ReportingSummaryItemV1("supplierReturnUnmeasuredLines", "1"),
            new ReportingSummaryItemV1("salesRecordedKgTotal", "2062.75"), new ReportingSummaryItemV1("salesKgMissingLines", "1"),
            new ReportingSummaryItemV1("purchaseRecordedKgTotal", "2100"), new ReportingSummaryItemV1("purchaseKgMissingLines", "1"),
            new ReportingSummaryItemV1("pageRows", "5"),
        }, table.Summary.ToArray());
        Assert.Empty(table.SourceStatuses);

        // A page is a slice of the whole matrix; the summary stays the whole period's.
        var second = await RunDispatchDifference(harness, 2, 3);
        Assert.Equal(new[] { "Other", "UnmeasuredSupplierReturn" }, second.Rows.Select(row => row[0]).ToArray());
        Assert.Contains(new ReportingSummaryItemV1("salesRecordedKgTotal", "2062.75"), second.Summary);

        // Nothing issued or received in the period: the three units with zeros (a recorded empty period, not an error).
        var empty = await RunDispatchDifference(new ReportingHarness());
        Assert.Equal(new[] { "Kilogram", "Piece", "Metre" }, empty.Rows.Select(row => row[0]).ToArray());
        Assert.All(empty.Rows, row => Assert.All(row.Skip(3), cell => Assert.Equal("0", cell)));
    }

    [Fact]
    public async Task A_period_over_the_dispatch_bound_is_refused_and_never_shown_as_a_cut_matrix()
    {
        var harness = WithDispatchFacts();
        harness.DispatchDifference.TooManyLines = true;
        Assert.Equal((503, ReportingProblemCodesV1.SourceTooManyLines), await Code(() => RunDispatchDifference(harness)));
        // A period longer than the catalogue bound is refused before any owner read.
        var tooLong = new Dictionary<string, string?> { ["from"] = "2026-01-01", ["to"] = "2027-01-02" };
        var fresh = WithDispatchFacts();
        Assert.Equal(422, (await Assert.ThrowsAsync<ReportingException>(() =>
            fresh.Service(Reader, DispatchRead).RunAsync("dispatch-difference", tooLong, null, null))).StatusCode);
        Assert.Empty(fresh.DispatchDifference.Asked);
    }

    [Fact]
    public async Task A_malformed_dispatch_owner_answer_fails_the_whole_matrix_closed()
    {
        async Task<(int, string)> RunWith(Action<FakeDispatchDifference> arrange)
        {
            var harness = WithDispatchFacts();
            arrange(harness.DispatchDifference);
            return await Code(() => RunDispatchDifference(harness));
        }

        var unavailable = (503, ReportingProblemCodesV1.SourceUnavailable);
        Assert.Equal(unavailable, await RunWith(source => source.AnswerAs = ReportingHarness.OtherCompany));
        Assert.Equal(unavailable, await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.Unavailable));
        Assert.Equal((403, "forbidden"), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.Denied));
        Assert.Equal((503, ReportingProblemCodesV1.SourceNotConnected), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.NotConnected));
        // A fact outside the period (either side), of an unlisted unit, repeated, with an unknown side or a purchase line number above 1.
        Assert.Equal(unavailable, await RunWith(source => source.Facts[0] = source.Facts[0] with { BusinessDate = DispatchFrom.AddDays(-1) }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[0] = source.Facts[0] with { BusinessDate = DispatchTo.AddDays(1) }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[0] = source.Facts[0] with { UnitId = Guid.NewGuid() }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts.Add(source.Facts[1])));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[0] = source.Facts[0] with { Side = "PurchaseReturned" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[3] = source.Facts[3] with { LineNo = 2 }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[0] = source.Facts[0] with { DocumentId = Guid.Empty }));
        // Quantities and kilograms: zero, negative, non-invariant; a kg line carrying a second kilogram figure.
        Assert.Equal(unavailable, await RunWith(source => source.Facts[0] = source.Facts[0] with { Quantity = "0" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[0] = source.Facts[0] with { Quantity = "-1" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[0] = source.Facts[0] with { Quantity = "1250,5" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[1] = source.Facts[1] with { Kg = "0" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[0] = source.Facts[0] with { Kg = "1250.5" }));
        // Returns (#1189 7874171352): a return carrying kilograms, a missing quantity on anything but a supplier return, a zero or
        // non-invariant return quantity, a return line number above 1, a return outside the period or repeated.
        Assert.Equal(unavailable, await RunWith(source => source.Facts[9] = source.Facts[9] with { Kg = "40" }));
        // #1189 7875190992: a supplier return with neither a unit quantity nor kilograms, or with non-positive or malformed kilograms.
        Assert.Equal(unavailable, await RunWith(source => source.Facts[11] = source.Facts[11] with { Kg = null }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[11] = source.Facts[11] with { Kg = "0" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[11] = source.Facts[11] with { Kg = "-12.5" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[11] = source.Facts[11] with { Kg = "12,5" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[8] = source.Facts[8] with { Kg = "50.5" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[8] = source.Facts[8] with { Quantity = null }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[0] = source.Facts[0] with { Quantity = null }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[3] = source.Facts[3] with { Quantity = null }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[9] = source.Facts[9] with { Quantity = "0" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[12] = source.Facts[12] with { Quantity = "-4" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[9] = source.Facts[9] with { Quantity = "150,0" }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[10] = source.Facts[10] with { LineNo = 2 }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts[8] = source.Facts[8] with { BusinessDate = DispatchTo.AddDays(1) }));
        Assert.Equal(unavailable, await RunWith(source => source.Facts.Add(source.Facts[11])));
        // Units: a named unit missing or twice, an unknown kind, an empty code, two units with one code.
        Assert.Equal(unavailable, await RunWith(source => source.Units.RemoveAt(2)));
        Assert.Equal(unavailable, await RunWith(source => source.Units.Add(new(Guid.NewGuid(), "kg2", "Kilogram"))));
        Assert.Equal(unavailable, await RunWith(source => source.Units[3] = source.Units[3] with { Kind = "Weight" }));
        Assert.Equal(unavailable, await RunWith(source => source.Units[3] = source.Units[3] with { UnitCode = " " }));
        Assert.Equal(unavailable, await RunWith(source => source.Units[3] = source.Units[3] with { UnitCode = "kg" }));
    }

    [Fact]
    public async Task A_permission_revoked_while_the_dispatch_owner_read_ran_releases_nothing()
    {
        var harness = WithDispatchFacts();
        var authority = new FakeAuthority(DispatchRead) { RevokeAfter = DispatchRead.Length };
        var refused = await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ReportingHarness.Company, authority).RunAsync("dispatch-difference", DispatchPeriod(), null, null));
        Assert.Equal(403, refused.StatusCode);
        Assert.Single(harness.DispatchDifference.Asked);
    }

    [Fact]
    public async Task A_dispatch_matrix_export_keeps_the_unit_and_writes_the_screen_texts()
    {
        var harness = WithDispatchFacts();
        var request = new ReportingExportRequestV1("xlsx", DispatchPeriod(), 1, 100,
            ["unitKind", "salesQuantity", "customerReturnQuantity", "salesNetQuantity", "supplierReturnQuantity", "purchaseNetQuantity",
                "differenceQuantity"]);
        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, DispatchRead).ExportAsync("dispatch-difference", request))).StatusCode);
        var csv = await harness.Service(Reader, [.. DispatchRead, ErpPermissions.ReportingExport]).ExportAsync("dispatch-difference",
            request with { Format = "csv" });
        var lines = Encoding.UTF8.GetString(csv.Content, 3, csv.Content.Length - 3).Split("\r\n");
        Assert.Equal("Birim türü,Satış irsaliyesi miktarı,Müşteri iadesi miktarı,Net satış miktarı (iade düşülmüş),Tedarikçiye iade miktarı,Net alış miktarı (iade düşülmüş),"
            + "Fark (Net alış − Net satış),Birim kimliği", lines[0]);
        Assert.Equal($"KG,1250.5,50.5,1200,150,1250,50,{FakeDispatchDifference.Kilogram:D}", lines[1]);
        Assert.Equal($"Adet,50,4,46,5,25,-21,{FakeDispatchDifference.Piece:D}", lines[2]);
        Assert.Equal($"Birim miktarı olmayan tedarikçiye iade (kg),,,,12.5,,,{FakeDispatchDifference.Kilogram:D}", lines[5]);
        Assert.Equal(5, csv.RowCount);
        var xlsx = await harness.Service(Reader, [.. DispatchRead, ErpPermissions.ReportingExport]).ExportAsync("dispatch-difference", request);
        Assert.Equal(5, xlsx.RowCount);
    }
}
