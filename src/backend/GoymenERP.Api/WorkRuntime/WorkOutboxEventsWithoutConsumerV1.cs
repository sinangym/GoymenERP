using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Work.Infrastructure;

namespace GoymenERP.Api.WorkRuntime;

/// <summary>
/// AG-064: the only events that are written to an outbox and pass without a consumer, each with its own reason. The rows stay in the
/// outbox. When a module starts to consume one, its line is removed here and the source declares it; the host does not start with a
/// consumer and a line for the same event.
/// </summary>
internal static class WorkOutboxEventsWithoutConsumerV1
{
    private const string Reason = "The contract leaves publication and consumers outside the writing command; no module asks for it.";

    /// <summary>Called where the Inventory source is registered.</summary>
    public static IServiceCollection AddInventoryOutboxEventsWithoutConsumer(this IServiceCollection services)
    {
        foreach (var (eventType, version) in new[]
        {
            (InventoryFutureAllocationCreatedOutboxV1.EventType, InventoryFutureAllocationCreatedOutboxV1.SchemaVersion),
            (InventoryFutureAllocationConvertedOutboxV1.EventType, InventoryFutureAllocationConvertedOutboxV1.SchemaVersion),
            (InventoryGoodsReceiptReversalCodesV1.EventType, 1),
            (InventoryDefiniteShipmentOutboxV1.EventType, InventoryDefiniteShipmentOutboxV1.SchemaVersion),
            (InventorySupplierReturnExitOutboxV1.EventType, InventorySupplierReturnExitOutboxV1.SchemaVersion),
            (InventoryCustomerReturnOutboxV1.EventType, InventoryCustomerReturnOutboxV1.SchemaVersion),
            (InventorySubcontractDeliveryContractV1.EventType, 1),
        })
        {
            services.AllowWorkOutboxEventWithoutConsumer(InventoryOutboxContractV1.SourceName, new WorkOutboxEventTypeV1(eventType, version), Reason);
        }

        return services;
    }

    /// <summary>
    /// Called where the Purchasing source is registered. The closed (or reopened) line changes nothing Inventory keeps: it reads the
    /// expected supply live from Purchasing, and a close that releases linked allocations does so in its own transaction, while a plain
    /// close with allocations is refused (409).
    /// </summary>
    public static IServiceCollection AddPurchasingOutboxEventsWithoutConsumer(this IServiceCollection services) =>
        services.AllowWorkOutboxEventWithoutConsumer(PurchaseInvoiceFinalizedEventV1.SourceName,
            new WorkOutboxEventTypeV1(PurchasingOrderLineClosedEventV1.EventType, PurchasingOrderLineClosedEventV1.SchemaVersion),
            "Inventory reads the supply live; allocations are released in the closing transaction.");

    /// <summary>Called where the Identity source is registered.</summary>
    public static IServiceCollection AddIdentityOutboxEventsWithoutConsumer(this IServiceCollection services) =>
        services.AllowWorkOutboxEventWithoutConsumer(IdentityCompanyFirstAdminAssignedV1.SourceName,
            new WorkOutboxEventTypeV1(IdentityPermissionChangedV1.EventType, IdentityPermissionChangedV1.SchemaVersion), Reason);
}
