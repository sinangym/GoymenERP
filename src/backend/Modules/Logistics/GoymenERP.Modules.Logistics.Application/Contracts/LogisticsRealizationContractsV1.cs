using GoymenERP.Modules.Sales.Application.Contracts;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Logistics.Application.Contracts;

// The browser supplies identities/version preconditions, never stock position, company, approval or product facts.
public sealed record RecordShipmentRequest(
    string ExpectedVersion, Guid ShipmentId, Guid AllocationId, string ExpectedAllocationVersion,
    string ExpectedLabelVersion, Guid MovementId, string Quantity, DateTimeOffset OccurredAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LogisticsPlanExcessUseV1>? PlanExcessUses = null,
    // AK-4 (KLN-D119): on a piece line <c>Quantity</c> is whole pieces and this is their physical kg (the label kg leaving);
    // required there, refused on a kg line.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? QuantityKg = null,
    // KIM-D66: on a kg line whose allocation is tracked in pieces, the pieces leaving (required there, refused otherwise).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PieceCount = null);

public sealed record RecordDeliveryRequest(
    string ExpectedVersion, Guid DeliveryId, Guid SourceShipmentId, string Quantity, DateTimeOffset OccurredAtUtc);

public interface ILogisticsRealizationServiceV1
{
    Task<LoadingInstructionResponse> RecordShipmentAsync(Guid instructionId, Guid lineId, RecordShipmentRequest request,
        LogisticsCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<LoadingInstructionResponse> RecordDeliveryAsync(Guid instructionId, Guid lineId, RecordDeliveryRequest request,
        LogisticsCommandMetadata metadata, CancellationToken cancellationToken = default);
}

public static class LogisticsRealizationApiV1
{
    public const string ShipmentsPath = LogisticsApiV1.InstructionDetailPath + "/lines/{lineId}/shipments";
    public const string DeliveriesPath = LogisticsApiV1.InstructionDetailPath + "/lines/{lineId}/deliveries";
}

public static class LogisticsRealizationCodesV1
{
    public const string Unavailable = "logistics_realization_unavailable";
    public const string AllocationSourceMismatch = "logistics_allocation_source_mismatch";
    public const string ShipmentExceedsLoaded = "logistics_shipment_exceeds_loaded";
    public const string DeliveryExceedsShipment = "logistics_delivery_exceeds_shipment";
    public const string ShipmentSourceInvalid = "logistics_shipment_source_invalid";
}

/// <summary>
/// Existing cross-module names consumed by definite shipment. These are contract pins, not a new grant:
/// the API host and Inventory remain the owners of registration, authorization and refusal semantics.
/// </summary>
public static class LogisticsRealizationDependenciesV1
{
    public const string InventoryPhysicalAllocationWritePermission = "inventory.physical-allocation.write";

    // InventoryDefiniteShipmentCodesV1.Status409Codes, pinned here without adding a Logistics -> Inventory
    // application reference. Only these closed owner refusals may become durable Logistics terminal attempts.
    public static IReadOnlySet<string> InventoryTerminalConflictCodes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "inventory_allocation_version_conflict",
        "inventory_label_version_conflict",
        "inventory_allocation_state_conflict",
        "inventory_allocation_label_mismatch",
        "inventory_allocation_insufficient",
        "inventory_label_not_releasable",
        "inventory_physical_stock_insufficient",
        "inventory_definite_shipment_owner_not_company",
        "inventory_definite_shipment_weighing_stock_short",
        "inventory_definite_shipment_weighing_pieces_remain",
        "inventory_definite_shipment_shortfall_approval_required",
        "inventory_definite_shipment_idempotency_conflict",
        "inventory_definite_shipment_concurrent_change",
    };
}

/// <summary>
/// API-host-owned atomic boundary. Use the SAME scoped Logistics store/context and a borrowed Inventory
/// participant on the same SQL connection/transaction. Operation stages writes, beforeCommit performs the
/// last fresh authority check, then the host alone commits. Any exception (including cancellation, a stock
/// refusal or lost authority) rolls back BOTH modules and clears tracked entities/pending audit drafts before
/// returning control. No post-commit authority check. Never retry the callback implicitly.
/// ExecuteDeliveryAsync is Logistics-only (also used to durably record a terminal refusal); it must not read,
/// enlist or mutate Inventory. No production connection, DB provisioning or grant is supplied by this contract.
/// </summary>
public interface ILogisticsRealizationTransactionRunnerV1
{
    Task<T> ExecuteShipmentAsync<T>(Guid companyId,
        Func<ILogisticsShipmentStockV1, CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task> beforeCommit, CancellationToken cancellationToken = default);

    Task<T> ExecuteDeliveryAsync<T>(Guid companyId, Func<CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task> beforeCommit, CancellationToken cancellationToken = default);

    /// <summary>SAT-D417: new approval/capacity usage must hold the same Serializable owner snapshot through final authority and commit.
    /// Legacy adapters fail closed; this never upgrades their capabilities by default.</summary>
    Task<T> ExecutePlanExcessAsync<T>(Guid companyId, Func<CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task> beforeCommit, CancellationToken cancellationToken = default) =>
        throw new LogisticsInstructionServiceException(503, LogisticsPlanExcessV1.Unavailable);
    Task<T> ExecutePlanExcessShipmentAsync<T>(Guid companyId, Func<ILogisticsShipmentStockV1, CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task> beforeCommit, CancellationToken cancellationToken = default) =>
        throw new LogisticsInstructionServiceException(503, LogisticsPlanExcessV1.Unavailable);
}

/// <summary>
/// Host adapter over existing Inventory owner reads and IInventoryDefiniteShipmentParticipantV1.
/// FindAllocationAsync must use the public authorized Sales-order-line allocation read, retain its independent
/// inventory.physical-allocation.write authority check, verify demand kind, and select exactly one allocation.
/// A full search window without a match is NOT a proven not-found: fail closed as unavailable. No raw table read.
/// StageAsync forwards the closed Inventory refusal status/code as LogisticsInstructionServiceException;
/// a staged result is not a commit. Delivery never invokes this port.
/// </summary>
public interface ILogisticsShipmentStockV1
{
    /// <summary>
    /// Takes <c>goymen:sales-order-line:{company}:{line}</c> on the shipment's own transaction, before the Sales line is read, so
    /// an order end (close / cancel) and a definite shipment of the same line never interleave. A refused lock is a 409
    /// <c>sales_order_line_busy</c> that records nothing.
    /// </summary>
    Task LockSalesOrderLineAsync(Guid salesOrderLineId, CancellationToken cancellationToken = default);

    Task<LogisticsShipmentAllocationV1?> FindAllocationAsync(Guid salesOrderId, Guid salesOrderLineId, Guid allocationId,
        CancellationToken cancellationToken = default);

    Task<LogisticsShipmentStockResultV1> StageAsync(LogisticsShipmentStockRequestV1 request, LogisticsWriteEnvelope envelope,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The Sales cash payment gate on the shipment's own transaction, before the sales order line lock and the stock (lock order:
    /// customer account, then order line). Null: the gate is not composed and today's flow applies.
    /// </summary>
    Task<SalesShipmentPaymentGateReadV1?> StagePaymentGateAsync(SalesShipmentPaymentStageRequestV1 request,
        SalesShipmentPaymentMetadataV1 metadata, CancellationToken cancellationToken = default) =>
        Task.FromResult<SalesShipmentPaymentGateReadV1?>(null);
}

public sealed record LogisticsShipmentAllocationV1(
    Guid CompanyId, Guid AllocationId, Guid LabelId, Guid SalesOrderId, Guid SalesOrderLineId, Guid ProductId,
    string? RemainingKg = null, int? RemainingPieces = null);

/// <summary>SAT-D319: the Settings delivery tolerance as the weighing tolerance reads it; null means no tolerance.</summary>
public sealed record LogisticsWeighingToleranceV1(decimal WarnPercent, decimal ApprovalPercent, decimal BlockPercent);

public interface ILogisticsWeighingTolerancePortV1
{
    Task<LogisticsWeighingToleranceV1?> FindAsync(Guid companyId, DateOnly effectiveOn, CancellationToken cancellationToken = default);
}

public sealed record LogisticsShipmentStockRequestV1(
    Guid CompanyId, Guid ShipmentId, Guid LoadingInstructionId, Guid LoadingInstructionLineId,
    Guid AllocationId, string ExpectedAllocationVersion, Guid LabelId, string ExpectedLabelVersion,
    Guid MovementId, string QuantityKg, DateTimeOffset OccurredAtUtc, int? PieceCount = null, string? WeighingExcessKg = null,
    string? WeighingDifferenceLimit = null);

public sealed record LogisticsShipmentStockResultV1(
    Guid CompanyId, Guid ShipmentId, Guid AllocationId, Guid LabelId, Guid MovementId, Guid OutboxMessageId,
    bool IsReplay, string OriginalCorrelationId);

public static class LogisticsRealizationJson
{
    public static RecordShipmentRequest ReadShipment(string json)
    {
        var request = JsonSerializer.Deserialize<RecordShipmentRequest>(json, LogisticsJson.Options)
            ?? throw new JsonException("Request body is required.");
        Validate(request);
        return request;
    }

    public static RecordDeliveryRequest ReadDelivery(string json)
    {
        var request = JsonSerializer.Deserialize<RecordDeliveryRequest>(json, LogisticsJson.Options)
            ?? throw new JsonException("Request body is required.");
        Validate(request);
        return request;
    }

    public static void Validate(RecordShipmentRequest request)
    {
        RequireVersion(request.ExpectedVersion);
        RequireVersion(request.ExpectedAllocationVersion);
        RequireVersion(request.ExpectedLabelVersion);
        if (request.ShipmentId == Guid.Empty || request.AllocationId == Guid.Empty || request.MovementId == Guid.Empty)
        {
            throw new JsonException("Shipment identities are required.");
        }

        RequireQuantityAndTime(request.Quantity, request.OccurredAtUtc);
        if (request.QuantityKg is not null) RequireQuantityAndTime(request.QuantityKg, request.OccurredAtUtc);
    }

    public static void Validate(RecordDeliveryRequest request)
    {
        RequireVersion(request.ExpectedVersion);
        if (request.DeliveryId == Guid.Empty || request.SourceShipmentId == Guid.Empty)
        {
            throw new JsonException("Delivery and source shipment identities are required.");
        }

        RequireQuantityAndTime(request.Quantity, request.OccurredAtUtc);
    }

    private static void RequireVersion(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 19 || text[0] is < '1' or > '9'
            || text.Any(character => character is < '0' or > '9')
            || !long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            throw new JsonException("Version must be canonical positive integer text.");
        }
    }

    private static void RequireQuantityAndTime(string text, DateTimeOffset occurredAtUtc)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 128 || text[0] == '.' || text[^1] == '.'
            || text.Count(character => character == '.') > 1
            || text.Any(character => character != '.' && character is not (>= '0' and <= '9'))
            || !text.Any(character => character is >= '1' and <= '9')
            || occurredAtUtc == default || occurredAtUtc.Offset != TimeSpan.Zero)
        {
            throw new JsonException("Exact positive decimal quantity and UTC event time are required.");
        }
    }
}

/// <summary>
/// SAT-D344: Settings publishes the weighing-difference approval rate as a PERCENT ("0.5" is 0.5%); Inventory's definite shipment
/// takes it as a RATIO ("0.005"). This is the only place the two meet. Null (unreadable or out of range) sends nothing, so
/// Inventory keeps refusing as before.
/// </summary>
public static class LogisticsWeighingDifferenceLimit
{
    public static string? RatioText(decimal? ratePercent) => ratePercent is { } percent && percent > 0m && percent <= 100m
        ? (percent / 100m).ToString("0.########", System.Globalization.CultureInfo.InvariantCulture)
        : null;
}
