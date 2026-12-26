namespace GoymenERP.Modules.Inventory.Domain.Costing;

/// <summary>
/// One on-hand position of the company's own goods that the company itself holds (KLN-D84: consignment held for others and
/// the company's goods at a counterparty are not part of it), summed over its labels and blocks. <see cref="UnitKey"/> names
/// the physical quantity history: <see cref="CompanyStockValueCalculator.KilogramUnitKey"/> for kilogram stock, otherwise
/// the base-unit binding (unit, profile, profile version, scale) as the caller spells it. URT-D128: goods of one product at one
/// place are averaged per accounting class, so <see cref="CostClass"/> is part of the position (0 = nobody chose it).
/// </summary>
public sealed record CompanyStockValueStock(Guid LocationId, Guid ProductId, string UnitKey, decimal Quantity,
    int CostClass = 0);

/// <summary>
/// One currency's owner cost pool of a (location, product, cost class): the existing moving-average position Inventory already keeps
/// (status, the exact priced quantity and the 4-decimal average per stock unit, or the unreadable reason). Nothing here
/// derives a pool; the caller reads it as stored.
/// </summary>
public sealed record CompanyStockValuePool(
    Guid LocationId,
    Guid ProductId,
    Guid CurrencyId,
    string UnitKey,
    AverageCostStatus Status,
    ExactCostRatio? Quantity,
    decimal? AverageCost,
    AverageCostUnreadableReason? UnreadableReason,
    int CostClass = 0);

public enum CompanyStockValueStatus
{
    /// <summary>Every on-hand position has a known pool of this currency that covers exactly its stock.</summary>
    Known = 1,

    /// <summary>At least one position cannot be valued in this currency: no total is given (never a partial sum, never zero).</summary>
    Unreadable = 2,
}

public enum CompanyStockValueGap
{
    /// <summary>The pool exists but is unreadable; <see cref="CompanyStockValueResult.PoolReason"/> says why.</summary>
    PoolUnreadable = 1,

    /// <summary>Stock is on hand but no pool of this currency, or a known pool that covers another quantity (uncosted stock).</summary>
    UncostedStock = 2,

    /// <summary>A known pool carries a priced quantity where no own stock is on hand.</summary>
    PoolWithoutStock = 3,

    /// <summary>The pool's unit history is not the stock's (kilogram vs base unit, or another base-unit binding).</summary>
    UnitMismatch = 4,

    /// <summary>The exact total is not a terminating decimal within 28 places.</summary>
    NotExact = 5,
}

/// <summary>
/// One currency's current stock value. A known value carries <see cref="Value"/>; an unreadable one carries the gap and the
/// first (location, product) in id order where it was found, so the answer is deterministic.
/// </summary>
public sealed record CompanyStockValueResult(
    Guid CurrencyId,
    CompanyStockValueStatus Status,
    decimal? Value,
    CompanyStockValueGap? Gap,
    AverageCostUnreadableReason? PoolReason,
    Guid? LocationId,
    Guid? ProductId,
    int PositionCount);

/// <summary>
/// İP-08 / M1b: the value of the company's own on-hand stock
/// in one currency is the sum of each position's existing owner-pool value, <see cref="ExactAverageCostPool.Value"/> =
/// priced quantity × the pool's recorded average. No new valuation rule, rate, rounding or tolerance is introduced: the sum
/// is exact and only the final exact total is turned into a decimal (it is refused, not rounded, when that is not exact).
/// Currencies are separate valuations of the same stock and are never added or converted. Pure: no clock, storage,
/// company or role.
/// </summary>
public static class CompanyStockValueCalculator
{
    public const string KilogramUnitKey = "kg";

