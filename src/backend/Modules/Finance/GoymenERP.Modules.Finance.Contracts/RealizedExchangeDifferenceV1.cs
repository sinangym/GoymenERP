namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>One realized difference in TL, each figure already rounded to kuruş.</summary>
public readonly record struct RealizedExchangeDifferenceFiguresV1(decimal BaseTry, decimal SettledTry, decimal SignedEffect);

/// <summary>
/// FX-C (FNS-D158, FNS-D160, FNS-D164, YOL-D105): the one deterministic calculator of a realized exchange difference.
/// When a foreign-currency open item is settled by an allocation of <c>amount</c> (in the item's currency):
/// <list type="bullet">
/// <item>TL base = round(amount × the item's own invoice rate) (YOL-D105, ALS-D41: the invoice side is its own rate);</item>
/// <item>TL settled = round(amount × the settlement day's TCMB forex selling rate) (FNS-D158 "ödeme günü kuru", FNS-D160);</item>
/// <item>effect = settled − base for a receivable and base − settled for a payable (positive is a gain).</item>
/// </list>
/// Every figure is rounded to kuruş, midpoint away from zero, on its own (FNS-D164 / SAT-D11). Null when a rate is not
/// positive or a product does not fit; the caller then records the fact as not calculated, never guessed.
/// </summary>
public static class RealizedExchangeDifferenceCalculatorV1
{
    public static RealizedExchangeDifferenceFiguresV1? Calculate(FinanceOpenItemDirectionV1 direction, decimal amount,
        decimal invoiceRate, decimal settlementRate)
    {
        if (amount <= 0m || invoiceRate <= 0m || settlementRate <= 0m)
        {
            return null;
        }

        try
        {
            var baseTry = Round(amount * invoiceRate);
            var settled = Round(amount * settlementRate);
            var effect = direction == FinanceOpenItemDirectionV1.Payable ? baseTry - settled : settled - baseTry;
            return new RealizedExchangeDifferenceFiguresV1(baseTry, settled, effect);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    public static decimal Round(decimal value) =>
        Math.Round(value, PartyTryEquivalentCalculatorV1.TryScale, MidpointRounding.AwayFromZero);
}

/// <summary>
/// FX-C (SINAN-CEVAP 2026-12-09 "Eşleşsin, kur gelince tamamlansın"): complete the pending realized exchange differences
/// whose settlement day is <see cref="SettlementDay"/>, at that same day's TCMB forex selling rate, now that it is in the
/// Settings rate record. Each pending fact is completed at most once by its own immutable completing fact; nothing is
/// updated or deleted. Behind the allocation write authority.
/// </summary>
public sealed record CompleteRealizedExchangeDifferencesRequestV1(DateOnly SettlementDay);

/// <summary>
/// The completion's answer: how many pending facts of the day it completed and how many stay pending (the day's rate is
/// still missing for their currency, or more remain than one command completes).
/// </summary>
public sealed record RealizedExchangeCompletionResultV1(
    CommandOutcome Outcome,
    DateOnly? SettlementDay,
    int Completed,
    int StillPending,
    bool IsReplay,
    string OriginalCorrelationId,
    IReadOnlyList<ValidationIssue> Issues);

public static class RealizedExchangeCompletionRules
{
    /// <summary>Technical bound: the pending facts one command completes; the rest stay pending for the next command.</summary>
    public const int MaximumPerCommand = 500;

    public const string FutureDayCode = "finance_realized_exchange_future_day";
}

/// <summary>The completion command port (allocation write authority, Idempotency-Key, audit).</summary>
public interface IFinanceRealizedExchangeCompletionServiceV1
{
    Task<RealizedExchangeCompletionResultV1> CompleteAsync(FinanceContext context, CommandMetadata metadata,
        CompleteRealizedExchangeDifferencesRequestV1 request, CancellationToken cancellationToken);
}
