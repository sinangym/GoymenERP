using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchaseIncomingInvoiceMatchSource
{
    /// <summary>
    /// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4 "Mal kabul atlansın"): reads each service-line share
    /// from the approved order line itself — a service (HZM) line has no goods receipt. The expected net is the order price times
    /// the invoiced quantity through the same commercial calculator the goods match uses; the quantity already bound by other
    /// invoices is read here and re-checked by the store under the same order lock.
    /// </summary>
    public async Task<PurchaseIncomingInvoiceMatchSourceV1> ReadWithServiceLinesAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<PurchaseInvoiceReceiptSelectionV1> selected, IReadOnlyList<PurchaseInvoiceAdditionalCostSelectionV1> expenses,
        IReadOnlyList<PurchaseInvoiceServiceLineSelectionV1> serviceLines, CancellationToken cancellationToken = default)
    {
        var source = await ReadWithAdditionalCostsAsync(invoice, selected, expenses, cancellationToken);
        if (serviceLines.Count == 0) return source;
        if (invoice.OfficialRate is not null)
            throw new PurchasingRuleException(PurchaseIncomingInvoice.ServiceLineRateDayPending,
                "Dövizli faturada hizmet satırının kontrol kuru günü karara bağlanmadı; eşleştirme yapılmaz.");
        var matches = new List<PurchaseInvoiceServiceLineMatch>();
        foreach (var item in serviceLines)
        {
            cancellationToken.ThrowIfCancellationRequested(); RequireScope(invoice.CompanyId);
            var line = invoice.Lines.SingleOrDefault(x => x.Id == item.InvoiceLineId) ?? throw Mismatch();
            var quantity = Quantity(item.Quantity);
            var order = await context.Orders.AsNoTracking().Where(row => row.Id == item.PurchaseOrderId)
                .Select(row => new { row.CompanyId, row.Id, row.Status, row.Version, row.SupplierPartyId, row.CompanyAccountId, row.CurrencyId })
                .SingleOrDefaultAsync(cancellationToken);
            RequireScope(invoice.CompanyId);
            var orderLine = await context.OrderLines.AsNoTracking()
                .Where(row => row.OrderId == item.PurchaseOrderId && row.LineId == item.PurchaseOrderLineId)
                .Select(row => new { row.CompanyId, row.IsService, row.Kind, row.ProductId, row.UnitId, row.Ordered, row.Cancelled, row.Closed,
                    row.UnitIsKilogram, row.UnitIsMeasure })
                .SingleOrDefaultAsync(cancellationToken);
            RequireScope(invoice.CompanyId);
            if (order is null || orderLine is null || order.CompanyId != invoice.CompanyId || orderLine.CompanyId != invoice.CompanyId
                || order.Status != (int)PurchaseOrderStatus.Approved || order.SupplierPartyId != invoice.SupplierPartyId
                || order.CompanyAccountId != invoice.CompanyAccountId || (order.CurrencyId is not null && order.CurrencyId != invoice.CurrencyId)
                || !orderLine.IsService || orderLine.Kind != (int)PurchaseOrderLineKind.General
                || orderLine.ProductId != line.ProductId || orderLine.UnitId != line.UnitId) throw Mismatch();
            var price = await prices.GetAsync(invoice.CompanyId, item.PurchaseOrderId, item.PurchaseOrderLineId, cancellationToken);
            RequireScope(invoice.CompanyId);
            if (price.CompanyId != invoice.CompanyId || price.PurchaseOrderId != item.PurchaseOrderId
                || price.PurchaseOrderLineId != item.PurchaseOrderLineId) throw Mismatch();
            RequirePriced(price);
            if (price.Outcome != PurchaseOrderLineCostOutcomeV1.Known || price.Price is not { } value
                || price.OrderVersion != order.Version) throw Unavailable();
            if (value.ProductId != line.ProductId || value.LineUnitId != line.UnitId || value.PriceUnitId != line.UnitId
                || value.UnitPrice.CurrencyId != invoice.CurrencyId) throw Mismatch();
            var billed = await context.InvoiceServiceLineBindings.AsNoTracking()
                .Where(row => row.OrderId == item.PurchaseOrderId && row.OrderLineId == item.PurchaseOrderLineId)
                .SumAsync(row => (decimal?)row.Quantity, cancellationToken) ?? 0m;
            RequireScope(invoice.CompanyId);
            decimal expected;
            try { expected = CommercialLinePriceCalculator.ExactLineAmount(quantity, value.UnitPrice.Amount,
                value.DiscountPercent, value.DiscountAmount, value.DeferralPercent, value.DeferralAmount); }
            catch (Exception exception) when (exception is ArgumentException or OverflowException) { throw Unavailable(); }
            // #1293 A P2-1 / P3-2 (Uygulama ayrıntısı, geri alınabilir): the cap is ordered − cancelled − closed and the share keeps
            // the order line unit kind's scale; the store re-reads both under the same order lock.
            matches.Add(new PurchaseInvoiceServiceLineMatch(invoice.CompanyId, line.Id, order.Id, item.PurchaseOrderLineId, order.Version,
                order.SupplierPartyId, order.CompanyAccountId, invoice.CurrencyId, line.ProductId, line.UnitId, quantity, expected,
                PurchasingStore.InvoiceableServiceQuantity(orderLine.Ordered, orderLine.Cancelled, orderLine.Closed), billed,
                PurchasingStore.ServiceShareScale(orderLine.UnitIsKilogram, orderLine.UnitIsMeasure)));
        }
        RequireScope(invoice.CompanyId);
        return source with { ServiceLines = matches };
    }
}
