using System.Runtime.ExceptionServices;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchaseIncomingInvoiceMatchSource
{
    /// <summary>
    /// ALS-D168: the receipts of a waiting invoice and the documents that can correct it. The settling command reads it under the orders'
    /// locks; the page reads the same without them.
    /// </summary>
    public async Task<PurchaseInvoiceCorrectionSourceV1> ReadCorrectionAsync(PurchaseIncomingInvoice invoice, CancellationToken cancellationToken = default)
    {
        try { return await ReadCorrectionSourceAsync(invoice, cancellationToken); }
        // Inside a command the lost deadlock itself has to reach the store: it answers "somebody else was faster" (409), not "unavailable".
        catch (InvalidOperationException failure) when (context.Database.CurrentTransaction is not null && PurchasingStore.MixedDeadlock(failure))
        {
            ExceptionDispatchInfo.Throw(failure.GetBaseException());
            throw;
        }
    }

    private async Task<PurchaseInvoiceCorrectionSourceV1> ReadCorrectionSourceAsync(PurchaseIncomingInvoice invoice, CancellationToken cancellationToken)
    {
        RequireScope(invoice.CompanyId);
        var receipts = invoice.Closure?.Returns.Select(item => item.AcceptanceId).Distinct().ToArray() ?? [];
        var rows = await (from accepted in context.Acceptances.AsNoTracking()
                          join order in context.Orders.AsNoTracking() on accepted.OrderId equals order.Id
                          join line in context.OrderLines.AsNoTracking() on new { accepted.OrderId, accepted.LineId } equals new { line.OrderId, line.LineId }
                          where receipts.Contains(accepted.AcceptanceId)
                          orderby accepted.RecordedAtUtc, accepted.AcceptanceId
                          select new { accepted.CompanyId, accepted.AcceptanceId, accepted.RecordedAtUtc, accepted.Quantity, accepted.OrderId, accepted.LineId,
                              order.DocumentNumber, line.LineNo, line.ProductId, line.UnitId }).ToArrayAsync(cancellationToken);
        if (rows.Length != receipts.Length || rows.Any(row => row.CompanyId != invoice.CompanyId)) throw Unavailable();
        var steps = await context.ReceiptAdjustments.AsNoTracking().Where(row => receipts.Contains(row.AcceptanceId))
            .Select(row => new { row.AcceptanceId, row.UndoQuantity, row.IsSupplierReturn }).ToListAsync(cancellationToken);
        var bound = await context.InvoiceReceiptBindings.AsNoTracking().Where(row => receipts.Contains(row.AcceptanceId))
            .Select(row => new { row.InvoiceId, row.AcceptanceId, row.Quantity }).ToListAsync(cancellationToken);
        var documents = (await PurchaseSupplierReturnPendingReadPort.ReadInvoicesAsync(context, invoice.CompanyId,
            [.. bound.Select(row => row.InvoiceId).Distinct()], cancellationToken)).Values.Select(item => item.Restore()).ToArray();
        var final = documents.Where(item => PurchaseInvoiceRealizationRule.CountsTowardRealization(item.Status)).Select(item => item.Id).ToHashSet();
        var uses = await PurchaseInvoiceClosureUses.ReadAsync(context, invoice.CompanyId, [invoice.SupplierPartyId], cancellationToken);
        var chains = PurchaseInvoiceClosureUses.Chains(uses);
        var own = chains.GetValueOrDefault(invoice.Id, invoice.Id);
        var result = new List<PurchaseInvoiceCorrectionReceiptV1>();
        foreach (var row in rows)
        {
            var undone = steps.Where(step => step.AcceptanceId == row.AcceptanceId).ToArray();
            var returned = undone.Where(step => step.IsSupplierReturn).Sum(step => step.UndoQuantity);
            var accepted = row.Quantity - undone.Where(step => !step.IsSupplierReturn).Sum(step => step.UndoQuantity);
            result.Add(new(row.OrderId, row.DocumentNumber, row.LineNo, row.AcceptanceId, row.RecordedAtUtc, row.ProductId, row.UnitId, accepted, returned,
                accepted - returned, bound.Where(item => item.AcceptanceId == row.AcceptanceId && final.Contains(item.InvoiceId)).Sum(item => item.Quantity),
                await ExpectedAsync(row.OrderId, row.LineId, row.UnitId, accepted - returned)));
        }

        RequireScope(invoice.CompanyId);
        return new(result, [.. documents.Where(invoice.IsCorrectedBy).OrderBy(item => item.RecordedAtUtc).ThenBy(item => item.Id)],
            uses.Where(use => chains[use.Id] != own && use.Closure!.Correction is not null).Select(use => use.Closure!.Correction!.Current.CorrectedInvoiceId).ToHashSet());

        // The order's own price of the goods that stayed. A price Purchasing cannot say for this unit stays unknown.
        async Task<decimal?> ExpectedAsync(Guid orderId, Guid lineId, Guid unitId, decimal remaining)
        {
            var price = await prices.GetAsync(invoice.CompanyId, orderId, lineId, cancellationToken);
            RequireScope(invoice.CompanyId);
            if (price.Outcome != PurchaseOrderLineCostOutcomeV1.Known || price.Price is not { } value || value.LineUnitId != unitId
                || value.PriceUnitId != unitId || value.UnitPrice.CurrencyId != invoice.CurrencyId) return null;
            if (remaining == 0m) return 0m;
            try
            {
                return CommercialLinePriceCalculator.ExactLineAmount(remaining, value.UnitPrice.Amount, value.DiscountPercent, value.DiscountAmount,
                    value.DeferralPercent, value.DeferralAmount);
            }
            catch (Exception exception) when (exception is ArgumentException or OverflowException) { return null; }
        }
    }
}
