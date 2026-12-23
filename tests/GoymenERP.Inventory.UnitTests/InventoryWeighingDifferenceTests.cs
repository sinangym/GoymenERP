using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>SAT-D322: the kilograms a definite shipment weighed above its label's stock.</summary>
public sealed class InventoryWeighingDifferenceTests
{
    private static readonly Guid Company = Guid.NewGuid();

    private static StockPosition Position(BlockState block = BlockState.Free) => new(Company,
        new StockOwner(StockPartyKind.Company, Company), new StockCustodian(StockPartyKind.Company, Company), Guid.NewGuid(),
        new MaterialLabel(Guid.NewGuid(), Company, "SYN-WEIGH", Guid.NewGuid(), Guid.NewGuid(), "v1"), block);

    private static StockMovement Movement(StockMovementKind kind, StockDirection direction, BlockState block = BlockState.Free,
        PieceCount? pieces = null) => new(Guid.NewGuid(), Company, kind, DateTimeOffset.UnixEpoch,
            new StockSourceReference(StockMovementSourceKinds.WeighingDifference, Guid.NewGuid(), Guid.NewGuid()),
            [new StockMovementLine(Position(block), direction, Kilograms.Positive(40m), pieces)]);

    [Fact]
    public void The_entry_only_adds_and_its_reversal_only_removes_free_kilograms_without_pieces()
    {
        Assert.Single(Movement(StockMovementKind.WeighingDifferenceEntry, StockDirection.In, pieces: PieceCount.Zero).Lines);
        Assert.Single(Movement(StockMovementKind.WeighingDifferenceEntryReversal, StockDirection.Out).Lines);
        Assert.Throws<InventoryRuleException>(() => Movement(StockMovementKind.WeighingDifferenceEntry, StockDirection.Out));
        Assert.Throws<InventoryRuleException>(() => Movement(StockMovementKind.WeighingDifferenceEntryReversal, StockDirection.In));
        Assert.Throws<InventoryRuleException>(() =>
            Movement(StockMovementKind.WeighingDifferenceEntry, StockDirection.In, BlockState.Blocked));
        Assert.Throws<InventoryRuleException>(() =>
            Movement(StockMovementKind.WeighingDifferenceEntry, StockDirection.In, pieces: PieceCount.Of(1)));
    }

    [Fact]
    public void An_allocation_is_raised_to_the_scale_weight_consumed_and_given_back_without_the_raise()
    {
        var allocation = StockAllocation.Restore(Guid.NewGuid(), Position(), Kilograms.Positive(12_000m), Kilograms.Of(12_000m), 1,
            StockAllocationStatus.Active, PieceCount.Of(40), PieceCount.Of(40));
        var weighed = Kilograms.Positive(12_040m);
        Assert.False(allocation.RaiseToWeighed(2, allocation.LabelId, weighed, PieceCount.Of(40)));
        Assert.False(allocation.RaiseToWeighed(1, Guid.NewGuid(), weighed, PieceCount.Of(40)));
        Assert.False(allocation.RaiseToWeighed(1, allocation.LabelId, weighed, PieceCount.Of(39)));
        Assert.False(allocation.RaiseToWeighed(1, allocation.LabelId, Kilograms.Positive(12_000m), PieceCount.Of(40)));

        Assert.True(allocation.RaiseToWeighed(1, allocation.LabelId, weighed, PieceCount.Of(40)));
        allocation.Consume(1, allocation.LabelId, weighed, PieceCount.Of(40));
        Assert.Equal((12_040m, 0m, StockAllocationStatus.Consumed),
            (allocation.Allocated.Value, allocation.Remaining.Value, allocation.Status));

        allocation.RestoreShipped(weighed, PieceCount.Of(40));
        allocation.LowerRaised(Kilograms.Positive(40m));
        Assert.Equal((12_000m, 12_000m, 40, 3L),
            (allocation.Allocated.Value, allocation.Remaining.Value, allocation.RemainingPieces!.Value.Value, allocation.Version));
    }

    [Theory]
    [InlineData("0.005", "0.005")]
    [InlineData("0.0999", "0.0999")]
    [InlineData("0", null)]
    [InlineData("0.1", null)]
    [InlineData("0.5", null)]
    [InlineData("1", null)]
    [InlineData(null, null)]
    [InlineData("", "refused")]
    [InlineData("-0.005", "refused")]
    [InlineData("0,005", "refused")]
    [InlineData("5e-3", "refused")]
    public void The_limit_is_a_plausible_fraction_and_a_percentage_sent_by_mistake_counts_as_none(string? text, string? expected)
    {
        var request = new InventoryDefiniteShipmentRequestV1(Company, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "1", Guid.NewGuid(), "1", Guid.NewGuid(), "12040", DateTimeOffset.UnixEpoch, 40, text);
        if (expected == "refused")
        {
            Assert.Equal(InventoryDefiniteShipmentCodesV1.InvalidRequest, Assert.Throws<InventoryDefiniteShipmentException>(() =>
                InventoryDefiniteShipmentContractV1.WeighingDifferenceLimit(request)).Code);
            return;
        }

        Assert.Equal(expected is null ? null : decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            InventoryDefiniteShipmentContractV1.WeighingDifferenceLimit(request));
    }

    [Fact]
    public void The_migration_widens_the_movement_kind_to_20_and_its_Down_refuses_first()
    {
        var migration = new AddWeighingDifferenceMovementKinds();

        Assert.Equal((19, 20), ((int)StockMovementKind.WeighingDifferenceEntry, (int)StockMovementKind.WeighingDifferenceEntryReversal));
        Assert.Contains("THROW 52662", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Equal("[Kind] BETWEEN 1 AND 20", Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>()).Sql);
        Assert.Equal("[Kind] BETWEEN 1 AND 18", Assert.IsType<AddCheckConstraintOperation>(migration.DownOperations[^1]).Sql);
    }
}
