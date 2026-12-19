namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// İP-08 / M1b: the CURRENT value of the server-resolved company's own on-hand stock, owned and computed by Inventory
/// (#1189 7871442056: prova-2 compares the current value; the dated value is January). Contract version 1 facts are pinned
/// by <c>InventoryCompanyStockValueReadContractTests</c>.
/// </summary>
public static class InventoryCompanyStockValueReadContractV1
{
    public const int Version = 1;

    /// <summary>The figure is the value at the read moment (<see cref="InventoryCompanyStockValueAnswerV1.ReadAtUtc"/>), never a dated one.</summary>
    public const string ValuationBasis = "current";

    /// <summary>The existing moving-average purchase cost pools (SAT-D262, SAT-D263), as the average-cost reads.</summary>
    public const string CostBasis = InventoryAverageCostReadContractV1.CostBasis;

    /// <summary>
    /// Σ over the company's own on-hand positions (owner and holder = the company, KLN-D84) of the position's owner-pool value:
    /// priced quantity × the pool's recorded average (<c>ExactAverageCostPool.Value</c>), exact, never rounded.
    /// </summary>
    public const string Aggregation = "own-on-hand-positions-owner-pool-value";

    /// <summary>
    /// The disclosure permission Inventory measures itself (AI-D45 "maliyet görme izni"): company-wide
    /// <c>inventory.average-cost.read</c>. No other name confers it.
    /// </summary>
    public const string Permission = "inventory.average-cost.read";
}

public enum InventoryCompanyStockValueOutcomeV1
{
    Found = 1,

    /// <summary>No resolved company or actor, or the actor lacks the company-wide <see cref="InventoryCompanyStockValueReadContractV1.Permission"/>.</summary>
    Denied = 2,
}

public enum InventoryCompanyStockValuationStatusV1
{
    Value = 1,
    Unavailable = 2,
}

/// <summary>Why one currency's value cannot be told. Unknown is never a zero and never a partial sum.</summary>
public static class InventoryCompanyStockValueUnavailableCodesV1
{
    /// <summary>Stock is on hand without a known pool of the currency that covers exactly that stock.</summary>
    public const string UncostedStock = InventoryAverageCostUnreadableCodesV1.LedgerStockMismatch;

    /// <summary>A known pool prices a quantity where no own stock is on hand.</summary>
    public const string PoolWithoutStock = "cost_pool_without_stock";

    /// <summary>The pool and the stock have different unit histories (kilogram vs base unit, another binding).</summary>
    public const string UnitMismatch = "cost_pool_unit_mismatch";

    /// <summary>The exact total is not a terminating decimal (no rounding is chosen here).</summary>
    public const string NotExact = "stock_value_not_exact";

    /// <summary>The company's own goods are held by a counterparty (subcontractor, consignment out): no owner pool prices them.</summary>
    public const string OwnedStockHeldElsewhere = "owned_stock_held_elsewhere";

    /// <summary>A transfer is dispatched and not fully accepted: its goods are in no on-hand position.</summary>
    public const string StockInTransit = "stock_in_transit";

    /// <summary>A position mixes kilogram and base-unit, or different base-unit, histories.</summary>
    public const string MixedUnitHistory = "mixed_unit_history";

    /// <summary>A position's own on-hand total is negative (an invariant breach, SAT-D318).</summary>
    public const string NegativeStock = InventoryAverageCostUnreadableCodesV1.NegativeStock;

    /// <summary>
    /// Every code a valuation can carry: the ones above and a pool's own unreadable reason
    /// (<see cref="InventoryAverageCostUnreadableCodesV1.All"/>).
    /// </summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(
        new[] { UncostedStock, PoolWithoutStock, UnitMismatch, NotExact, OwnedStockHeldElsewhere, StockInTransit,
            MixedUnitHistory, NegativeStock }.Concat(InventoryAverageCostUnreadableCodesV1.All), StringComparer.Ordinal);
}

/// <summary>
/// One currency's current value of the whole own on-hand stock. Currencies are parallel valuations of the SAME stock
/// (Inventory keeps a pool per cost currency): they are never added or converted. <see cref="IsCompanyBaseCurrency"/>
/// marks the company-base-currency valuation (<see cref="InventoryCompanyWideAverageCostReadContractV1.CostCurrencyBasis"/>).
/// </summary>
public sealed record InventoryCompanyStockValuationV1
{
    private InventoryCompanyStockValuationV1(Guid currencyId, bool isCompanyBaseCurrency,
        InventoryCompanyStockValuationStatusV1 status, decimal? amount, string? unavailableCode, Guid? locationId,
        Guid? productId, int positionCount)
    {
        CurrencyId = currencyId;
        IsCompanyBaseCurrency = isCompanyBaseCurrency;
        Status = status;
        Amount = amount;
        UnavailableCode = unavailableCode;
        UnavailableLocationId = locationId;
        UnavailableProductId = productId;
        PositionCount = positionCount;
    }

    public Guid CurrencyId { get; }

