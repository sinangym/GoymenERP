using System.Text;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure;

namespace GoymenERP.Reporting.UnitTests;

/// <summary>SENTETIK data only. YOL-D143 (#1189 7871425141): the read-only party balance list ("Cari bakiye listesi").</summary>
public sealed partial class ReportingServiceTests
{
    private static readonly string[] BalanceRead =
        [ErpPermissions.FinancePartyLedgerRead, ErpPermissions.FinancePartyLedgerAmountRead, ErpPermissions.CounterpartyPartiesRead];
    private static readonly Guid BalanceTry = Guid.Parse("e2000000-0000-4000-8000-000000000301");
    private static readonly Guid BalanceUsd = Guid.Parse("e2000000-0000-4000-8000-000000000302");
    private static readonly DateOnly BalanceRateDay = new(2026, 12, 19);

    private static Guid BalanceParty(int number) => Guid.Parse($"e0000000-0000-4000-8000-{300 + number:D12}");

    private static Guid BalanceAccount(int number) => Guid.Parse($"e1000000-0000-4000-8000-{300 + number:D12}");

    private static ReportingPartyBalanceSourceRowV1 BalanceRow(int number, string code, Guid? currency, string debit, string credit,
        string side, string balance, string? tryAmount, string? trySide, string tryState = "Calculated") =>
        new(BalanceParty(number), BalanceAccount(number), code, $"SENTETIK Cari {number}", true, currency, debit, credit, balance, side,
            tryAmount, trySide, tryState, BalanceRateDay);

    private static ReportingPartyBalanceSourceRowV1 NotCalculatedRow(int number, string code) =>
        new(BalanceParty(number), BalanceAccount(number), code, $"SENTETIK Cari {number}", false, null, null, null, null, null, null, null,
            null, BalanceRateDay);

    private static ReportingHarness WithBalances()
    {
        var harness = new ReportingHarness();
        // Owner order is not the report order: the report orders by party code (numeric order of CAR- codes), account, currency.
        harness.PartyBalances.Rows.Add(BalanceRow(2, "CAR-1000000", BalanceTry, "10", "10", "Zero", "0", "0.00", "Zero"));
        harness.PartyBalances.Rows.Add(BalanceRow(1, "CAR-000002", BalanceUsd, "100.005", "40", "Debit", "60.005", null, null, "Unavailable"));
        harness.PartyBalances.Rows.Add(BalanceRow(1, "CAR-000002", BalanceTry, "250.50", "1000", "Credit", "749.50", "749.50", "Credit"));
        // An account without any recorded fact is listed with zero and no currency.
        harness.PartyBalances.Rows.Add(BalanceRow(3, "CAR-000001", null, "0", "0", "Zero", "0", "0.00", "Zero"));
        // An account over the owner's fact bound stays in the list, marked, never dropped.
        harness.PartyBalances.Rows.Add(NotCalculatedRow(4, "CAR-000003"));
        return harness;
    }

