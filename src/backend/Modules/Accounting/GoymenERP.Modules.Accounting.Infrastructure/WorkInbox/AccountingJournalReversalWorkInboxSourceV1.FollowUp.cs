using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the journal reversal proposals as Work's follow-up cycle reads them,
/// under the server-resolved company only (no user). The list is the screen list's own read and page builder, so the
/// proposer, the KLN-D17 cancellation actor and the Finance rejection people are the same; only the notification-safe
/// shaping of <see cref="WorkInboxFollowUpKitV1"/> is added.
/// <para>
/// The decision of the Accounting Manager's cycle (D10), from the proposal and its General Manager step only: Pending waits;
/// a proposal with a General Manager step was approved by the manager at the step's recorded <c>ManagerApprovedAtUtc</c>
/// (moving to the General Manager ends the manager's cycle; the General Manager's own step is not this kind's cycle);
/// otherwise Approved or Rejected at the proposal's recorded <c>DecidedAtUtc</c>. Anything inconsistent is unavailable.
/// </para>
/// </summary>
internal sealed partial class AccountingJournalReversalWorkInboxSourceV1
{
    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, fence.SameCompany,
            token => ReadPendingPageAsync(companyId, maxCount, fence.FollowUpFence(companyId), token),
            page => BuildPendingPage(page.Rows, page.Actors, page.Finance, maxCount, companyId), cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.JournalReversalProposals.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            if (rows.Count != 1) return null;
            await fence.FollowUpFence(companyId)(token);
            var steps = await dbContext.JournalReversalGeneralManagerSteps.AsNoTracking()
                .Where(step => step.CompanyId == companyId && step.ProposalId == itemId).Take(2).ToListAsync(token);
            if (steps.Count > 1) return null;
            return DecisionFact(rows[0], steps.SingleOrDefault());
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(Persistence.AccountingJournalReversalProposalRow row,
        Persistence.AccountingJournalReversalGeneralManagerStepRow? step)
    {
        if (row.Id == Guid.Empty || row.CompanyId == Guid.Empty || row.ProposedByUserId == Guid.Empty) return null;
        var since = row.ProposedAtUtc.ToUniversalTime();
        var status = (AccountingJournalReversalProposalStatusV1)row.Status;
        if (status == AccountingJournalReversalProposalStatusV1.Pending)
        {
            return step is null && row.DecidedByUserId is null && row.DecidedAtUtc is null && row.ReversalJournalId is null
                ? WorkInboxDecisionFactV1.Pending(row.CompanyId, row.Id, since)
                : null;
        }

        if (step is not null)
        {
            // The manager's approval moved the proposal to the General Manager: the manager's cycle ended approved then.
            return status is AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager
                    or AccountingJournalReversalProposalStatusV1.Approved or AccountingJournalReversalProposalStatusV1.Rejected
                && step.CompanyId == row.CompanyId && step.ProposalId == row.Id && step.ManagerApprovedBy != Guid.Empty
                    ? WorkInboxDecisionFactV1.Decided(row.CompanyId, row.Id, since, step.ManagerApprovedAtUtc,
                        WorkInboxDecisionsV1.Approved)
                    : null;
        }

        return status switch
        {
            AccountingJournalReversalProposalStatusV1.Approved when row.DecidedByUserId is { } by && by != Guid.Empty
                && row.DecidedAtUtc is { } at && row.ReversalJournalId is not null =>
                WorkInboxDecisionFactV1.Decided(row.CompanyId, row.Id, since, at, WorkInboxDecisionsV1.Approved),
            AccountingJournalReversalProposalStatusV1.Rejected when row.DecidedByUserId is { } by && by != Guid.Empty
                && row.DecidedAtUtc is { } at && row.ReversalJournalId is null =>
                WorkInboxDecisionFactV1.Decided(row.CompanyId, row.Id, since, at, WorkInboxDecisionsV1.Rejected),
            // AwaitingGeneralManager without its step, or an unknown status: the owner's own invariants are broken.
            _ => null,
        };
    }
}
