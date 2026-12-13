namespace GoymenERP.Modules.Purchasing.Domain.Invoices;

/// <summary>
/// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4 "Mal kabul atlansın"; KIM-D67, KIM-D108, KIM-D125): an
/// invoice line's share of a service (HZM) purchase order line. A service line has no goods receipt, so the share is bound to the
/// order line itself; the owner reads the order's supplier, account, currency, approved version, product, unit, the invoiceable
/// quantity, the quantity other invoices already bound and the exact expected net from the order price — never from the client.
/// The three-way control (quantity, price) is the goods match's; a difference waits for the existing variance approval.
/// <para>
/// #1293 A P2-1: <see cref="InvoiceableQuantity"/> is the order line's ordered − cancelled − closed quantity (a closed or cancelled
/// service is never invoiced). #1293 A P3-2: <see cref="QuantityScale"/> is the order line unit kind's scale (sefer/adet whole,
/// kg 3); the share is held to it. Uygulama ayrıntısı (geri alınabilir).
/// </para>
/// </summary>
public sealed record PurchaseInvoiceServiceLineMatch(Guid CompanyId, Guid InvoiceLineId, Guid OrderId, Guid OrderLineId,
    long OrderVersion, Guid SupplierPartyId, Guid CompanyAccountId, Guid CurrencyId, Guid ProductId, Guid UnitId,
    decimal Quantity, decimal ExpectedNet, decimal InvoiceableQuantity, decimal PreviouslyInvoicedQuantity, int QuantityScale);

public sealed partial class PurchaseIncomingInvoice
{
    /// <summary>
    /// B2c-2: a foreign-currency invoice with a service-line share is refused — the goods control rate is the bulletin of the
    /// receipt day and a service line has none; which day applies is an open money policy (NEEDS-SINAN), never guessed.
    /// </summary>
    public const string ServiceLineRateDayPending = "purchasing_invoice_service_line_rate_day_pending";

    /// <summary>#1293 A P3-1: the shares would bill a service order line beyond its invoiceable (ordered − cancelled − closed) quantity.</summary>
    public const string ServiceLineOverInvoiced = "purchasing_invoice_service_line_over_invoiced";

    public IReadOnlyList<PurchaseInvoiceServiceLineMatch> ServiceLineMatches { get; private set; } = [];

    private PurchaseInvoiceServiceLineMatch[] ValidateServiceLineShares(IEnumerable<PurchaseInvoiceServiceLineMatch>? serviceLines)
    {
        var frozen = serviceLines?.ToArray() ?? [];
        if (frozen.Length == 0) return frozen;
        if (frozen.Any(x => x is null) || frozen.Select(x => (x.InvoiceLineId, x.OrderId, x.OrderLineId)).Distinct().Count() != frozen.Length)
            throw new ArgumentException("Hizmet satırı payı yalnız bir kez eşleştirilir.");
        if (OfficialRate is not null)
            throw new PurchasingRuleException(ServiceLineRateDayPending,
                "Dövizli faturada hizmet satırının kontrol kuru günü karara bağlanmadı; eşleştirme yapılmaz.");
        foreach (var item in frozen)
        {
            var line = Lines.SingleOrDefault(x => x.Id == item.InvoiceLineId);
            if (item.CompanyId != CompanyId || item.OrderId == Guid.Empty || item.OrderLineId == Guid.Empty || item.OrderVersion < 1
                || item.SupplierPartyId != SupplierPartyId || item.CompanyAccountId != CompanyAccountId || item.CurrencyId != CurrencyId
                || item.Quantity <= 0 || item.Quantity > MaximumStoredQuantity || decimal.Round(item.Quantity, MaximumStoredScale) != item.Quantity
                || item.ExpectedNet < 0 || item.InvoiceableQuantity < 0 || item.PreviouslyInvoicedQuantity < 0
                || item.QuantityScale is < 0 or > MaximumStoredScale
                || line is null || line.LinePurpose != "service" || line.ServiceTypeId is not null || line.ExpenseTypeId is not null
                || line.ProductId != item.ProductId || line.UnitId != item.UnitId)
                throw new PurchasingRuleException(SourceMismatch, "Hizmet satırı payı faturanın carisi, para birimi veya kalemiyle uyuşmuyor.");
            // #1293 A P3-2: the share is held to its unit's scale (a trip or a piece is whole, like a goods piece line).
            if (decimal.Round(item.Quantity, item.QuantityScale) != item.Quantity)
                throw new PurchasingRuleException(item.QuantityScale == 0 ? PieceQuantityInvalid : SourceMismatch,
                    "Hizmet satırı payı biriminin ondalık ölçeğini aşıyor.");
        }
        foreach (var group in frozen.GroupBy(x => (x.OrderId, x.OrderLineId)))
        {
            var first = group.First();
            if (group.Any(x => x.OrderVersion != first.OrderVersion || x.InvoiceableQuantity != first.InvoiceableQuantity
                    || x.PreviouslyInvoicedQuantity != first.PreviouslyInvoicedQuantity || x.QuantityScale != first.QuantityScale))
                throw new PurchasingRuleException(SourceMismatch, "Hizmet satırı payları aynı sipariş satırı olgularını taşımalı.");
            if (first.PreviouslyInvoicedQuantity + group.Sum(x => x.Quantity) > first.InvoiceableQuantity)
                throw new PurchasingRuleException(ServiceLineOverInvoiced,
                    "Hizmet satırının faturalanan toplamı siparişin iptal ve kapanış dışı miktarını aşamaz.");
        }
        return frozen;
    }
}
