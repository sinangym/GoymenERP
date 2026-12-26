using GoymenERP.Modules.Logistics.Domain.Loading;

namespace GoymenERP.Modules.Logistics.Application.Contracts;

/// <summary>AG-081: request and decision of the full cancellation of an uninvoiced definite shipment.</summary>
public static class LogisticsShipmentCancellationV1
{
    public const string RequestCommand = "logistics.shipment-cancellation.request.v1";
    public const string ApproveCommand = "logistics.shipment-cancellation.approve.v1";
    public const string RejectCommand = "logistics.shipment-cancellation.reject.v1";
    public const string AlreadyRequested = "logistics_shipment_cancel_already_requested";
    public const string Invoiced = "logistics_shipment_cancel_invoiced";
    public const string CostRecorded = "logistics_shipment_cancel_cost_recorded";
    public const string Invalid = "validation_failed";
}

public sealed record RequestShipmentCancellationV1(Guid CancellationId, Guid ShipmentId, string ExpectedInstructionVersion, string Reason);
public sealed record ShipmentReturnEvidenceV1(DateOnly VerifiedOn, string Reference);
public sealed record OfficialDispatchCancellationDocumentV1(string Number, DateOnly IssuedOn);
public sealed record ApproveShipmentCancellationV1(string ExpectedVersion, Guid InventoryMovementId, ShipmentReturnEvidenceV1? GoodsReturn = null,
    OfficialDispatchCancellationDocumentV1? OfficialDocument = null, string? Note = null);
public sealed record RejectShipmentCancellationV1(string ExpectedVersion, string? Note = null);

/// <summary><see cref="OfficialDocumentRequired"/> tells the screen which document the approval needs.</summary>
public sealed record ShipmentCancellationViewV1(Guid CompanyId, Guid CancellationId, Guid InstructionId, Guid ShipmentId, string Status,
    string Version, string Reason, string RequestedBy, DateTimeOffset RequestedAtUtc, string? DecidedBy, DateTimeOffset? DecidedAtUtc,
    string? Note, ShipmentReturnEvidenceV1? GoodsReturn, OfficialDispatchCancellationDocumentV1? OfficialDocument,
    IReadOnlyList<string> EDispatchNumbers, bool OfficialDocumentRequired, bool IsReplay, string OriginalCorrelationId);
public sealed record ShipmentCancellationListV1(Guid CompanyId, Guid InstructionId, IReadOnlyList<ShipmentCancellationViewV1> Items);
