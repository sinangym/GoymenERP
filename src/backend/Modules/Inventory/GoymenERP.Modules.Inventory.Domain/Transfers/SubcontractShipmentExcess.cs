namespace GoymenERP.Modules.Inventory.Domain.Transfers;

/// <summary>One whole label that would leave for a subcontractor, at its real kilograms.</summary>
public sealed record SubcontractShipmentPiece(Guid LabelId, Guid ProductId, decimal Kilograms, string? CoilNumber, bool CountsPieces)
{
    /// <summary>
    /// A coil that cannot be divided: it carries a coil number and its label does not count pieces. Sheets, open kilograms and a
    /// label nobody can recognise as a coil are divisible.
    /// </summary>
    public bool IsWholeCoil => !string.IsNullOrWhiteSpace(CoilNumber) && !CountsPieces;
}

/// <summary>Kilograms of one product.</summary>
public sealed record SubcontractProductKilograms(Guid ProductId, decimal Kilograms);

/// <summary>One product of the order against everything sent on it, this shipment included.</summary>
public sealed record SubcontractProductShipment(Guid ProductId, decimal OrderedKg, decimal PreviouslySentKg, decimal SendingKg, bool IsUnavoidable)
{
    public decimal RemainingKg => Math.Max(0m, OrderedKg - PreviouslySentKg);

    public decimal ExcessKg => Math.Max(0m, PreviouslySentKg + SendingKg - OrderedKg);
}

/// <summary>
/// K04-3: more kilograms than the order names leave only as the real weight of coils that cannot be divided. The excess is
/// unavoidable when every label of the product is a whole coil and the order would stay short without any one of them; a coil whose
/// absence still leaves the order met is an extra shipment. No sales or weighing tolerance applies. Products are compared apart, so
/// a short product does not hide the excess of another.
/// </summary>
public static class SubcontractShipmentExcess
{
    public static IReadOnlyList<SubcontractProductShipment> Evaluate(IReadOnlyCollection<SubcontractProductKilograms> ordered,
        IReadOnlyCollection<SubcontractProductKilograms> previouslySent, IReadOnlyCollection<SubcontractShipmentPiece> sending)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        ArgumentNullException.ThrowIfNull(previouslySent);
        ArgumentNullException.ThrowIfNull(sending);
        if (sending.Count == 0 || sending.Any(piece => piece.Kilograms <= 0m || piece.LabelId == Guid.Empty || piece.ProductId == Guid.Empty)
            || sending.Select(piece => piece.LabelId).Distinct().Count() != sending.Count
            || ordered.Concat(previouslySent).Any(row => row.Kilograms < 0m || row.ProductId == Guid.Empty))
            throw new InventoryRuleException("subcontract_shipment_invalid", "A shipment to a subcontractor is compared by whole labels with positive kilograms.");

        return [.. sending.GroupBy(piece => piece.ProductId).OrderBy(group => group.Key).Select(group =>
        {
            var orderedKg = Sum(ordered, group.Key);
            var before = Sum(previouslySent, group.Key);
            var now = group.Sum(piece => piece.Kilograms);
            var unavoidable = before + now > orderedKg && group.All(piece => piece.IsWholeCoil)
                && before + now - group.Min(piece => piece.Kilograms) < orderedKg;
            return new SubcontractProductShipment(group.Key, orderedKg, before, now, unavoidable);
        })];
    }

    private static decimal Sum(IEnumerable<SubcontractProductKilograms> rows, Guid productId) =>
        rows.Where(row => row.ProductId == productId).Sum(row => row.Kilograms);
}
