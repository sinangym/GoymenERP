using System.Data;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingStore : IPurchasingSupplierRevisionStoreV1
{
    public Task<PurchasingOrderStoreResult?> ReviseSupplierAsync(Guid orderId, long expectedVersion, Guid partyId, Guid companyAccountId,
        string reason, PurchasingWriteEnvelope envelope, string requestHash, Func<CancellationToken, Task> requireStillAuthorized,
        CancellationToken cancellationToken = default, Func<PurchaseOrder, IDbTransaction, CancellationToken, Task>? allocationGuard = null)
    {
        ArgumentNullException.ThrowIfNull(requireStillAuthorized);
        if (companyAccountId == Guid.Empty) throw new ArgumentException("Cari şirket hesabı gerekli.", nameof(companyAccountId));
        var invoiceHistory = PurchaseOrderInvoiceHistory.Unavailable;
        return MutateOrderCoreAsync(envelope, requestHash, PurchasingCommands.OrderSupplierReviseV1, orderId,
            (order, now) => order.ReviseSupplier(expectedVersion, partyId, invoiceHistory, envelope.ActorId.Trim(), reason, now),
            allocationGuard, new PurchasingMutationAudit("purchasing.purchase-order.supplier-revised.v1", "ReviseSupplier", reason), cancellationToken,
            async (_, token) =>
            {
                invoiceHistory = await dbContext.InvoiceOrderBindings.AsNoTracking().AnyAsync(item => item.OrderId == orderId, token)
                    ? PurchaseOrderInvoiceHistory.Exists : PurchaseOrderInvoiceHistory.None;
                await requireStillAuthorized(token);
            }, companyAccountId, requireStillAuthorized);
    }

    public Task<PurchasingOrderStoreResult?> SetRevisionPriceAsync(Guid orderId, Guid lineId, long expectedVersion, PurchaseOrderLinePrice price,
        PurchasingWriteEnvelope envelope, string requestHash, Func<CancellationToken, Task> requireStillAuthorized,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requireStillAuthorized);
        return MutateOrderCoreAsync(envelope, requestHash, PurchasingCommands.OrderSupplierRevisionPriceV1, orderId,
            (order, now) => order.SetSupplierRevisionPrice(expectedVersion, lineId, price, envelope.ActorId.Trim(), now),
            null, new PurchasingMutationAudit("purchasing.purchase-order.supplier-revision-price-recorded.v1", "SetRevisionPrice", "Yeni cari için fiyat girildi"),
            cancellationToken, null, null, requireStillAuthorized);
    }

    /// <summary>
    /// ASSUMPTION: a bulk receipt waiting for an approval was entered for the order's supplier, so the supplier
    /// does not change under it. Neither is its remainder cancelled nor a line closed: the goods stand on the site, and an order that is over
    /// takes no receipt any more. Read under the general line locks; a receipt sent meanwhile waits for them and reads the supplier again.
    /// </summary>
    private async Task RequireNoWaitingReceiptAsync(Guid orderId, string code, CancellationToken cancellationToken)
    {
        var waiting = await (from batch in dbContext.GoodsReceiptBatches.AsNoTracking()
                             join label in dbContext.GoodsReceiptBatchLabels.AsNoTracking() on batch.BatchId equals label.BatchId
                             where batch.OrderId == orderId && batch.Status == (int)PurchaseGoodsReceiptBatchStatus.PendingApproval
                             orderby batch.PreparedAtUtc, batch.BatchId, label.LineNo
                             select new { batch.BatchId, batch.ReceivedQuantityKg, label.LabelCode }).ToListAsync(cancellationToken);
        if (waiting.Count == 0) return;
        var first = waiting[0]; var receipts = waiting.Select(item => item.BatchId).Distinct().Count();
        throw new PurchasingRuleException(code, (code == PurchasingRuleCodes.OrderReceiptPending ? "Bu siparişte onay bekleyen mal kabul var. Önce kabulü onaylayın ya da reddedin. " : "")
            + $"Onay bekleyen mal kabul: {first.LabelCode} etiketli, {PurchaseAcceptanceParticipantContractV1.FormatQuantity(first.ReceivedQuantityKg)} kg"
            + (receipts > 1 ? $" (toplam {receipts} kabul)." : "."));
    }
}
