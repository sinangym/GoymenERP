using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using static GoymenERP.Inventory.UnitTests.InventoryFixture;

namespace GoymenERP.Inventory.UnitTests;

public sealed class StockBaseUnitLedgerTests
{
    private static StockBaseUnitBindingV1 Binding(int scale = 2) => new(CompanyA, Guid.NewGuid(), Guid.NewGuid(), 1, scale);

    [Fact]
    public void Receipt_issue_and_replay_use_the_same_ledger_without_a_kilogram_value()
    {
        var binding = Binding(); var position = Position(); var ledger = new StockLedger();
        var receipt = Movement(StockMovementKind.Receipt, StockMovementLine.InBaseUnit(position, StockDirection.In, binding, 12.25m));
        ledger.Apply(receipt); Assert.Throws<InventoryRuleException>(() => ledger.Apply(receipt));
        ledger.Apply(Movement(StockMovementKind.Issue, StockMovementLine.InBaseUnit(position, StockDirection.Out, binding, 2.25m)));
        Assert.Equal(10m, ledger.PhysicalQuantityAt(position, binding).Value);
        var balance = Assert.Single(ledger.Balances);
        Assert.Equal(binding, balance.PhysicalQuantity.Binding);
        Assert.Throws<InvalidOperationException>(() => balance.Quantity);
        Assert.Throws<InvalidOperationException>(() => ledger.QuantityAt(position));
        Assert.Throws<InvalidOperationException>(() => receipt.Lines[0].Quantity);
        Assert.Equal(2, ledger.AppliedMovements.Count);
        Assert.Empty(StockLedger.ReconcilePhysical(ledger.Balances, ledger.AppliedMovements));
        Assert.Throws<InvalidOperationException>(() => StockLedger.Reconcile(ledger.Balances, ledger.AppliedMovements));
        var discrepancy = Assert.Single(StockLedger.ReconcilePhysical([], ledger.AppliedMovements));
        Assert.Equal(binding, discrepancy.Binding);
        Assert.Equal(10m, discrepancy.FromMovements);
    }

    [Fact]
    public void Negative_physical_stock_is_refused_without_changing_the_balance()
    {
        var binding = Binding(); var position = Position();
        var ledger = StockLedger.FromStoredBalances([StockBalance.InBaseUnit(position, binding, 2m)]);
        Assert.Throws<InventoryRuleException>(() => ledger.Apply(Movement(StockMovementKind.Issue,
            StockMovementLine.InBaseUnit(position, StockDirection.Out, binding, 3m))));
        Assert.Equal(2m, ledger.PhysicalQuantityAt(position, binding).Value);
        Assert.Empty(ledger.AppliedMovements);
    }

    [Fact]
    public void Empty_balance_retains_immutable_profile_and_cannot_be_reinterpreted_as_kg()
    {
        var binding = Binding(); var position = Position();
        var ledger = StockLedger.FromStoredBalances([StockBalance.InBaseUnit(position, binding, 0m)]);
        Assert.Throws<InvalidOperationException>(() => ledger.Apply(Receipt(position, 1m)));
        Assert.Equal(0m, ledger.PhysicalQuantityAt(position, binding).Value);
    }

    [Fact]
    public void A_changed_unit_profile_cannot_rebind_a_stored_label()
    {
        var binding = Binding(); var position = Position();
        var ledger = StockLedger.FromStoredBalances([StockBalance.InBaseUnit(position, binding, 1m)]);
        var changed = new StockBaseUnitBindingV1(binding.CompanyId, binding.UnitId, binding.ProfileId, 2, binding.Scale);
        Assert.Throws<InvalidOperationException>(() => ledger.Apply(Movement(StockMovementKind.Return,
            StockMovementLine.InBaseUnit(position, StockDirection.In, changed, 1m))));
        Assert.Equal(1m, ledger.PhysicalQuantityAt(position, binding).Value);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1.001)]
    public void Quantity_is_not_rounded_to_the_approved_scale(decimal value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => StockPhysicalQuantityV1.InBaseUnit(Binding(), value));

    [Fact]
    public void Profile_28_is_retained_but_a_quantity_exceeding_physical_storage_precision_is_refused()
    {
        var binding = Binding(28);
        Assert.Equal(28, binding.Scale);
        Assert.Throws<ArgumentOutOfRangeException>(() => StockPhysicalQuantityV1.InBaseUnit(binding, 0.0000000000000000001m));
        Assert.Equal(0.000000000000000001m, StockPhysicalQuantityV1.InBaseUnit(binding, 0.000000000000000001m).Value);
        Assert.Throws<ArgumentException>(() => Binding(29));
    }

    [Fact]
    public void Base_unit_identity_participates_in_movement_idempotency_hash()
    {
        var binding = Binding(); var position = Position();
        var first = Movement(StockMovementKind.Receipt, StockMovementLine.InBaseUnit(position, StockDirection.In, binding, 2m));
        var changed = new StockBaseUnitBindingV1(binding.CompanyId, Guid.NewGuid(), binding.ProfileId, 1, binding.Scale);
        var second = new StockMovement(first.Id, first.CompanyId, first.Kind, first.OccurredAtUtc, first.Source,
            [StockMovementLine.InBaseUnit(position, StockDirection.In, changed, 2m)]);
        Assert.NotEqual(InventoryStore.PayloadHash(first), InventoryStore.PayloadHash(second));
    }
}
