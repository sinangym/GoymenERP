using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingStore
{
    /// <summary>
    /// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4): re-reads each service-line share's order and line
    /// under the match's order lock and refuses the save when the order version, supplier, account, currency, product, unit or the
    /// quantity still open for invoicing changed since the owner read; nothing is written then.
    /// </summary>
    private async Task<List<PurchaseInvoiceServiceLineBindingRow>> PrepareServiceLineInvoiceBindingsAsync(PurchaseIncomingInvoice invoice,
        Guid[] lockedOrders, CancellationToken token)
    {
        var rows = new List<PurchaseInvoiceServiceLineBindingRow>();
        foreach (var group in invoice.ServiceLineMatches.GroupBy(match => (match.OrderId, match.OrderLineId)))
        {
            var first = group.First();
            if (!lockedOrders.Contains(first.OrderId)) throw new InvalidOperationException("Fatura bağı sipariş kilidi gerektirir.");
            var order = await dbContext.Orders.AsNoTracking().SingleOrDefaultAsync(row => row.Id == first.OrderId, token);
            var line = await dbContext.OrderLines.AsNoTracking()
                .SingleOrDefaultAsync(row => row.OrderId == first.OrderId && row.LineId == first.OrderLineId, token);
            var billed = await dbContext.InvoiceServiceLineBindings.AsNoTracking()
                .Where(row => row.OrderId == first.OrderId && row.OrderLineId == first.OrderLineId)
                .SumAsync(row => (decimal?)row.Quantity, token) ?? 0m;
            if (order is null || line is null || order.Version != first.OrderVersion || order.Status != (int)PurchaseOrderStatus.Approved
                || order.SupplierPartyId != invoice.SupplierPartyId || order.CompanyAccountId != invoice.CompanyAccountId
                || order.CurrencyId != invoice.CurrencyId || !line.IsService || line.Kind != (int)PurchaseOrderLineKind.General
                || line.ProductId != first.ProductId || line.UnitId != first.UnitId || line.Ordered != first.OrderedQuantity
                || billed != first.PreviouslyInvoicedQuantity || billed + group.Sum(match => match.Quantity) > line.Ordered)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.SourceMismatch, "Faturalanan hizmet satırı kaynağı değişti.");
            rows.AddRange(group.Select(match => new PurchaseInvoiceServiceLineBindingRow
            {
                CompanyId = invoice.CompanyId, InvoiceId = invoice.Id, InvoiceLineId = match.InvoiceLineId,
                OrderId = match.OrderId, OrderLineId = match.OrderLineId, OrderVersion = match.OrderVersion, Quantity = match.Quantity,
            }));
        }
        return rows;
    }
}
