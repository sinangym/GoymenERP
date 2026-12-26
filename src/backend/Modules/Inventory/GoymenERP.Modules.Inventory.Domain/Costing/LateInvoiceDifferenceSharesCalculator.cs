namespace GoymenERP.Modules.Inventory.Domain.Costing;

/// <summary>
/// A late price difference of one receipt whose goods are averaged in more than one place by now. Each part takes the share its kilograms had
/// in the receipt, in whole kuruş; the largest part (the first of equals) takes what the rounding leaves, so the parts add up exactly.
/// </summary>
public static class LateInvoiceDifferenceSharesCalculator
{
    private const int KurusScale = 2;

    /// <param name="previousValue">What the receipt was worth before; no part becomes worth less than nothing by a rounded kuruş.</param>
    public static IReadOnlyList<ExactCostRatio> Split(ExactCostRatio difference, ExactCostRatio previousValue, IReadOnlyList<ExactCostRatio> kilograms)
    {
        ArgumentNullException.ThrowIfNull(difference);
        ArgumentNullException.ThrowIfNull(previousValue);
        ArgumentNullException.ThrowIfNull(kilograms);
        if (kilograms.Count == 0 || kilograms.Any(part => part.Sign <= 0))
            throw new ArgumentException("Every part of a receipt has kilograms.", nameof(kilograms));
        var total = Sum(kilograms);
        var exact = kilograms.Select(part => difference.Multiply(part).Divide(total)).ToArray();
        var largest = 0;
        for (var index = 1; index < kilograms.Count; index++)
            if (kilograms[index].CompareTo(kilograms[largest]) > 0) largest = index;
        var shares = exact.Select(share => ExactCostRatio.Of(share.Round(KurusScale))).ToArray();
        shares[largest] = ExactCostRatio.Of(0m);
        shares[largest] = difference.Subtract(Sum(shares));
        return shares.Where((share, index) => previousValue.Multiply(kilograms[index]).Divide(total).Add(share).Sign < 0).Any() ? exact : shares;
    }

    private static ExactCostRatio Sum(IEnumerable<ExactCostRatio> values) => values.Aggregate(ExactCostRatio.Of(0m), (sum, value) => sum.Add(value));
}
