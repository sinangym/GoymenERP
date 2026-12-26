using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// AG-078 / S9p: the one predicate of every waiting admission reader. A <c>finance_reversal_pending</c> row no longer waits once its own
/// reversal journal is posted: its <c>FinanceRejectionReversals</c> row names an approved proposal with a reversal journal (the same facts
/// as <see cref="IAccountingFinancePartyReversalLinkReaderV1"/>). A party reversal is found by its own source id and version; an advance
/// taken back has no movement of its own, so it is the same id at a later version. An advance taken back before anything was posted has
/// no journal to turn around and awaits nothing either; nor does the reversal of an offset its advance allocation books. The row itself is never written.
/// </summary>
internal static class AccountingWaitingAdmissionsV1
{
    public static IQueryable<AccountingSourceDocumentAdmissionRow> WithoutPostedFinanceReversal(
        this IQueryable<AccountingSourceDocumentAdmissionRow> rows, AccountingDbContext db, Guid companyId)
    {
        var booked = OffsetsBookedByAllocation(db, companyId);
        return rows.Where(x => x.ReasonCode != AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending
            || !db.FinanceRejectionReversals.Any(r => r.CompanyId == companyId
                && (r.ReversalSourceId == x.InvoiceId && r.ReversalSourceVersion == x.FinalizedVersion
                    || r.SourceKind == AccountingEmployeeAdvanceRejectionReaderV1.Kind && x.DocumentKind == r.SourceKind
                        && r.SourceId == x.InvoiceId && x.FinalizedVersion > AccountingEmployeeAdvanceRejectionReaderV1.OriginalVersion)
                && (r.SourceKind == AccountingFinanceRejectionReversalInboxV1.PartyOffsetKind && booked.Contains(r.SourceId)
                    || r.SourceKind == AccountingEmployeeAdvanceRejectionReaderV1.Kind
                        && r.Status == (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal
                    || db.JournalReversalProposals.Any(p => p.CompanyId == companyId && p.Id == r.ProposalId
                        && p.Status == (int)AccountingJournalReversalProposalStatusV1.Approved && p.ReversalJournalId != null))));
    }

    /// <summary>
    /// FNS-D150: the offsets whose voucher their advance allocation makes, and whose reverse the release makes. Such an offset has no voucher
    /// of its own, so its reversal has none to turn around. Read, not stored: the two events may come in either order.
    /// </summary>
    public static IQueryable<Guid> OffsetsBookedByAllocation(AccountingDbContext db, Guid companyId) =>
        db.SourceDocumentAdmissions.Where(x => x.CompanyId == companyId && x.DocumentKind == AccountingSourceDocumentKindsV1.AdvanceAllocation
                && !db.SourceDocumentVoucherDrafts.Any(d => d.CompanyId == companyId && d.InvoiceId == x.InvoiceId
                    && d.DocumentKind == AccountingFinanceRejectionReversalInboxV1.PartyOffsetKind && d.Status != AccountingSourceVoucherDraftStatusV1.Closed))
            .Select(x => x.InvoiceId);
}
