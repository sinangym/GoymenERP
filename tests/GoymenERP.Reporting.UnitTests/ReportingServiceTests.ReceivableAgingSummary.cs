using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure;

namespace GoymenERP.Reporting.UnitTests;

/// <summary>SENTETIK data only. #1189 7660186861 md.1: the home page's per-currency customer receivable aging.</summary>
public sealed partial class ReportingServiceTests
{
    private static readonly string[] OpenItemRead = [ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead];
    private static readonly Guid SummaryTry = Guid.Parse("e2000000-0000-4000-8000-000000000201");
    private static readonly Guid SummaryUsd = Guid.Parse("e2000000-0000-4000-8000-000000000202");

    private static Dictionary<string, string?> SummaryAsOf() => new() { ["asOf"] = "2026-11-22" };

    private static ReportingHarness WithSummaryReceivables()
    {
        var harness = new ReportingHarness();
        var partyA = Guid.Parse("e0000000-0000-4000-8000-000000000201");
        var partyB = Guid.Parse("e0000000-0000-4000-8000-000000000202");
        var account = Guid.Parse("e1000000-0000-4000-8000-000000000201");
        // Two parties in TRY (summed together), one of them also in USD (never added to TRY), and a dishonoured TRY instrument.
        harness.PartyAging.Receivables.Add(new(partyA, account, SummaryTry, new DateOnly(2026, 12, 1), "100.50"));
        harness.PartyAging.Receivables.Add(new(partyB, account, SummaryTry, new DateOnly(2026, 11, 22), "10"));
        harness.PartyAging.Receivables.Add(new(partyA, account, SummaryTry, new DateOnly(2026, 11, 21), "3"));
        harness.PartyAging.Receivables.Add(new(partyB, account, SummaryTry, new DateOnly(2026, 10, 1), "20"));
        harness.PartyAging.Receivables.Add(new(partyA, account, SummaryTry, new DateOnly(2026, 9, 1), "30"));
        harness.PartyAging.Receivables.Add(new(partyA, account, SummaryTry, new DateOnly(2026, 8, 1), "5"));
        harness.PartyAging.Receivables.Add(new(partyB, account, SummaryTry, null, "1"));
        harness.PartyAging.Receivables.Add(new(partyA, account, SummaryTry, new DateOnly(2026, 10, 15), "40", DishonouredInstrument: true));
        harness.PartyAging.Receivables.Add(new(partyA, account, SummaryUsd, new DateOnly(2026, 10, 1), "7"));
        harness.PartyAging.Payables.Add(new(partyA, account, SummaryTry, new DateOnly(2026, 10, 1), "999"));
        return harness;
    }

    [Fact]
    public void The_receivable_aging_summary_is_gated_as_the_party_aging_and_has_one_currency_column_and_the_decided_buckets()
    {
        var report = ReportingCatalogV1.Find(ReportingCatalogV1.ReceivableAgingSummary)!;
        var party = ReportingCatalogV1.Find(ReportingCatalogV1.PartyAging)!;
        Assert.Equal("receivable-aging-summary", report.Id);
        Assert.Equal("finance", report.OwnerModule);
        Assert.Equal(party.RequiredPermissions.ToArray(), report.RequiredPermissions.ToArray());
        var parameter = Assert.Single(report.Parameters);
        Assert.Equal(("asOf", ReportingParameterKindV1.Date, true), (parameter.Id, parameter.Kind, parameter.Required));
        Assert.Equal(new[]
        {
            ("currencyId", ReportingColumnKindV1.Identifier), ("notDue", ReportingColumnKindV1.Number), ("dueToday", ReportingColumnKindV1.Number),
            ("overdue1To30", ReportingColumnKindV1.Number), ("overdue31To60", ReportingColumnKindV1.Number), ("overdue61To90", ReportingColumnKindV1.Number),
            ("overdue90Plus", ReportingColumnKindV1.Number), ("dueUnknown", ReportingColumnKindV1.Number), ("total", ReportingColumnKindV1.Number),
            ("itemCount", ReportingColumnKindV1.Number), ("dishonouredAmount", ReportingColumnKindV1.Number),
        }, report.Columns.Select(column => (column.Id, column.Kind)).ToArray());
        Assert.Equal(["currencyId"], ReportingCatalogV1.RequiredColumns(ReportingCatalogV1.ReceivableAgingSummary));
        Assert.All(report.Columns, column => Assert.NotEqual(column.Id, ReportingTextsTrV1.Header(column.Id)));
    }

