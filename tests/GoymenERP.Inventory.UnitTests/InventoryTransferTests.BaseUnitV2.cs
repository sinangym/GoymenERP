using System.Text.Json;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
namespace GoymenERP.Inventory.UnitTests;
public sealed partial class InventoryTransferTests
{
    [Fact]
    public void Same_transfer_aggregate_moves_frozen_base_quantity_through_dispatch_and_whole_line_acceptance_without_kilograms()
    {
        var (plan, buckets, binding) = BaseTransferLine(); var transfer = Transfer(plan); var ledger = StockLedger.FromStoredBalances(buckets);
        var dispatch = transfer.Dispatch(1, At.AddHours(1), Document("outgoing"), [new(plan.LineId, 7, buckets)]);
        var line = Assert.Single(dispatch.Lines); Assert.Equal(3m, line.PhysicalActualQuantity.Value); Assert.Equal(binding, line.PhysicalActualQuantity.Binding);
        Assert.Throws<InvalidOperationException>(() => line.ActualQuantity); Assert.Throws<InvalidOperationException>(() => transfer.Lines[0].PlannedQuantity);
        ledger.Apply(dispatch.Movement(Guid.NewGuid(), Company));
        Assert.All(buckets, bucket => Assert.Equal(0m, ledger.PhysicalQuantityAt(bucket.Position, binding).Value));
        var accept = transfer.AcceptLine(2, plan.LineId, At.AddHours(2), Document("incoming"));
        var movement = accept.Movement(Guid.NewGuid(), Company); ledger.Apply(movement);
        Assert.All(movement.Lines, item => { Assert.Null(item.Pieces); Assert.Equal(binding, item.PhysicalQuantity.Binding); Assert.Equal(Destination, item.Position.LocationId); });
        Assert.Equal(3m, movement.Lines.Sum(item => item.PhysicalQuantity.Value)); Assert.Equal(InventoryTransferStatus.Accepted, transfer.Status);
    }
    [Fact]
    public void Base_transfer_cancel_restores_exact_source_quantities_and_does_not_turn_them_into_kilograms()
    {
        var (plan, buckets, binding) = BaseTransferLine(); var transfer = Transfer(plan); var ledger = StockLedger.FromStoredBalances(buckets);
        ledger.Apply(transfer.Dispatch(1, At.AddHours(1), Document("outgoing"), [new(plan.LineId, 7, buckets)]).Movement(Guid.NewGuid(), Company));
        var cancellation = transfer.CancelDispatch(2, At.AddHours(2)); ledger.Apply(cancellation.Movement(Guid.NewGuid(), Company));
        Assert.All(buckets, item => Assert.Equal(item.PhysicalQuantity.Value, ledger.PhysicalQuantityAt(item.Position, binding).Value));
        Assert.Equal(InventoryTransferStatus.DispatchCancelled, transfer.Status);
    }
    [Fact]
    public void Base_transfer_refuses_changed_unit_profile_and_legacy_weighed_receipt_does_not_mutate_it()
    {
        var (plan, buckets, binding) = BaseTransferLine(); var transfer = Transfer(plan);
        var wrong = new StockBaseUnitBindingV1(Company, binding.UnitId, binding.ProfileId, binding.ProfileVersion + 1, 0);
        Assert.Throws<InventoryRuleException>(() => transfer.Dispatch(1, At.AddHours(1), Document("outgoing"),
            [new(plan.LineId, 7, [StockBalance.InBaseUnit(buckets[0].Position, wrong, 3m)])]));
        Assert.Equal(1, transfer.Version);
        transfer.Dispatch(1, At.AddHours(1), Document("outgoing"), [new(plan.LineId, 7, buckets)]);
        Assert.Throws<InvalidOperationException>(() => transfer.ReceiveLine(2, plan.LineId, At.AddHours(2), Document("incoming"), Kilograms.Positive(3m)));
        Assert.Equal(InventoryTransferStatus.InTransit, transfer.Status);
    }
    [Fact]
    public void Partial_base_acceptance_keeps_real_remaining_quantity_in_transit_and_does_not_auto_write_off_a_shortage()
    {
        var (plan, buckets, binding) = BaseTransferLine(); var transfer = Transfer(plan);
        var single = StockBalance.InBaseUnit(buckets[0].Position, binding, 3m); var ledger = StockLedger.FromStoredBalances([single]);
        ledger.Apply(transfer.Dispatch(1, At.AddHours(1), Document("outgoing"), [new(plan.LineId, 7, [single])]).Movement(Guid.NewGuid(), Company));
        var first = transfer.AcceptBaseLine(2, plan.LineId, At.AddHours(2), Document("incoming"), StockPhysicalQuantityV1.InBaseUnit(binding, 1m));
        // Native persistence supplies the genuine receipt-document line as each partial physical effect identity.
        ledger.Apply(new StockMovement(Guid.NewGuid(), Company, StockMovementKind.TransferAccept, At.AddHours(2),
            new StockSourceReference(InventoryTransfer.SourceKind, transfer.Id, Guid.NewGuid()), first.Movement(Guid.NewGuid(), Company).Lines));
        Assert.Equal(InventoryTransferStatus.PartiallyAccepted, transfer.Status);
        Assert.Equal(InventoryTransferLineStatus.PartiallyAccepted, Assert.Single(transfer.Lines).Status);
        Assert.Throws<InventoryRuleException>(() => transfer.CancelDispatch(3, At.AddHours(3)));
        Assert.Throws<InventoryRuleException>(() => transfer.AcceptBaseLine(3, plan.LineId, At.AddHours(3), Document("incoming"), StockPhysicalQuantityV1.InBaseUnit(binding, 3m)));
        var last = transfer.AcceptBaseLine(3, plan.LineId, At.AddHours(3), Document("incoming"), StockPhysicalQuantityV1.InBaseUnit(binding, 2m));
        Assert.Equal(2m, last.Line.PhysicalActualQuantity.Value); Assert.Equal(InventoryTransferStatus.Accepted, transfer.Status);
    }
    [Fact]
    public void Explicit_bucket_selection_preserves_actual_block_and_rejects_overdraw_or_unselected_partial_distribution()
    {
        var (plan, buckets, binding) = BaseTransferLine(); var transfer = Transfer(plan);
        transfer.Dispatch(1, At.AddHours(1), Document("outgoing"), [new(plan.LineId, 7, buckets)]);
        var received = StockPhysicalQuantityV1.InBaseUnit(binding, 1m);
        Assert.Throws<InventoryRuleException>(() => transfer.AcceptBaseLine(2, plan.LineId, At.AddHours(2), Document("incoming"), received));
        var first = transfer.AcceptBaseLine(2, plan.LineId, At.AddHours(2), Document("incoming"), received, [new(2, 1m)]);
        Assert.Equal(BlockState.Blocked, Assert.Single(first.Line.Buckets).Position.Block);
        Assert.Throws<InventoryRuleException>(() => transfer.AcceptBaseLine(3, plan.LineId, At.AddHours(3), Document("incoming"), StockPhysicalQuantityV1.InBaseUnit(binding, 2m), [new(2, 2m)]));
        Assert.Throws<InventoryRuleException>(() => transfer.AcceptBaseLine(3, plan.LineId, At.AddHours(3), Document("incoming"), received, [new(1, 1m), new(1, 1m)]));
        var free = transfer.AcceptBaseLine(3, plan.LineId, At.AddHours(3), Document("incoming"), received, [new(1, 1m)]);
        Assert.Equal(BlockState.Free, Assert.Single(free.Line.Buckets).Position.Block);
        Assert.Equal(InventoryTransferStatus.PartiallyAccepted, transfer.Status);
        transfer.AcceptBaseLine(4, plan.LineId, At.AddHours(4), Document("incoming"), received, [new(2, 1m)]);
        Assert.Equal(InventoryTransferStatus.Accepted, transfer.Status);
    }
    [Fact]
    public void Null_bucket_history_preserves_earlier_single_bucket_partial_and_multiple_bucket_full_acceptance()
    {
        var (plan, buckets, binding) = BaseTransferLine();
        var document = Document("outgoing"); var received = Document("incoming");
        var full = InventoryTransfer.Restore(Guid.NewGuid(), Company, Source, new(StockPartyKind.Company, Company), Destination,
            new(StockPartyKind.Company, Company), At, [plan], 3, InventoryTransferStatus.Accepted, At.AddHours(1), document,
            [new(plan.LineId, 7, buckets)], [new(plan.LineId, At.AddHours(2), received) { PhysicalQuantity = StockPhysicalQuantityV1.InBaseUnit(binding, 3m) }]);
        Assert.Equal(InventoryTransferStatus.Accepted, full.Status);
        var single = StockBalance.InBaseUnit(buckets[0].Position, binding, 3m);
        var partial = InventoryTransfer.Restore(Guid.NewGuid(), Company, Source, new(StockPartyKind.Company, Company), Destination,
            new(StockPartyKind.Company, Company), At, [plan], 3, InventoryTransferStatus.PartiallyAccepted, At.AddHours(1), document,
            [new(plan.LineId, 7, [single])], [new(plan.LineId, At.AddHours(2), received) { PhysicalQuantity = StockPhysicalQuantityV1.InBaseUnit(binding, 1m) }]);
        partial.AcceptBaseLine(3, plan.LineId, At.AddHours(3), received, StockPhysicalQuantityV1.InBaseUnit(binding, 2m), [new(1, 2m)]);
        Assert.Equal(InventoryTransferStatus.Accepted, partial.Status);
    }
    [Fact]
    public void Kilogram_transfer_effect_json_retains_legacy_fields_without_physical_carrier_fields()
    {
        var plan = Planned("70000000-0000-0000-0000-000000000005", "80000000-0000-0000-0000-000000000005", 3m);
        var transfer = Transfer(plan); var effect = transfer.Dispatch(1, At.AddHours(1), Document("outgoing"), [Actual(plan, Balance(plan.LabelId, 3m))]);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(effect.Lines[0]));
        Assert.Equal(new[] { "LineId", "LabelId", "PlannedQuantity", "ActualQuantity", "DifferenceKg", "Buckets", "ActualPieces" }, json.RootElement.EnumerateObject().Select(x => x.Name));
    }
    private static (InventoryTransferPlanLine Plan, IReadOnlyList<StockBalance> Buckets, StockBaseUnitBindingV1 Binding) BaseTransferLine()
    {
        var binding = new StockBaseUnitBindingV1(Company, Guid.NewGuid(), Guid.NewGuid(), 3, 0);
        var label = MaterialLabel.InBaseUnit(Guid.NewGuid(), Company, "SENTETIK-BASE-TRANSFER", Product, Lot, "1", binding);
        var position = new StockPosition(Company, new(StockPartyKind.Company, Owner), new(StockPartyKind.Company, Company), Source, label, BlockState.Free);
        return (InventoryTransferPlanLine.InBaseUnit(Guid.NewGuid(), label.Id, 7, binding, 3m),
            [StockBalance.InBaseUnit(position, binding, 1m), StockBalance.InBaseUnit(position.Relocate(position.Custodian, position.LocationId).WithBlock(BlockState.Blocked), binding, 2m)], binding);
    }
}
