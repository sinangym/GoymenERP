namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;

/// <summary>
/// URT-D113: a plan whose sales order was cancelled, and what its planner decided. Written once by the cancellation and answered once;
/// a plan waits for at most one decision at a time. Never deleted.
/// </summary>
internal sealed class SalesCancellationRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public Guid PlanId { get; set; }
    public Guid SalesOrderId { get; set; }
    public Guid SalesOrderLineId { get; set; }
    public DateTimeOffset CancelledAtUtc { get; set; }
    public string CancelledBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public int? Decision { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
}
