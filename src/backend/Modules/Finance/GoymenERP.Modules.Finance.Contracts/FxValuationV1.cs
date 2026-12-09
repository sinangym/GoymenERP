using System.Globalization;
using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

// FX-B (FNS-D158, FNS-D160, FNS-D161, FNS-D164, YOL-D105): the unrealized exchange difference of the context company's
// open foreign-currency items — a report only. Each open item's TL base is its outstanding amount at its own invoice
// rate; its value is the outstanding amount at the TCMB forex selling rate of the valuation day. Nothing is recorded,
// posted or moved (FNS-D161: "değerleme para hareketi üretmez"); the official voucher stays in Mikro in the first year
// (YOL-D3). Computed only by FxValuationCalculatorV1; screens never compute it.

/// <summary>
/// Which open amounts the report values. <c>Current</c> ("anlık", today): the items' open amounts now.
/// <c>Historical</c> (a chosen past day, e.g. a month end): the open amounts as of that day, recomputed on request from the
/// dated allocations, cancellations and credits (SINAN-CEVAP 2026-12-09: the report is not stored). A record entered late
/// with an earlier business date changes a past report.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FxValuationBasis>))]
public enum FxValuationBasis
{
    Current = 1,
    Historical = 2,
}

/// <summary>What an open item's valuation line could give.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FxValuationLineState>))]
public enum FxValuationLineState
{
    /// <summary>Base and value are known; the difference is given.</summary>
    Calculated = 1,

    /// <summary>The valuation day has no TCMB forex selling rate for the item's currency; nothing is substituted.</summary>
    RateUnavailable = 2,

    /// <summary>
    /// The item's TL base is unknown, so no difference is guessed: it carries no invoice rate (admitted before the rate
    /// was recorded, or an opening item awaiting its rate), or its exact open amount, invoice rate or their product does
    /// not fit the calculator's decimal range.
    /// </summary>
    BaseUnknown = 3,
}

/// <summary>
/// The effect of a difference from the company's view: a receivable worth more in TL, or a payable worth less, is a
/// <c>Gain</c> (kur farkı geliri); the reverse is a <c>Loss</c> (kur farkı gideri).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FxDifferenceEffect>))]
public enum FxDifferenceEffect
{
    Zero = 0,
    Gain = 1,
    Loss = 2,
}

/// <summary>A non-negative TL difference and its effect.</summary>
public sealed record FxDifferenceV1(FxDifferenceEffect Effect, MoneyText Amount);

/// <summary>
/// One open foreign-currency item at the valuation day. <see cref="InvoiceRate"/> and <see cref="BaseTry"/> are null
/// only for <c>BaseUnknown</c>; <see cref="ValuationRate"/>, <see cref="ValuedTry"/> and <see cref="Difference"/> are
/// present only for <c>Calculated</c>. Rates are exact decimal text (one currency unit in TRY).
/// </summary>
public sealed record FxValuationLineV1(
    Guid OpenItemId,
    Guid PartyId,
    Guid CompanyAccountId,
    FinanceOpenItemDirectionV1 Direction,
    Guid SourceId,
    DateOnly? DueOn,
    MoneyText Outstanding,
    FxValuationLineState State,
    string? InvoiceRate,
    MoneyText? BaseTry,
    string? ValuationRate,
    MoneyText? ValuedTry,
    FxDifferenceV1? Difference);

/// <summary>
/// The report: the valuation day (the company business day of the read, Europe/Istanbul), every open non-TRY item of
/// the company ordered by party, company account and item, and the TL totals of the <c>Calculated</c> lines (the sum of
/// the rounded lines, FNS-D164). Lines that are not calculated are listed and counted, never folded into a total.
/// </summary>
public sealed record FxValuationReportV1(
    Guid CompanyId,
    DateOnly RateDay,
    FxValuationBasis Basis,
    IReadOnlyList<FxValuationLineV1> Lines,
    MoneyText TotalGain,
    MoneyText TotalLoss,
    FxDifferenceV1 Net,
    int RateUnavailableCount,
    int BaseUnknownCount);

public enum FxValuationOutcome
{
    Unavailable,
    Denied,
    Found,
    /// <summary>The company has more open items than <see cref="FxValuationRules.MaximumOpenItems"/>.</summary>
    TooManyOpenItems,
    /// <summary>The asked valuation day is after today's business day (the endpoint refuses a malformed day itself).</summary>
    Invalid,
}

public sealed record FxValuationResultV1(FxValuationOutcome Outcome, FxValuationReportV1? Report);

public static class FxValuationRules
{
    /// <summary>
    /// ASSUMPTION-FIN-S11-CAP (technical, reversible; the party-account list's bound): the report reads at most this
    /// many open items; beyond it the report is refused, never cut, because a cut report would show wrong totals.
    /// </summary>
    public const int MaximumOpenItems = PartyAccountReadRules.MaximumOpenItems;

