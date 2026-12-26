using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchaseIncomingInvoiceMatchSource
{
    /// <summary>
    /// ALS-D157: what went back from the receipts of one order line and that no invoice has settled yet. A receipt whose remaining
    /// goods are all billed is settled: its supplier already left the returned goods out. So is what a closed invoice was explained with.
    /// </summary>
    private async Task<decimal> ReadUnbilledReturnsAsync(Guid companyId, Guid orderId, Guid orderLineId, CancellationToken cancellationToken)
    {
        var steps = await context.ReceiptAdjustments.AsNoTracking().Where(row => row.OrderId == orderId && row.LineId == orderLineId)
            .Select(row => new { row.AdjustmentId, row.AcceptanceId, row.UndoQuantity, row.IsSupplierReturn }).ToListAsync(cancellationToken);
        var receipts = steps.Where(step => step.IsSupplierReturn).Select(step => step.AcceptanceId).Distinct().ToArray();
        if (receipts.Length == 0) return 0m;
        var accepted = await context.Acceptances.AsNoTracking().Where(row => receipts.Contains(row.AcceptanceId))
            .Select(row => new { row.AcceptanceId, row.Quantity }).ToListAsync(cancellationToken);
        var billed = await context.InvoiceReceiptBindings.AsNoTracking().Where(row => receipts.Contains(row.AcceptanceId))
            .Select(row => new { row.AcceptanceId, row.Quantity }).ToListAsync(cancellationToken);
        var supplier = await context.Orders.AsNoTracking().Where(row => row.Id == orderId).Select(row => row.SupplierPartyId).SingleAsync(cancellationToken);
        var settled = PurchaseInvoiceClosureUses.Settled(await PurchaseInvoiceClosureUses.ReadAsync(context, companyId, [supplier], cancellationToken));
        var invoicedReturns = (await PurchaseReturnedGoodsSource.ReadAsync(context, receipts, cancellationToken)).ToDictionary(item => item.ReturnId, item => item.Invoiced ?? 0m);
        return accepted.Sum(receipt =>
        {
            var own = steps.Where(step => step.AcceptanceId == receipt.AcceptanceId).ToArray();
            var invoiced = billed.Where(row => row.AcceptanceId == receipt.AcceptanceId).Sum(row => row.Quantity);
            return invoiced > 0m && invoiced >= receipt.Quantity - own.Sum(step => step.UndoQuantity)
                ? 0m : own.Where(step => step.IsSupplierReturn).Sum(step =>
                    Math.Max(0m, step.UndoQuantity - invoicedReturns.GetValueOrDefault(step.AdjustmentId) - settled.GetValueOrDefault(step.AdjustmentId)));
        });
    }

    public async Task<IReadOnlyList<PurchaseInvoiceReturnedGoods>> ReadReturnedGoodsAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<PurchaseInvoiceReturnSelectionV1> selected, Guid? previousInvoiceId, CancellationToken cancellationToken = default)
    {
        RequireScope(invoice.CompanyId);
        if (context.Database.CurrentTransaction is null) throw Unavailable();
        var goods = new List<PurchaseInvoiceReturnedGoods>();
        var uses = await PurchaseInvoiceClosureUses.ReadAsync(context, invoice.CompanyId, [invoice.SupplierPartyId], cancellationToken);
        RequireScope(invoice.CompanyId);
        // A waiting invoice whose other goods went back too: what it and its chain took of the returns is its own.
        var own = invoice.Status == PurchaseIncomingInvoiceStatus.AwaitingCorrection ? invoice.Id : previousInvoiceId;
        // The earlier wrong invoice: waiting for a corrected one, for these goods, and not yet followed by another.
        if (previousInvoiceId is { } previous && (uses.SingleOrDefault(use => use.Id == previous) is not { } earlier
            || earlier.Status != PurchaseIncomingInvoiceStatus.AwaitingCorrection || earlier.CompanyAccountId != invoice.CompanyAccountId
            || earlier.CurrencyId != invoice.CurrencyId || uses.Any(use => use.Closure!.PreviousInvoiceId == previous)
            || !earlier.Closure!.Returns.Any(goods => selected.Any(item => item.SupplierReturnId == goods.SupplierReturnId))))
            throw NotAwaiting();
        foreach (var item in selected)
        {
            var row = await (from step in context.ReceiptAdjustments.AsNoTracking()
                             join accepted in context.Acceptances.AsNoTracking() on step.AcceptanceId equals accepted.AcceptanceId
                             join order in context.Orders.AsNoTracking() on step.OrderId equals order.Id
                             join line in context.OrderLines.AsNoTracking() on new { step.OrderId, step.LineId } equals new { line.OrderId, line.LineId }
                             where step.AdjustmentId == item.SupplierReturnId && step.OrderId == item.PurchaseOrderId && step.IsSupplierReturn
                             select new
                             {
                                 step.CompanyId, step.AcceptanceId, step.LineId, step.UndoQuantity, order.SupplierPartyId, order.CompanyAccountId,
                                 order.CurrencyId, line.ProductId, line.UnitId, accepted.Quantity,
                                 Undone = context.ReceiptAdjustments.Where(other => other.AcceptanceId == step.AcceptanceId)
                                     .Sum(other => (decimal?)other.UndoQuantity) ?? 0m,
                                 Billed = context.InvoiceReceiptBindings.Where(other => other.AcceptanceId == step.AcceptanceId)
                                     .Sum(other => (decimal?)other.Quantity) ?? 0m,
                             }).SingleOrDefaultAsync(cancellationToken);
            RequireScope(invoice.CompanyId);
            // Goods another invoice billed before they went back are settled by a return invoice, not by closing this one.
            if (row is null || row.CompanyId != invoice.CompanyId || row.SupplierPartyId != invoice.SupplierPartyId
                || row.CompanyAccountId != invoice.CompanyAccountId || row.CurrencyId != invoice.CurrencyId
                || row.Billed > row.Quantity - row.Undone) throw Mismatch();
            // The goods of another receipt may still be here: their invoice is owed, whatever went back from this one.
            if (row.AcceptanceId != item.GoodsAcceptanceId)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.ReturnOfOtherReceipt, "Seçilen iade, bu faturanın kabulünden yapılmamış.");
            var source = (await PurchaseReturnedGoodsSource.ReadAsync(context, [row.AcceptanceId], cancellationToken)).Single(entry => entry.ReturnId == item.SupplierReturnId);
            RequireScope(invoice.CompanyId);
            if (source.Uninvoiced is not { } uninvoiced)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.ReturnedGoodsSourceUnknown,
                    "Seçilen iadenin faturalı mı faturasız mı maldan olduğu kayıtta yok.");
            // Goods another invoice billed: this invoice is the one of the goods that stayed, and it is owed.
            if (uninvoiced == 0m)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.ReturnedGoodsBilled, "Seçilen iade, başka bir faturada faturalanmış maldan yapılmış.");
            // The corrected invoice came: whatever is sent after it corrects nothing.
            if (previousInvoiceId is not null && row.Billed > 0m && row.Billed >= row.Quantity - row.Undone) throw NotAwaiting();
            var open = uninvoiced - PurchaseInvoiceClosureUses.Taken(uses, item.SupplierReturnId, own);
            if (open <= 0m)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.ReturnAlreadyUsed, "Seçilen iade başka bir faturanın kapatılmasında kullanılmış.");
            goods.Add(new(item.SupplierReturnId, row.AcceptanceId, item.PurchaseOrderId, row.LineId, row.ProductId, row.UnitId, open));
        }

        return goods;

        static PurchasingRuleException NotAwaiting() => new(PurchaseIncomingInvoice.PreviousNotAwaitingCorrection,
            "Seçilen önceki fatura bu mal için düzeltilmiş fatura beklemiyor.");
    }
}
