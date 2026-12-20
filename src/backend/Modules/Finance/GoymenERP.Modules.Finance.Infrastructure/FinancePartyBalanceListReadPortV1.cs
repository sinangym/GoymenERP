using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// YOL-D143 (#1189 7871425141): the Finance-owned implementation of <see cref="IFinancePartyBalanceListReadPortV1"/>. Each named
/// account is summarized by <see cref="PartyLedgerService.SummarizeForReportAsync"/> — the same fact gathering and
/// <c>PartyLedgerPolicy.Build</c> as the authorized single-account summary (API-04), without its authority (the report centre
/// fences). Each currency's balance gets its own informational TL figure from <see cref="PartyTryEquivalentCalculatorV1"/>
/// (FNS-D163/D164: that currency's signed net at the TCMB forex selling rate of today's business day, rounded to kuruş) — the
/// same calculator and the same rate-of-the-day reading (one read per foreign currency, a failed read is only a missing rate)
/// as the Cari Hesaplar account view's TL total. A missing rate leaves that row's TL figure unavailable; nothing is substituted.
/// Currencies are never added together. Only the context company's rows are read (the tenant-filtered context); nothing is
/// written. A stored invariant break on any account fails the whole answer (never a partial list); an account over the fact
/// bound is answered as <see cref="FinancePartyBalanceListAccountStateV1.TooManyFacts"/>, never cut or dropped.
/// </summary>
internal sealed class FinancePartyBalanceListReadPortV1(
    PartyLedgerService ledger,
    ICompanyContext companyContext,
    IFinanceTryRateSourceV1? tryRates,
    TimeProvider timeProvider) : IFinancePartyBalanceListReadPortV1
{
    public async Task<FinancePartyBalanceListAnswerV1> SummarizeAsync(IReadOnlyList<FinancePartyAccountKeyV1> accounts,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            return Refused(FinancePartyBalanceListOutcomeV1.Unavailable, Guid.Empty);
        }

        var companyId = companyContext.CompanyId;
        if (accounts.Count > PartyBalanceListRules.MaximumAccounts)
        {
            return Refused(FinancePartyBalanceListOutcomeV1.TooManyAccounts, companyId);
        }

        if (accounts.Any(account => account is null || account.PartyId == Guid.Empty || account.CompanyAccountId == Guid.Empty)
            || accounts.Select(account => account.CompanyAccountId).Distinct().Count() != accounts.Count)
        {
            return Refused(FinancePartyBalanceListOutcomeV1.Unavailable, companyId);
        }

        var summaries = new List<(FinancePartyAccountKeyV1 Key, PartyBalanceView? View)>(accounts.Count);
        foreach (var account in accounts)
        {
            var result = await ledger.SummarizeForReportAsync(companyId, account.PartyId, account.CompanyAccountId, cancellationToken);
            if (companyContext.CompanyId != companyId)
            {
                return Refused(FinancePartyBalanceListOutcomeV1.Unavailable, companyId);
            }

            switch (result.Outcome)
            {
                case PartyBalanceOutcome.Found when result.Balance is { } view && view.CompanyId == companyId
                    && view.PartyId == account.PartyId && view.CompanyAccountId == account.CompanyAccountId:
                    summaries.Add((account, view));
                    break;
                case PartyBalanceOutcome.TooManyFacts:
                    summaries.Add((account, null));
                    break;
                default:
                    return Refused(FinancePartyBalanceListOutcomeV1.Unavailable, companyId);
            }
        }

        var currencies = summaries.Where(summary => summary.View is not null)
            .SelectMany(summary => summary.View!.Currencies.Select(currency => currency.CurrencyId));
        var rates = await RatesAsync(currencies, cancellationToken);
        if (companyContext.CompanyId != companyId)
        {
            return Refused(FinancePartyBalanceListOutcomeV1.Unavailable, companyId);
        }

        var answered = new List<FinancePartyBalanceListAccountV1>(summaries.Count);
        foreach (var (key, view) in summaries)
        {
            if (view is null)
            {
                answered.Add(new FinancePartyBalanceListAccountV1(key.PartyId, key.CompanyAccountId,
                    FinancePartyBalanceListAccountStateV1.TooManyFacts, []));
                continue;
            }

            var rows = new List<FinancePartyBalanceListCurrencyV1>(view.Currencies.Count);
            foreach (var currency in view.Currencies)
            {
                if (Row(currency, rates) is not { } row)
                {
                    return Refused(FinancePartyBalanceListOutcomeV1.Unavailable, companyId);
                }

                rows.Add(row);
            }

            answered.Add(new FinancePartyBalanceListAccountV1(key.PartyId, key.CompanyAccountId,
                FinancePartyBalanceListAccountStateV1.Calculated, rows));
        }

        return new FinancePartyBalanceListAnswerV1(FinancePartyBalanceListOutcomeV1.Found, companyId, rates.RateDay,
            rates.Equivalent([]), answered);
    }

    /// <summary>
    /// One currency of the disclosed summary. A missing side or amount, an amount in another currency or a total that is not an
    /// exact non-negative number breaks the summary's own invariant (null: the whole answer is refused).
    /// </summary>
    private static FinancePartyBalanceListCurrencyV1? Row(PartyBalanceCurrency currency, DayRates rates)
    {
        if (currency.Balance.Side is not { } side
            || Exact(currency.DebitTotal, currency.CurrencyId) is not { } debit
            || Exact(currency.CreditTotal, currency.CurrencyId) is not { } credit
            || Exact(currency.Balance.Amount, currency.CurrencyId) is not { } balance)
        {
            return null;
        }

        // A balance that does not fit the calculator leaves only this row's TL figure unavailable (the totals stay shown).
        var equivalent = SignedNet(currency.CurrencyId, side, balance) is { } net
            ? rates.Equivalent([net])
            : PartyTryEquivalentV1.Unavailable(rates.RateDay);
        return new FinancePartyBalanceListCurrencyV1(currency.CurrencyId, debit, credit, side, balance, equivalent);
    }

    private static string? Exact(AmountView amount, Guid currencyId) =>
        amount is { Disclosure: AmountDisclosure.Visible, Money: { } money } && money.CurrencyId == currencyId
            && FinanceExactDecimalText.TryParseNonNegative(money.Amount, out _)
            ? money.Amount
            : null;

    /// <summary>The balance as a signed net (debit positive); null when it does not fit the calculator (TL then unavailable).</summary>
    private static PartyCurrencyNetV1? SignedNet(Guid currencyId, PartyLedgerBalanceSide side, string amount)
    {
        if (!decimal.TryParse(amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        return side switch
        {
            PartyLedgerBalanceSide.Debit => new PartyCurrencyNetV1(currencyId, value),
            PartyLedgerBalanceSide.Credit => new PartyCurrencyNetV1(currencyId, -value),
            PartyLedgerBalanceSide.Zero when value == 0m => new PartyCurrencyNetV1(currencyId, 0m),
            _ => null,
        };
    }

    /// <summary>
    /// FX-A: the TCMB forex selling rate of today's business day for each foreign currency, read once per currency. A failed
    /// read is only a missing rate (that currency's TL figure is then "hesaplanamadı"); cancellation is not swallowed.
    /// </summary>
    private async Task<DayRates> RatesAsync(IEnumerable<Guid> currencies, CancellationToken cancellationToken)
    {
        if (!FinanceBusinessDay.TryToday(timeProvider, out var today))
        {
            return new DayRates(null, Guid.Empty, new Dictionary<Guid, decimal>());
        }

        if (tryRates is null)
        {
            return new DayRates(today, Guid.Empty, new Dictionary<Guid, decimal>());
        }

        var local = tryRates.TryCurrencyId;
        var found = new Dictionary<Guid, decimal>();
        foreach (var currency in currencies.Where(currency => currency != local).Distinct())
        {
            FinanceTryRateAnswerV1 answer;
            try
            {
                answer = await tryRates.ReadAsync(today, currency, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                continue;
            }

            if (answer is { Outcome: FinanceTryRateOutcomeV1.Resolved, SellingRate: { } rate } && rate > 0m)
            {
                found[currency] = rate;
            }
        }

        return new DayRates(today, local, found);
    }

    private static FinancePartyBalanceListAnswerV1 Refused(FinancePartyBalanceListOutcomeV1 outcome, Guid companyId) =>
        new(outcome, companyId, null, null, []);

    /// <summary>The rate day, the TRY identity (empty when no rate source is composed) and the rates found.</summary>
    private sealed record DayRates(DateOnly? RateDay, Guid TryCurrencyId, IReadOnlyDictionary<Guid, decimal> Rates)
    {
        /// <summary>One currency's TL figure (one net), or the zero figure of an account without facts (no net).</summary>
        public PartyTryEquivalentV1 Equivalent(IReadOnlyList<PartyCurrencyNetV1> nets)
        {
            if (RateDay is not { } day || TryCurrencyId == Guid.Empty)
            {
                return PartyTryEquivalentV1.Unavailable(RateDay);
            }

            var total = PartyTryEquivalentCalculatorV1.SignedTotal(nets, TryCurrencyId, Rates);
            return total is { } signed
                ? PartyTryEquivalentCalculatorV1.Calculated(signed, day, TryCurrencyId)
                : PartyTryEquivalentV1.Unavailable(day);
        }
    }
}
