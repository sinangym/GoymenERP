namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>Native invoice match ledger extension for a whole genuine NOPO receipt. Existing PO foreign keys remain unchanged.</summary>
internal sealed class PurchaseInvoiceUnorderedReceiptBindingRow : IPurchasingTenantRow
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
