namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// One cancelled invoice whose cost left the average again (YOL-D253). The application and its receipt effects stay as recorded;
/// while this row exists the effects no longer count, so a corrected invoice can take the same receipt share.
/// </summary>
internal sealed class PurchaseInvoiceCostReversalRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid SourceEventId { get; set; }
    public Guid CancellationId { get; set; }
    public string RequestSha256 { get; set; } = string.Empty;
    public string ResultJson { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public DateOnly CancelledOn { get; set; }
    public string CancelledBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}
