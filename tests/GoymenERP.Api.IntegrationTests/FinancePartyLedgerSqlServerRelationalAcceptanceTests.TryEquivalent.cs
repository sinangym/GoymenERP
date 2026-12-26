using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-029 (FNS-D163/D164/D189/D205) over real SQL, SENTETIK: two USD receipts of 100.00 and 50.25 read at a chosen day's
/// rate of 40.0000 show 4,000.00 and 2,010.00 and a block total of 6,010.00; the balance stays in USD. Another day without
/// a rate shows "kur yok" for the block and no TL figure at all.
/// </summary>
public sealed partial class FinancePartyLedgerSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task AG029_statement_rows_show_their_TL_at_the_chosen_days_rate_and_a_day_without_a_rate_says_kur_yok()
    {
        await using var run = await Run.StartAsync();
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        await run.RecordReceiptAsync(CompanyA, party, account, DollarBank, Dollar, "100.00", new DateOnly(2026, 9, 12));
        await run.RecordReceiptAsync(CompanyA, party, account, DollarBank, Dollar, "50.25", new DateOnly(2026, 9, 13));
        var rateDay = new DateOnly(2026, 9, 30);
        var rates = new BalanceListRates(Lira, rateDay, Dollar, 40.0000m);
        var request = new PartyLedgerRequest(party, account, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), rateDay);

        await using (var reader = run.Ledger(CompanyA, rates: rates))
        {
            var result = await reader.Service.ReadAuthorizedAsync(reader.Context, request, CancellationToken.None);
            var usd = Assert.Single(result.Ledger!.Currencies);
            Assert.Equal(Dollar, usd.CurrencyId);
            Assert.Equal(["4000.00", "2010.00"], usd.Entries.Select(entry => entry.TryAmount));
            Assert.Equal(new PartyLedgerCurrencyTryV1(PartyTryEquivalentState.Calculated, rateDay, "40.0000", "0", "6010.00", null,
                new PartyLedgerTryBalanceV1(PartyLedgerBalanceSide.Credit, "6010.00")), usd.TryEquivalent);
            Assert.Equal("150.25", usd.ClosingBalance.Amount.Money!.Amount);
        }

        await using (var reader = run.Ledger(CompanyA, rates: rates))
        {
            var otherDay = await reader.Service.ReadAuthorizedAsync(reader.Context, request with { RateDay = rateDay.AddDays(-1) },
                CancellationToken.None);
            var usd = Assert.Single(otherDay.Ledger!.Currencies);
            Assert.Equal(new PartyLedgerCurrencyTryV1(PartyTryEquivalentState.Unavailable, rateDay.AddDays(-1), null, null, null,
                null, null), usd.TryEquivalent);
            Assert.All(usd.Entries, entry => Assert.Null(entry.TryAmount));
        }
    }
}
