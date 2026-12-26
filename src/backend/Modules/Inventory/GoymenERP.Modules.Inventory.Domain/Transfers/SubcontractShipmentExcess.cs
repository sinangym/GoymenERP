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
public sealed record SubcontractProductShipment(Guid ProductId, decimal OrderedKg, decimal PreviouslySentKg, decimal ReturnedKg, decimal SendingKg,
    bool IsUnavoidable)
{
    public decimal RemainingKg => Math.Max(0m, OrderedKg - PreviouslySentKg + ReturnedKg);

    public decimal ExcessKg => Math.Max(0m, PreviouslySentKg - ReturnedKg + SendingKg - OrderedKg);
}

/// <summary>LOJ-D33: one product of the order, and what may still be sent of it.</summary>
public sealed record SubcontractProductRemaining(Guid ProductId, decimal OrderedKg, decimal SentKg, decimal ReturnedKg)
{
    public decimal RemainingKg => Math.Max(0m, OrderedKg - SentKg + ReturnedKg);
}

/// <summary>
/// kural: more kilograms than the order names leave only as the real weight of coils that cannot be divided. The excess is
/// unavoidable when every label of the product is a whole coil and the order would stay short without any one of them; a coil whose
/// absence still leaves the order met is an extra shipment. No sales or weighing tolerance applies. Products are compared apart, so
/// a short product does not hide the excess of another. Goods that came back unprocessed may be sent again (LOJ-D33): they are taken
/// off what was sent, never beyond it.
/// </summary>
public static class SubcontractShipmentExcess
{
    public static IReadOnlyList<SubcontractProductShipment> Evaluate(IReadOnlyCollection<SubcontractProductKilograms> ordered,
        IReadOnlyCollection<SubcontractProductKilograms> previouslySent, IReadOnlyCollection<SubcontractProductKilograms> returned,
        IReadOnlyCollection<SubcontractShipmentPiece> sending)
    {
        ArgumentNullException.ThrowIfNull(sending);
        var kilograms = Remaining(ordered, previouslySent, returned).ToDictionary(row => row.ProductId);
        if (sending.Count == 0 || sending.Any(piece => piece.Kilograms <= 0m || piece.LabelId == Guid.Empty || piece.ProductId == Guid.Empty)
            || sending.Select(piece => piece.LabelId).Distinct().Count() != sending.Count)
            throw Invalid();

        return [.. sending.GroupBy(piece => piece.ProductId).OrderBy(group => group.Key).Select(group =>
        {
            var product = kilograms.GetValueOrDefault(group.Key) ?? new(group.Key, 0m, 0m, 0m);
            var before = product.SentKg - product.ReturnedKg;
            var now = group.Sum(piece => piece.Kilograms);
            var unavoidable = before + now > product.OrderedKg && group.All(piece => piece.IsWholeCoil)
                && before + now - group.Min(piece => piece.Kilograms) < product.OrderedKg;
            return new SubcontractProductShipment(group.Key, product.OrderedKg, product.SentKg, product.ReturnedKg, now, unavoidable);
        })];
    }

    /// <summary>Every product that was ordered or sent.</summary>
    public static IReadOnlyList<SubcontractProductRemaining> Remaining(IReadOnlyCollection<SubcontractProductKilograms> ordered,
        IReadOnlyCollection<SubcontractProductKilograms> sent, IReadOnlyCollection<SubcontractProductKilograms> returned)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(returned);
        var all = ordered.Concat(sent).Concat(returned).ToArray();
        if (all.Any(row => row.Kilograms < 0m || row.ProductId == Guid.Empty)) throw Invalid();
        SubcontractProductRemaining[] rows = [.. all.Select(row => row.ProductId).Distinct().Order().Select(product =>
            new SubcontractProductRemaining(product, Sum(ordered, product), Sum(sent, product), Sum(returned, product)))];
        return rows.Any(row => row.ReturnedKg > row.SentKg) ? throw Invalid() : rows;
    }

    private static InventoryRuleException Invalid() => new("subcontract_shipment_invalid",
        "A shipment to a subcontractor is compared by whole labels with positive kilograms, and no more comes back than was sent.");

    private static decimal Sum(IEnumerable<SubcontractProductKilograms> rows, Guid productId) =>
        rows.Where(row => row.ProductId == productId).Sum(row => row.Kilograms);
}
