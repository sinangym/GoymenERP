using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Domain.Costing;

/// <summary>Private priced share of one physical position. Exact shares can be non-terminating;
/// only the existing final 4dp average is rounded. A structural binding is not runtime owner approval.</summary>
public sealed record ExactAverageCostPool
{
    private ExactCostRatio quantity;
    private decimal average;
    public ExactAverageCostPool(ExactCostRatio QuantityKg, decimal AverageCostPerKg)
    { quantity = QuantityKg; average = AverageCostPerKg; }
    private ExactAverageCostPool(ExactCostRatio quantity, decimal average, AverageCostBaseUnitBindingV1 binding)
    { this.quantity = quantity; this.average = average; BaseUnitBinding = binding; }
    // The original positional constructor, properties, deconstruction and legacy JSON surface remain kilogram-only.
    public ExactCostRatio QuantityKg
    {
        get { RequireLegacy(); return quantity; }
        init { RequireLegacy(); quantity = value; }
    }
    public decimal AverageCostPerKg
    {
        get { RequireLegacy(); return average; }
        init { RequireLegacy(); average = value; }
    }
    [JsonIgnore] public AverageCostBaseUnitBindingV1? BaseUnitBinding { get; }
    [JsonIgnore] public ExactCostRatio QuantityInBaseUnit => quantity;
    [JsonIgnore] public decimal AverageCostPerBaseUnit => average;
    public ExactCostRatio Value => quantity.Multiply(average);
    public void Deconstruct(out ExactCostRatio QuantityKg, out decimal AverageCostPerKg)
    { RequireLegacy(); QuantityKg = quantity; AverageCostPerKg = average; }

    public static ExactAverageCostPool InBaseUnit(AverageCostBaseUnitBindingV1 binding, ExactCostRatio quantity, decimal average)
    {
        ArgumentNullException.ThrowIfNull(binding); ArgumentNullException.ThrowIfNull(quantity);
        if (quantity.Sign < 0) throw new ArgumentOutOfRangeException(nameof(quantity));
        _ = AverageCostPosition.Known(0m, average); // Reuse the current non-negative/internal-cost precision rule.
        // A costed material SHARE can be rational even when the physical base unit has scale zero.
        return new(quantity, average, binding);
    }
    public ExactAverageCostPool Add(ExactCostRatio quantity, ExactCostRatio value)
    { RequireLegacy(); return AddCore(quantity, value); }
    public ExactAverageCostPool Remove(ExactCostRatio quantity, ExactCostRatio? actualValue = null)
    { RequireLegacy(); return RemoveCore(quantity, actualValue); }
    public ExactAverageCostPool AddInBaseUnit(AverageCostBaseUnitBindingV1 binding, ExactCostRatio quantity, ExactCostRatio value)
    { ArgumentNullException.ThrowIfNull(binding); binding.RequireSame(BaseUnitBinding); return AddCore(quantity, value); }
    public ExactAverageCostPool RemoveInBaseUnit(AverageCostBaseUnitBindingV1 binding, ExactCostRatio quantity, ExactCostRatio? actualValue = null)
    { ArgumentNullException.ThrowIfNull(binding); binding.RequireSame(BaseUnitBinding); return RemoveCore(quantity, actualValue); }
    private ExactAverageCostPool AddCore(ExactCostRatio added, ExactCostRatio value)
    {
        if (added.Sign < 0 || value.Sign < 0 || quantity.Sign < 0) throw new ArgumentOutOfRangeException(nameof(quantity));
        var after = quantity.Add(added);
        return after.Sign == 0 ? this : Next(after, Value.Add(value).Divide(after).Round(AverageCostPrecision.InternalScale));
    }
    private ExactAverageCostPool RemoveCore(ExactCostRatio removed, ExactCostRatio? actualValue)
    {
        if (removed.Sign < 0 || removed.CompareTo(quantity) > 0) throw new ArgumentOutOfRangeException(nameof(quantity));
        var after = quantity.Subtract(removed);
        if (actualValue is null) return Next(after, average); // An ordinary issue keeps the recorded average.
        var value = Value.Subtract(actualValue);
        if (value.Sign < 0 || after.Sign == 0 && value.Sign != 0)
            throw new InvalidOperationException("The original cost effect does not reconcile with the priced pool.");
        return after.Sign == 0 ? Next(after, average)
            : Next(after, value.Divide(after).Round(AverageCostPrecision.InternalScale));
    }
    private ExactAverageCostPool Next(ExactCostRatio nextQuantity, decimal nextAverage) => BaseUnitBinding is { } binding
        ? new(nextQuantity, nextAverage, binding) : new(nextQuantity, nextAverage);
    private void RequireLegacy()
    {
        if (BaseUnitBinding is not null) throw new InvalidOperationException("A bound base-unit pool cannot enter a legacy kilogram path.");
    }
}
