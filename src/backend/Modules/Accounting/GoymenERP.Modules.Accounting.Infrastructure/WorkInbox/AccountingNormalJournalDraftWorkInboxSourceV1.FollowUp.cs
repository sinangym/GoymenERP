using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the normal journal drafts as Work's follow-up cycle reads them, under
/// the server-resolved company only (no user): the screen list's own read and item builder, then the notification-safe
/// shaping of <see cref="WorkInboxFollowUpKitV1"/>.
/// <para>
/// The decision of the approver's cycle (D10), from the draft and its General Manager step only: a Draft waits; a draft with
/// a General Manager step (S26c, FNS-D136) was approved by the Accounting Manager at the step's recorded
/// <c>ManagerApprovedAtUtc</c> — moving to AwaitingGeneralManager ends this cycle, whatever the General Manager decides
/// later; a one-step Approved draft was approved at its recorded <c>ApprovedAtUtc</c>. Anything inconsistent (a Rejected
/// or AwaitingGeneralManager draft without its step, a missing time) is unavailable.
/// </para>
/// </summary>
internal sealed partial class AccountingNormalJournalDraftWorkInboxSourceV1
{
    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, fence.SameCompany,
            token => ReadPendingAsync(companyId, maxCount, token),
            snapshot => BuildPendingPage(snapshot, maxCount), cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.NormalJournalDrafts.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            if (rows.Count != 1) return null;
            await fence.FollowUpFence(companyId)(token);
            var steps = await dbContext.NormalJournalDraftGeneralManagerSteps.AsNoTracking()
                .Where(step => step.CompanyId == companyId && step.DraftId == itemId).Take(2).ToListAsync(token);
            return steps.Count > 1 ? null : DecisionFact(rows[0], steps.SingleOrDefault());
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(NormalJournalDraftRow row, AccountingNormalJournalDraftGeneralManagerStepRow? step)
    {
        if (row.Id == Guid.Empty || row.CompanyId == Guid.Empty || row.PreparedByUserId == Guid.Empty) return null;
        var since = row.PreparedAtUtc.ToUniversalTime();
        var status = (NormalJournalDraftStatusV1)row.Status;
        if (status == NormalJournalDraftStatusV1.Draft)
        {
            return step is null && row.ApprovedByUserId is null && row.ApprovedAtUtc is null && row.PostedJournalId is null
                ? WorkInboxDecisionFactV1.Pending(row.CompanyId, row.Id, since)
                : null;
        }

        if (step is not null)
        {
            return status is NormalJournalDraftStatusV1.AwaitingGeneralManager or NormalJournalDraftStatusV1.Approved
                    or NormalJournalDraftStatusV1.Rejected
                && step.CompanyId == row.CompanyId && step.DraftId == row.Id && step.ManagerApprovedBy != Guid.Empty
                    ? WorkInboxDecisionFactV1.Decided(row.CompanyId, row.Id, since, step.ManagerApprovedAtUtc,
                        WorkInboxDecisionsV1.Approved)
                    : null;
        }

        return status == NormalJournalDraftStatusV1.Approved && row.ApprovedByUserId is { } by && by != Guid.Empty
            && row.ApprovedAtUtc is { } at && row.PostedJournalId is not null
                ? WorkInboxDecisionFactV1.Decided(row.CompanyId, row.Id, since, at, WorkInboxDecisionsV1.Approved)
                : null;
    }
}
