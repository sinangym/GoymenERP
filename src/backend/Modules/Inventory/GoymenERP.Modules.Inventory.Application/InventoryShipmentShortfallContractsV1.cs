using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// SAT-D531: a shipment whose pieces all leave far below their reserved kilograms does not become definite until a second person
/// approves that weight, or the weight is corrected. The request names the allocation at one version and the weighed kilograms; an
/// approval is good for exactly these, so it ends with the shipment and never covers another weight. No stock moves here.
/// Example with 3 %: 500 kg reserved and 480 on the scale waits; after the approval the shipment goes and 20 kg are free stock.
/// </summary>
/// <param name="ShortfallId">Chosen by the client; the same id with the same content is the same request.</param>
/// <param name="WeighedKg">The kilograms the shipment will name, below the reserved kilograms.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordInventoryShipmentShortfallV1(
    [property: JsonRequired] Guid ShortfallId,
    [property: JsonRequired] Guid AllocationId,
    [property: JsonRequired] string ExpectedAllocationVersion,
    [property: JsonRequired] string WeighedKg,
    [property: JsonRequired] string Reason);

/// <summary>The wire form is the name ("Approve" / "Reject").</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InventoryShipmentShortfallDecisionKindV1>))]
public enum InventoryShipmentShortfallDecisionKindV1
{
    Approve = 1,
    Reject = 2,
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideInventoryShipmentShortfallV1(
    [property: JsonRequired] InventoryShipmentShortfallDecisionKindV1 Decision,
    [property: JsonRequired] string Reason);

/// <summary>Actor ids stay in the audit. The decision fields are null while the request waits.</summary>
public sealed record InventoryShipmentShortfallViewV1(Guid ShortfallId, Guid CompanyId, Guid AllocationId, string AllocationVersion,
    Guid LabelId, string LabelCode, Guid ProductId, int PieceCount, string ReservedKg, string WeighedKg, string ShortfallKg, string Reason,
    DateTimeOffset RecordedAtUtc, string Status, DateTimeOffset? DecidedAtUtc, string? DecisionReason);

public static class InventoryShipmentShortfallStatusesV1
{
    public const string PendingApproval = "PendingApproval";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

public sealed record InventoryShipmentShortfallResultV1(InventoryShipmentShortfallViewV1 Shortfall, bool IsReplay, string OriginalCorrelationId);

/// <summary>The waiting requests, oldest first; <c>WindowFull</c> says more are waiting.</summary>
public sealed record InventoryPendingShipmentShortfallsV1(IReadOnlyList<InventoryShipmentShortfallViewV1> Items, bool WindowFull);

/// <summary>
/// Inventory-owned storage boundary. The caller supplies a freshly authorized envelope and a callback that measures the same scope
/// again before anything is saved.
/// </summary>
public interface IInventoryShipmentShortfallStoreV1
{
    Task<InventoryShipmentShortfallResultV1> RecordShipmentShortfallAsync(RecordInventoryShipmentShortfallV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default);

    Task<InventoryShipmentShortfallResultV1> DecideShipmentShortfallAsync(Guid shortfallId, DecideInventoryShipmentShortfallV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default);

    Task<InventoryPendingShipmentShortfallsV1> ReadPendingShipmentShortfallsAsync(CancellationToken cancellationToken = default);
}

/// <summary>The commands and the waiting list as a caller uses them: identity, company and permission are measured here.</summary>
public interface IInventoryShipmentShortfallServiceV1
{
    Task<InventoryShipmentShortfallResultV1> RecordAsync(RecordInventoryShipmentShortfallV1 request, InventoryCommandMetadata transport,
        CancellationToken cancellationToken = default);

    Task<InventoryShipmentShortfallResultV1> DecideAsync(Guid shortfallId, DecideInventoryShipmentShortfallV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default);

    Task<InventoryPendingShipmentShortfallsV1> ReadPendingAsync(CancellationToken cancellationToken = default);
}

public static class InventoryShipmentShortfallApiV1
{
    public const string Path = "/api/v1/inventory/shipment-shortfalls";
    public const string DecisionPath = Path + "/{shortfallId:guid}/decision";
    public const string PendingPath = Path + "/pending";
    public const string RecordOperationId = "RecordInventoryShipmentShortfallV1";
    public const string DecideOperationId = "DecideInventoryShipmentShortfallV1";
    public const string PendingOperationId = "ListInventoryPendingShipmentShortfallsV1";
}

public static class InventoryShipmentShortfallLimitsV1
{
    public const int PendingWindow = 100;
    public const int MaximumReasonLength = 1000;
}

public static class InventoryShipmentShortfallCodesV1
{
    public const string Unauthenticated = "unauthenticated";
    public const string Forbidden = "forbidden";
    public const string ValidationFailed = "validation_failed";
    public const string IdempotencyConflict = "idempotency_conflict";
    public const string AllocationNotFound = "inventory_shipment_shortfall_allocation_not_found";
    public const string NotFound = "inventory_shipment_shortfall_not_found";
    public const string AllocationVersionConflict = "inventory_allocation_version_conflict";

    /// <summary>The allocation holds no pieces, is no longer active, or the weight is not below its reserved kilograms.</summary>
    public const string NotApplicable = "inventory_shipment_shortfall_not_applicable";

    /// <summary>The same weight of the same allocation already waits or is approved, or the id is stored with other content.</summary>
    public const string AlreadyRecorded = "inventory_shipment_shortfall_already_recorded";

    public const string AlreadyDecided = "inventory_shipment_shortfall_already_decided";
    public const string SelfApproval = "inventory_shipment_shortfall_self_approval";

    /// <summary>The allocation changed after the request; a new weight needs a new request.</summary>
    public const string Stale = "inventory_shipment_shortfall_stale";

    public const string ConcurrentChange = "inventory_concurrent_change";
    public const string Unavailable = "inventory_shipment_shortfall_unavailable";
}

public sealed class InventoryShipmentShortfallException(int status, string code, Exception? innerException = null) : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
