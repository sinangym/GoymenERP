using System.Globalization;
using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

// FX-A (FNS-D157, FNS-D163, FNS-D160, FNS-D164): the single net balance per currency and the informational
// "TL karşılığı toplam" line of a party account. Balances stay per currency (FNS-D6); the TL line is information only,
// never the balance of record, and it is computed here in the backend so a screen never converts or adds currencies.

/// <summary>
/// FNS-D157: one currency's single net figure of a party account in the Cari Hesaplar list — the open receivable minus
/// the open payable, with its side from the company's view: <c>Debit</c> (the party owes), <c>Credit</c> (we owe) or
/// <c>Zero</c>. <see cref="Amount"/> is non-negative and exact (no rounding); the receivable / payable detail stays beside it.
/// </summary>
public sealed record PartyAccountNetV1(PartyLedgerBalanceSide Side, MoneyText Amount);

/// <summary>Whether the informational TL total could be given.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PartyTryEquivalentState>))]
public enum PartyTryEquivalentState
{
    /// <summary>Every non-TRY currency had a TCMB forex selling rate for <see cref="PartyTryEquivalentV1.RateDay"/>.</summary>
    Calculated = 1,

    /// <summary>
    /// FNS-D163: a rate of the day was not found (or the business day could not be resolved); the line says
    /// "hesaplanamadı". Nothing is substituted from another day.
    /// </summary>
    Unavailable = 2,

    /// <summary>The account's amounts are not disclosed to this actor, so their TL equivalent is not either.</summary>
    Withheld = 3,
}

/// <summary>
/// FNS-D163: the informational "TL karşılığı toplam" of a party account's per-currency net balances, at the TCMB forex
/// selling rate (FNS-D160) of <see cref="RateDay"/> — the company business day (Europe/Istanbul) of the read. Each
/// currency's net is converted and rounded to kuruş half away from zero on its own, then the rounded lines are added
/// (FNS-D164). <see cref="Side"/> and <see cref="Amount"/> are present only when <see cref="State"/> is
/// <c>Calculated</c>; <see cref="RateDay"/> is null only when the business day itself could not be resolved.
/// </summary>
public sealed record PartyTryEquivalentV1(
    PartyTryEquivalentState State,
    DateOnly? RateDay,
    PartyLedgerBalanceSide? Side,
    MoneyText? Amount)
{
    public static PartyTryEquivalentV1 Withheld(DateOnly? rateDay) =>
        new(PartyTryEquivalentState.Withheld, rateDay, null, null);

    public static PartyTryEquivalentV1 Unavailable(DateOnly? rateDay) =>
        new(PartyTryEquivalentState.Unavailable, rateDay, null, null);
}

/// <summary>One currency's signed net for the TL total: positive is a debit balance (the party owes), negative a credit.</summary>
public readonly record struct PartyCurrencyNetV1(Guid CurrencyId, decimal SignedNet);

/// <summary>
/// FX-A: the one deterministic calculator of the informational TL total (FNS-D163, FNS-D164). For each currency:
/// TRY lines are taken as they are; any other currency is <c>net × rate</c> with the TCMB forex selling rate of the day
/// (one unit of the currency in TRY, FNS-D160). Every line is rounded to two decimals, midpoint away from zero (the
/// SAT-D11 invoice rule: ,005 and above goes up), then the rounded lines are added. A missing or non-positive rate makes
/// the whole total unavailable (FNS-D163: "hesaplanamadı"); a partial total is never given.
/// </summary>
public static class PartyTryEquivalentCalculatorV1
{
    /// <summary>Kuruş: the TL line's decimals (FNS-D164).</summary>
    public const int TryScale = 2;

    /// <summary>The signed TL total, or null when a needed rate is missing, non-positive or the product overflows.</summary>
    public static decimal? SignedTotal(IEnumerable<PartyCurrencyNetV1> nets, Guid tryCurrencyId,
        IReadOnlyDictionary<Guid, decimal> sellingRates)
    {
        ArgumentNullException.ThrowIfNull(nets);
        ArgumentNullException.ThrowIfNull(sellingRates);
        var total = 0m;
        try
        {
            foreach (var net in nets)
            {
                decimal line;
                if (net.CurrencyId == tryCurrencyId)
                {
                    line = net.SignedNet;
                }
                else if (net.SignedNet == 0m)
                {
                    line = 0m;
                }
                else if (sellingRates.TryGetValue(net.CurrencyId, out var rate) && rate > 0m)
                {
                    line = net.SignedNet * rate;
                }
                else
                {
                    return null;
                }

                total += Math.Round(line, TryScale, MidpointRounding.AwayFromZero);
            }
        }
        catch (OverflowException)
        {
            return null;
        }

        return total;
    }

    /// <summary>The TL total as the wire carries it: side and a non-negative amount with two decimals.</summary>
    public static PartyTryEquivalentV1 Calculated(decimal signedTotal, DateOnly rateDay, Guid tryCurrencyId)
    {
        var side = signedTotal switch
        {
            > 0m => PartyLedgerBalanceSide.Debit,
            < 0m => PartyLedgerBalanceSide.Credit,
            _ => PartyLedgerBalanceSide.Zero,
        };
        var amount = Math.Abs(signedTotal).ToString("0.00", CultureInfo.InvariantCulture);
        return new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, rateDay, side,
            new MoneyText(amount, tryCurrencyId));
    }
}

/// <summary>Whether a TCMB forex selling rate of the asked day was found.</summary>
public enum FinanceTryRateOutcomeV1
{
    Resolved = 1,
    Unavailable = 2,
}

/// <summary>One currency's TCMB forex selling rate (one unit in TRY) of exactly the asked day, or unavailable.</summary>
public sealed record FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1 Outcome, decimal? SellingRate)
{
    public static FinanceTryRateAnswerV1 None { get; } = new(FinanceTryRateOutcomeV1.Unavailable, null);
}

/// <summary>
/// FX-A: the rate source of the informational TL total. The host adapts the Settings rate record (DEC-FIN-010: TCMB
/// indicative forex selling, the only source admitted; FNS-D160: the same rate type for receivables and payables). An
/// implementation answers only the asked day's resolved rate and never substitutes another day; any failure is
/// <c>Unavailable</c>. The caller authorizes its own read; this source never widens it.
/// </summary>
public interface IFinanceTryRateSourceV1
{
    /// <summary>The company's functional currency (TRY) identity the rates convert into.</summary>
    Guid TryCurrencyId { get; }

    Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken);
}
