namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>AG-081: the request and decision of one shipment cancellation; the share itself records the effect.</summary>
internal sealed class ShipmentCancellationRow : ILogisticsTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid CancellationId { get; set; }
    public Guid InstructionId { get; set; }
    public Guid ShipmentId { get; set; }
    public string Reason { get; set; } = "";
    public string RequestedBy { get; set; } = "";
    public DateTimeOffset RequestedAtUtc { get; set; }
    public int Status { get; set; }
    public long Version { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionNote { get; set; }
    public DateOnly? ReturnVerifiedOn { get; set; }
    public string? ReturnReference { get; set; }
    public string? OfficialDocumentNumber { get; set; }
    public DateOnly? OfficialDocumentIssuedOn { get; set; }
    public Guid? InventoryMovementId { get; set; }
}
