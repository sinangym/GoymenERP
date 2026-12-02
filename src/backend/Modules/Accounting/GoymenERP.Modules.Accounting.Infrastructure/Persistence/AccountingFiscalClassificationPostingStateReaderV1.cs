using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>Reads Accounting's actual purchase admission. Missing, foreign or inconsistent identity is unknown,
/// not an assertion that no journal exists. No journal amount or general ledger access is exposed.</summary>
public sealed class AccountingFiscalClassificationPostingStateReaderV1(AccountingDbContext db, ICompanyContext company)
    : IAccountingFiscalClassificationPostingStateReaderV1
{
    public async Task<AccountingFiscalClassificationPostingStateV1?> ReadAsync(Guid companyId, Guid invoiceId,
        long finalizedVersion, Guid sourceDocumentId, CancellationToken cancellationToken = default)
    {
        bool Current() => company.IsResolved && company.CompanyId == companyId;
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty || invoiceId == Guid.Empty || sourceDocumentId == Guid.Empty || finalizedVersion < 1 || !Current()) return null;
        var admission = await db.SourceDocumentAdmissions.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId
            && x.InvoiceId == invoiceId && x.FinalizedVersion == finalizedVersion
            && x.DocumentKind == AccountingSourceDocumentKindsV1.PurchaseInvoice, cancellationToken);
        if (!Current() || admission is null || admission.SourceDocumentId != sourceDocumentId || admission.Version < 1) return null;
        var cancelled = await db.SourceInvoiceCancellations.AsNoTracking().AnyAsync(x => x.CompanyId == companyId
            && x.InvoiceId == invoiceId && x.FinalizedVersion == finalizedVersion && x.SourceDocumentId == sourceDocumentId
            && x.DocumentKind == AccountingSourceDocumentKindsV1.PurchaseInvoice, cancellationToken);
        if (!Current()) return null;
        if ((admission.Status is 1 or 3) && admission.VoucherDraftId is null)
            return new(companyId, invoiceId, finalizedVersion, sourceDocumentId, admission.Version,
                cancelled ? "Cancelled" : admission.Status == 1 ? "AdmissionWaiting" : "AdmissionRefused", null, null, null);
        if (admission.Status != 2 || admission.VoucherDraftId is not { } voucherId) return null;
        var voucher = await db.SourceDocumentVoucherDrafts.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId
            && x.Id == voucherId, cancellationToken);
        if (!Current() || voucher is null || voucher.SourceDocumentId != sourceDocumentId || voucher.InvoiceId != invoiceId
            || voucher.FinalizedVersion != finalizedVersion || voucher.DocumentKind != AccountingSourceDocumentKindsV1.PurchaseInvoice
            || voucher.Version < 1) return null;
        if (voucher.Status == 1 && voucher.JournalId is null)
            return new(companyId, invoiceId, finalizedVersion, sourceDocumentId, admission.Version,
                cancelled ? "Cancelled" : "AwaitingPosting", voucherId, voucher.Version, null);
        if (voucher.Status == 3 && voucher.JournalId is null && cancelled)
            return new(companyId, invoiceId, finalizedVersion, sourceDocumentId, admission.Version,
                "Cancelled", voucherId, voucher.Version, null);
        if (voucher.Status != 2 || voucher.JournalId != voucherId || voucher.ApprovedBy is null || voucher.ApprovedAtUtc is null) return null;
        var journal = await db.Journals.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId
            && x.Id == voucherId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Current() || journal is null || journal.SourceId != sourceDocumentId
            || journal.PostingPurpose != AccountingSourceDocumentPostingPurposesV1.InvoiceSource
            || journal.PeriodId != voucher.PeriodId || journal.TransactionDate != voucher.DocumentDate
            || journal.AccountingDate != voucher.DocumentDate
            || !Guid.TryParse(journal.StoredBy, out var actor) || actor != voucher.ApprovedBy) return null;
        return new(companyId, invoiceId, finalizedVersion, sourceDocumentId, admission.Version,
            cancelled ? "CancellationPending" : "Posted", voucherId, voucher.Version, voucherId);
    }
}
