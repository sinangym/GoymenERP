using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (KLN-D124, KLN-D129, S26c FNS-D136; YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the normal journal drafts waiting
/// at the General Manager step (a manual draft or the virman / cash-transfer journal; no other draft reaches status 4), as one
/// Onaylarım kind and its follow-up. The same records the separate General Manager list shows: one record, two views. Only a
/// company-wide holder of the existing <c>accounting.journal.gm-approve</c> reads it (no new permission).
/// <list type="bullet">
/// <item>Waiting since: the step's stored <c>ManagerApprovedAtUtc</c>.</item>
/// <item>Excluded deciders: exactly the General Manager decision's people
/// (<see cref="AccountingStore.NormalDraftDeciders"/>): the preparer (<c>PreparedBy</c>) and the Accounting Manager who
/// approved first.</item>
/// <item>Decision (D10), from the draft and its step only: an Awaiting step waits; an Approved or Rejected step was decided
/// at the step's stored <c>DecidedAtUtc</c>. Anything inconsistent is unavailable.</item>
/// <item>The link opens the draft's detail screen; WRK-03 slice 3 decides the row through the Work decision host, which
/// calls the owner's General Manager commands (see the Decision partial).</item>
/// </list>
/// </summary>
internal sealed partial class AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1(
    AccountingDbContext dbContext,
    AccountingWorkInboxFence fence, FinanceCashTransferRecorderReadV1? cashTransferRecorders = null) : IWorkInboxFollowUpSourceV1
{
    public const string ModuleName = "accounting";
    public const string KindName = "accounting.normal-journal-draft-general-manager.v1";

    /// <summary>The normal journal draft detail screen (<c>/muhasebe/normal-fisler/:draftId</c>).</summary>
    public const string ScreenPath = "/muhasebe/normal-fisler";

    /// <summary>The Accounting Manager approved; the journal needs the General Manager too (FNS-D136).</summary>
    public const string GeneralManagerApprovalRequiredRule = "accounting.normal-journal-draft-general-manager-approval-required";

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
        // The permission and company are read again between the two reads (as the reversal source).
        async Task FreshReadFence(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (await fence.CheckAsync(context, ApproverPermission, token) is { } refused)
            {
                if (refused.Outcome == NativeApprovalQueueOutcomeV1.Denied) throw new UnauthorizedAccessException();
                throw new InvalidOperationException("General Manager normal journal draft authority unavailable.");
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
            var rows = await dbContext.NormalJournalDrafts.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            if (rows.Count != 1) return null;
            await fence.FollowUpFence(companyId)(token);
            var steps = await dbContext.NormalJournalDraftGeneralManagerSteps.AsNoTracking()
                .Where(step => step.CompanyId == companyId && step.DraftId == itemId).Take(2).ToListAsync(token);
            return steps.Count == 1 ? DecisionFact(rows[0], steps[0]) : null;
        }, cancellationToken);

    /// <summary>
    /// The one pending read of the screen list and the follow-up list: the waiting steps whose draft waits for the General
    /// Manager (oldest manager approval first, at most <paramref name="maxCount"/> + 1) and whether a waiting draft lacks its
    /// waiting step, with <paramref name="fresh"/> between the reads.
    /// </summary>
    private async Task<PendingSnapshot> ReadPendingAsync(Guid companyId, int maxCount, Func<CancellationToken, Task> fresh,
        CancellationToken token)
    {
        const int awaitingDraft = (int)NormalJournalDraftStatusV1.AwaitingGeneralManager;
        const int awaitingStep = (int)AccountingGeneralManagerStepStatusV1.Awaiting;
        var drafts = dbContext.NormalJournalDrafts.AsNoTracking().Where(row => row.CompanyId == companyId);
        var steps = dbContext.NormalJournalDraftGeneralManagerSteps.AsNoTracking().Where(row => row.CompanyId == companyId);
        var rows = await (from step in steps
                          where step.Status == awaitingStep
                          join draft in drafts on step.DraftId equals draft.Id
                          orderby step.ManagerApprovedAtUtc, step.DraftId
                          select new Waiting(draft, step))
            .Take(maxCount + 1).ToListAsync(token);
        await fresh(token);
        // FNS-D248: the virman drafts' Finance recorders are excluded too.
        var recorders = await AccountingStore.CashTransferRecordersAsync(dbContext, companyId, rows.Select(row => row.Draft), token,
            cashTransferRecorders);
        rows = [.. rows.Select(row => row with { Recorder = recorders.GetValueOrDefault(row.Draft.Id, AccountingStore.CashTransferRecorderV1.None) })];
        var orphan = await drafts.AnyAsync(draft => draft.Status == awaitingDraft
            && !steps.Any(step => step.DraftId == draft.Id && step.Status == awaitingStep), token);
        await fresh(token);
        return new PendingSnapshot(rows, orphan);
    }

    /// <summary>The one item builder of the screen list and the follow-up list; an orphan waiting draft gives no page.</summary>
    internal static (IReadOnlyList<WorkInboxItemV1>? Items, bool HasMore) BuildPendingPage(PendingSnapshot snapshot, int maxCount,
        Guid companyId) =>
        snapshot.Orphan
            ? (null, false)
            : WorkInboxFollowUpKitV1.Page(snapshot.Rows, maxCount, companyId, row => row.Draft.CompanyId, Item);

    private static WorkInboxItemV1? Item(Waiting row)
    {
        var (draft, step) = (row.Draft, row.Step);
        if (draft.Id == Guid.Empty || draft.PreparedByUserId == Guid.Empty || draft.SourceId == Guid.Empty
            || draft.CurrencyId == Guid.Empty || draft.PostedJournalId is not null
            || draft.Status != (int)NormalJournalDraftStatusV1.AwaitingGeneralManager
            || step.CompanyId != draft.CompanyId || step.DraftId != draft.Id || step.ManagerApprovedBy == Guid.Empty
            || step.PeriodId == Guid.Empty || step.Status != (int)AccountingGeneralManagerStepStatusV1.Awaiting
            || step.DecidedBy is not null || step.DecidedAtUtc is not null)
        {
            return null;
        }

        return Build(row);
    }

    /// <summary>
    /// The item of one General Manager cycle, waiting or decided (WRK-03 slice 3): the same caption, rule, references and
    /// excluded people as the waiting row; a decided cycle must be consistent (<see cref="DecisionFact"/>).
    /// </summary>
    internal static WorkInboxItemV1? DecisionItem(Waiting row) => DecisionFact(row.Draft, row.Step) is null ? null : Build(row);

    private static WorkInboxItemV1? Build(Waiting row)
    {
        var (draft, step) = (row.Draft, row.Step);
        if (draft.Id == Guid.Empty || draft.PreparedByUserId == Guid.Empty || draft.SourceId == Guid.Empty
            || draft.CurrencyId == Guid.Empty || step.CompanyId != draft.CompanyId || step.DraftId != draft.Id
            || step.ManagerApprovedBy == Guid.Empty || step.PeriodId == Guid.Empty)
        {
            return null;
        }

        // FNS-D136: the same people the General Manager decision refuses; the preparer stays PreparedBy.
        // FNS-D248: the virman's Finance recorder, when another person, is excluded as well.
        var people = AccountingStore.NormalDraftDeciders(draft.PreparedByUserId, step.ManagerApprovedBy, row.Recorder);
        var others = new List<string>(2);
        if (people.FirstApprover is { } manager && manager != people.ProposedBy) others.Add(AccountingWorkInboxFence.Actor(manager));
        if (people.RecordedBy != Guid.Empty && people.RecordedBy != people.ProposedBy && people.RecordedBy != people.FirstApprover)
            others.Add(AccountingWorkInboxFence.Actor(people.RecordedBy));
        IReadOnlyList<string>? excluded = others.Count == 0 ? null : others;
        return new WorkInboxItemV1(ModuleName, KindName, draft.Id, AccountingWorkInboxFence.ShortReference(draft.Id),
            step.ManagerApprovedAtUtc.ToUniversalTime(), AccountingWorkInboxFence.Link(ScreenPath, draft.Id),
            AccountingWorkInboxFence.Actor(draft.PreparedByUserId),
            [new WorkApprovalRuleResultV1(GeneralManagerApprovalRequiredRule, null, null, null, null)],
            [
                new WorkApprovalReferenceV1("source-record", AccountingWorkInboxFence.ShortReference(draft.SourceId), draft.SourceId, null),
                new WorkApprovalReferenceV1("currency", AccountingWorkInboxFence.ShortReference(draft.CurrencyId), draft.CurrencyId, null),
                new WorkApprovalReferenceV1("period", AccountingWorkInboxFence.ShortReference(step.PeriodId), step.PeriodId, null),
            ], excluded);
    }

    /// <summary>The General Manager cycle's decision, from the draft and its step only (stored times only).</summary>
    internal static WorkInboxDecisionFactV1? DecisionFact(NormalJournalDraftRow draft, AccountingNormalJournalDraftGeneralManagerStepRow step)
    {
        if (draft.Id == Guid.Empty || draft.CompanyId == Guid.Empty || step.CompanyId != draft.CompanyId || step.DraftId != draft.Id
            || step.ManagerApprovedBy == Guid.Empty) return null;
        var since = step.ManagerApprovedAtUtc.ToUniversalTime();
        var status = (NormalJournalDraftStatusV1)draft.Status;
        return (AccountingGeneralManagerStepStatusV1)step.Status switch
        {
            AccountingGeneralManagerStepStatusV1.Awaiting when step.DecidedBy is null && step.DecidedAtUtc is null
                && status == NormalJournalDraftStatusV1.AwaitingGeneralManager && draft.PostedJournalId is null =>
                WorkInboxDecisionFactV1.Pending(draft.CompanyId, draft.Id, since),
            AccountingGeneralManagerStepStatusV1.Approved when step.DecidedBy is { } by && by != Guid.Empty
                && step.DecidedAtUtc is { } at && status == NormalJournalDraftStatusV1.Approved =>
                WorkInboxDecisionFactV1.Decided(draft.CompanyId, draft.Id, since, at.ToUniversalTime(), WorkInboxDecisionsV1.Approved),
            AccountingGeneralManagerStepStatusV1.Rejected when step.DecidedBy is { } by && by != Guid.Empty
                && step.DecidedAtUtc is { } at && status == NormalJournalDraftStatusV1.Rejected && draft.PostedJournalId is null =>
                WorkInboxDecisionFactV1.Decided(draft.CompanyId, draft.Id, since, at.ToUniversalTime(), WorkInboxDecisionsV1.Rejected),
            _ => null,
        };
    }

    internal sealed record Waiting(NormalJournalDraftRow Draft, AccountingNormalJournalDraftGeneralManagerStepRow Step)
    {
        /// <summary>FNS-D248: the virman's Finance recorder (none for any other draft).</summary>
        public AccountingStore.CashTransferRecorderV1 Recorder { get; init; } = AccountingStore.CashTransferRecorderV1.None;
    }

    internal sealed record PendingSnapshot(IReadOnlyList<Waiting> Rows, bool Orphan);
}
