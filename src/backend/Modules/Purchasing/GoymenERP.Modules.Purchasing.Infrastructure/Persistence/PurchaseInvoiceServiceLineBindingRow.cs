namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4 "Mal kabul atlansın"): an incoming invoice line's share
/// of a service (HZM) purchase order line, bound to the order line itself because a service line has no goods receipt. Append-only;
/// the sum of a line's shares never exceeds its ordered quantity (checked under the order line lock).
/// </summary>
internal sealed class PurchaseInvoiceServiceLineBindingRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid InvoiceLineId { get; set; }
    public Guid OrderId { get; set; }
    public Guid OrderLineId { get; set; }
    public long OrderVersion { get; set; }
    public decimal Quantity { get; set; }
}
