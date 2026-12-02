namespace GoymenERP.Modules.Inventory.Domain.Quantities;

/// <summary>Immutable historical physical unit identity. Structural only: the runtime owner must verify actual Product/Settings.</summary>
public sealed record StockBaseUnitBindingV1
{
    public StockBaseUnitBindingV1(Guid companyId, Guid unitId, Guid profileId, long profileVersion, int scale)
    {
        if (companyId == Guid.Empty || unitId == Guid.Empty || profileId == Guid.Empty || profileVersion <= 0 || scale is < 0 or > 28)
            throw new ArgumentException("A complete physical base-unit identity and scale is required.");
        CompanyId = companyId; UnitId = unitId; ProfileId = profileId; ProfileVersion = profileVersion; Scale = scale;
    }
    public Guid CompanyId { get; }
    public Guid UnitId { get; }
    public Guid ProfileId { get; }
    public long ProfileVersion { get; }
    public int Scale { get; }
}

/// <summary>Exactly one physical carrier. A base quantity is never a kilogram value, even when numerically equal.</summary>
public sealed record StockPhysicalQuantityV1
{
    public const int MaximumStorageScale = 18;
    public const decimal MaximumStorageMagnitudeExclusive = 100000000000000000000m;
    private StockPhysicalQuantityV1(decimal value, StockBaseUnitBindingV1? binding) { Value = value; Binding = binding; }
    public decimal Value { get; }
    public StockBaseUnitBindingV1? Binding { get; }
    public bool IsKilogram => Binding is null;
    public Kilograms RequireKilograms() => IsKilogram ? Kilograms.Of(Value)
        : throw new InvalidOperationException("A base-unit stock quantity cannot enter a legacy kilogram consumer.");
    public static StockPhysicalQuantityV1 FromKilograms(Kilograms quantity) => new(quantity.Value, null);
    public static StockPhysicalQuantityV1 InBaseUnit(StockBaseUnitBindingV1 binding, decimal value)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (value < 0m || value >= MaximumStorageMagnitudeExclusive || decimal.Round(value, binding.Scale) != value
            || decimal.Round(value, MaximumStorageScale) != value)
            throw new ArgumentOutOfRangeException(nameof(value), "A physical quantity must retain its approved profile scale exactly.");
        return new(value, binding);
    }
}
