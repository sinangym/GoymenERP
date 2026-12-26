namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// AG-081: a single-use Inventory participant borrowed by the host's already-open shipment-cancellation transaction. It
/// stages one reversing stock entry, the allocation restore, audit and outbox, and never commits. The host calls it only
/// after the approval, the invoice and official-document fences and (when the goods had left) the verified return.
/// </summary>
public interface IInventoryDefiniteShipmentReversalParticipantV1 : IAsyncDisposable
{
    Task<InventoryDefiniteShipmentReversalResultV1> StageAsync(
        InventoryDefiniteShipmentReversalRequestV1 request,
        InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Only identities (the quantity, position and allocation come from the shipment's own stored facts) and the verified
/// return: without the day and the reference of the goods coming back, no stock is put back.
/// </summary>
public sealed record InventoryDefiniteShipmentReversalRequestV1(
    Guid CompanyId,
    Guid ShipmentId,
    Guid CancellationId,
    Guid MovementId,
    DateTimeOffset OccurredAtUtc,
    DateOnly ReturnVerifiedOn,
    string ReturnReference);

public sealed record InventoryDefiniteShipmentReversalResultV1(
    Guid CompanyId,
    Guid ShipmentId,
    Guid CancellationId,
    Guid AllocationId,
    string AllocationVersion,
    string RemainingAllocatedKg,
    string RestoredKg,
    Guid LabelId,
    string LabelVersion,
    Guid OriginalMovementId,
    Guid MovementId,
    Guid OutboxMessageId,
    bool IsReplay,
    string OriginalCorrelationId);

public static class InventoryDefiniteShipmentReversalCodesV1
{
    public const string InvalidRequest = "inventory_shipment_reversal_invalid_request";
    public const string InvalidReference = "inventory_shipment_reversal_invalid_reference";
    public const string AlreadyReversed = "inventory_shipment_reversal_already_reversed";

    /// <summary>The label moved on after the shipment (transfer, count, scrap, split, return…): adding back could double stock.</summary>
    public const string StockMoved = "inventory_shipment_reversal_stock_moved";
    /// <summary>The rest of the label is in another block state; decide the block first.</summary>
    public const string LabelBlocked = "inventory_shipment_reversal_label_blocked";
    public const string AllocationState = "inventory_shipment_reversal_allocation_state";
    public const string IdempotencyConflict = "inventory_shipment_reversal_idempotency_conflict";
    public const string ConcurrentChange = "inventory_shipment_reversal_concurrent_change";
    public const string Unavailable = "inventory_shipment_reversal_unavailable";
}

public sealed class InventoryDefiniteShipmentReversalException(int status, string code, Exception? innerException = null)
    : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public static class InventoryDefiniteShipmentReversalOutboxV1
{
    public const string EventType = "inventory.definite-shipment.reversed.v1";
    public const int SchemaVersion = 1;
    public const string SourceOperation = "inventory.definite-shipment.reverse.v1";
    public const string AggregateType = "Inventory.MaterialLabel";

    /// <summary>The reversing movement's source kind; its source id is the shipment's Issue movement, its line the shipment.</summary>
    public const string SourceKind = "logistics.definite-shipment-cancellation";
}

public sealed record InventoryDefiniteShipmentReversedV1(
    Guid CompanyId,
    Guid ShipmentId,
    Guid CancellationId,
    Guid AllocationId,
    string AllocationVersion,
    Guid LabelId,
    Guid OriginalMovementId,
    Guid MovementId,
    string QuantityKg,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string? CausationId);
