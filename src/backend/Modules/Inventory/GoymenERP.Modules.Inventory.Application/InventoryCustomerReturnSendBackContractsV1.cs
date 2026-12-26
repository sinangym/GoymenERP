namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// SAT-D546: rejected goods of a customer return go back to that customer. They leave the blocked stock only; no sale and no second
/// account movement comes of it. <c>PieceCount</c> is required exactly when the return is counted in pieces.
/// </summary>
public sealed record InventoryCustomerReturnSendBackRequestV1(Guid CompanyId, Guid SendBackId, Guid CustomerReturnId,
    Guid InventoryMovementId, string QuantityKg, DateTimeOffset OccurredAtUtc, int? PieceCount = null);

/// <summary>The dispatch document was cancelled: the goods come back as rejected, blocked goods, once.</summary>
public sealed record InventoryCustomerReturnSendBackCancellationRequestV1(Guid CompanyId, Guid SendBackId, Guid InventoryMovementId,
    DateTimeOffset OccurredAtUtc);

/// <param name="RemainingRejectedKg">Rejected goods of the return that are still here after this command.</param>
public sealed record InventoryCustomerReturnSendBackResultV1(Guid CompanyId, Guid SendBackId, Guid CustomerReturnId, Guid InventoryMovementId,
    Guid ReturnMovementId, Guid LabelId, string LabelVersion, Guid ProductId, Guid LocationId, string QuantityKg, int? PieceCount,
    string RemainingRejectedKg, int? RemainingRejectedPieces, Guid OutboxMessageId, bool IsReplay, string OriginalCorrelationId);

/// <summary>Single-use participant in the owner's open transaction; the owner commits or rolls back and holds the authority.</summary>
public interface IInventoryCustomerReturnSendBackParticipantV1 : IAsyncDisposable
{
    Task<InventoryCustomerReturnSendBackResultV1> StageAsync(InventoryCustomerReturnSendBackRequestV1 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<InventoryCustomerReturnSendBackResultV1> CancelAsync(InventoryCustomerReturnSendBackCancellationRequestV1 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken = default);
}

/// <summary>
/// The durable fact of both directions. The TL figures are what the goods took out of (or brought back into) the stock: the cost their
/// return had entered with, so a return that is sent back leaves nothing behind. Null while that cost is not known.
/// </summary>
public sealed record InventoryCustomerReturnSendBackRecordedV1(Guid CompanyId, Guid SendBackId, Guid CustomerReturnId, Guid SourceShipmentId,
    Guid InventoryMovementId, Guid ReturnMovementId, Guid? CancelledMovementId, Guid LabelId, Guid ProductId, Guid LocationId,
    string QuantityKg, int? PieceCount, decimal? TlUnitCostPerKg, decimal? TlAmount, DateTimeOffset OccurredAtUtc, string CorrelationId,
    string? CausationId, string AccountClass, StockOriginV1 Origin,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? RecordedBy = null);

public static class InventoryCustomerReturnSendBackContractV1
{
    public const string StageCommand = "inventory.customer-return-send-back.stage.v1";
    public const string CancelCommand = "inventory.customer-return-send-back.cancel.v1";
    public const string SourceKind = "inventory.customer-return-send-back";
    public const string CancellationSourceKind = "inventory.customer-return-send-back-cancellation";
    public const string RecordedEventType = "inventory.customer-return-send-back.recorded.v1";
    public const string CancelledEventType = "inventory.customer-return-send-back.cancelled.v1";
    public const string AggregateType = "Inventory.CustomerReturnStock";
    public const int SchemaVersion = 1;
}

public static class InventoryCustomerReturnSendBackCodesV1
{
    public const string InvalidRequest = "inventory_customer_return_send_back_invalid_request";
    public const string QuantityInvalid = "inventory_customer_return_send_back_quantity_invalid";
    public const string InvalidReference = "inventory_customer_return_send_back_invalid_reference";

    /// <summary>Nothing of this return is rejected and still here.</summary>
    public const string NotRejected = "inventory_customer_return_send_back_not_rejected";
    public const string ExceedsRejected = "inventory_customer_return_send_back_exceeds_rejected";

    /// <summary>A count corrected the blocked goods; fewer are here than were rejected.</summary>
    public const string StockMissing = "inventory_customer_return_send_back_stock_missing";
    public const string AlreadyCancelled = "inventory_customer_return_send_back_already_cancelled";

    /// <summary>The customer has brought the same goods back again, so the sending cannot be undone.</summary>
    public const string ReturnedAgain = "inventory_customer_return_send_back_returned_again";
    public const string IdempotencyConflict = "inventory_customer_return_send_back_idempotency_conflict";
    public const string ConcurrentChange = "inventory_customer_return_send_back_concurrent_change";
    public const string Unavailable = "inventory_customer_return_send_back_unavailable";

    public static bool IsDefined(int status, string code) => status switch
    {
        400 => code is InvalidRequest or QuantityInvalid,
        404 => code == InvalidReference,
        409 => code is NotRejected or ExceedsRejected or StockMissing or AlreadyCancelled or ReturnedAgain or IdempotencyConflict or ConcurrentChange,
        503 => code == Unavailable,
        _ => false,
    };
}

public sealed class InventoryCustomerReturnSendBackException : Exception
{
    public InventoryCustomerReturnSendBackException(int status, string code, Exception? innerException = null) : base(code, innerException)
    {
        if (!InventoryCustomerReturnSendBackCodesV1.IsDefined(status, code))
        {
            throw new InvalidOperationException("An undefined customer-return send-back refusal.");
        }

        Status = status;
        Code = code;
    }

    public int Status { get; }
    public string Code { get; }
}