    public bool IsCompanyBaseCurrency { get; }

    public InventoryCompanyStockValuationStatusV1 Status { get; }

    /// <summary>Only with <see cref="InventoryCompanyStockValuationStatusV1.Value"/>: exact, non-negative.</summary>
    public decimal? Amount { get; }

    /// <summary>Only with <see cref="InventoryCompanyStockValuationStatusV1.Unavailable"/>: one of <see cref="InventoryCompanyStockValueUnavailableCodesV1.All"/>.</summary>
    public string? UnavailableCode { get; }

    public Guid? UnavailableLocationId { get; }

    public Guid? UnavailableProductId { get; }

    /// <summary>The own on-hand positions the valuation covers (0 when no stock is on hand).</summary>
    public int PositionCount { get; }

    public static InventoryCompanyStockValuationV1 ForValue(Guid currencyId, bool isCompanyBaseCurrency, decimal amount,
        int positionCount)
    {
        RequireCurrency(currencyId);
        if (amount < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "A stock value is never negative.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(positionCount);
        return new(currencyId, isCompanyBaseCurrency, InventoryCompanyStockValuationStatusV1.Value, amount, null, null, null,
            positionCount);
    }

    public static InventoryCompanyStockValuationV1 ForUnavailable(Guid currencyId, bool isCompanyBaseCurrency, string code,
        Guid? locationId, Guid? productId, int positionCount)
    {
        RequireCurrency(currencyId);
        if (!InventoryCompanyStockValueUnavailableCodesV1.All.Contains(code))
        {
            throw new ArgumentOutOfRangeException(nameof(code), "Unknown unavailable code.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(positionCount);
        return new(currencyId, isCompanyBaseCurrency, InventoryCompanyStockValuationStatusV1.Unavailable, null, code,
            locationId, productId, positionCount);
    }

    private static void RequireCurrency(Guid currencyId)
    {
        if (currencyId == Guid.Empty)
        {
            throw new ArgumentException("The currency is named.", nameof(currencyId));
        }
    }
}

/// <summary>
/// The owner answer. Found carries one valuation per cost currency (ordered by currency id; the company base currency is
/// always present) and the server read moment; Denied carries neither.
/// </summary>
public sealed record InventoryCompanyStockValueAnswerV1
{
    private InventoryCompanyStockValueAnswerV1(InventoryCompanyStockValueOutcomeV1 outcome, Guid companyId,
        DateTimeOffset? readAtUtc, IReadOnlyList<InventoryCompanyStockValuationV1> valuations)
    {
        Outcome = outcome;
        CompanyId = companyId;
        ReadAtUtc = readAtUtc;
        Valuations = valuations;
    }

    public int ContractVersion => InventoryCompanyStockValueReadContractV1.Version;

    public string ValuationBasis => InventoryCompanyStockValueReadContractV1.ValuationBasis;

    public InventoryCompanyStockValueOutcomeV1 Outcome { get; }

    public Guid CompanyId { get; }

    public DateTimeOffset? ReadAtUtc { get; }

    public IReadOnlyList<InventoryCompanyStockValuationV1> Valuations { get; }

    public static InventoryCompanyStockValueAnswerV1 Found(Guid companyId, DateTimeOffset readAtUtc,
        IEnumerable<InventoryCompanyStockValuationV1> valuations)
    {
        if (companyId == Guid.Empty)
        {
            throw new ArgumentException("The company is named.", nameof(companyId));
        }

        if (readAtUtc.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("The read moment is UTC.", nameof(readAtUtc));
        }

        ArgumentNullException.ThrowIfNull(valuations);
        var ordered = valuations.ToArray();
        if (ordered.Any(valuation => valuation is null)
            || ordered.Select(valuation => valuation.CurrencyId).Distinct().Count() != ordered.Length
            || ordered.Count(valuation => valuation.IsCompanyBaseCurrency) != 1)
        {
            throw new ArgumentException("One valuation per currency, exactly one in the company base currency.", nameof(valuations));
        }

        return new(InventoryCompanyStockValueOutcomeV1.Found, companyId, readAtUtc,
            [.. ordered.OrderBy(valuation => valuation.CurrencyId)]);
    }

    public static InventoryCompanyStockValueAnswerV1 Denied() =>
        new(InventoryCompanyStockValueOutcomeV1.Denied, Guid.Empty, null, []);
}

/// <summary>
/// Read port V1, owned and implemented by Inventory: the current value of the server-resolved company's own on-hand stock
/// per cost currency. Unlike the per-product average-cost ports it measures its own disclosure permission
/// (<see cref="InventoryCompanyStockValueReadContractV1.Permission"/>, company-wide) for the server's actor before and after
/// reading; the company is never a parameter. It reads only that company's rows, untracked, and writes nothing.
/// </summary>
public interface IInventoryCompanyStockValueReadPortV1
{
    Task<InventoryCompanyStockValueAnswerV1> ReadCurrentAsync(CancellationToken cancellationToken = default);
}
