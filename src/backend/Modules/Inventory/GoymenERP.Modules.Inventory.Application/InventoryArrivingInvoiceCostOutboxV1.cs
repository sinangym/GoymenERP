using GoymenERP.BuildingBlocks.Messaging;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// The cost of a final purchase invoice whose goods are on the way between two of our locations: they are in no average, and not sold
/// either. The invoice is kept here instead of being tried again until the dispatcher gives up, and comes back when the goods arrive.
/// The payable is not Inventory's and does not wait.
/// </summary>
public static class InventoryArrivingInvoiceCostOutboxV1
{
    /// <summary>The kept invoice, once per invoice. It waits while it has no recorded cost application.</summary>
    public const string WaitingEventType = "inventory.purchase-invoice-cost.waiting.v1";

    /// <summary>Goods of its product arrived, or came back: try the invoice again. The answer may be that others are still on the way.</summary>
    public const string DueEventType = "inventory.purchase-invoice-cost.due.v1";

    /// <summary>The waiting invoice was cancelled: nothing of it reached the stock, and nothing will.</summary>
    public const string ClosedEventType = "inventory.purchase-invoice-cost.waiting-closed.v1";
    public const int SchemaVersion = 1;
    public const string SourceOperation = "inventory.purchase-invoice-cost.wait.v1";
}

/// <param name="Invoice">The event as Purchasing sent it.</param>
/// <param name="ProductIds">The products of the invoice's receipts.</param>
/// <param name="AcceptanceIds">The invoiced receipts.</param>
public sealed record InventoryArrivingInvoiceCostV1(WorkInboxEventV1 Invoice, Guid AdmissionId, IReadOnlyList<Guid> ProductIds, IReadOnlyList<Guid> AcceptanceIds);

/// <summary>What the cancellation of a waiting invoice answered, for the same request sent again.</summary>
public sealed record InventoryArrivingInvoiceCostClosedV1(InventoryPurchaseInvoiceCancellationResultV1 Result, string RequestSha256, string CancelledBy);
