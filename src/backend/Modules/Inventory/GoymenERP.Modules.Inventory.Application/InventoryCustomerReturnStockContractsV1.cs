using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// SAT-D546: goods of an approved customer return are blocked from the moment they are in the warehouse. A second person accepts
/// (free stock) or rejects them, whole or in parts, with a reason. Until then, and for the rejected part afterwards, they cannot be
/// reserved, sold, used in production, transferred or returned to a supplier. Nor can they be
/// scrapped, split or merged; a count only corrects their kilograms.
/// </summary>
/// <param name="DecisionId">Chosen by the client.</param>
/// <param name="AcceptedKg">"0" when nothing is accepted; the pieces are required exactly when the goods are counted.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideInventoryCustomerReturnStockV1(
    [property: JsonRequired] Guid DecisionId,
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string AcceptedKg,
    [property: JsonRequired] string RejectedKg,
    [property: JsonRequired] string Reason,
    int? AcceptedPieces = null,
    int? RejectedPieces = null);

/// <summary>The stock of one customer return. Every part is kilograms with its pieces (null when the goods are not counted).</summary>
/// <param name="WaitingKg">Not decided yet.</param>
/// <param name="RemainingRejectedKg">Rejected and not sent back yet.</param>
/// <param name="Version">Rises with every decision and every sending back.</param>
public sealed record InventoryCustomerReturnStockV1(Guid CustomerReturnId, Guid SourceShipmentId, Guid ReturnMovementId, Guid LabelId,
    string LabelCode, Guid ProductId, Guid LocationId, DateTimeOffset ReceivedAtUtc,
    string ReturnedKg, int? ReturnedPieces, string WaitingKg, int? WaitingPieces, string AcceptedKg, int? AcceptedPieces,
    string RejectedKg, int? RejectedPieces, string SentBackKg, int? SentBackPieces, string RemainingRejectedKg, int? RemainingRejectedPieces,
    string Version, IReadOnlyList<InventoryCustomerReturnStockDecisionV1> Decisions);

/// <summary>Actor ids stay in the audit. <c>ReleaseMovementId</c> is null when nothing was accepted.</summary>
public sealed record InventoryCustomerReturnStockDecisionV1(Guid DecisionId, string AcceptedKg, int? AcceptedPieces, string RejectedKg,
    int? RejectedPieces, string Reason, Guid? ReleaseMovementId, DateTimeOffset DecidedAtUtc);

public sealed record InventoryCustomerReturnStockResultV1(InventoryCustomerReturnStockV1 Stock, bool IsReplay, string OriginalCorrelationId);

/// <summary>Returns with goods that wait for a decision or for sending back, oldest first.</summary>
public sealed record InventoryOpenCustomerReturnStocksV1(IReadOnlyList<InventoryCustomerReturnStockV1> Items, bool WindowFull);

/// <summary>For another module; it gives no authority. Null: this company has no such return, or it came in before goods were
/// blocked. What cannot be read is an <see cref="InventoryCustomerReturnStockException"/> with 503, never null.</summary>
public interface IInventoryCustomerReturnStockReadPortV1
{
    Task<InventoryCustomerReturnStockV1?> GetAsync(Guid companyId, Guid customerReturnId, CancellationToken cancellationToken = default);
}

public interface IInventoryCustomerReturnStockStoreV1
{
    Task<InventoryCustomerReturnStockResultV1> DecideCustomerReturnStockAsync(Guid customerReturnId, DecideInventoryCustomerReturnStockV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default);

    Task<InventoryCustomerReturnStockV1?> ReadCustomerReturnStockAsync(Guid customerReturnId, CancellationToken cancellationToken = default);

    Task<InventoryOpenCustomerReturnStocksV1> ReadOpenCustomerReturnStocksAsync(CancellationToken cancellationToken = default);
}

/// <summary>Identity, company and permission are measured here.</summary>
public interface IInventoryCustomerReturnStockServiceV1
{
    Task<InventoryCustomerReturnStockResultV1> DecideAsync(Guid customerReturnId, DecideInventoryCustomerReturnStockV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default);

    Task<InventoryCustomerReturnStockV1> ReadAsync(Guid customerReturnId, CancellationToken cancellationToken = default);

    Task<InventoryOpenCustomerReturnStocksV1> ReadOpenAsync(CancellationToken cancellationToken = default);
}

public static class InventoryCustomerReturnStockApiV1
{
    public const string ListPath = "/api/v1/inventory/customer-returns/open";
    public const string Path = "/api/v1/inventory/customer-returns/{customerReturnId:guid}/stock";
    public const string DecisionPath = "/api/v1/inventory/customer-returns/{customerReturnId:guid}/stock-decisions";
    public const string ListOperationId = "ListInventoryOpenCustomerReturnStocksV1";
    public const string ReadOperationId = "GetInventoryCustomerReturnStockV1";
    public const string DecideOperationId = "DecideInventoryCustomerReturnStockV1";
    public const int OpenWindow = 100;
    public const int MaximumReasonLength = 1000;

    /// <summary>The source of the movement that frees accepted goods.</summary>
    public const string ReleaseSourceKind = "inventory.customer-return-acceptance";
}

public static class InventoryCustomerReturnStockCodesV1
{
    public const string Unauthenticated = "unauthenticated";
    public const string Forbidden = "forbidden";
    public const string ValidationFailed = "validation_failed";
    public const string IdempotencyConflict = "idempotency_conflict";
    public const string NotFound = "inventory_customer_return_stock_not_found";
    public const string VersionConflict = "inventory_customer_return_stock_version_conflict";

    /// <summary>More than what still waits for a decision, or the last pieces without the last kilograms.</summary>
    public const string ExceedsWaiting = "inventory_customer_return_stock_exceeds_waiting";

    /// <summary>Whoever asked for the return or took the goods in does not decide them.</summary>
    public const string SelfApproval = "inventory_customer_return_stock_self_approval";

    /// <summary>The blocked goods are no longer all there (a count corrected them).</summary>
    public const string StockMissing = "inventory_customer_return_stock_missing";
    public const string ConcurrentChange = "inventory_concurrent_change";
    public const string Unavailable = "inventory_customer_return_stock_unavailable";

    /// <summary>Another command would have moved goods that wait for their decision or for sending back.</summary>
    public const string Held = "inventory_customer_return_stock_held";
}

public sealed class InventoryCustomerReturnStockException(int status, string code, Exception? innerException = null) : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