    [Fact]
    public async Task The_receivable_aging_summary_sums_each_currency_apart_in_the_decided_buckets_and_reads_only_receivables()
    {
        var harness = WithSummaryReceivables();
        var table = await harness.Service(Reader, OpenItemRead).RunAsync("receivable-aging-summary", SummaryAsOf(), null, null);
        Assert.Equal(new[] { (ReportingHarness.Company, true) }, harness.PartyAging.Asked.ToArray());
        Assert.Equal(new[] { new DateOnly(2026, 11, 22) }, harness.PartyAging.AskedAsOf.ToArray());
        Assert.Equal(ReportingCatalogV1.Find("receivable-aging-summary")!.Columns.Select(column => column.Id), table.Columns);
        Assert.Equal(2, table.Rows.Count);
        // TRY: 100.5 not due; 10 due today (S-7: its own column, not overdue); 3 one day overdue (1-30); 20 + 40 (dishonoured,
        // 38 days) in 31-60; 30 (82 days) in 61-90; 5 in 90+; 1 unknown.
        Assert.Equal(new string?[] { SummaryTry.ToString("D"), "100.5", "10", "3", "60", "30", "5", "1", "209.5", "8", "40" }, table.Rows[0].ToArray());
        // USD stays its own row: 7 is never converted or added to TRY, and the payable 999 is never read.
        Assert.Equal(new string?[] { SummaryUsd.ToString("D"), "0", "0", "0", "7", "0", "0", "0", "7", "1", "0" }, table.Rows[1].ToArray());
        Assert.Equal(new ReportingSummaryItemV1("currencies", "2"), Assert.Single(table.Summary));
        Assert.False(table.HasMore);
    }

    [Fact]
    public async Task The_receivable_aging_summary_with_no_open_receivable_is_an_empty_table_not_a_zero_row()
    {
        var harness = new ReportingHarness();
        var table = await harness.Service(Reader, OpenItemRead).RunAsync("receivable-aging-summary", SummaryAsOf(), null, null);
        Assert.Empty(table.Rows);
        Assert.Equal(new ReportingSummaryItemV1("currencies", "0"), Assert.Single(table.Summary));
    }

    [Fact]
    public async Task The_receivable_aging_summary_is_forbidden_without_both_open_item_reads_and_asks_no_owner()
    {
        var harness = WithSummaryReceivables();
        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() => harness.Service(Reader, ErpPermissions.FinanceOpenItemsRead)
            .RunAsync("receivable-aging-summary", SummaryAsOf(), null, null))).StatusCode);
        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() => harness.Service(Reader, ErpPermissions.FinanceOpenItemsAmountRead)
            .RunAsync("receivable-aging-summary", SummaryAsOf(), null, null))).StatusCode);
        Assert.Empty(harness.PartyAging.Asked);
        Assert.DoesNotContain((await harness.Service(Reader, ErpPermissions.FinanceOpenItemsRead).ListReportsAsync()).Reports,
            report => report.Id == ReportingCatalogV1.ReceivableAgingSummary);
    }

    [Fact]
    public async Task The_receivable_aging_summary_refuses_a_full_window_a_non_positive_amount_and_a_disconnected_or_foreign_source()
    {
        var harness = WithSummaryReceivables();
        harness.PartyAging.WindowFull = true;
        Assert.Equal((503, ReportingProblemCodesV1.SourceWindowFull), await Code(() => harness.Service(Reader, OpenItemRead)
            .RunAsync("receivable-aging-summary", SummaryAsOf(), null, null)));

        foreach (var amount in new[] { "0", "-5" })
        {
            var bad = WithSummaryReceivables();
            bad.PartyAging.Receivables.Add(new(Guid.NewGuid(), Guid.NewGuid(), SummaryTry, new DateOnly(2026, 11, 1), amount));
            Assert.Equal((503, ReportingProblemCodesV1.SourceUnavailable), await Code(() => bad.Service(Reader, OpenItemRead)
                .RunAsync("receivable-aging-summary", SummaryAsOf(), null, null)));
        }

        var disconnected = WithSummaryReceivables();
        disconnected.PartyAging.HistoricalConnected = false;
        Assert.Equal((503, ReportingProblemCodesV1.SourceNotConnected), await Code(() => disconnected.Service(Reader, OpenItemRead)
            .RunAsync("receivable-aging-summary", SummaryAsOf(), null, null)));

        var missing = Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(
            ReportingCatalogV1.Find(ReportingCatalogV1.ReceivableAgingSummary)!, new Dictionary<string, string?>()));
        Assert.Equal((422, ReportingProblemCodesV1.ParameterRequired, "asOf"), (missing.StatusCode, missing.Code, missing.Field));
    }

    [Fact]
    public async Task The_receivable_aging_summary_pages_by_currency_and_an_export_keeps_the_currency_column()
    {
        var harness = WithSummaryReceivables();
        var second = await harness.Service(Reader, OpenItemRead).RunAsync("receivable-aging-summary", SummaryAsOf(), 2, 1);
        Assert.Equal(SummaryUsd.ToString("D"), Assert.Single(second.Rows)[0]);
        Assert.False(second.HasMore);
        Assert.Equal(new ReportingSummaryItemV1("currencies", "2"), Assert.Single(second.Summary));
        var file = await harness.Service(Reader, [.. OpenItemRead, ErpPermissions.ReportingExport]).ExportAsync("receivable-aging-summary",
            new ReportingExportRequestV1("csv", SummaryAsOf(), 1, 100, ["total"]));
        var text = System.Text.Encoding.UTF8.GetString(file.Content, 3, file.Content.Length - 3);
        Assert.Equal($"Toplam açık,Para birimi kimliği\r\n209.5,{SummaryTry:D}\r\n7,{SummaryUsd:D}\r\n", text);
    }
}
