using System.Data.Common;
using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// ALS-D174: where the goods of one received lot were made and which quality their supplier declared. The declared quality is the
/// supplier's word: it is neither the quality that was ordered nor the result of a control nor a certificate.
/// </summary>
public static class InventoryLotTraceV1
{
    /// <summary>A document, the origin or the declaration is still missing.</summary>
    public const string DocumentsPending = "DocumentsPending";

    /// <summary>Everything is there but the declaration does not match the card, or cannot be compared with it.</summary>
    public const string QualityControlPending = "QualityControlPending";

    public const string BlockSourceKind = "inventory.lot-trace.hold";
    public const string ReleaseSourceKind = "inventory.lot-trace.release";
    public const int MaximumQualityLength = 64;
    public const int MaximumReasonLength = 1000;

    /// <summary>
    /// Whether these three can stand together. Nothing at all is a lot received without them; goods without a hold have both facts, and
    /// a quality control needs both to look at.
    /// </summary>
    public static bool IsValid(string? originCountryCode, string? declaredQuality, string? traceHold) =>
        (originCountryCode is null || originCountryCode is [>= 'A' and <= 'Z', >= 'A' and <= 'Z'])
        && (declaredQuality is null || declaredQuality.Length is > 0 and <= MaximumQualityLength && declaredQuality == declaredQuality.Trim()
            && !declaredQuality.Any(char.IsControl))
        && traceHold switch
        {
            null => originCountryCode is null == declaredQuality is null,
            DocumentsPending => true,
            QualityControlPending => originCountryCode is not null && declaredQuality is not null,
            _ => false,
        };
}

/// <summary>What is known of a lot now. Version 0: nothing was ever recorded.</summary>
public sealed record InventoryLotTraceStateV1(Guid LotId, string LotTraceVersion, string? OriginCountryCode, string? DeclaredQuality,
    string? TraceHold);

/// <summary>The whole new state of the lot; what is left out is unknown again.</summary>
public sealed record SetInventoryLotTraceV1(Guid CompanyId, Guid LotId, string ExpectedLotTraceVersion, string? OriginCountryCode,
    string? DeclaredQuality, string? TraceHold, string Reason);

public sealed record ReleaseInventoryLotTraceHoldV1(Guid CompanyId, Guid LotId, string ExpectedLotTraceVersion, string Reason);

/// <summary><c>FutureSupply</c>: the reservations that waited with the lot and were linked, or released, when its hold ended.</summary>
public sealed record InventoryLotTraceResultV1(InventoryLotTraceStateV1 Trace, bool IsReplay, string OriginalCorrelationId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<InventoryGoodsReceiptFutureSupplyResultV1>? FutureSupply = null);

/// <summary>One lot the goods of a label came from. <c>AcceptanceId</c> is null for goods that did not come in by a purchase acceptance.</summary>
public sealed record InventoryLotTraceSourceV1(Guid LotId, Guid LabelId, string LabelCode, Guid ProductId, string? HeatNumber, string? CoilNumber,
    Guid? AcceptanceId, string? OriginCountryCode, string? DeclaredQuality, string? TraceHold, string LotTraceVersion);

/// <summary>Every source of a label, back through slitting, cutting, merging and production. Not complete: the family is too large to follow.</summary>
public sealed record InventoryLabelLotTraceV1(Guid LabelId, bool Complete, IReadOnlyList<InventoryLotTraceSourceV1> Sources);

/// <summary>
/// The commands on the caller's open connection and transaction; the caller owns commit and rollback, its own authority fence, and has
/// taken the lock of the purchase line the lot was accepted on. One session runs one command.
/// </summary>
public interface IInventoryLotTraceSessionV1 : IAsyncDisposable
{
    /// <summary>
    /// Completes or corrects a lot. A new hold blocks the lot's stock; the end of "documents pending" frees what that hold blocked. A
    /// quality control ends only by <see cref="ReleaseAsync"/>.
    /// </summary>
    Task<InventoryLotTraceResultV1> SetAsync(SetInventoryLotTraceV1 request, InventoryCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ends a quality control. The caller requires the authority that approves stock counts; whoever recorded the facts of the lot is
    /// refused here.
    /// </summary>
    Task<InventoryLotTraceResultV1> ReleaseAsync(ReleaseInventoryLotTraceHoldV1 request, InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

public interface IInventoryLotTracePortV1
{
    Task<IInventoryLotTraceSessionV1> EnlistAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken = default);
}

public interface IInventoryLotTraceReadPortV1
{
    /// <summary>The state of each lot that exists in the resolved company; the others are left out.</summary>
    Task<IReadOnlyList<InventoryLotTraceStateV1>> ReadLotsAsync(IReadOnlyCollection<Guid> lotIds, CancellationToken cancellationToken = default);

    /// <summary>Null: no such label.</summary>
    Task<InventoryLabelLotTraceV1?> ReadLabelAsync(Guid labelId, CancellationToken cancellationToken = default);
}

public static class InventoryLotTraceApiV1
{
    public const string LabelPath = "/api/v1/inventory/labels/{labelId:guid}/lot-trace";
    public const string GetLabelOperationId = "GetInventoryLabelLotTraceV1";
}

public static class InventoryLotTraceCodesV1
{
    public const string ValidationFailed = "inventory_lot_trace_validation_failed";
    public const string NotFound = "inventory_lot_trace_lot_not_found";
    public const string VersionConflict = "inventory_lot_trace_version_conflict";
    public const string IdempotencyConflict = "inventory_lot_trace_idempotency_conflict";
    public const string ConcurrentChange = "inventory_lot_trace_concurrent_change";

    /// <summary>409: the lot waits for documents or a quality control, so its goods are not used, moved, divided or merged.</summary>
    public const string Hold = "inventory_lot_trace_hold";

    /// <summary>409: some of the lot is reserved, on its way or with somebody else, so it cannot be held here.</summary>
    public const string InUse = "inventory_lot_trace_in_use";

    /// <summary>409: a quality control does not end by changing the facts; somebody else releases it.</summary>
    public const string ReleaseRequired = "inventory_lot_trace_release_required";

    /// <summary>409: there is no quality control to end.</summary>
    public const string NoQualityControl = "inventory_lot_trace_no_quality_control";

    public const string SelfRelease = "inventory_lot_trace_self_release";
    public const string Unavailable = "inventory_lot_trace_unavailable";
}

public sealed class InventoryLotTraceException(int status, string code, Exception? innerException = null) : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
