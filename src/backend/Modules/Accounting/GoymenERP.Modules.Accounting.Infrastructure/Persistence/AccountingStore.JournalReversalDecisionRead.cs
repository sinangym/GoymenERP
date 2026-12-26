using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingStore : IAccountingJournalReversalDecisionStoreV1
{
    public async Task<AccountingJournalReversalDecisionSourceV1?> ReadJournalReversalDecisionAsync(Guid proposalId,
        Func<CancellationToken, Task> freshFence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(freshFence); await freshFence(cancellationToken); cancellationToken.ThrowIfCancellationRequested();
        var company = RequireResolvedCompany();
        var row = await dbContext.JournalReversalProposals.AsNoTracking().SingleOrDefaultAsync(x => x.Id == proposalId, cancellationToken);
        await freshFence(cancellationToken); cancellationToken.ThrowIfCancellationRequested();
        if (row is null) return null;
        var journals = await dbContext.Journals.AsNoTracking().Where(x => x.Id == row.SourceJournalId || x.Id == row.ReversalJournalId)
            .Select(x => new { x.Id, x.CompanyId, x.Kind, x.LinkedJournalId, x.PeriodId, x.TransactionDate, x.AccountingDate,
                x.ValueDate, x.RecordedAtUtc, x.StoredBy, x.CorrelationId }).ToListAsync(cancellationToken);
        await freshFence(cancellationToken); cancellationToken.ThrowIfCancellationRequested();
        // Same KLN-D17 owner predicate as native approval; JournalId equals the unique voucher Id.
        var cancellationActors = await dbContext.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(v => v.Status == 2 && v.JournalId == row.SourceJournalId
                && dbContext.SourceInvoiceCancellations.Any(c => c.SourceDocumentId == v.SourceDocumentId
                    && c.InvoiceId == v.InvoiceId && c.FinalizedVersion == v.FinalizedVersion))
            .Select(v => v.SourceActorId).Take(2).ToListAsync(cancellationToken);
        await freshFence(cancellationToken); cancellationToken.ThrowIfCancellationRequested();
        RequireCompany(company);
        // Schema requires an approved voucher JournalId == its primary Id. Retain fail-closed ambiguity protection for malformed legacy data.
        if (cancellationActors.Count > 1) return new(RestoreReversalProposal(row), false, false, null, null);
        Guid? cancellationActor = cancellationActors.Count == 0 ? null : cancellationActors[0];
        var reversal = journals.SingleOrDefault(x => x.Id == row.ReversalJournalId);
        var bound = reversal is not null && reversal.CompanyId == company && reversal.Kind == (int)JournalKind.Reversal
            && reversal.LinkedJournalId == row.SourceJournalId && reversal.PeriodId == row.PeriodId
            && reversal.TransactionDate == row.TransactionDate && reversal.AccountingDate == row.AccountingDate
            && reversal.ValueDate == row.ValueDate && reversal.RecordedAtUtc == row.DecidedAtUtc
            && Guid.TryParse(reversal.StoredBy, out var checker) && checker == row.DecidedByUserId;
        AccountingJournalReversalWaitingStepV1? waiting = null;
        if (row.Status == (int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager)
        {
            // S26b: exactly one waiting step names the manager who approved first; anything else is no waiting step (fail closed).
            var steps = await dbContext.JournalReversalGeneralManagerSteps.AsNoTracking().Where(x => x.ProposalId == row.Id)
                .Select(x => new { x.CompanyId, x.Status, x.ManagerApprovedBy, x.ManagerApprovedAtUtc }).Take(2).ToListAsync(cancellationToken);
            await freshFence(cancellationToken); cancellationToken.ThrowIfCancellationRequested();
            RequireCompany(company);
            if (steps is [{ Status: (int)AccountingGeneralManagerStepStatusV1.Awaiting } step] && step.CompanyId == company)
                waiting = new(step.ManagerApprovedBy, step.ManagerApprovedAtUtc);
        }

        // S9p lockout: a Finance-rejection reversal's excluded people (server-side only).
        var finance = await dbContext.FinanceRejectionReversals.AsNoTracking().Where(x => x.ProposalId == row.Id).Take(2)
            .ToListAsync(cancellationToken);
        await freshFence(cancellationToken); cancellationToken.ThrowIfCancellationRequested();
        RequireCompany(company);
        var deciders = finance is [var rejection]
            ? FinanceRejectionDeciders(rejection, row.ProposedByUserId, waiting?.ManagerApprovedBy) : null;
        return new(RestoreReversalProposal(row), journals.Any(x => x.Id == row.SourceJournalId && x.CompanyId == company),
            bound, bound ? reversal!.CorrelationId : null, cancellationActor)
        {
            WaitingStep = waiting, FinanceDeciders = deciders,
            // Onaylarım lists the Finance people as excluded deciders; it refuses a link it cannot establish (fail closed).
            FinanceDecidersUnestablished = finance.Count > 1
                || finance is [var linked] && !FinanceRejectionLinkWellFormed(linked, company, row.Id),
        };
    }

    /// <summary>
    /// Onaylarım (excluded deciders): a Finance rejection row linked to <paramref name="proposalId"/> is usable only when it is
    /// the company's, names that proposal in a status that holds one (3 proposed, 5 reversal rejected), and every person
    /// column the schema allows is a real id (the rejecter and recorder always; the optional ones null or a real id).
    /// </summary>
    internal static bool FinanceRejectionLinkWellFormed(AccountingFinanceRejectionReversalRow row, Guid company, Guid proposalId) =>
        row.CompanyId == company && company != Guid.Empty && row.ProposalId == proposalId && proposalId != Guid.Empty
        && row.Status is (int)AccountingFinanceRejectionReversalStatusV1.Proposed
            or (int)AccountingFinanceRejectionReversalStatusV1.ReversalRejected
        && row.RejectedBy != Guid.Empty && row.RecordedBy != Guid.Empty
        && row.OriginalRecordedBy != Guid.Empty && row.OriginalPreparedBy != Guid.Empty && row.ReversesRecordedBy != Guid.Empty
        && row.ReversesPreparedBy != Guid.Empty && row.ReversalPreparedBy != Guid.Empty;
}
