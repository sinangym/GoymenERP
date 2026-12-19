using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// SENTETIK / NOT_ENV. YOL-D143 (#1189 7871425141): the party balance list read port over the same story, in memory. Each account
/// is the authorized summary's own rule (equal totals per currency), an account without facts is answered with none, another
/// company's facts never appear, each currency's TL figure is the FX-A calculator at the rate of today's business day (a missing
/// rate leaves only that figure unavailable), and the port needs no authority (it never asks the permission port). The SQL evidence
/// is <c>FinancePartyLedgerSqlServerRelationalAcceptanceTests.BalanceList</c>.
/// </summary>
public sealed partial class PartyLedgerServiceTests
{
    private static readonly Guid ZeroParty = Guid.Parse("44444444-4444-4444-8444-444444444499");
    private static readonly Guid ZeroAccount = Guid.Parse("55555555-5555-4555-8555-555555555599");
    private static readonly DateOnly ListRateDay = new(2026, 12, 19);

    [Fact]
    public async Task The_balance_list_gives_each_account_the_summarys_own_totals_per_currency_and_a_movement_free_account_none()
    {
        await using var run = new Run();
        await run.SeedStoryAsync();
        PartyBalanceView summary;
        await using (var reader = run.Ledger("reader", Company))
        {
            summary = (await reader.Service.SummarizeAuthorizedAsync(reader.Context, new PartyBalanceRequest(Party, Account),
                CancellationToken.None)).Balance!;
        }

        var rates = new ListRates(Currency, new Dictionary<Guid, decimal> { [Usd] = 32.1234m });
        await using var port = BalanceList(run, Company, rates);
        var answer = await port.Port.SummarizeAsync([new(Party, Account), new(ZeroParty, ZeroAccount)]);

        Assert.Equal((FinancePartyBalanceListOutcomeV1.Found, Company, (DateOnly?)ListRateDay), (answer.Outcome, answer.CompanyId, answer.RateDay));
        Assert.Equal(new[] { Account, ZeroAccount }, answer.Accounts.Select(account => account.CompanyAccountId).ToArray());
        var story = answer.Accounts[0];
        Assert.Equal((Party, FinancePartyBalanceListAccountStateV1.Calculated), (story.PartyId, story.State));
        // The same rule as the single-account summary: per currency, the same totals, side and balance (no second formula).
        Assert.Equal(
            summary.Currencies.Select(currency => (currency.CurrencyId, currency.DebitTotal.Money!.Amount, currency.CreditTotal.Money!.Amount,
                currency.Balance.Side!.Value, currency.Balance.Amount.Money!.Amount)),
            story.Currencies.Select(currency => (currency.CurrencyId, currency.DebitTotal, currency.CreditTotal, currency.BalanceSide,
                currency.Balance)));
        var lira = story.Currencies.Single(currency => currency.CurrencyId == Currency);
        Assert.Equal(("1450.00", "1600.00", PartyLedgerBalanceSide.Credit, "150.00"),
            (lira.DebitTotal, lira.CreditTotal, lira.BalanceSide, lira.Balance));
        // TRY: the balance itself in kuruş; USD: 75.5 x 32.1234 = 2425.3167 -> 2425.32 (kuruş, half away from zero), credit side.
        Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, ListRateDay, PartyLedgerBalanceSide.Credit,
            new MoneyText("150.00", Currency)), lira.TryEquivalent);
        var usd = story.Currencies.Single(currency => currency.CurrencyId == Usd);
        Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, ListRateDay, PartyLedgerBalanceSide.Credit,
            new MoneyText("2425.32", Currency)), usd.TryEquivalent);
        // The rate of the day only, read once per foreign currency.
        Assert.Equal(new[] { (ListRateDay, Usd) }, rates.Asked.ToArray());
        // The account without any recorded fact is answered, with no currency; its TL figure is zero.
        Assert.Equal((ZeroParty, FinancePartyBalanceListAccountStateV1.Calculated, 0),
            (answer.Accounts[1].PartyId, answer.Accounts[1].State, answer.Accounts[1].Currencies.Count));
        Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, ListRateDay, PartyLedgerBalanceSide.Zero,
            new MoneyText("0.00", Currency)), answer.ZeroTryEquivalent);
    }

    [Fact]
    public async Task The_balance_list_of_another_company_answers_only_that_companys_own_facts_for_the_same_ids()
    {
        await using var run = new Run();
        await run.SeedStoryAsync();
        PartyBalanceView foreignSummary;
        await using (var reader = run.Ledger("reader", OtherCompany))
        {
            foreignSummary = (await reader.Service.SummarizeAuthorizedAsync(reader.Context, new PartyBalanceRequest(Party, Account),
                CancellationToken.None)).Balance!;
        }

        await using var port = BalanceList(run, OtherCompany, new ListRates(Currency, new Dictionary<Guid, decimal>()));
        var answer = await port.Port.SummarizeAsync([new(Party, Account)]);
        Assert.Equal((FinancePartyBalanceListOutcomeV1.Found, OtherCompany), (answer.Outcome, answer.CompanyId));
        var only = Assert.Single(Assert.Single(answer.Accounts).Currencies);
        var expected = Assert.Single(foreignSummary.Currencies);
        Assert.Equal((expected.CurrencyId, expected.DebitTotal.Money!.Amount, expected.CreditTotal.Money!.Amount, expected.Balance.Amount.Money!.Amount),
            (only.CurrencyId, only.DebitTotal, only.CreditTotal, only.Balance));
        // Company A's 1450.00 / 1600.00 never leak into company B's answer.
        Assert.DoesNotContain(answer.Accounts.SelectMany(account => account.Currencies), currency => currency.DebitTotal == "1450.00"
            || currency.CreditTotal == "1600.00" || currency.CurrencyId == Usd);
    }

    [Fact]
    public async Task A_missing_rate_of_the_day_leaves_only_that_currencys_tl_figure_unavailable_and_never_guesses()
    {
        await using var run = new Run();
        await run.SeedStoryAsync();
        FinancePartyBalanceListAnswerV1 answer;
        await using (var port = BalanceList(run, Company, new ListRates(Currency, new Dictionary<Guid, decimal>())))
        {
            answer = await port.Port.SummarizeAsync([new(Party, Account)]);
        }

        var currencies = Assert.Single(answer.Accounts).Currencies;
        Assert.Equal(PartyTryEquivalentV1.Unavailable(ListRateDay), currencies.Single(currency => currency.CurrencyId == Usd).TryEquivalent);
        Assert.Equal(PartyTryEquivalentState.Calculated, currencies.Single(currency => currency.CurrencyId == Currency).TryEquivalent.State);
        // The totals stay shown; only the TL figure is missing.
        Assert.Equal(("75.5", PartyLedgerBalanceSide.Credit),
            (currencies.Single(currency => currency.CurrencyId == Usd).Balance, currencies.Single(currency => currency.CurrencyId == Usd).BalanceSide));

        // A failing rate read is only a missing rate; no rate source at all leaves every TL figure unavailable.
        await using (var failing = BalanceList(run, Company, new ListRates(Currency, new Dictionary<Guid, decimal>()) { Fail = true }))
        {
            var failed = await failing.Port.SummarizeAsync([new(Party, Account)]);
            Assert.Equal(PartyTryEquivalentState.Unavailable,
                Assert.Single(failed.Accounts).Currencies.Single(currency => currency.CurrencyId == Usd).TryEquivalent.State);
        }

        await using (var none = BalanceList(run, Company, null))
        {
            var unconverted = await none.Port.SummarizeAsync([new(Party, Account)]);
            Assert.All(Assert.Single(unconverted.Accounts).Currencies,
                currency => Assert.Equal(PartyTryEquivalentV1.Unavailable(ListRateDay), currency.TryEquivalent));
            Assert.Equal(PartyTryEquivalentV1.Unavailable(ListRateDay), unconverted.ZeroTryEquivalent);
        }
    }

    [Fact]
    public async Task The_balance_list_refuses_a_malformed_or_oversized_request_and_an_unresolved_company_without_reading()
    {
        await using var run = new Run();
        await run.SeedStoryAsync();
        var rates = new ListRates(Currency, new Dictionary<Guid, decimal>());
        await using (var port = BalanceList(run, Company, rates))
        {
            Assert.Equal(FinancePartyBalanceListOutcomeV1.Unavailable,
                (await port.Port.SummarizeAsync([new(Party, Account), new(ZeroParty, Account)])).Outcome);
            Assert.Equal(FinancePartyBalanceListOutcomeV1.Unavailable, (await port.Port.SummarizeAsync([new(Guid.Empty, Account)])).Outcome);
            var oversized = Enumerable.Range(0, PartyBalanceListRules.MaximumAccounts + 1)
                .Select(_ => new FinancePartyAccountKeyV1(Guid.NewGuid(), Guid.NewGuid())).ToArray();
            var refused = await port.Port.SummarizeAsync(oversized);
            Assert.Equal((FinancePartyBalanceListOutcomeV1.TooManyAccounts, 0), (refused.Outcome, refused.Accounts.Count));
            Assert.Empty((await port.Port.SummarizeAsync([])).Accounts);
        }

        await using (var unresolved = BalanceList(run, Company, rates, new CompanyContext()))
        {
            Assert.Equal(FinancePartyBalanceListOutcomeV1.Unavailable, (await unresolved.Port.SummarizeAsync([new(Party, Account)])).Outcome);
        }

        Assert.Empty(rates.Asked);
    }

    /// <summary>The port over the story's store, with a permission port that fails the test if the port ever asks it.</summary>
    private static ListScope BalanceList(Run run, Guid company, IFinanceTryRateSourceV1? rates, ICompanyContext? companyContext = null)
    {
        var scope = run.Ledger("reader", company, new NeverAsked());
        var context = companyContext ?? Resolved(company);
        return new ListScope(scope, new FinancePartyBalanceListReadPortV1((PartyLedgerService)scope.Service, context, rates, new ListClock()));
    }

    private static CompanyContext Resolved(Guid company)
    {
        var context = new CompanyContext();
        context.Set(company);
        return context;
    }

    private sealed class ListScope(IAsyncDisposable scope, IFinancePartyBalanceListReadPortV1 port) : IAsyncDisposable
    {
        public IFinancePartyBalanceListReadPortV1 Port => port;
        public ValueTask DisposeAsync() => scope.DisposeAsync();
    }

    /// <summary>The report centre fences; the port itself never measures an authority.</summary>
    private sealed class NeverAsked : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => throw new InvalidOperationException("SENTETIK: the balance list port asked an authority.");
    }

    /// <summary>2026-12-19 09:00 UTC: business day 2026-12-19 in Europe/Istanbul.</summary>
    private sealed class ListClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    }

    /// <summary>SENTETIK TCMB forex selling rates of exactly the asked day (a test input, not a rate).</summary>
    private sealed class ListRates(Guid tryCurrency, IReadOnlyDictionary<Guid, decimal> rates) : IFinanceTryRateSourceV1
    {
        public bool Fail { get; init; }
        public List<(DateOnly Day, Guid Currency)> Asked { get; } = [];
        public Guid TryCurrencyId => tryCurrency;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken)
        {
            Asked.Add((rateDay, currencyId));
            if (Fail) throw new TimeoutException("SENTETIK rate source timeout");
            return Task.FromResult(rateDay == ListRateDay && rates.TryGetValue(currencyId, out var rate)
                ? new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, rate)
                : FinanceTryRateAnswerV1.None);
        }
    }
}
