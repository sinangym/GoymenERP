using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// W1-A (AI-D31, AI-D32): the normal journal drafts waiting for approval, as Accounting lists them for the Work inbox. A
/// draft waits while its status is Draft (the approve command refuses anything else, <c>..._draft_not_pending</c>) since it
/// was prepared; it is approved and posted on the draft's approval screen by a company-wide holder of
/// <c>accounting.normal-journal.draft.approve</c>.
/// <para>
/// Maker ≠ checker as the owner enforces it (ROL-D14, locked): the approve command refuses the draft's preparer
/// (<c>accounting_normal_journal_draft_self_approval</c>; a draft whose source is a credit movement proposal keeps its Q9
/// code <c>accounting_credit_journal_self_approval</c>), so the preparer is always the maker (YOL-D23). FNS-D248: on the
/// virman journal the cash transfer's Finance recorder is refused too (coded 422 <c>excluded_actor:recorder</c>) and is the
/// item's one excluded decider. The approve command accepts only a company-wide grant (D11: no scoped approver).
/// </para>
/// </summary>
internal sealed partial class AccountingNormalJournalDraftWorkInboxSourceV1(
    AccountingDbContext dbContext,
    AccountingWorkInboxFence fence, INormalJournalDraftDecisionReadV1? owner = null,
    FinanceCashTransferRecorderReadV1? cashTransferRecorders = null) : IWorkInboxFollowUpSourceV1
{
    public const string ModuleName = "accounting";
    public const string KindName = "accounting.normal-journal-draft.v1";
    public const string ScreenPath = "/onaylarim/accounting.normal-journal-draft.v1";

    /// <summary>A normal journal draft is posted only with the approve grant, by someone other than its preparer (ROL-D14).</summary>
    public const string ApprovalRequiredRule = "accounting.normal-journal-draft-approval-required";

    /// <summary>The draft comes from a credit movement: its preparer may not approve it (Q9).</summary>
    public const string CreditMakerCheckerRule = "accounting.credit-journal-maker-checker";

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => NormalJournalPermissionNamesV1.DraftApprove;

    public Task<WorkInboxSourceResultV1> ListPendingAsync(
        WorkInboxSourceContextV1 context,
        int maxCount,
        CancellationToken cancellationToken) =>
        fence.ListAsync(context, ApproverPermission, maxCount,
            token => ReadPendingAsync(context.CompanyId, maxCount, token),
            snapshot => BuildPendingPage(snapshot, maxCount),
            cancellationToken);

    /// <summary>
    /// The one pending read of the screen list and the follow-up list: the company's Draft records (oldest first, at most
    /// <paramref name="maxCount"/> + 1) and which of the page's sources are credit movement proposals.
    /// </summary>
    private async Task<PendingDrafts> ReadPendingAsync(Guid company, int maxCount, CancellationToken token)
    {
        var drafts = await dbContext.NormalJournalDrafts.AsNoTracking()
            .Where(row => row.CompanyId == company && row.Status == (int)NormalJournalDraftStatusV1.Draft)
            .OrderBy(row => row.PreparedAtUtc).ThenBy(row => row.Id)
            .Take(maxCount + 1)
            .ToListAsync(token);
        var sourceIds = drafts.Take(maxCount).Select(row => row.SourceId).Distinct().ToArray();
        var creditSources = await dbContext.CreditMovementProposals.AsNoTracking()
            .Where(row => row.CompanyId == company && sourceIds.Contains(row.Id))
            .Select(row => row.Id)
            .ToListAsync(token);
        // FNS-D248: the virman drafts' Finance recorders (excluded deciders, so the reminders skip them).
        var recorders = await AccountingStore.CashTransferRecordersAsync(dbContext, company, drafts.Take(maxCount), token,
            cashTransferRecorders);
        return new PendingDrafts(drafts, creditSources.ToHashSet(), recorders);
    }

    /// <summary>The one item builder of the screen list and the follow-up list.</summary>
    private static (IReadOnlyList<WorkInboxItemV1>? Items, bool HasMore) BuildPendingPage(PendingDrafts snapshot, int maxCount) =>
        // inceleme: a virman whose recorder source cannot be read stays listed (no recorder to exclude); its decision read
        // is unavailable, so the decision answers 503, and the other rows are unaffected.
        AccountingWorkInboxFence.Page(snapshot.Drafts, maxCount, row => Item(row, snapshot.Credit.Contains(row.SourceId),
            snapshot.Recorders.GetValueOrDefault(row.Id, AccountingStore.CashTransferRecorderV1.None).RecordedBy));

    private sealed record PendingDrafts(IReadOnlyList<NormalJournalDraftRow> Drafts, IReadOnlySet<Guid> Credit,
        IReadOnlyDictionary<Guid, AccountingStore.CashTransferRecorderV1> Recorders);

    private static WorkInboxItemV1? Item(NormalJournalDraftRow row, bool creditSource, Guid? transferRecordedBy)
    {
        if (row.Id == Guid.Empty || row.PreparedByUserId == Guid.Empty || row.SourceId == Guid.Empty
            || row.CurrencyId == Guid.Empty || row.ApprovedByUserId is not null || row.PostedJournalId is not null
            || transferRecordedBy == Guid.Empty)
        {
            return null;
        }

        var rules = new List<WorkApprovalRuleResultV1>(2) { new(ApprovalRequiredRule, null, null, null, null) };
        var references = new List<WorkApprovalReferenceV1>(2)
        {
            creditSource
                ? new("credit-movement-proposal", AccountingWorkInboxFence.ShortReference(row.SourceId), row.SourceId, null)
                : new("source-record", AccountingWorkInboxFence.ShortReference(row.SourceId), row.SourceId, null),
            new("currency", AccountingWorkInboxFence.ShortReference(row.CurrencyId), row.CurrencyId, null),
        };
        if (creditSource)
        {
            rules.Add(new(CreditMakerCheckerRule, null, null, null, null));
        }

        // FNS-D248: the virman's Finance recorder, when another person than the preparer, may not approve it either.
        IReadOnlyList<string>? excluded = transferRecordedBy is { } recorder && recorder != row.PreparedByUserId
            ? [AccountingWorkInboxFence.Actor(recorder)]
            : null;
        return new WorkInboxItemV1(ModuleName, KindName, row.Id, AccountingWorkInboxFence.ShortReference(row.Id),
            row.PreparedAtUtc.ToUniversalTime(), AccountingWorkInboxFence.Link(ScreenPath, row.Id),
            AccountingWorkInboxFence.Actor(row.PreparedByUserId), rules, references, excluded);
    }
}
