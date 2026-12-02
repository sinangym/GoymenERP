using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingStore
{
    private async Task<Action> PrepareUnorderedInvoiceBindingsAsync(PurchaseIncomingInvoice invoice, CancellationToken token)
    {
        if (invoice.Matches.Count != 0 || invoice.AdditionalCosts.Count != 0 || invoice.Policy is not null
            || invoice.UnorderedMatches.Count != invoice.Lines.Count) throw InvalidUnorderedBinding();
        var bindings = new List<PurchaseInvoiceUnorderedReceiptBindingRow>();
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
                || reviewRow.AcceptanceVersion != match.AcceptanceVersion || facts.Quantity != match.Quantity)
                throw InvalidUnorderedBinding();
            // Serializable range read + unique key protect concurrent whole-receipt claims. Stage only after all rows validate.
            if (await dbContext.Set<PurchaseInvoiceUnorderedReceiptBindingRow>().AsNoTracking().AnyAsync(x =>
                x.CompanyId == invoice.CompanyId && x.AcceptanceId == match.AcceptanceId && x.AcceptanceLineId == match.AcceptanceLineId, token))
                throw InvalidUnorderedBinding();
            if (await dbContext.Set<PurchaseInvoiceUnorderedMaterialShareBindingRow>().AsNoTracking().AnyAsync(x =>
                x.CompanyId == invoice.CompanyId && x.AcceptanceId == match.AcceptanceId && x.AcceptanceLineId == match.AcceptanceLineId, token))
                throw InvalidUnorderedBinding();
            bindings.Add(new() { CompanyId = invoice.CompanyId, InvoiceId = invoice.Id, InvoiceLineId = match.InvoiceLineId,
                SourceInvoiceVersion = match.SourceInvoiceVersion, ReviewId = match.ReviewId, ReviewSha256 = match.ReviewSha256,
                AcceptanceId = match.AcceptanceId, AcceptanceLineId = match.AcceptanceLineId, AcceptanceVersion = match.AcceptanceVersion,
                ReceiptId = match.ReceiptId, Quantity = match.Quantity });
        }
        return () => dbContext.Set<PurchaseInvoiceUnorderedReceiptBindingRow>().AddRange(bindings);
    }
    private async Task RequireRetainedUnorderedBindingsAsync(PurchaseIncomingInvoice invoice, CancellationToken token)
    {
        if (invoice.UnorderedMatches.Count == 0) return;
        var retained = await dbContext.Set<PurchaseInvoiceUnorderedReceiptBindingRow>().AsNoTracking()
            .Where(x => x.CompanyId == invoice.CompanyId && x.InvoiceId == invoice.Id).ToArrayAsync(token);
        if (retained.Length != invoice.UnorderedMatches.Count) throw InvalidUnorderedBinding();
        foreach (var match in invoice.UnorderedMatches)
        {
            var row = retained.SingleOrDefault(x => x.InvoiceLineId == match.InvoiceLineId);
            if (row is null || row.SourceInvoiceVersion != match.SourceInvoiceVersion || row.ReviewId != match.ReviewId
                || row.ReviewSha256 != match.ReviewSha256 || row.AcceptanceId != match.AcceptanceId
                || row.AcceptanceLineId != match.AcceptanceLineId || row.AcceptanceVersion != match.AcceptanceVersion
                || row.ReceiptId != match.ReceiptId || row.Quantity != match.Quantity) throw InvalidUnorderedBinding();
        }
    }

    private static PurchasingRuleException InvalidUnorderedBinding() => new(PurchaseIncomingInvoice.SourceMismatch,
        "Siparişsiz kabulün fatura payı zaten kullanılmış veya ticari kontrol kaynağı değişmiş.");
}
