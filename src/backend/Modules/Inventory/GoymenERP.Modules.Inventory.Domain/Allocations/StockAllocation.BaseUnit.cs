using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Modules.Inventory.Domain.Allocations;

public sealed partial class StockAllocation
{
    public static StockAllocation InBaseUnit(Guid id, StockPosition position, StockBaseUnitBindingV1 binding, decimal quantity) =>
        RestoreBaseUnit(id, position, binding, quantity, quantity, 1, StockAllocationStatus.Active);

    public static StockAllocation RestoreBaseUnit(Guid id, StockPosition position, StockBaseUnitBindingV1 binding,
        decimal allocated, decimal remaining, long version, StockAllocationStatus status) =>
        new(id, position, StockPhysicalQuantityV1.InBaseUnit(binding, allocated),
            StockPhysicalQuantityV1.InBaseUnit(binding, remaining), version, status, null, null);

    public void ConsumeBaseUnit(long expectedVersion, Guid labelId, StockPhysicalQuantityV1 quantity)
    {
        RequireBaseChange(expectedVersion, quantity);
        if (labelId != LabelId) throw new StockAllocationException(StockAllocationFailure.LabelMismatch);
        if (quantity.Value <= 0m || quantity.Value > PhysicalRemaining.Value)
            throw new StockAllocationException(StockAllocationFailure.Insufficient);
        var remaining = StockPhysicalQuantityV1.InBaseUnit(PhysicalRemaining.Binding!, PhysicalRemaining.Value - quantity.Value);
        var nextVersion = checked(Version + 1);
        PhysicalRemaining = remaining;
        Version = nextVersion;
        if (remaining.Value == 0m) Status = StockAllocationStatus.Consumed;
    }

    /// <summary>Preserves the already consumed quantity. The caller proves any increase against real unreserved stock and demand.</summary>
    public decimal ResizeBaseUnit(long expectedVersion, StockPhysicalQuantityV1 remaining)
    {
        RequireBaseChange(expectedVersion, remaining);
        if (remaining.Value <= 0m) throw new StockAllocationException(StockAllocationFailure.Insufficient);
        if (remaining.Value == PhysicalRemaining.Value) throw new StockAllocationException(StockAllocationFailure.Unchanged);
        var consumed = PhysicalAllocated.Value - PhysicalRemaining.Value;
        var allocated = StockPhysicalQuantityV1.InBaseUnit(PhysicalAllocated.Binding!, checked(consumed + remaining.Value));
        var difference = remaining.Value - PhysicalRemaining.Value;
        var nextVersion = checked(Version + 1);
        PhysicalAllocated = allocated;
        PhysicalRemaining = remaining;
        Version = nextVersion;
        return difference;
    }

    /// <summary>Releases the actual remaining base quantity without creating a stock movement.</summary>
    public StockPhysicalQuantityV1 ReleaseBaseUnit(long expectedVersion)
    {
        RequireBaseChange(expectedVersion, PhysicalRemaining);
        var released = PhysicalRemaining;
        var zero = StockPhysicalQuantityV1.InBaseUnit(PhysicalRemaining.Binding!, 0m);
        var nextVersion = checked(Version + 1);
        PhysicalRemaining = zero;
        Version = nextVersion;
        Status = StockAllocationStatus.Released;
        return released;
    }

    private void RequireBaseChange(long expectedVersion, StockPhysicalQuantityV1 quantity)
    {
        ArgumentNullException.ThrowIfNull(quantity);
        if (PhysicalAllocated.IsKilogram || quantity.IsKilogram || PhysicalAllocated.Binding != quantity.Binding)
            throw new ArgumentException("The allocation and quantity must carry the same immutable base-unit proof.");
        if (expectedVersion != Version) throw new StockAllocationException(StockAllocationFailure.VersionConflict);
        if (Status != StockAllocationStatus.Active) throw new StockAllocationException(StockAllocationFailure.StateConflict);
    }
}
