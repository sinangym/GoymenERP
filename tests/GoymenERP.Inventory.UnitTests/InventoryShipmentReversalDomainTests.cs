using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Inventory.UnitTests;

public sealed class InventoryShipmentReversalDomainTests
{
    private static StockAllocation Allocation(decimal remaining, StockAllocationStatus status)
    {
        var company = Guid.NewGuid();
        var label = new MaterialLabel(Guid.NewGuid(), company, "SYN-REV", Guid.NewGuid(), Guid.NewGuid(), "v1");
        var position = new StockPosition(company, new StockOwner(StockPartyKind.Company, company),
            new StockCustodian(StockPartyKind.Company, company), Guid.NewGuid(), label, BlockState.Free);
        return StockAllocation.Restore(Guid.NewGuid(), position, Kilograms.Positive(10m), Kilograms.Of(remaining), 3, status);
    }

    [Fact]
    public void A_consumed_allocation_takes_back_at_most_what_was_consumed_and_a_released_one_nothing()
    {
        var allocation = Allocation(0m, StockAllocationStatus.Consumed);

        allocation.RestoreShipped(Kilograms.Positive(4m));

        Assert.Equal((4m, StockAllocationStatus.Active, 4L), (allocation.Remaining.Value, allocation.Status, allocation.Version));
        Assert.Equal(StockAllocationFailure.Insufficient,
            Assert.Throws<StockAllocationException>(() => allocation.RestoreShipped(Kilograms.Positive(7m))).Failure);
        Assert.Equal(StockAllocationFailure.StateConflict, Assert.Throws<StockAllocationException>(() =>
            Allocation(0m, StockAllocationStatus.Released).RestoreShipped(Kilograms.Positive(1m))).Failure);
    }

    [Fact]
    public void The_migration_widens_the_movement_kind_to_17_and_its_Down_refuses_first()
    {
        var migration = new AddDefiniteShipmentReversalMovementKind();

        Assert.Equal(17, (int)StockMovementKind.DefiniteShipmentReversal);
        Assert.Contains("THROW 52631", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Equal("[Kind] BETWEEN 1 AND 17",
            Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>()).Sql);
        Assert.Equal("[Kind] BETWEEN 1 AND 16",
            Assert.IsType<AddCheckConstraintOperation>(migration.DownOperations[^1]).Sql);
    }
}