    [Fact]
    public async Task The_party_balance_list_is_listed_only_for_the_party_ledger_amount_and_party_read_gate_and_asks_nothing_without_it()
    {
        var harness = WithBalances();
        foreach (var missing in BalanceRead)
        {
            var held = BalanceRead.Where(permission => permission != missing).ToArray();
            Assert.DoesNotContain((await harness.Service(Reader, held).ListReportsAsync()).Reports, report => report.Id == "party-balances");
            Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
                harness.Service(Reader, held).RunAsync("party-balances", new Dictionary<string, string?>(), null, null))).StatusCode);
        }

        Assert.Empty(harness.PartyBalances.Asked);
        var listed = Assert.Single((await harness.Service(Reader, BalanceRead).ListReportsAsync()).Reports);
        Assert.Equal(("party-balances", "finance", false), (listed.Id, listed.OwnerModule, listed.CanExport));
        Assert.Empty(listed.Parameters);
    }

    [Fact]
    public async Task The_party_balance_list_shows_every_account_one_row_per_currency_in_code_order_with_the_owners_exact_texts()
    {
        var harness = WithBalances();
        var table = await harness.Service(Reader, BalanceRead).RunAsync("party-balances", new Dictionary<string, string?>(), null, null);
        Assert.Equal(new[] { ReportingHarness.Company }, harness.PartyBalances.Asked.ToArray());
        Assert.Equal(ReportingCatalogV1.Find("party-balances")!.Columns.Select(column => column.Id), table.Columns);
        Assert.Equal(new[] { "CAR-000001", "CAR-000002", "CAR-000002", "CAR-000003", "CAR-1000000" }, table.Rows.Select(row => row[0]).ToArray());
        // The zero-movement account: one row, no currency, zero totals and a zero TL figure.
        Assert.Equal(new string?[] { "CAR-000001", "SENTETIK Cari 3", BalanceAccount(3).ToString("D"), BalanceParty(3).ToString("D"), null, "0", "0",
            "0", "Zero", "0.00", "Zero", "Calculated", "2026-12-19", "Calculated" }, table.Rows[0].ToArray());
        // One account, two currencies: two rows, never added together; amounts are the owner's exact text (no re-rounding).
        var currencies = new[] { BalanceTry, BalanceUsd }.Order().Select(id => id.ToString("D")).ToArray();
        Assert.Equal(currencies, new[] { table.Rows[1][4], table.Rows[2][4] });
        var usd = table.Rows.Single(row => row[4] == BalanceUsd.ToString("D"));
        Assert.Equal(new string?[] { "100.005", "40", "60.005", "Debit", null, null, "Unavailable", "2026-12-19", "Calculated" }, usd.Skip(5).ToArray());
        var tl = table.Rows.Single(row => row[0] == "CAR-000002" && row[4] == BalanceTry.ToString("D"));
        Assert.Equal(new string?[] { "250.50", "1000", "749.50", "Credit", "749.50", "Credit", "Calculated" }, tl.Skip(5).Take(7).ToArray());
        // The account the owner could not sum: one row, no currency, no figure, marked.
        Assert.Equal(new string?[] { "CAR-000003", "SENTETIK Cari 4", BalanceAccount(4).ToString("D"), BalanceParty(4).ToString("D"), null, null,
            null, null, null, null, null, null, "2026-12-19", "TooManyFacts" }, table.Rows[3].ToArray());
        Assert.Equal(new[]
        {
            new ReportingSummaryItemV1("accounts", "4"), new ReportingSummaryItemV1("accountsNotCalculated", "1"),
            new ReportingSummaryItemV1("pageRows", "5"),
        }, table.Summary.ToArray());
        Assert.Equal((1, false), (table.Page, table.HasMore));

        // The page is a slice of the whole ordered list.
        var second = await harness.Service(Reader, BalanceRead).RunAsync("party-balances", new Dictionary<string, string?>(), 2, 2);
        Assert.Equal(new[] { "CAR-000002", "CAR-000003" }, second.Rows.Select(row => row[0]).ToArray());
        Assert.True(second.HasMore);
        Assert.Contains(new ReportingSummaryItemV1("pageRows", "2"), second.Summary);
    }

    [Fact]
    public async Task A_company_over_the_account_bound_is_refused_and_never_shown_as_a_cut_list()
    {
        var harness = WithBalances();
        harness.PartyBalances.WindowFull = true;
        Assert.Equal((503, ReportingProblemCodesV1.SourceTooManyAccounts), await Code(() =>
            harness.Service(Reader, BalanceRead).RunAsync("party-balances", new Dictionary<string, string?>(), null, null)));
    }

    [Fact]
    public async Task A_malformed_party_balance_owner_answer_fails_the_whole_report_closed()
    {
        async Task<(int, string)> RunWith(Action<FakePartyBalances> arrange)
        {
            var harness = WithBalances();
            arrange(harness.PartyBalances);
            return await Code(() => harness.Service(Reader, BalanceRead).RunAsync("party-balances", new Dictionary<string, string?>(), null, null));
        }

        var unavailable = (503, ReportingProblemCodesV1.SourceUnavailable);
        Assert.Equal(unavailable, await RunWith(source => source.AnswerAs = ReportingHarness.OtherCompany));
        Assert.Equal(unavailable, await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.Unavailable));
        Assert.Equal((403, "forbidden"), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.Denied));
        Assert.Equal((503, ReportingProblemCodesV1.SourceNotConnected), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.NotConnected));
        // The same account and currency twice; one account named for two parties; a no-currency row beside currency rows.
        Assert.Equal(unavailable, await RunWith(source => source.Rows.Add(source.Rows[2])));
        Assert.Equal(unavailable, await RunWith(source => source.Rows.Add(source.Rows[0] with { PartyId = BalanceParty(9), CurrencyId = BalanceUsd })));
        Assert.Equal(unavailable, await RunWith(source => source.Rows.Add(source.Rows[1] with { CurrencyId = null })));
        // A side that disagrees with its balance, a negative or non-invariant amount, an unknown side or state.
        Assert.Equal(unavailable, await RunWith(source => source.Rows[2] = source.Rows[2] with { BalanceSide = "Zero" }));
        Assert.Equal(unavailable, await RunWith(source => source.Rows[0] = source.Rows[0] with { BalanceSide = "Debit" }));
        Assert.Equal(unavailable, await RunWith(source => source.Rows[2] = source.Rows[2] with { DebitTotal = "-250.50" }));
        Assert.Equal(unavailable, await RunWith(source => source.Rows[2] = source.Rows[2] with { CreditTotal = "1,000" }));
        Assert.Equal(unavailable, await RunWith(source => source.Rows[2] = source.Rows[2] with { BalanceSide = "Borç" }));
        Assert.Equal(unavailable, await RunWith(source => source.Rows[2] = source.Rows[2] with { TryEquivalentState = "Withheld" }));
        // A TL figure given while unavailable, or missing while calculated; a zero row with an amount; a not-calculated row with one.
        Assert.Equal(unavailable, await RunWith(source => source.Rows[1] = source.Rows[1] with { TryEquivalent = "2100.18" }));
        Assert.Equal(unavailable, await RunWith(source => source.Rows[2] = source.Rows[2] with { TryEquivalent = null }));
        Assert.Equal(unavailable, await RunWith(source => source.Rows[3] = source.Rows[3] with { DebitTotal = "5", Balance = "5",
            BalanceSide = "Debit" }));
        Assert.Equal(unavailable, await RunWith(source => source.Rows[4] = source.Rows[4] with { Balance = "0" }));
        Assert.Equal(unavailable, await RunWith(source => source.Rows[4] = source.Rows[4] with { PartyCode = " " }));
    }

    [Fact]
    public async Task A_permission_revoked_while_the_party_balance_owner_read_ran_releases_nothing()
    {
        var harness = WithBalances();
        var authority = new FakeAuthority(BalanceRead) { RevokeAfter = BalanceRead.Length };
        var refused = await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ReportingHarness.Company, authority).RunAsync("party-balances", new Dictionary<string, string?>(), null, null));
        Assert.Equal(403, refused.StatusCode);
        Assert.Single(harness.PartyBalances.Asked);
    }

    [Fact]
    public async Task A_party_balance_export_needs_the_export_permission_keeps_account_and_currency_and_writes_the_screen_texts()
    {
        var harness = WithBalances();
        var request = new ReportingExportRequestV1("csv", new Dictionary<string, string?>(), 1, 100,
            ["partyCode", "companyAccountId", "currencyId", "balance", "balanceSide", "tryEquivalentState", "calculation"]);
        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, BalanceRead).ExportAsync("party-balances", request))).StatusCode);
        var file = await harness.Service(Reader, [.. BalanceRead, ErpPermissions.ReportingExport]).ExportAsync("party-balances", request);
        var lines = Encoding.UTF8.GetString(file.Content, 3, file.Content.Length - 3).Split("\r\n");
        Assert.Equal("Cari kodu,Cari hesap kimliği,Para birimi kimliği,Bakiye,Bakiye yönü,TL karşılığı durumu,Hesaplama", lines[0]);
        Assert.Equal($"CAR-000001,{BalanceAccount(3):D},,0,Sıfır,Hesaplandı,Hesaplandı", lines[1]);
        Assert.Contains(lines, line => line.StartsWith($"CAR-000002,{BalanceAccount(1):D},{BalanceUsd:D},60.005,Borç,Hesaplanamadı",
            StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith($"CAR-000003,{BalanceAccount(4):D},,,,,Hesaplanamadı", StringComparison.Ordinal));
        Assert.Equal(("reporting.report.exported.v1", 5), (Assert.Single(harness.Audit.Events).EventType, file.RowCount));

        // Left out, the account and the currency are appended: two currencies of one account never look like one row.
        var narrow = await harness.Service(Reader, [.. BalanceRead, ErpPermissions.ReportingExport]).ExportAsync("party-balances",
            new ReportingExportRequestV1("csv", new Dictionary<string, string?>(), 1, 100, ["partyCode", "balance"]));
        Assert.StartsWith("Cari kodu,Bakiye,Cari hesap kimliği,Para birimi kimliği\r\n",
            Encoding.UTF8.GetString(narrow.Content, 3, narrow.Content.Length - 3), StringComparison.Ordinal);
    }
}
