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