    public static IReadOnlyList<CompanyStockValueResult> Calculate(
        IEnumerable<CompanyStockValueStock> stock,
        IEnumerable<CompanyStockValuePool> pools,
        IEnumerable<Guid> currencies)
    {
        ArgumentNullException.ThrowIfNull(stock);
        ArgumentNullException.ThrowIfNull(pools);
        ArgumentNullException.ThrowIfNull(currencies);
        var positions = stock.ToArray();
        var allPools = pools.ToArray();
        var wanted = currencies.Distinct().Order().ToArray();
        if (positions.Any(position => position is null || position.LocationId == Guid.Empty || position.ProductId == Guid.Empty
                || string.IsNullOrEmpty(position.UnitKey) || position.Quantity <= 0m)
            || positions.Select(position => (position.LocationId, position.ProductId, position.CostClass)).Distinct().Count() != positions.Length)
        {
            throw new ArgumentException("Each on-hand position is named once with a positive quantity.", nameof(stock));
        }

        if (allPools.Any(pool => pool is null || pool.CurrencyId == Guid.Empty)
            || allPools.Select(pool => (pool.LocationId, pool.ProductId, pool.CostClass, pool.CurrencyId)).Distinct().Count() != allPools.Length)
        {
            throw new ArgumentException("A (location, product, cost class, currency) has one pool.", nameof(pools));
        }

        if (wanted.Any(currency => currency == Guid.Empty))
        {
            throw new ArgumentException("A currency is named.", nameof(currencies));
        }

        var ordered = positions.OrderBy(position => position.LocationId).ThenBy(position => position.ProductId)
            .ThenBy(position => position.CostClass).ToArray();
        var stocked = ordered.Select(position => (position.LocationId, position.ProductId, position.CostClass)).ToHashSet();
        return [.. wanted.Select(currency => Value(currency, ordered, stocked,
            allPools.Where(pool => pool.CurrencyId == currency).ToDictionary(pool => (pool.LocationId, pool.ProductId, pool.CostClass))))];
    }

    private static CompanyStockValueResult Value(
        Guid currency,
        IReadOnlyList<CompanyStockValueStock> positions,
        HashSet<(Guid LocationId, Guid ProductId, int CostClass)> stocked,
        Dictionary<(Guid LocationId, Guid ProductId, int CostClass), CompanyStockValuePool> pools)
    {
        var total = ExactCostRatio.Of(0m);
        foreach (var position in positions)
        {
            if (!pools.TryGetValue((position.LocationId, position.ProductId, position.CostClass), out var pool))
            {
                return Gap(currency, CompanyStockValueGap.UncostedStock, null, position.LocationId, position.ProductId, positions.Count);
            }

            if (pool.UnitKey != position.UnitKey)
            {
                return Gap(currency, CompanyStockValueGap.UnitMismatch, null, position.LocationId, position.ProductId, positions.Count);
            }

            if (pool.Status != AverageCostStatus.Known)
            {
                return Gap(currency, CompanyStockValueGap.PoolUnreadable, pool.UnreadableReason, position.LocationId,
                    position.ProductId, positions.Count);
            }

            if (pool.Quantity is not { } quantity || pool.AverageCost is not { } average || average < 0m
                || quantity.CompareTo(ExactCostRatio.Of(position.Quantity)) != 0)
            {
                return Gap(currency, CompanyStockValueGap.UncostedStock, null, position.LocationId, position.ProductId, positions.Count);
            }

            // The pool's own value (ExactAverageCostPool.Value): priced quantity × recorded average, exact.
            total = total.Add(quantity.Multiply(average));
        }

        foreach (var pool in pools.Values.OrderBy(pool => pool.LocationId).ThenBy(pool => pool.ProductId).ThenBy(pool => pool.CostClass))
        {
            if (!stocked.Contains((pool.LocationId, pool.ProductId, pool.CostClass)) && pool.Status == AverageCostStatus.Known
                && pool.Quantity is { Sign: not 0 })
            {
                return Gap(currency, CompanyStockValueGap.PoolWithoutStock, null, pool.LocationId, pool.ProductId, positions.Count);
            }
        }

        return total.TryToDecimal(out var value)
            ? new(currency, CompanyStockValueStatus.Known, value, null, null, null, null, positions.Count)
            : Gap(currency, CompanyStockValueGap.NotExact, null, null, null, positions.Count);
    }

    private static CompanyStockValueResult Gap(Guid currency, CompanyStockValueGap gap, AverageCostUnreadableReason? reason,
        Guid? location, Guid? product, int count) =>
        new(currency, CompanyStockValueStatus.Unreadable, null, gap, reason, location, product, count);
}
