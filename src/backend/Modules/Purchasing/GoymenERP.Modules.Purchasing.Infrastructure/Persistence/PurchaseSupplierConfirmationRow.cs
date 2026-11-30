namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

internal sealed class PurchaseSupplierConfirmationRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public long OrderVersion { get; set; }
    public string RecordJson { get; set; } = string.Empty;
    public string RecordHash { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}
