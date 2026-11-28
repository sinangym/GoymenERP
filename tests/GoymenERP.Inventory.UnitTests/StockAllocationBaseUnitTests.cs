using System.Text.Json;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Inventory.UnitTests;

public sealed class StockAllocationBaseUnitTests
{
    private static readonly Guid Company = Guid.Parse("89000000-0000-0000-0000-000000000001");
    private static readonly Guid Label = Guid.Parse("89000000-0000-0000-0000-000000000003");
    private static readonly StockBaseUnitBindingV1 Binding = new(Company, Guid.NewGuid(), Guid.NewGuid(), 2, 2);
    private static StockPosition Position() => new(Company, new(StockPartyKind.Company, Company),
        new(StockPartyKind.Company, Company), Guid.NewGuid(), new MaterialLabel(Label, Company, "BASE-ALLOCATION", Guid.NewGuid(), Guid.NewGuid(), "1"), BlockState.Free);
    private static StockPhysicalQuantityV1 Quantity(decimal value) => StockPhysicalQuantityV1.InBaseUnit(Binding, value);

    [Fact]
    public void Base_consumption_resize_and_release_preserve_the_same_quantity_and_version_lifecycle()
    {
        var allocation = StockAllocation.InBaseUnit(Guid.NewGuid(), Position(), Binding, 3m);
        allocation.ConsumeBaseUnit(1, Label, Quantity(1m));
        Assert.Equal(2m, allocation.PhysicalRemaining.Value);
        Assert.Equal(1m, allocation.ResizeBaseUnit(2, Quantity(3m)));
        Assert.Equal(4m, allocation.PhysicalAllocated.Value); // The consumed one is retained.
        Assert.Equal(3m, allocation.ReleaseBaseUnit(3).Value);
        Assert.Equal(0m, allocation.PhysicalRemaining.Value);
        Assert.Equal(StockAllocationStatus.Released, allocation.Status);
        Assert.Equal(4, allocation.Version);
    }

    [Fact]
    public void Base_quantity_never_enters_the_existing_kilogram_carrier_or_mutator()
    {
        var allocation = StockAllocation.InBaseUnit(Guid.NewGuid(), Position(), Binding, 3m);
        Assert.Throws<InvalidOperationException>(() => allocation.Allocated);
        Assert.Throws<InvalidOperationException>(() => allocation.Remaining);
        Assert.Throws<InvalidOperationException>(() => allocation.Consume(1, Label, Kilograms.Positive(1m)));
        Assert.Equal(3m, allocation.PhysicalRemaining.Value);
        Assert.Equal(1, allocation.Version);
    }

    [Fact]
    public void Base_change_refuses_foreign_binding_stale_version_and_label_without_a_partial_effect()
    {
        var allocation = StockAllocation.InBaseUnit(Guid.NewGuid(), Position(), Binding, 3m);
        var foreign = new StockBaseUnitBindingV1(Company, Guid.NewGuid(), Binding.ProfileId, Binding.ProfileVersion, Binding.Scale);
        Assert.Throws<ArgumentException>(() => allocation.ConsumeBaseUnit(1, Label, StockPhysicalQuantityV1.InBaseUnit(foreign, 1m)));
        Assert.Equal(StockAllocationFailure.VersionConflict, Assert.Throws<StockAllocationException>(() => allocation.ConsumeBaseUnit(2, Label, Quantity(1m))).Failure);
        Assert.Equal(StockAllocationFailure.LabelMismatch, Assert.Throws<StockAllocationException>(() => allocation.ConsumeBaseUnit(1, Guid.NewGuid(), Quantity(1m))).Failure);
        Assert.Equal(3m, allocation.PhysicalRemaining.Value);
        Assert.Equal(1, allocation.Version);
    }

    [Fact]
    public void Restore_refuses_cross_company_unit_proof_and_inconsistent_lifecycle()
    {
        var foreign = new StockBaseUnitBindingV1(Guid.NewGuid(), Binding.UnitId, Binding.ProfileId, Binding.ProfileVersion, Binding.Scale);
        Assert.Throws<ArgumentException>(() => StockAllocation.InBaseUnit(Guid.NewGuid(), Position(), foreign, 1m));
        Assert.Throws<ArgumentException>(() => StockAllocation.RestoreBaseUnit(Guid.NewGuid(), Position(), Binding, 3m, 1m, 1, StockAllocationStatus.Released));
    }

    [Fact]
    public void Legacy_serialization_does_not_expose_new_physical_carriers()
    {
        var allocation = StockAllocation.Create(Guid.NewGuid(), Position(), Kilograms.Positive(3m));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(allocation));
        Assert.False(json.RootElement.TryGetProperty("PhysicalAllocated", out _));
        Assert.False(json.RootElement.TryGetProperty("PhysicalRemaining", out _));
        Assert.True(json.RootElement.TryGetProperty("Allocated", out _));
    }
}
