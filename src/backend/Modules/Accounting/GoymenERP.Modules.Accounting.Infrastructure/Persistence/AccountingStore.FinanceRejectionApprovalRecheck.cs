using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// S9a/S26b approval-time re-check: the correction check made when a Finance rejection is
/// admitted is repeated at approval, in the transaction that would post (the Accounting Manager's owned serializable approval
/// and the General Manager's serializable decision). An effective (not reversed) correction journal linked to the journal the rejection wanted reversed
/// means its amount may differ from what Finance rejected, so nothing is posted and no amount rule is coded: the proposal is
/// closed through the existing state machine (Rejected, with a fixed reason; the General Manager step, when present, is
/// Rejected with it too) and the rejection returns to <see cref="AccountingFinanceRejectionReversalStatusV1.WaitingReview"/>
/// without a proposal. The closure, the audit and the recorded 409 answer commit together.
/// </summary>
public sealed partial class AccountingStore
{
    internal const string FinanceRejectionCorrectionLinkedReason =
        "Asıl muhasebe fişine sonradan bir düzeltme fişi bağlandı; ters fiş yazılmadı, öneri sistemce kapatıldı ve Finans reddi muhasebe incelemesine döndü. "
        + FinanceRejectionCorrectionPath;

    /// <summary>The accountant's path past a linked correction.</summary>
    internal const string FinanceRejectionCorrectionPath =
        "Önce düzeltme fişini ters kayıtla kapatın, sonra asıl fiş için ters fiş önerin.";

    /// <summary>
    /// The one predicate behind every Finance-rejection correction check (admission, the WaitingReview advance, the manager's
    /// and the General Manager's approval re-check, the list's review reason): the EFFECTIVE corrections, i.e. posted
    /// <c>Kind=Correction</c> journals that no posted <c>Kind=Reversal</c> journal is linked to. A correction whose own
    /// reversal is only proposed (pending, awaiting the General Manager) is still effective. The accountant's path (Q1
    /// proje decision): reverse the correction through the general journal reversal, then propose the original's.
    /// </summary>
    private IQueryable<JournalRow> EffectiveFinanceRejectionCorrections() =>
        dbContext.Journals.AsNoTracking().Where(correction => correction.Kind == (int)JournalKind.Correction
            && !dbContext.Journals.Any(reversal => reversal.Kind == (int)JournalKind.Reversal && reversal.LinkedJournalId == correction.Id));

    /// <summary>The fail-closed fact shared by admission and approval: an effective correction is linked to the journal.</summary>
    private Task<bool> FinanceRejectionCorrectionLinkedAsync(Guid journalId, CancellationToken cancellationToken) =>
        EffectiveFinanceRejectionCorrections().AnyAsync(x => x.LinkedJournalId == journalId, cancellationToken);

    /// <summary>
    /// Answers null when the proposal is not linked to a Finance rejection or no correction is linked to its source journal
    /// (the caller then continues as before). Otherwise closes the proposal, saves and answers the closed proposal; the
    /// caller commits. <paramref name="step"/> is the General Manager step when the General Manager decides.
    /// </summary>
    private async Task<AccountingJournalReversalProposalV1?> CloseIfFinanceRejectionCorrectedAsync(
        AccountingJournalReversalProposalRow row, AccountingJournalReversalProposalV1 before, int expectedVersion, Guid deciderId,
        AccountingFinanceRejectionReversalRow? rejection, AccountingJournalReversalGeneralManagerStepRow? step,
        Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata, CancellationToken cancellationToken)
    {
        if (rejection is null) return null;
        var corrected = await FinanceRejectionCorrectionLinkedAsync(before.SourceJournalId, cancellationToken);
        await JournalReversalApprovalFenceAsync(cancellationToken);
        RequireCompany(row.CompanyId);
        if (!corrected) return null;

        var closedAtUtc = timeProvider.GetUtcNow();
        var request = new DecideAccountingJournalReversalV1(row.Id, expectedVersion, FinanceRejectionCorrectionLinkedReason);
        // The same state checks as the approval itself (pending or awaiting the General Manager, version, proposer).
        var closed = step is null
            ? AccountingJournalReversalPolicyV1.Reject(before, request, deciderId, closedAtUtc)
            : AccountingJournalReversalPolicyV1.RejectAsGeneralManager(before, request, deciderId, closedAtUtc);
        await freshAuthorityFence(cancellationToken);
        RequireCompany(row.CompanyId);

        ApplyReversalProposal(row, closed);
        var context = System.Text.Json.JsonSerializer.Serialize(new
        {
            financeRejection = rejection.EventId, rejection.RejectedBy, rejection.RecordedBy, trigger = "correction-linked",
            closedBy = "system", requestedBy = deciderId, generalManagerStep = step is not null,
        }, Json);
        Audit(metadata, row.CompanyId, ReversalProposalEntityType, row.Id.ToString("D"), "accounting.journal-reversal.rejected.v1",
            "SystemCloseCorrectionLinked", before.Version, closed.Version, ReversalProposalAudit(before), ReversalProposalAudit(closed),
            FinanceRejectionCorrectionLinkedReason, context);
        if (step is not null)
        {
            var stepBefore = GeneralManagerStepAudit(step);
            step.Status = (int)AccountingGeneralManagerStepStatusV1.Rejected;
            step.DecidedBy = deciderId;
            step.DecidedAtUtc = closedAtUtc;
            step.DecisionReason = closed.DecisionReason;
            Audit(metadata, row.CompanyId, GeneralManagerStepEntityType, row.Id.ToString("D"),
                "accounting.journal-reversal-general-manager-step.decided.v1", "SystemCloseCorrectionLinked",
                (int)AccountingGeneralManagerStepStatusV1.Awaiting, step.Status, stepBefore, GeneralManagerStepAudit(step),
                FinanceRejectionCorrectionLinkedReason);
        }

        // The status check requires no proposal while the rejection waits for review; the closed proposal row stays.
        rejection.ProposalId = null;
        MarkFinanceRejectionForReview(rejection, new FinanceRejectionActor(AuditActorTypes.User, metadata.ActorId,
            metadata.PermissionCode, metadata.RoleCodes, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey), FinanceRejectionCorrectionLinkedReason);
        Complete(metadata, row.CompanyId, closed);
        await JournalReversalApprovalFenceAsync(cancellationToken);
        await SaveAsync(cancellationToken);
        return closed;
    }
}
