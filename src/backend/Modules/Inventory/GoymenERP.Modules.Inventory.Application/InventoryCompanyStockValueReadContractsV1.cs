namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// İP-08 / M1b: the CURRENT value of the server-resolved company's own stock, owned and computed by Inventory
/// (#1189 7871442056: prova-2 compares the current value; the dated value is January; #1189 7874504093: total = on hand +
/// held elsewhere at the recorded cost + in transit at the dispatch cost). Contract version 1 facts are pinned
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
    /// On hand: Σ over the company's own on-hand positions (owner and holder = the company, KLN-D84) of the owner-pool value,
    /// priced quantity × the pool's recorded average (<c>ExactAverageCostPool.Value</c>). Held elsewhere: the held quantity ×
    /// the unit cost the transfer dispatch that took it there stamped. In transit: the pending dispatched quantity × that
    /// dispatch line's stamped unit cost. Exact, never rounded (rounding to the ledger scale is the consumer's comparison rule).
    /// </summary>
    public const string Aggregation = "on-hand-pool-value+held-elsewhere-dispatch-stamp+in-transit-dispatch-stamp";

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

    /// <summary>
    /// The company's stock or cost state changed while it was being read (a movement, a pool, ledger, stamp or transfer
    /// version moved between the read's start and end marks), also on the one retry: no figure is given, never a total mixed
    /// from two moments. Reading again answers.
    /// </summary>
    ConcurrentChange = 3,
}

public enum InventoryCompanyStockValuationStatusV1
{
    Value = 1,
    Unavailable = 2,
}

/// <summary>Why one part of a currency's value cannot be told. Unknown is never a zero and never a partial sum.</summary>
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

    /// <summary>A position mixes kilogram and base-unit, or different base-unit, histories.</summary>
    public const string MixedUnitHistory = "mixed_unit_history";

    /// <summary>A position's own on-hand total is negative (an invariant breach, SAT-D318).</summary>
    public const string NegativeStock = InventoryAverageCostUnreadableCodesV1.NegativeStock;

    /// <summary>
    /// Goods the company owns but a counterparty holds have no known recorded cost: they did not arrive there through a
    /// transfer whose dispatch stamped a known cost in this currency (#1189 7874504093 (3)).
    /// </summary>
    public const string HeldElsewhereCostUnknown = "held_elsewhere_cost_unknown";

    /// <summary>A pending transfer line has no known dispatch cost stamp in this currency (#1189 7874504093 (4)).</summary>
    public const string TransitDispatchCostUnknown = "transit_dispatch_cost_unknown";

    /// <summary>
    /// Every code a part can carry: the ones above and a pool's own unreadable reason
    /// (<see cref="InventoryAverageCostUnreadableCodesV1.All"/>).
    /// </summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(
        new[] { UncostedStock, PoolWithoutStock, UnitMismatch, NotExact, MixedUnitHistory, NegativeStock,
            HeldElsewhereCostUnknown, TransitDispatchCostUnknown }.Concat(InventoryAverageCostUnreadableCodesV1.All),
        StringComparer.Ordinal);
}

/// <summary>The three parts of the company's stock value (#1189 7874504093): total = on hand + held elsewhere + in transit.</summary>
public enum InventoryCompanyStockValuePartV1
{
    /// <summary>Own goods the company itself holds, at their owner cost pools ("elde").</summary>
    OnHand = 1,

    /// <summary>Own goods a counterparty holds (subcontractor, consignment), at the recorded dispatch cost ("dışarıda").</summary>
    HeldElsewhere = 2,

    /// <summary>Own goods of a dispatched, not yet accepted transfer, at the dispatch cost stamp ("yolda").</summary>
    InTransit = 3,
}

/// <summary>One part's value in one currency: a known exact amount, or a code and the first place it was found.</summary>
public sealed record InventoryCompanyStockValueComponentV1
{
    private InventoryCompanyStockValueComponentV1(InventoryCompanyStockValuePartV1 part,
        InventoryCompanyStockValuationStatusV1 status, decimal? amount, string? code, Guid? locationId, Guid? productId,
        int positionCount)
    {
        Part = part;
        Status = status;
        Amount = amount;
        UnavailableCode = code;
        UnavailableLocationId = locationId;
        UnavailableProductId = productId;
        PositionCount = positionCount;
    }

    public InventoryCompanyStockValuePartV1 Part { get; }

    public InventoryCompanyStockValuationStatusV1 Status { get; }

    /// <summary>Only with a value: exact, non-negative, never rounded.</summary>
    public decimal? Amount { get; }

    public string? UnavailableCode { get; }

    public Guid? UnavailableLocationId { get; }

    public Guid? UnavailableProductId { get; }

    /// <summary>The positions (on hand, held elsewhere) or pending transfer lines (in transit) the part covers.</summary>
    public int PositionCount { get; }

