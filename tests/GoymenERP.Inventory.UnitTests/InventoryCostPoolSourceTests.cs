using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>
/// Q-19 P1-1: the movement costing and the company stock value pick a kilogram position's cost row by one rule. An approved
/// opening cost lives on the ledger until the next costed movement writes the pool. Every identity and time is SENTETIK.
/// </summary>
public sealed class InventoryCostPoolSourceTests
{
    private static readonly DateTimeOffset PoolWrittenAt = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void An_opening_decision_newer_than_the_pool_makes_the_ledger_the_source()
    {
        var pool = new ExactCostPoolRow { UpdatedAtUtc = PoolWrittenAt };

        Assert.Equal(InventoryStore.CostPoolSource.Ledger,
            InventoryStore.CostPoolSourceOf(pool, hasLedger: true, PoolWrittenAt.AddMinutes(1)));
    }

    [Fact]
    public void A_pool_written_after_the_opening_decision_governs_again()
    {
        var pool = new ExactCostPoolRow { UpdatedAtUtc = PoolWrittenAt };

        Assert.Equal(InventoryStore.CostPoolSource.ExactPool,
            InventoryStore.CostPoolSourceOf(pool, hasLedger: true, PoolWrittenAt.AddMinutes(-1)));
        Assert.Equal(InventoryStore.CostPoolSource.ExactPool,
            InventoryStore.CostPoolSourceOf(pool, hasLedger: true, PoolWrittenAt));
        Assert.Equal(InventoryStore.CostPoolSource.ExactPool, InventoryStore.CostPoolSourceOf(pool, hasLedger: true, null));
    }

    [Fact]
    public void Without_a_pool_the_ledger_is_the_source_and_without_either_there_is_no_cost()
    {
        Assert.Equal(InventoryStore.CostPoolSource.Ledger, InventoryStore.CostPoolSourceOf(null, hasLedger: true, PoolWrittenAt));
        Assert.Equal(InventoryStore.CostPoolSource.Ledger, InventoryStore.CostPoolSourceOf(null, hasLedger: true, null));
        Assert.Equal(InventoryStore.CostPoolSource.None, InventoryStore.CostPoolSourceOf(null, hasLedger: false, PoolWrittenAt));
        Assert.Equal(InventoryStore.CostPoolSource.None,
            InventoryStore.CostPoolSourceOf(new ExactCostPoolRow { UpdatedAtUtc = PoolWrittenAt }, hasLedger: false,
                PoolWrittenAt.AddMinutes(1)));
    }
}
