namespace GoymenERP.Modules.Sales.Domain.Drafts;

/// <summary>
/// SAT-D541 (a): a piece-ordered line priced per kilogram. Its amount is
/// the kg × the kg price — the real scale kg for the invoice, return, profit and cost; until weighed (order total, approval, risk,
/// remaining) the ESTIMATE pieces × the kg/piece recorded on the line (SAT-D437; ASSUMPTION-SATD541-1). The theoretical weight is
/// never the invoiced quantity. The kilogram unit's identity is the caller's (the Settings unit contract), never a constant here.
/// </summary>
public static class SalesKilogramPricedPiece
{
    /// <summary>Whether the line is a piece line priced per kilogram: a count order unit and the kilogram as its price unit.</summary>
    public static bool Is(CommercialDraftFields commercial, UnitProfileSnapshot orderUnit, Guid kilogramUnitId)
    {
        ArgumentNullException.ThrowIfNull(commercial);
        ArgumentNullException.ThrowIfNull(orderUnit);
        return kilogramUnitId != Guid.Empty && commercial.UnitPrice is not null && !orderUnit.IsKilogram
            && string.Equals(orderUnit.DimensionCode, PieceDimensionCode, StringComparison.Ordinal)
            && commercial.PriceUnitId == kilogramUnitId && orderUnit.UnitId != kilogramUnitId;
    }

    /// <summary>The count dimension of a piece unit (the Settings unit profile's dimension code).</summary>
    public const string PieceDimensionCode = "count";

    /// <summary>
    /// The estimated kg of <paramref name="pieces"/>: pieces × the recorded kg/piece, exact (no rounding — the amount is rounded once
    /// by <see cref="SalesLinePriceCalculator"/>). Null when either is missing or not positive: never zero, never guessed.
    /// </summary>
    public static decimal? EstimatedKilograms(decimal pieces, decimal? kilogramsPerPiece)
    {
        if (kilogramsPerPiece is not { } perPiece || perPiece <= 0m || pieces < 0m)
        {
            return null;
        }

        try
        {
            return pieces * perPiece;
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}