    /// <summary>
    /// ASSUMPTION-FIN-FX-SCAN (technical, reversible): a past-day report pages the open-item owner's dated read, which lists
    /// every item dated up to that day (closed and TRY items included). It reads at most this many items; beyond it the
    /// report is refused as too many, never cut.
    /// </summary>
    public const int MaximumHistoricalScannedItems = 5 * MaximumOpenItems;

    public const string TooManyOpenItemsCode = "finance_fx_valuation_too_many_open_items";

    /// <summary>The asked valuation day is after today's business day.</summary>
    public const string FutureDayCode = "finance_fx_valuation_future_day";
}

/// <summary>One line's inputs: direction, outstanding foreign amount, the item's invoice rate and the day's rate.</summary>
public readonly record struct FxValuationInputV1(
    FinanceOpenItemDirectionV1 Direction,
    decimal Outstanding,
    decimal? InvoiceRate,
    decimal? ValuationRate);

/// <summary>One line's result in TL (each value already rounded to kuruş).</summary>
public readonly record struct FxValuationFiguresV1(
    FxValuationLineState State,
    decimal? BaseTry,
    decimal? ValuedTry,
    decimal? SignedEffect);

/// <summary>
/// FX-B: the one deterministic calculator of the unrealized difference (FNS-D158). For an open item:
/// <list type="bullet">
/// <item>TL base = round(outstanding × invoice rate) (YOL-D105: kalan açık döviz tutarı × fatura kuru);</item>
/// <item>TL value = round(outstanding × the day's TCMB forex selling rate) (FNS-D160);</item>
/// <item>effect = value − base for a receivable and base − value for a payable (positive is a gain).</item>
/// </list>
/// Rounding is to kuruş, midpoint away from zero, on every figure of every item separately (FNS-D164 / SAT-D11); totals
/// add the rounded lines. A missing invoice rate is <c>BaseUnknown</c>; a missing or non-positive day rate is
/// <c>RateUnavailable</c>; nothing is substituted.
/// </summary>
public static class FxValuationCalculatorV1
{
    public static FxValuationFiguresV1 Calculate(FxValuationInputV1 input)
    {
        if (input.InvoiceRate is not { } invoiceRate || invoiceRate <= 0m)
        {
            return new FxValuationFiguresV1(FxValuationLineState.BaseUnknown, null, null, null);
        }

        decimal baseTry;
        try
        {
            baseTry = Round(input.Outstanding * invoiceRate);
        }
        catch (OverflowException)
        {
            return new FxValuationFiguresV1(FxValuationLineState.BaseUnknown, null, null, null);
        }

        if (input.ValuationRate is not { } dayRate || dayRate <= 0m)
        {
            return new FxValuationFiguresV1(FxValuationLineState.RateUnavailable, baseTry, null, null);
        }

        decimal valued;
        try
        {
            valued = Round(input.Outstanding * dayRate);
        }
        catch (OverflowException)
        {
            return new FxValuationFiguresV1(FxValuationLineState.RateUnavailable, baseTry, null, null);
        }

        var effect = input.Direction == FinanceOpenItemDirectionV1.Payable ? baseTry - valued : valued - baseTry;
        return new FxValuationFiguresV1(FxValuationLineState.Calculated, baseTry, valued, effect);
    }

    public static decimal Round(decimal value) =>
        Math.Round(value, PartyTryEquivalentCalculatorV1.TryScale, MidpointRounding.AwayFromZero);

    /// <summary>A TL figure as the wire carries it: two decimals, invariant.</summary>
    public static MoneyText Try(decimal value, Guid tryCurrencyId) =>
        new(value.ToString("0.00", CultureInfo.InvariantCulture), tryCurrencyId);

    /// <summary>A signed effect as an effect and a non-negative amount.</summary>
    public static FxDifferenceV1 Difference(decimal signedEffect, Guid tryCurrencyId) => new(
        signedEffect switch
        {
            > 0m => FxDifferenceEffect.Gain,
            < 0m => FxDifferenceEffect.Loss,
            _ => FxDifferenceEffect.Zero,
        },
        Try(Math.Abs(signedEffect), tryCurrencyId));
}

/// <summary>
/// The FX-B report port. Behind the party ledger's authorities (<c>ReadPartyLedger</c> and <c>ReadPartyLedgerAmount</c>,
/// measured before and after the reads); refused without either. A past valuation day also needs the open-item owner's
/// dated read and its own authorities. Nothing is written.
/// </summary>
public interface IFinanceFxValuationServiceV1
{
    /// <summary>
    /// <paramref name="valuationDay"/> null or today's business day: <c>Current</c>. A past day: <c>Historical</c>, valued at
    /// that day's rate. A future day is <c>Invalid</c>.
    /// </summary>
    Task<FxValuationResultV1> ValueAuthorizedAsync(FinanceContext context, DateOnly? valuationDay,
        CancellationToken cancellationToken);
}
