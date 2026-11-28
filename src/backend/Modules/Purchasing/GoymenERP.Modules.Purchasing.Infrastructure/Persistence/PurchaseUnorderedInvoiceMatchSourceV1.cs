using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>Trusted accepted review owner. Reads genuine immutable records inside the invoice owner's transaction.
/// This reader does not reserve a receipt; native typed whole/share bindings serialize the actual quantity claim.</summary>
public sealed partial class PurchaseUnorderedInvoiceMatchSourceV1(PurchasingDbContext db, ICompanyContext company,
    PurchaseUnorderedPhysicalReceiptStoreV1 physical, ISettingsPrerequisiteProvider? profiles = null) : IPurchaseUnorderedInvoiceMatchSourceV1
{
    public async Task<IReadOnlyList<PurchaseInvoiceAcceptedUnorderedReceiptMatch>> ReadAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<Guid> reviewIds, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken token = default)
    {
        RequireTransaction(invoice.CompanyId);
        await requireStillAuthorized(token);
        if (reviewIds.Count == 0 || reviewIds.Distinct().Count() != reviewIds.Count) throw Failure();
        var result = new List<PurchaseInvoiceAcceptedUnorderedReceiptMatch>();
        foreach (var id in reviewIds)
        {
            var row = await db.Set<PurchaseUnorderedCommercialReviewRow>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.CompanyId == invoice.CompanyId && x.ReviewId == id, token);
            await requireStillAuthorized(token); RequireTransaction(invoice.CompanyId);
            if (row is null) throw Failure();
            result.Add(await ReadAcceptedAsync(invoice, row, requireStillAuthorized, token));
        }
        await requireStillAuthorized(token); RequireTransaction(invoice.CompanyId);
        // A legacy whole review already proves accepted == matched. When another line uses the new share
        // family, carry that genuine whole quantity into the same typed share transaction, without rewriting its review.
        return result.Any(x => x.AcceptedQuantity is not null)
            ? result.Select(x => x.AcceptedQuantity is null ? x with { AcceptedQuantity = x.Quantity } : x).ToArray() : result;
    }

    private async Task<PurchaseInvoiceAcceptedUnorderedReceiptMatch> ReadAcceptedAsync(PurchaseIncomingInvoice invoice,
        PurchaseUnorderedCommercialReviewRow row, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken token)
    {
        var review = PurchaseUnorderedCommercialReviewServiceV1.Restore(row);
        if (review.Request.Decision != PurchaseUnorderedCommercialDecisionV1.Accepted
            || review.Facts.InvoiceVersion != invoice.Version || review.Facts.InvoiceId != invoice.Id) throw Failure();
        var receipt = await physical.ReadExistingAsync(invoice.CompanyId, row.AcceptanceId, row.AcceptanceLineId, token);
        await requireStillAuthorized(token); RequireTransaction(invoice.CompanyId);
        if (receipt is null) throw Failure();
        var current = PurchaseUnorderedCommercialReviewRulesV1.ReadFacts(PurchaseIncomingInvoiceSnapshot.Capture(invoice), receipt,
            PurchaseUnorderedCommercialReviewContractV1.Subject(review.Request));
        if (JsonSerializer.Serialize(current, PurchasingJson.Options) != JsonSerializer.Serialize(review.Facts, PurchasingJson.Options)) throw Failure();
        var proof = current.QuantityProof; var stock = current.PhysicalReceipt.Stock;
        return new(invoice.CompanyId, invoice.Id, invoice.Version, current.InvoiceLineId, row.ReviewId, row.RecordHash,
            review.ReviewedBy, row.AcceptanceId, row.AcceptanceLineId, row.AcceptanceVersion, stock.ReceiptId,
            stock.MovementId, stock.LabelId, stock.LabelVersion, current.ProductId, stock.ProductVersion, current.UnitId,
            proof.UnitProfileId, proof.UnitProfileVersion, proof.QuantityScale, current.Share?.MatchedQuantity ?? current.Quantity,
            current.CurrencyId, current.FunctionalCurrencyId, current.Amounts, current.FunctionalAmounts,
            current.OfficialSource.DocumentId, current.OfficialSource.DocumentVersion, current.OfficialSource.Sha256, current.OfficialSource.Ettn, current.Share?.AcceptedQuantity);
    }

    private void RequireTransaction(Guid id)
    {
        if (!company.IsResolved || company.CompanyId != id || id == Guid.Empty || !db.Database.IsRelational()
            || db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new PurchasingServiceException(503, "service_unavailable");
    }
    private static PurchasingRuleException Failure() => new(PurchaseIncomingInvoice.SourceMismatch,
        "Kabul edilmiş ticari kontrol ve güncel gerçek kabul kanıtı uyuşmuyor.");
}
