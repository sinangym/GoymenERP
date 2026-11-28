using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingStore
{
    private async Task<Action> PrepareUnorderedMaterialShareBindingsAsync(PurchaseIncomingInvoice invoice, CancellationToken token)
    {
        if (dbContext.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable || invoice.Matches.Count != 0 || invoice.AdditionalCosts.Count != 0 || invoice.Policy is not null
            || invoice.UnorderedMatches.Count == 0 || invoice.UnorderedMatches.Any(x => x.AcceptedQuantity is null)) throw InvalidUnorderedBinding();
        var bindings = new List<PurchaseInvoiceUnorderedMaterialShareBindingRow>();
        foreach (var match in invoice.UnorderedMatches)
        {
            var reviewRow = await dbContext.Set<PurchaseUnorderedCommercialReviewRow>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.CompanyId == invoice.CompanyId && x.ReviewId == match.ReviewId, token);
            if (reviewRow is null || reviewRow.RecordHash != match.ReviewSha256) throw InvalidUnorderedBinding();
            var review = PurchaseUnorderedCommercialReviewServiceV1.Restore(reviewRow);
            var facts = review.Facts; var stock = facts.PhysicalReceipt.Stock;
            if (review.Request.Decision != PurchaseUnorderedCommercialDecisionV1.Accepted
                || facts.CompanyId != invoice.CompanyId || facts.InvoiceId != invoice.Id || facts.InvoiceLineId != match.InvoiceLineId
                || facts.InvoiceVersion != match.SourceInvoiceVersion || match.SourceInvoiceVersion != invoice.Version - 1
                || review.ReviewedBy != match.ReviewedBy || stock.ReceiptId != match.ReceiptId || stock.MovementId != match.MovementId
                || reviewRow.AcceptanceId != match.AcceptanceId || reviewRow.AcceptanceLineId != match.AcceptanceLineId
                || reviewRow.AcceptanceVersion != match.AcceptanceVersion
                || (facts.Share is { } share
                    ? share.AcceptedQuantity != match.AcceptedQuantity || share.MatchedQuantity != match.Quantity
                    : facts.Quantity != match.Quantity || facts.Quantity != match.AcceptedQuantity))
                throw InvalidUnorderedBinding();
            bindings.Add(new() { CompanyId = invoice.CompanyId, InvoiceId = invoice.Id, InvoiceLineId = match.InvoiceLineId,
                SourceInvoiceVersion = match.SourceInvoiceVersion, ReviewId = match.ReviewId, ReviewSha256 = match.ReviewSha256,
                AcceptanceId = match.AcceptanceId, AcceptanceLineId = match.AcceptanceLineId, AcceptanceVersion = match.AcceptanceVersion,
                ReceiptId = match.ReceiptId, Quantity = match.Quantity });
        }
        foreach (var group in invoice.UnorderedMatches.GroupBy(x => (x.AcceptanceId, x.AcceptanceLineId)))
        {
            var key = group.Key;
            // Always read both indexed claim families in the same order under the native SERIALIZABLE invoice transaction.
            var whole = await dbContext.Set<PurchaseInvoiceUnorderedReceiptBindingRow>().AsNoTracking()
                .Where(x => x.CompanyId == invoice.CompanyId && x.AcceptanceId == key.AcceptanceId && x.AcceptanceLineId == key.AcceptanceLineId)
                .SumAsync(x => (decimal?)x.Quantity, token) ?? 0m;
            var partial = await dbContext.Set<PurchaseInvoiceUnorderedMaterialShareBindingRow>().AsNoTracking()
                .Where(x => x.CompanyId == invoice.CompanyId && x.AcceptanceId == key.AcceptanceId && x.AcceptanceLineId == key.AcceptanceLineId)
                .SumAsync(x => (decimal?)x.Quantity, token) ?? 0m;
            if (whole < 0 || partial < 0 || checked(whole + partial + group.Sum(x => x.Quantity)) > group.First().AcceptedQuantity!.Value)
                throw InvalidUnorderedBinding();
        }
        return () => dbContext.Set<PurchaseInvoiceUnorderedMaterialShareBindingRow>().AddRange(bindings);
    }
    private async Task RequireRetainedUnorderedMaterialSharesAsync(PurchaseIncomingInvoice invoice, CancellationToken token)
    {
        if (invoice.UnorderedMatches.Count == 0) return;
        var retained = await dbContext.Set<PurchaseInvoiceUnorderedMaterialShareBindingRow>().AsNoTracking()
            .Where(x => x.CompanyId == invoice.CompanyId && x.InvoiceId == invoice.Id).ToArrayAsync(token);
        if (retained.Length != invoice.UnorderedMatches.Count) throw InvalidUnorderedBinding();
        foreach (var match in invoice.UnorderedMatches)
        {
            var row = retained.SingleOrDefault(x => x.InvoiceLineId == match.InvoiceLineId && x.AcceptanceId == match.AcceptanceId && x.AcceptanceLineId == match.AcceptanceLineId);
            if (row is null || row.SourceInvoiceVersion != match.SourceInvoiceVersion || row.ReviewId != match.ReviewId
                || row.ReviewSha256 != match.ReviewSha256 || row.AcceptanceId != match.AcceptanceId
                || row.AcceptanceLineId != match.AcceptanceLineId || row.AcceptanceVersion != match.AcceptanceVersion
                || row.ReceiptId != match.ReceiptId || row.Quantity != match.Quantity) throw InvalidUnorderedBinding();
        }
    }

}
