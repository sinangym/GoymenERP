namespace GoymenERP.Modules.Sales.Domain.Drafts;

/// <summary>SAT-D541 (a): the kg-priced piece line on the order (see <see cref="SalesKilogramPricedPiece"/>).</summary>
public sealed partial class SalesOrderDraft
{
    /// <summary>
    /// The kilogram unit's identity (the Settings unit contract), given by the application and the store after the draft is built.
    /// Not persisted; <see cref="Guid.Empty"/> keeps every kg-priced piece line refused (the SAT-D541 guard).
    /// </summary>
    public Guid KilogramUnitId { get; private set; }

    /// <summary>Gives the kilogram identity once; the same identity again is a no-op, another one is an invariant error.</summary>
    public void UseKilogramUnit(Guid kilogramUnitId)
    {
        if (kilogramUnitId == Guid.Empty || KilogramUnitId != Guid.Empty && KilogramUnitId != kilogramUnitId)
        {
            throw new InvalidOperationException("Kilogram birimi kimliği geçersiz ya da değiştirilemez.");
        }

        KilogramUnitId = kilogramUnitId;
    }

    /// <summary>Whether the line is a piece line priced per kilogram.</summary>
    public bool IsKilogramPricedPiece(SalesOrderDraftLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return !IsSubcontractService && SalesKilogramPricedPiece.Is(line.Commercial, line.OrderUnit, KilogramUnitId);
    }

    /// <summary>
    /// ASSUMPTION-SATD541-1: the estimated kg of <paramref name="pieces"/> of a kg-priced piece line — pieces × the kg/piece pinned
    /// on the line (SAT-D437). Null for any other line, and while no figure is pinned (before the approval): never zero.
    /// </summary>
    public decimal? EstimatedKilograms(SalesOrderDraftLine line, decimal pieces) =>
        IsKilogramPricedPiece(line) ? SalesKilogramPricedPiece.EstimatedKilograms(pieces, KilogramsPerUnitOf(line.Id)?.KilogramsPerUnit) : null;
}
