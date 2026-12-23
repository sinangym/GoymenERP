namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// A signal that a shipment which left without a cost has got one. It carries no money: the consumer reads the value with
/// <see cref="IInventoryShipmentCostReadPortV1"/> (<c>LateCompletion</c>). Written in the transaction that brought the last
/// missing cost.
/// </summary>
public static class InventoryShipmentCostCompletedOutboxV1
{
    public const string EventType = "inventory.shipment-cost.completed.v1";
    public const int SchemaVersion = 1;
    public const string AggregateType = "Inventory.ShipmentCostCompletion";
    public const string SourceOperation = "inventory.shipment-cost.complete.v1";
}

/// <param name="CompletionId">The same id as <c>LateCompletion.CompletionId</c> and the weighing difference's.</param>
/// <param name="SaleDate">The Istanbul day of the shipment.</param>
/// <param name="CompletedOn">The Istanbul day the missing cost came; the month of the sale may be closed by then.</param>
public sealed record InventoryShipmentCostCompletedV1(Guid EventId, Guid CompanyId, Guid ShipmentId, Guid MovementId, Guid CompletionId,
    DateOnly SaleDate, DateOnly CompletedOn);
