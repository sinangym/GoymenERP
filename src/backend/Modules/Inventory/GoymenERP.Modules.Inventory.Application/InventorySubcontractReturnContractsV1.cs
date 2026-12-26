using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// LOJ-D33: what may still be sent on a subcontract order is the ordered kilograms, less everything sent on it, plus the kilograms that
/// came back unprocessed and were confirmed as such. A return counts only when somebody confirmed it; processed goods, scrap and
/// waste give nothing back, and a return whose dispatch is unknown or that exceeds it waits for review.
/// </summary>
/// <param name="Unprocessed">True: the goods came back as they were sent. False: they were processed; the return gives nothing back.</param>
/// <param name="ReturnedKg">The kilograms that were shown.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReviewInventorySubcontractReturnV1(
    [property: JsonRequired] bool Unprocessed,
    [property: JsonRequired] string ReturnedKg,
    [property: JsonRequired] string Reason);

/// <summary>One transfer line that came back from a subcontractor.</summary>
/// <param name="Status">One of <see cref="InventorySubcontractReturnStatusesV1"/>.</param>
/// <param name="SubcontractOrderId">The order of the dispatch the goods left on; null while that dispatch is unknown.</param>
/// <param name="SentKg">What that dispatch line sent.</param>
/// <param name="ConfirmedKg">What was already confirmed as returned unprocessed from that dispatch line.</param>
public sealed record InventorySubcontractReturnV1(Guid TransferId, Guid LineId, Guid LabelId, string LabelCode, Guid ProductId,
    Guid SubcontractorPartyId, DateTimeOffset ReturnedAtUtc, string ReturnedKg, string Status, Guid? SubcontractOrderId,
    Guid? SentTransferId, Guid? SentLineId, string? SentKg, string? ConfirmedKg, string? Reason);

public static class InventorySubcontractReturnStatusesV1
{
    public const string Waiting = "Waiting";

    /// <summary>The dispatch cannot be found from the label: merged goods, or a label that never left on an order.</summary>
    public const string SourceUnknown = "SourceUnknown";

    /// <summary>More would have come back unprocessed than the dispatch line sent.</summary>
    public const string ExceedsSent = "ExceedsSent";
    public const string Unprocessed = "Unprocessed";
    public const string Processed = "Processed";
}

public sealed record InventorySubcontractReturnResultV1(InventorySubcontractReturnV1 Return, bool IsReplay, string OriginalCorrelationId);

/// <summary>Returns nobody reviewed yet, oldest first.</summary>
public sealed record InventoryOpenSubcontractReturnsV1(IReadOnlyList<InventorySubcontractReturnV1> Items, bool WindowFull);

public interface IInventorySubcontractReturnStoreV1
{
    Task<InventorySubcontractReturnResultV1> ReviewSubcontractReturnAsync(Guid transferId, Guid lineId, ReviewInventorySubcontractReturnV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default);

    Task<InventoryOpenSubcontractReturnsV1> ReadOpenSubcontractReturnsAsync(CancellationToken cancellationToken = default);
}

/// <summary>Identity, company and permission are measured here.</summary>
public interface IInventorySubcontractReturnServiceV1
{
    Task<InventorySubcontractReturnResultV1> ReviewAsync(Guid transferId, Guid lineId, ReviewInventorySubcontractReturnV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default);

    Task<InventoryOpenSubcontractReturnsV1> ReadOpenAsync(CancellationToken cancellationToken = default);
}

/// <summary>What may still be sent on a subcontract order. The goods may leave only while the order is approved and open.</summary>
public sealed record InventorySubcontractOrderRemainingV1(Guid OrderId, bool IsApproved, bool IsOpen,
    IReadOnlyList<InventorySubcontractOrderRemainingProductV1> Products);

/// <param name="SentKg">Everything sent, shipments after a return included.</param>
/// <param name="ReturnedUnprocessedKg">Confirmed returns only.</param>
public sealed record InventorySubcontractOrderRemainingProductV1(Guid ProductId, string OrderedKg, string SentKg, string ReturnedUnprocessedKg,
    string RemainingKg);

/// <summary>
/// For another module; it gives no authority and reserves nothing: the dispatch compares again under the company's stock lock. Null:
/// this company has no such order. What cannot be read is an <see cref="InventoryTransferException"/> with 503,
/// and 409 names an earlier dispatch without recorded kilograms.
/// </summary>
public interface IInventorySubcontractOrderRemainingReadPortV1
{
    Task<InventorySubcontractOrderRemainingV1?> ReadAsync(Guid companyId, Guid subcontractOrderId, CancellationToken cancellationToken = default);
}

public static class InventorySubcontractReturnApiV1
{
    public const string ListPath = "/api/v1/inventory/subcontract-returns/open";
    public const string ReviewPath = "/api/v1/inventory/subcontract-returns/{transferId:guid}/lines/{lineId:guid}/review";
    public const string ListOperationId = "ListInventoryOpenSubcontractReturnsV1";
    public const string ReviewOperationId = "ReviewInventorySubcontractReturnV1";
    public const int OpenWindow = 100;
    public const int MaximumReasonLength = 1000;
}

public static class InventorySubcontractReturnCodesV1
{
    /// <summary>No goods came back from a subcontractor on this line.</summary>
    public const string NotFound = "inventory_subcontract_return_not_found";
    public const string AlreadyReviewed = "inventory_subcontract_return_already_reviewed";

    /// <summary>The returned kilograms are no longer the ones shown.</summary>
    public const string Changed = "inventory_subcontract_return_changed";
    public const string SourceUnknown = "inventory_subcontract_return_source_unknown";
    public const string ExceedsSent = "inventory_subcontract_return_exceeds_sent";
}
