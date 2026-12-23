namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// A signal that a shipment which left without a cost has got one. It carries no money: the consumer reads the value with
/// <see cref="IInventoryShipmentCostReadPortV1"/> (<c>LateCompletion</c>). Nothing writes it today: how a waiting shipment is
/// completed is open with the owner.
/// </summary>
public static class InventoryShipmentCostCompletedOutboxV1
{
    public const string EventType = "inventory.shipment-cost.completed.v1";
    public const int SchemaVersion = 1;
    public const string AggregateType = "Inventory.ShipmentCostCompletion";
}

/// <param name="CompletionId">The same id as <c>LateCompletion.CompletionId</c> and the weighing difference's.</param>
public sealed record InventoryShipmentCostCompletedV1(Guid EventId, Guid CompanyId, Guid ShipmentId, Guid MovementId, Guid CompletionId);
