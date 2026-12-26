namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

internal sealed class CustomerReturnSendBackRow : ILogisticsTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid SendBackId { get; set; }
    public Guid CustomerReturnId { get; set; }
    public int QuantityUnit { get; set; }
    public decimal Quantity { get; set; }
    public int? PieceCount { get; set; }
    public decimal? MeasuredKg { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset OccurredAtUtc { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
    public Guid? InventoryMovementId { get; set; }
    public int Status { get; set; }
    public long Version { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public string CreateKeyHash { get; set; } = string.Empty;
    public string CreateRequestHash { get; set; } = string.Empty;
    public string CreateCorrelationId { get; set; } = string.Empty;
    public string? CancelledBy { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public string? CancellationReason { get; set; }
    public string? CancelKeyHash { get; set; }
    public string? CancelRequestHash { get; set; }
    public string? CancelCorrelationId { get; set; }
}
