using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 slice 3 (KLN-D124, KLN-D129, KLN-D136): the General Manager decides a waiting normal journal draft from its
/// Onaylarım row. This source only certifies the record (the draft and its one General Manager step); the decision is the
/// owner's existing General Manager command, called by the Work decision host. The preparer and the Accounting Manager who
/// approved first read the row with CanDecide false (the command's fixed codes) and get its coded 422 if they decide anyway.
/// </summary>
internal sealed partial class AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1 : IWorkApprovalDecisionSourceV1
{
    public async Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(WorkInboxSourceContextV1 context, Guid itemId,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context); await Fence(token);
        var companyId = context.CompanyId;
        var drafts = await dbContext.NormalJournalDrafts.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
        await Fence(token);
        if (drafts.Count == 0) return null;
        var steps = await dbContext.NormalJournalDraftGeneralManagerSteps.AsNoTracking()
            .Where(step => step.CompanyId == companyId && step.DraftId == itemId).Take(2).ToListAsync(token);
        await Fence(token);
        // A draft that never reached the General Manager step is not this kind's record.
        if (drafts.Count == 1 && steps.Count == 0) return null;
        if (drafts.Count != 1 || steps.Count != 1) throw new InvalidOperationException("General Manager normal journal facts unavailable.");
        // FNS-D248: the virman's Finance recorder reads the row with CanDecide false like the other excluded people.
        var recorder = await AccountingStore.CashTransferRecorderAsync(dbContext, drafts[0], token, cashTransferRecorders);
        await Fence(token);
        // inceleme: the row stays listed, but a recorder that cannot be read gives no decision (503).
        if (!recorder.Available) throw new InvalidOperationException("General Manager normal journal recorder unavailable.");
        if (DecisionItem(new Waiting(drafts[0], steps[0]) { Recorder = recorder }) is not { } item)
            throw new InvalidOperationException("General Manager normal journal facts unavailable.");
        var (draft, step) = (drafts[0], steps[0]);
        if (item.Excludes(context.UserId) && (!Guid.TryParse(context.UserId, out var user)
                || AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(user,
                    AccountingStore.NormalDraftDeciders(draft.PreparedByUserId, step.ManagerApprovedBy, recorder)) is null))
            throw new UnauthorizedAccessException();
        var digest = AccountingGeneralManagerDecisionBindingV1.StepDigest(companyId, itemId, draft.Version,
            draft.PreparedByUserId, step.ManagerApprovedBy, step.ManagerApprovedAtUtc);
        return new(companyId, item, draft.Version.ToString(CultureInfo.InvariantCulture),
            step.Status == (int)AccountingGeneralManagerStepStatusV1.Awaiting)
        {
            NormalJournalDraftProof = new(companyId, itemId, draft.PreparedByUserId, draft.PreparedAtUtc.ToUniversalTime(),
                ((NormalJournalDraftStatusV1)draft.Status).ToString(), draft.Version, digest, digest),
        };
        async Task Fence(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (context.GrantScope is not null) throw new UnauthorizedAccessException();
            var refusal = await fence.CheckAsync(context, ApproverPermission, ct); ct.ThrowIfCancellationRequested();
            if (refusal?.Outcome == NativeApprovalQueueOutcomeV1.Denied) throw new UnauthorizedAccessException();
            if (refusal is not null) throw new InvalidOperationException("General Manager normal journal authority unavailable.");
        }
    }
}
