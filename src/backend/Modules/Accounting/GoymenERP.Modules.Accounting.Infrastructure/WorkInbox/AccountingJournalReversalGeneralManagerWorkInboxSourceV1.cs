using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (KLN-D124, KLN-D129, FNS-D238, S26c FNS-D136; YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the journal reversal
/// proposals waiting at the General Manager step, as one Onaylarım kind and its follow-up. The same records the separate
/// General Manager list (<c>GET /accounting/journal-reversal-proposals/awaiting-general-manager</c>) shows: one record, two
/// views. Only a company-wide holder of the existing <c>accounting.journal.gm-approve</c> reads it (no new permission).
/// <list type="bullet">
/// <item>Waiting since: the step's stored <c>ManagerApprovedAtUtc</c> (the Accounting Manager's approval began this cycle).</item>
/// <item>Excluded deciders: exactly the General Manager decision's people — the proposer (<c>PreparedBy</c>), the Accounting
/// Manager who approved first, for a Finance-linked proposal the Finance rejection people (FNS-D237/D238), and the KLN-D17
/// cancelled-invoice source actors of the source journal.</item>
/// <item>Decision (D10), from the proposal and its step only: an Awaiting step waits; an Approved or Rejected step was decided
/// at the step's stored <c>DecidedAtUtc</c>. Anything inconsistent is unavailable.</item>
/// <item>The link opens the proposal's detail (the reversal proposal approval page); WRK-03 slice 3 decides
/// the row through the Work decision host, which calls the owner's General Manager commands (see the Decision partial).</item>
/// </list>
/// </summary>
internal sealed partial class AccountingJournalReversalGeneralManagerWorkInboxSourceV1(
    AccountingDbContext dbContext,
    AccountingWorkInboxFence fence) : IWorkInboxFollowUpSourceV1
{
    public const string ModuleName = "accounting";
    public const string KindName = "accounting.journal-reversal-general-manager.v1";

    /// <summary>
    /// The row's link: the General Manager reversal approvals screen (shell route M-04-REVERSAL-GM,
    /// <c>/muhasebe/genel-mudur-ters-kayit-onaylari</c>), guarded by the same General Manager capability, so a General
    /// Manager holding only <c>accounting.journal.gm-approve</c> can open it. The screen reads no query, so none is sent.
    /// </summary>
    public const string ScreenPath = "/muhasebe/genel-mudur-ters-kayit-onaylari";

    public const string JournalScreenPath = AccountingJournalReversalWorkInboxSourceV1.JournalScreenPath;

    /// <summary>The Accounting Manager approved; the journal needs the General Manager too (FNS-D238 / FNS-D136).</summary>
    public const string GeneralManagerApprovalRequiredRule = "accounting.journal-reversal-general-manager-approval-required";

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove;

    public async Task<WorkInboxSourceResultV1> ListPendingAsync(
        WorkInboxSourceContextV1 context,
        int maxCount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context); ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        cancellationToken.ThrowIfCancellationRequested();
        if (context.GrantScope is not null) return WorkInboxSourceResultV1.Denied();
        var answer = await fence.ListAsync(context, ApproverPermission, maxCount,
            token => ReadPendingAsync(context.CompanyId, maxCount, FreshReadFence, token),
            snapshot => BuildPendingPage(snapshot, maxCount, context.CompanyId), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return answer;
        async Task FreshReadFence(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (await fence.CheckAsync(context, ApproverPermission, token) is { } refused)
            {
                if (refused.Outcome == NativeApprovalQueueOutcomeV1.Denied) throw new UnauthorizedAccessException();
                throw new InvalidOperationException("General Manager reversal authority unavailable.");
            }
            token.ThrowIfCancellationRequested();
        }
    }

    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, fence.SameCompany,
            token => ReadPendingAsync(companyId, maxCount, fence.FollowUpFence(companyId), token),
            snapshot => BuildPendingPage(snapshot, maxCount, companyId), cancellationToken);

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
            return steps.Count == 1 ? DecisionFact(rows[0], steps[0]) : null;
        }, cancellationToken);

    /// <summary>
    /// The one pending read of the screen list and the follow-up list: the waiting steps whose proposal waits for the General
    /// Manager (oldest manager approval first, at most <paramref name="maxCount"/> + 1), whether a waiting proposal lacks its
    /// waiting step, and the page's Finance rejection rows and KLN-D17 actors, with <paramref name="fresh"/> between the reads.
    /// </summary>
    private async Task<PendingSnapshot> ReadPendingAsync(Guid companyId, int maxCount, Func<CancellationToken, Task> fresh,
        CancellationToken token)
    {
        const int awaitingProposal = (int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager;
        const int awaitingStep = (int)AccountingGeneralManagerStepStatusV1.Awaiting;
        var proposals = dbContext.JournalReversalProposals.AsNoTracking().Where(row => row.CompanyId == companyId);
        var steps = dbContext.JournalReversalGeneralManagerSteps.AsNoTracking().Where(row => row.CompanyId == companyId);
        var rows = await (from step in steps
                          where step.Status == awaitingStep
                          join proposal in proposals on step.ProposalId equals proposal.Id
                          orderby step.ManagerApprovedAtUtc, step.ProposalId
                          select new Waiting(proposal, step))
            .Take(maxCount + 1).ToListAsync(token);
        await fresh(token);
        // A proposal waiting for the General Manager without its waiting step is inconsistent: no page (as the GM list).
        var orphan = await proposals.AnyAsync(proposal => proposal.Status == awaitingProposal
            && !steps.Any(step => step.ProposalId == proposal.Id && step.Status == awaitingStep), token);
        var page = rows.Take(maxCount).ToArray();
        if (page.Length == 0 || orphan) return new PendingSnapshot(rows, orphan, [], []);
        var journals = page.Select(row => row.Proposal.SourceJournalId).Distinct().ToArray();
        var ids = page.Select(row => row.Proposal.Id).Distinct().ToArray();
        await fresh(token);
        // KLN-D17: the same company-bound predicate as the General Manager decision; one bulk read.
        var actors = await dbContext.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(voucher => voucher.CompanyId == companyId && voucher.Status == 2
                && voucher.JournalId != null && journals.Contains(voucher.JournalId.Value)
                && dbContext.SourceInvoiceCancellations.Any(cancellation => cancellation.CompanyId == companyId
                    && cancellation.SourceDocumentId == voucher.SourceDocumentId && cancellation.InvoiceId == voucher.InvoiceId
                    && cancellation.FinalizedVersion == voucher.FinalizedVersion))
            .Select(voucher => new AccountingJournalReversalWorkInboxSourceV1.PendingCancellationActor(voucher.JournalId!.Value,
                voucher.SourceActorId))
            .ToListAsync(token);
        await fresh(token);
        var finance = await dbContext.FinanceRejectionReversals.AsNoTracking()
            .Where(link => link.CompanyId == companyId && link.ProposalId != null && ids.Contains(link.ProposalId.Value))
            .ToListAsync(token);
        await fresh(token);
        return new PendingSnapshot(rows, orphan, actors, finance);
    }

    /// <summary>
    /// The one item builder of the screen list and the follow-up list. Fail closed, never truncated: an orphan waiting proposal,
    /// several or malformed Finance rows for one proposal, a Finance row no longer Proposed (the GM list's own check) or an empty
    /// actor produce no page. A proposal with more excluded people than the contract allows stays listed without them (S26c);
    /// its decision read refuses the same list, so no one decides it from Onaylarım (503), and the other rows are unaffected.
    /// </summary>
    internal static (IReadOnlyList<WorkInboxItemV1>? Items, bool HasMore) BuildPendingPage(PendingSnapshot snapshot, int maxCount,
        Guid companyId)
    {
        if (snapshot.Orphan) return (null, false);
        var page = snapshot.Rows.Take(maxCount).ToArray();
        var ids = page.Select(row => row.Proposal.Id).ToHashSet();
        var journals = page.Select(row => row.Proposal.SourceJournalId).ToHashSet();
        if (ids.Count != page.Length
            || snapshot.Actors.Any(actor => actor.ActorId == Guid.Empty || !journals.Contains(actor.JournalId)))
            return (null, false);
        var links = snapshot.Finance.GroupBy(link => link.ProposalId).ToArray();
        if (links.Any(link => link.Key is not { } proposal || link.Count() != 1 || !ids.Contains(proposal)
                || !AccountingStore.FinanceRejectionLinkWellFormed(link.Single(), companyId, proposal)
                || link.Single().Status != (int)AccountingFinanceRejectionReversalStatusV1.Proposed))
            return (null, false);
        var linkByProposal = links.ToDictionary(link => link.Key!.Value, link => link.Single());
        var actorsByJournal = snapshot.Actors.GroupBy(actor => actor.JournalId)
            .ToDictionary(group => group.Key, group => group.Select(actor => actor.ActorId).Distinct().ToArray());
        return WorkInboxFollowUpKitV1.Page(snapshot.Rows, maxCount, companyId, row => row.Proposal.CompanyId, row =>
            Item(row, actorsByJournal.GetValueOrDefault(row.Proposal.SourceJournalId) ?? [],
                linkByProposal.GetValueOrDefault(row.Proposal.Id)));
    }

    /// <summary>
    /// The people the General Manager decision refuses beside the proposer: the first approver, the Finance people of a linked
    /// proposal (<see cref="AccountingStore.FinanceRejectionDeciders"/>) and the KLN-D17 actors.
    /// </summary>
    internal static IReadOnlyList<Guid> GeneralManagerExcludedPeople(Guid proposedBy, Guid managerApprovedBy,
        AccountingFinanceRejectionReversalRow? link, IReadOnlyList<Guid> cancellationActors)
    {
        var finance = link is null ? [] : AccountingJournalReversalDecisionEligibilityV1.FinancePeople(
            AccountingStore.FinanceRejectionDeciders(link, proposedBy, managerApprovedBy));
        return [managerApprovedBy, .. finance, .. cancellationActors];
    }

    private static WorkInboxItemV1? Item(Waiting row, IReadOnlyList<Guid> cancellationActors,
        AccountingFinanceRejectionReversalRow? link)
    {
        var (proposal, step) = (row.Proposal, row.Step);
        if (proposal.Id == Guid.Empty || proposal.SourceJournalId == Guid.Empty || proposal.PeriodId == Guid.Empty
            || proposal.ProposedByUserId == Guid.Empty || proposal.ReversalJournalId is not null
            || proposal.Status != (int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager
            || step.CompanyId != proposal.CompanyId || step.ProposalId != proposal.Id || step.ManagerApprovedBy == Guid.Empty
            || step.Status != (int)AccountingGeneralManagerStepStatusV1.Awaiting || step.DecidedBy is not null
            || step.DecidedAtUtc is not null)
        {
            return null;
        }

        // S26c (one unreadable item no longer drops the Onaylarım page): a row whose excluded people cannot be carried is listed
        // with none, like a virman whose recorder cannot be read; DecisionItem still refuses it (503 for everyone).
        return Build(row, cancellationActors, link, listWithoutExcluded: true);
    }

    /// <summary>
    /// The item of one General Manager cycle, waiting or decided (WRK-03 slice 3): the same caption, rule, references and
    /// excluded people as the waiting row; a decided cycle must be consistent (<see cref="DecisionFact"/>).
    /// </summary>
    internal static WorkInboxItemV1? DecisionItem(Waiting row, IReadOnlyList<Guid> cancellationActors,
        AccountingFinanceRejectionReversalRow? link) =>
        DecisionFact(row.Proposal, row.Step) is null ? null : Build(row, cancellationActors, link);

    private static WorkInboxItemV1? Build(Waiting row, IReadOnlyList<Guid> cancellationActors,
        AccountingFinanceRejectionReversalRow? link, bool listWithoutExcluded = false)
    {
        var (proposal, step) = (row.Proposal, row.Step);
        if (proposal.Id == Guid.Empty || proposal.SourceJournalId == Guid.Empty || proposal.PeriodId == Guid.Empty
            || proposal.ProposedByUserId == Guid.Empty || step.CompanyId != proposal.CompanyId || step.ProposalId != proposal.Id
            || step.ManagerApprovedBy == Guid.Empty)
        {
            return null;
        }

        if (!AccountingJournalReversalWorkInboxSourceV1.TryExcludedDeciders(proposal.ProposedByUserId, null,
                GeneralManagerExcludedPeople(proposal.ProposedByUserId, step.ManagerApprovedBy, link, cancellationActors),
                out var excluded))
        {
            if (!listWithoutExcluded) return null;
            excluded = null;
        }

        return new WorkInboxItemV1(ModuleName, KindName, proposal.Id, AccountingWorkInboxFence.ShortReference(proposal.Id),
            step.ManagerApprovedAtUtc.ToUniversalTime(),
            ScreenPath,
            AccountingWorkInboxFence.Actor(proposal.ProposedByUserId),
            [new WorkApprovalRuleResultV1(GeneralManagerApprovalRequiredRule, null, null, null, null)],
            [
                new WorkApprovalReferenceV1("journal", AccountingWorkInboxFence.ShortReference(proposal.SourceJournalId),
                    proposal.SourceJournalId, AccountingWorkInboxFence.Link(JournalScreenPath, proposal.SourceJournalId)),
                new WorkApprovalReferenceV1("period", AccountingWorkInboxFence.ShortReference(proposal.PeriodId), proposal.PeriodId, null),
            ], excluded);
    }

    /// <summary>The General Manager cycle's decision, from the proposal and its step only (stored times only).</summary>
    internal static WorkInboxDecisionFactV1? DecisionFact(AccountingJournalReversalProposalRow proposal,
        AccountingJournalReversalGeneralManagerStepRow step)
    {
        if (proposal.Id == Guid.Empty || proposal.CompanyId == Guid.Empty || step.CompanyId != proposal.CompanyId
            || step.ProposalId != proposal.Id || step.ManagerApprovedBy == Guid.Empty) return null;
        var since = step.ManagerApprovedAtUtc.ToUniversalTime();
        var status = (AccountingJournalReversalProposalStatusV1)proposal.Status;
        return (AccountingGeneralManagerStepStatusV1)step.Status switch
        {
            AccountingGeneralManagerStepStatusV1.Awaiting when step.DecidedBy is null && step.DecidedAtUtc is null
                && status == AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager =>
                WorkInboxDecisionFactV1.Pending(proposal.CompanyId, proposal.Id, since),
            AccountingGeneralManagerStepStatusV1.Approved when step.DecidedBy is { } by && by != Guid.Empty
                && step.DecidedAtUtc is { } at && status == AccountingJournalReversalProposalStatusV1.Approved
                && proposal.ReversalJournalId is not null =>
                WorkInboxDecisionFactV1.Decided(proposal.CompanyId, proposal.Id, since, at.ToUniversalTime(), WorkInboxDecisionsV1.Approved),
            // A General Manager rejection, or the S9a correction-linked close recorded on the step as its rejection.
            AccountingGeneralManagerStepStatusV1.Rejected when step.DecidedBy is { } by && by != Guid.Empty
                && step.DecidedAtUtc is { } at && status == AccountingJournalReversalProposalStatusV1.Rejected
                && proposal.ReversalJournalId is null =>
                WorkInboxDecisionFactV1.Decided(proposal.CompanyId, proposal.Id, since, at.ToUniversalTime(), WorkInboxDecisionsV1.Rejected),
            _ => null,
        };
    }

    internal sealed record Waiting(AccountingJournalReversalProposalRow Proposal, AccountingJournalReversalGeneralManagerStepRow Step);

    internal sealed record PendingSnapshot(IReadOnlyList<Waiting> Rows, bool Orphan,
        IReadOnlyList<AccountingJournalReversalWorkInboxSourceV1.PendingCancellationActor> Actors,
        IReadOnlyList<AccountingFinanceRejectionReversalRow> Finance);
}
