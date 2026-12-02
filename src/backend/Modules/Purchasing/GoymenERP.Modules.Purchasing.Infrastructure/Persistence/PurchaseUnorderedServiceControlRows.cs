namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>One native immutable delivery-control decision and its original idempotency receipt.</summary>
internal sealed class PurchaseUnorderedServiceControlRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ControlId { get; set; }
    public Guid AcceptanceId { get; set; }
    public Guid AcceptanceLineId { get; set; }
    public long AcceptanceVersion { get; set; }
    public string KeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public string RecordJson { get; set; } = string.Empty;
    public string RecordHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>Native partial service quantity claim; no PO or physical Inventory receipt foreign key.</summary>
internal sealed class PurchaseInvoiceUnorderedServiceBindingRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid InvoiceLineId { get; set; }
    public long SourceInvoiceVersion { get; set; }
    public Guid AcceptanceId { get; set; }
    public Guid AcceptanceLineId { get; set; }
    public long AcceptanceVersion { get; set; }
    public Guid ControlId { get; set; }
    public string ControlSha256 { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
}
