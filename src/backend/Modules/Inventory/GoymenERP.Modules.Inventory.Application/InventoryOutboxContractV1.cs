using GoymenERP.BuildingBlocks.Messaging;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// Stable Work committed-outbox source identity; registration does not activate the dispatcher. Every event type Inventory
/// writes is in <see cref="Publishes"/> or, with its reason, in <see cref="NotDelivered"/>.
/// </summary>
public static class InventoryOutboxContractV1
{
    public const string SourceName = "inventory.outbox.v1";
    public const string ManufacturingCostDifferenceProposed = "inventory.manufacturing-cost-difference.proposed.v1";
    public const int ManufacturingCostDifferenceSchemaVersion = 1;

    /// <summary>
    /// What the source hands to other modules; the host declares exactly this list. An event read before its consumer is
    /// registered is not delivered to that consumer later, so a type and its consumer go live together.
    /// </summary>
    public static IReadOnlyList<WorkOutboxEventTypeV1> Publishes { get; } = Array.AsReadOnly<WorkOutboxEventTypeV1>(
    [
        new(InventoryFutureAllocationReleasedOutboxV1.EventType, 1),
        new(InventoryPurchaseInvoiceCostDifferenceV1.EventType, 1),
        new(InventoryLateDifferenceOutboxV1.EventType, InventoryLateDifferenceOutboxV1.SchemaVersion),
        new(ManufacturingCostDifferenceProposed, ManufacturingCostDifferenceSchemaVersion),
        new(InventoryWeighingDifferenceOutboxV1.ValuedEventType, InventoryWeighingDifferenceOutboxV1.SchemaVersion),
        new(InventoryWeighingDifferenceOutboxV1.ReversedEventType, InventoryWeighingDifferenceOutboxV1.SchemaVersion),
        new(InventoryShipmentCostCompletedOutboxV1.EventType, InventoryShipmentCostCompletedOutboxV1.SchemaVersion),
        new(InventoryPurchaseInvoiceCostReversedOutboxV1.EventType, InventoryPurchaseInvoiceCostReversedOutboxV1.SchemaVersion),
        new(InventoryProductionCostOutboxV1.MaterialRecordedEventType, InventoryProductionCostOutboxV1.SchemaVersion),
        new(InventoryProductionCostOutboxV1.OutputCostRecordedEventType, InventoryProductionCostOutboxV1.SchemaVersion),
        new(InventoryStockCostClassChangedOutboxV1.EventType, InventoryStockCostClassChangedOutboxV1.SchemaVersion),
        new(InventoryArrivingInvoiceCostOutboxV1.DueEventType, InventoryArrivingInvoiceCostOutboxV1.SchemaVersion),
        new(InventoryCustomerReturnSendBackContractV1.RecordedEventType, InventoryCustomerReturnSendBackContractV1.SchemaVersion),
        new(InventoryCustomerReturnSendBackContractV1.CancelledEventType, InventoryCustomerReturnSendBackContractV1.SchemaVersion),
    ]);

    /// <summary>Stored but not handed over: no module subscribes to them today. The reason says who answers instead.</summary>
    public static IReadOnlyDictionary<string, string> NotDelivered { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [InventoryDefiniteShipmentOutboxV1.EventType] = "Evidence for Inventory's own cost reads; Logistics publishes the shipment.",
        [InventoryDefiniteShipmentReversalOutboxV1.EventType] = "Belongs to the transaction of the Logistics command that cancels the shipment.",
        [InventoryCustomerReturnOutboxV1.EventType] = "Written in the transaction of the Logistics command that receives the return.",
        [InventorySupplierReturnExitOutboxV1.EventType] = "Written in the transaction of the Purchasing command that sends the goods back.",
        [InventoryGoodsReceiptReversalCodesV1.EventType] = "Written in the transaction of the Purchasing command that reverses the receipt.",
        [InventorySubcontractDeliveryContractV1.EventType] = "Written in the transaction of the Logistics command that delivers to the subcontractor.",
        [InventoryArrivingInvoiceCostOutboxV1.ClosedEventType] = "Kept for Inventory itself; Purchasing cancelled the invoice and knows.",
        [InventoryArrivingInvoiceCostOutboxV1.WaitingEventType] = "Kept for Inventory itself; the arrival of the goods sends it back as due.",
        [InventoryFutureAllocationCreatedOutboxV1.EventType] = "The command that asked for the reservation has the answer.",
        [InventoryFutureAllocationConvertedOutboxV1.EventType] = "Written in the transaction of the Purchasing command that receives the goods.",
    };
}