    public static InventoryCompanyStockValueComponentV1 ForValue(InventoryCompanyStockValuePartV1 part, decimal amount,
        int positionCount)
    {
        RequirePart(part);
        if (amount < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "A stock value is never negative.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(positionCount);
        return new(part, InventoryCompanyStockValuationStatusV1.Value, amount, null, null, null, positionCount);
    }

    public static InventoryCompanyStockValueComponentV1 ForUnavailable(InventoryCompanyStockValuePartV1 part, string code,
        Guid? locationId, Guid? productId, int positionCount)
    {
        RequirePart(part);
        if (!InventoryCompanyStockValueUnavailableCodesV1.All.Contains(code))
        {
            throw new ArgumentOutOfRangeException(nameof(code), "Unknown unavailable code.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(positionCount);
        return new(part, InventoryCompanyStockValuationStatusV1.Unavailable, null, code, locationId, productId, positionCount);
    }

    private static void RequirePart(InventoryCompanyStockValuePartV1 part)
    {
        if (!Enum.IsDefined(part))
        {
            throw new ArgumentOutOfRangeException(nameof(part));
        }
    }
}

/// <summary>
/// One currency's current value of the company's own stock: <see cref="Amount"/> = on hand + held elsewhere + in transit,
/// known only when every part is known (otherwise Unavailable with the first unavailable part's code, in part order).
/// Currencies are parallel valuations of the SAME stock (Inventory keeps a pool and a stamp per cost currency): they are
/// never added or converted. <see cref="IsCompanyBaseCurrency"/> marks the company-base-currency valuation
/// (<see cref="InventoryCompanyWideAverageCostReadContractV1.CostCurrencyBasis"/>).
/// </summary>
public sealed record InventoryCompanyStockValuationV1
{
    private InventoryCompanyStockValuationV1(Guid currencyId, bool isCompanyBaseCurrency,
        IReadOnlyList<InventoryCompanyStockValueComponentV1> components)
    {
        CurrencyId = currencyId;
        IsCompanyBaseCurrency = isCompanyBaseCurrency;
        Components = components;
        var gap = components.FirstOrDefault(component => component.Status != InventoryCompanyStockValuationStatusV1.Value);
        Status = gap is null ? InventoryCompanyStockValuationStatusV1.Value : InventoryCompanyStockValuationStatusV1.Unavailable;
        Amount = gap is null ? components.Sum(component => component.Amount!.Value) : null;
        UnavailableCode = gap?.UnavailableCode;
        UnavailableLocationId = gap?.UnavailableLocationId;
        UnavailableProductId = gap?.UnavailableProductId;
    }

    public Guid CurrencyId { get; }

    public bool IsCompanyBaseCurrency { get; }

    public InventoryCompanyStockValuationStatusV1 Status { get; }

    /// <summary>Only with <see cref="InventoryCompanyStockValuationStatusV1.Value"/>: the exact sum of the three parts.</summary>
    public decimal? Amount { get; }

    public string? UnavailableCode { get; }

    public Guid? UnavailableLocationId { get; }

    public Guid? UnavailableProductId { get; }

    /// <summary>Exactly one component per part, in part order (on hand, held elsewhere, in transit).</summary>
    public IReadOnlyList<InventoryCompanyStockValueComponentV1> Components { get; }

    public InventoryCompanyStockValueComponentV1 Part(InventoryCompanyStockValuePartV1 part) =>
        Components.Single(component => component.Part == part);

    public static InventoryCompanyStockValuationV1 Of(Guid currencyId, bool isCompanyBaseCurrency,
        IEnumerable<InventoryCompanyStockValueComponentV1> components)
    {
        if (currencyId == Guid.Empty)
        {
            throw new ArgumentException("The currency is named.", nameof(currencyId));
        }

        ArgumentNullException.ThrowIfNull(components);
        var ordered = components.ToArray();
        if (ordered.Any(component => component is null)
            || !ordered.Select(component => component.Part).Order().SequenceEqual(Enum.GetValues<InventoryCompanyStockValuePartV1>()))
        {
            throw new ArgumentException("Exactly one component per part.", nameof(components));
        }

        return new(currencyId, isCompanyBaseCurrency, [.. ordered.OrderBy(component => component.Part)]);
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

    public static InventoryCompanyStockValueAnswerV1 ConcurrentChange(Guid companyId, DateTimeOffset readAtUtc)
    {
        if (companyId == Guid.Empty)
        {
            throw new ArgumentException("The company is named.", nameof(companyId));
        }

        return new(InventoryCompanyStockValueOutcomeV1.ConcurrentChange, companyId, readAtUtc.ToUniversalTime(), []);
    }
}

/// <summary>
/// Read port V1, owned and implemented by Inventory: the current value of the server-resolved company's own stock (on hand,
/// held elsewhere, in transit) per cost currency. Unlike the per-product average-cost ports it measures its own disclosure permission
/// (<see cref="InventoryCompanyStockValueReadContractV1.Permission"/>, company-wide) for the server's actor before and after
/// reading; the company is never a parameter. It reads only that company's rows, untracked, and writes nothing.
/// </summary>
public interface IInventoryCompanyStockValueReadPortV1
{
    Task<InventoryCompanyStockValueAnswerV1> ReadCurrentAsync(CancellationToken cancellationToken = default);
}
