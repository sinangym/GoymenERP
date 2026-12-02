namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>Append-only material quantity shares. The legacy whole-receipt binding and its unique keys remain intact.</summary>
internal sealed class PurchaseInvoiceUnorderedMaterialShareBindingRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid InvoiceLineId { get; set; }
    public long SourceInvoiceVersion { get; set; }
    public Guid ReviewId { get; set; }
    public string ReviewSha256 { get; set; } = string.Empty;
    public Guid AcceptanceId { get; set; }
    public Guid AcceptanceLineId { get; set; }
    public long AcceptanceVersion { get; set; }
    public Guid ReceiptId { get; set; }
    public decimal Quantity { get; set; }
}
