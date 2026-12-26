using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 slice 3 (KLN-D124, KLN-D129, KLN-D136): the General Manager decides a waiting reversal proposal from its Onaylarım
/// row. This source only certifies the record (the proposal and its one General Manager step, the Finance rejection that
/// names it and the KLN-D17 actors of the source journal); the decision itself is the owner's existing General Manager
/// command, called by the Work decision host. No new rule: the excluded people are the ones the command refuses.
/// </summary>
internal sealed partial class AccountingJournalReversalGeneralManagerWorkInboxSourceV1 : IWorkApprovalDecisionSourceV1
{
    public async Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(WorkInboxSourceContextV1 context, Guid itemId,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context); await Fence(token);
        var companyId = context.CompanyId;
        var proposals = await dbContext.JournalReversalProposals.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
        await Fence(token);
        if (proposals.Count == 0) return null;
        var steps = await dbContext.JournalReversalGeneralManagerSteps.AsNoTracking()
            .Where(step => step.CompanyId == companyId && step.ProposalId == itemId).Take(2).ToListAsync(token);
        await Fence(token);
        // A proposal that never reached the General Manager step is not this kind's record.
        if (proposals.Count == 1 && steps.Count == 0) return null;
        if (proposals.Count != 1 || steps.Count != 1) throw new InvalidOperationException("General Manager reversal facts unavailable.");
        var (proposal, step) = (proposals[0], steps[0]);
        var journalId = proposal.SourceJournalId;
        // KLN-D17: the same company-bound predicate as the pending read and the General Manager decision.
        var actors = await dbContext.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(voucher => voucher.CompanyId == companyId && voucher.Status == 2 && voucher.JournalId == journalId
                && dbContext.SourceInvoiceCancellations.Any(cancellation => cancellation.CompanyId == companyId
                    && cancellation.SourceDocumentId == voucher.SourceDocumentId && cancellation.InvoiceId == voucher.InvoiceId
                    && cancellation.FinalizedVersion == voucher.FinalizedVersion))
            .Select(voucher => voucher.SourceActorId).Distinct().ToListAsync(token);
        await Fence(token);
        var links = await dbContext.FinanceRejectionReversals.AsNoTracking()
            .Where(link => link.CompanyId == companyId && link.ProposalId == itemId).Take(2).ToListAsync(token);
        await Fence(token);
        var link = links.Count == 1 ? links[0] : null;
        var pending = step.Status == (int)AccountingGeneralManagerStepStatusV1.Awaiting;
        if (links.Count > 1 || actors.Contains(Guid.Empty)
            || link is not null && (!AccountingStore.FinanceRejectionLinkWellFormed(link, companyId, itemId)
                || pending && link.Status != (int)AccountingFinanceRejectionReversalStatusV1.Proposed)
            || DecisionItem(new Waiting(proposal, step), actors, link) is not { } item)
            throw new InvalidOperationException("General Manager reversal facts unavailable.");
        // A person the command refuses with a fixed code (excluded_actor:*) reads the row with CanDecide false and gets the
        // coded 422 if they decide anyway; a KLN-D17 actor has no code there and stays refused here, as on the manager row.
        if (item.Excludes(context.UserId) && (!Guid.TryParse(context.UserId, out var user)
                || AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(user, Deciders(proposal, step, link)) is null))
            throw new UnauthorizedAccessException();
        var status = ((AccountingJournalReversalProposalStatusV1)proposal.Status).ToString();
        var digest = AccountingGeneralManagerDecisionBindingV1.StepDigest(companyId, itemId, proposal.Version,
            proposal.ProposedByUserId, step.ManagerApprovedBy, step.ManagerApprovedAtUtc);
        return new(companyId, item, proposal.Version.ToString(CultureInfo.InvariantCulture), pending)
        {
            JournalReversalProof = new(companyId, itemId, proposal.SourceJournalId, proposal.PeriodId, proposal.ProposedByUserId,
                proposal.ProposedAtUtc.ToUniversalTime(), status, proposal.Version, null, digest, digest),
        };
        async Task Fence(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (context.GrantScope is not null) throw new UnauthorizedAccessException();
            var refusal = await fence.CheckAsync(context, ApproverPermission, ct); ct.ThrowIfCancellationRequested();
            if (refusal?.Outcome == NativeApprovalQueueOutcomeV1.Denied) throw new UnauthorizedAccessException();
            if (refusal is not null) throw new InvalidOperationException("General Manager reversal authority unavailable.");
        }
    }

    /// <summary>The people the General Manager command names by a fixed code (the store's own sets).</summary>
    private static AccountingJournalReversalDecidersV1 Deciders(AccountingJournalReversalProposalRow proposal,
        AccountingJournalReversalGeneralManagerStepRow step, AccountingFinanceRejectionReversalRow? link) =>
        link is null
            ? AccountingStore.GeneralReversalDeciders(proposal.ProposedByUserId, step.ManagerApprovedBy)
            : AccountingStore.FinanceRejectionDeciders(link, proposal.ProposedByUserId, step.ManagerApprovedBy);
}
