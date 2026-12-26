using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// W1-A (AI-D31, AI-D32): the journal reversal proposals waiting for a decision (ACC-V1), as Accounting lists them for the
/// Work inbox. A proposal waits while its status is Pending (the decision refuses anything else) since it was proposed; it
/// is decided on the reversal approval screen by a company-wide holder of <c>accounting.journal.reverse.approve</c> other
/// than its proposer (<c>MakerCheckerRequired</c>); KLN-D17 additionally excludes the actual invoice cancellation source actor, and a
/// Finance-rejection reversal (S9p) excludes the people of its Finance rejection row.
/// Purpose reads obtain that additional actor from the same owner predicate as the native command. The reversal proposals an invoiced-shipment
/// cost cancellation creates are the same records and are listed here too.
/// The decision command accepts only a company-wide grant (D11: no scoped approver).
/// </summary>
internal sealed partial class AccountingJournalReversalWorkInboxSourceV1(
    AccountingDbContext dbContext,
    AccountingWorkInboxFence fence,
    IAccountingJournalReversalDecisionReadV1? owner = null) : IWorkInboxFollowUpSourceV1
{
    public const string ModuleName = "accounting";
    public const string KindName = "accounting.journal-reversal.v1";
    public const string ScreenPath = "/onaylarim/accounting.journal-reversal.v1";
    public const string JournalScreenPath = "/muhasebe/fisler";

    /// <summary>A posted journal is reversed only with a different person's approval (maker ≠ checker).</summary>
    public const string ApprovalRequiredRule = "accounting.journal-reversal-approval-required";

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => AccountingJournalReversalPermissionNamesV1.Approve;

    public async Task<WorkInboxSourceResultV1> ListPendingAsync(
        WorkInboxSourceContextV1 context,
        int maxCount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context); ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        cancellationToken.ThrowIfCancellationRequested();
        if (context.GrantScope is not null) return WorkInboxSourceResultV1.Denied();
        var answer = await fence.ListAsync(context, ApproverPermission, maxCount,
            token => ReadPendingPageAsync(context.CompanyId, maxCount, FreshReadFence, token),
            page => BuildPendingPage(page.Rows, page.Actors, page.Finance, maxCount, context.CompanyId), cancellationToken);
        // The existing shared fence can receive a normal-completing, cancelled provider response.
        cancellationToken.ThrowIfCancellationRequested();
        return answer;
        async Task FreshReadFence(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (await fence.CheckAsync(context, ApproverPermission, token) is { } refused)
            {
                if (refused.Outcome == NativeApprovalQueueOutcomeV1.Denied) throw new UnauthorizedAccessException();
                throw new InvalidOperationException("Journal reversal pending authority unavailable.");
            }
            token.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// The one pending read of the screen list and the follow-up list: the company's Pending proposals (oldest first, at most
    /// <paramref name="maxCount"/> + 1), the KLN-D17 cancellation actors and the Finance rejection rows of the page, with
    /// <paramref name="fresh"/> (the caller's authority fence, or the follow-up's company check) between the reads.
    /// </summary>
    private async Task<PendingPage> ReadPendingPageAsync(Guid companyId, int maxCount, Func<CancellationToken, Task> fresh,
        CancellationToken token)
    {
        var rows = await dbContext.JournalReversalProposals.AsNoTracking()
            .Where(row => row.CompanyId == companyId
                && row.Status == (int)AccountingJournalReversalProposalStatusV1.Pending)
            .OrderBy(row => row.ProposedAtUtc).ThenBy(row => row.Id)
            .Take(maxCount + 1).ToListAsync(token);
        var journals = rows.Take(maxCount).Select(row => row.SourceJournalId).Distinct().ToArray();
        if (journals.Length == 0) return new PendingPage(rows, [], []);
        var proposals = rows.Take(maxCount).Select(row => row.Id).Distinct().ToArray();
        await fresh(token);
        // Same company-bound KLN-D17 predicate as native approval; one bulk read, never N+1 human reads.
        var actors = await dbContext.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(voucher => voucher.CompanyId == companyId && voucher.Status == 2
                && voucher.JournalId != null && journals.Contains(voucher.JournalId.Value)
                && dbContext.SourceInvoiceCancellations.Any(cancellation => cancellation.CompanyId == companyId
                    && cancellation.SourceDocumentId == voucher.SourceDocumentId && cancellation.InvoiceId == voucher.InvoiceId
                    && cancellation.FinalizedVersion == voucher.FinalizedVersion))
            .Select(voucher => new PendingCancellationActor(voucher.JournalId!.Value, voucher.SourceActorId))
            .ToListAsync(token);
        await fresh(token);
        // Finance-rejection reversals: the rows linked to this page's proposals, one bulk read (never N+1).
        var finance = await dbContext.FinanceRejectionReversals.AsNoTracking()
            .Where(link => link.CompanyId == companyId && link.ProposalId != null
                && proposals.Contains(link.ProposalId.Value))
            .ToListAsync(token);
        await fresh(token);
        return new PendingPage(rows, actors, finance);
    }

    internal static (IReadOnlyList<WorkInboxItemV1>? Items, bool HasMore) BuildPendingPage(
        IReadOnlyList<AccountingJournalReversalProposalRow> rows, IReadOnlyList<PendingCancellationActor> actors, int maxCount) =>
        BuildPendingPage(rows, actors, [], maxCount, rows.FirstOrDefault()?.CompanyId ?? Guid.Empty);

    /// <summary>
    /// The page. A proposal linked to a Finance rejection row lists that row's people (the same roles the decision refuses,
    /// <see cref="AccountingJournalReversalDecisionEligibilityV1.FinancePeople"/>) as excluded deciders beside the KLN-D17
    /// cancellation actor. Fail closed, never truncated: several rows for one proposal, a malformed row or a row of no listed
    /// proposal produce no page (the source is then unavailable in Onaylarım; other kinds still list). A proposal whose excluded
    /// people cannot be carried (<see cref="TryExcludedDeciders"/> refuses: more than
    /// <see cref="WorkInboxRulesV1.MaxExcludedDecidersPerItem"/> people or an empty id) stays listed without them; its decision
    /// read refuses the same list, so no one decides it from Onaylarım (503), and the other rows are unaffected.
    /// </summary>
    internal static (IReadOnlyList<WorkInboxItemV1>? Items, bool HasMore) BuildPendingPage(
        IReadOnlyList<AccountingJournalReversalProposalRow> rows, IReadOnlyList<PendingCancellationActor> actors,
        IReadOnlyList<AccountingFinanceRejectionReversalRow> finance, int maxCount, Guid companyId)
    {
        var page = rows.Take(maxCount).ToArray();
        var journalIds = page.Select(row => row.SourceJournalId).ToHashSet();
        var groups = actors.GroupBy(actor => actor.JournalId).ToArray();
        // Approved voucher JournalId equals its primary Id. Never guess if malformed/legacy rows violate uniqueness.
        if (groups.Any(group => group.Count() != 1) || actors.Any(actor => actor.ActorId == Guid.Empty || !journalIds.Contains(actor.JournalId)))
            return (null, false);
        var proposedBy = page.ToDictionary(row => row.Id, row => row.ProposedByUserId);
        if (proposedBy.Count != page.Length) return (null, false);
        var links = finance.GroupBy(link => link.ProposalId).ToArray();
        if (links.Any(link => link.Key is not { } proposal || link.Count() != 1 || !proposedBy.ContainsKey(proposal)
                || !AccountingStore.FinanceRejectionLinkWellFormed(link.Single(), companyId, proposal)))
            return (null, false);
        var peopleByProposal = links.ToDictionary(link => link.Key!.Value, link => AccountingJournalReversalDecisionEligibilityV1
            .FinancePeople(AccountingStore.FinanceRejectionDeciders(link.Single(), proposedBy[link.Key!.Value], null)));
        var actorByJournal = groups.ToDictionary(group => group.Key, group => group.Single().ActorId);
        return AccountingWorkInboxFence.Page(rows, maxCount, row =>
            Item(row, actorByJournal.TryGetValue(row.SourceJournalId, out var actor) ? actor : null,
                peopleByProposal.GetValueOrDefault(row.Id)));
    }
    internal sealed record PendingCancellationActor(Guid JournalId, Guid ActorId);
    private sealed record PendingPage(IReadOnlyList<AccountingJournalReversalProposalRow> Rows, IReadOnlyList<PendingCancellationActor> Actors,
        IReadOnlyList<AccountingFinanceRejectionReversalRow> Finance);

    /// <summary>
    /// The list row. S26c (one unreadable item no longer drops the Onaylarım page): when the excluded people cannot be carried
    /// the row is listed with none, like a virman whose recorder cannot be read. It is not decidable by anyone:
    /// <see cref="DecisionItem"/> refuses the same list, so the decision read is unavailable and the Work host answers 503.
    /// </summary>
    internal static WorkInboxItemV1? Item(AccountingJournalReversalProposalRow row, Guid? cancellationActor,
        IReadOnlyList<Guid>? financePeople)
    {
        if (row.Id == Guid.Empty || row.SourceJournalId == Guid.Empty || row.PeriodId == Guid.Empty
            || row.ProposedByUserId == Guid.Empty || row.DecidedByUserId is not null || row.ReversalJournalId is not null)
        {
            return null;
        }

        return IdentityItem(row.Id, row.SourceJournalId, row.PeriodId, row.ProposedByUserId, row.ProposedAtUtc, cancellationActor,
                financePeople)
            ?? Shape(row.Id, row.SourceJournalId, row.PeriodId, row.ProposedByUserId, row.ProposedAtUtc, null);
    }

    /// <summary>
    /// The excluded deciders beside the proposer (who stays <c>PreparedBy</c>): the KLN-D17 cancellation actor and the Finance
    /// people, as user ids, distinct and ordinally sorted. Null when there is none, and null (refused) when an id is empty or
    /// the list would exceed <see cref="WorkInboxRulesV1.MaxExcludedDecidersPerItem"/>.
    /// </summary>
    internal static bool TryExcludedDeciders(Guid proposedBy, Guid? cancellationActor, IReadOnlyList<Guid>? financePeople,
        out IReadOnlyList<string>? excluded)
    {
        excluded = null;
        if (cancellationActor == Guid.Empty || financePeople?.Contains(Guid.Empty) == true) return false;
        var people = (cancellationActor is { } actor ? [actor] : Array.Empty<Guid>()).Concat(financePeople ?? [])
            .Where(person => person != proposedBy).Select(AccountingWorkInboxFence.Actor).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray();
        if (people.Length > WorkInboxRulesV1.MaxExcludedDecidersPerItem) return false;
        excluded = people.Length == 0 ? null : people;
        return true;
    }

    private static WorkInboxItemV1? IdentityItem(Guid proposalId, Guid sourceJournalId, Guid periodId,
        Guid proposedBy, DateTimeOffset proposedAtUtc, Guid? cancellationActor, IReadOnlyList<Guid>? financePeople)
    {
        if (proposalId == Guid.Empty || sourceJournalId == Guid.Empty || periodId == Guid.Empty || proposedBy == Guid.Empty
            || !TryExcludedDeciders(proposedBy, cancellationActor, financePeople, out var excluded)) return null;
        return Shape(proposalId, sourceJournalId, periodId, proposedBy, proposedAtUtc, excluded);
    }

    private static WorkInboxItemV1 Shape(Guid proposalId, Guid sourceJournalId, Guid periodId, Guid proposedBy,
        DateTimeOffset proposedAtUtc, IReadOnlyList<string>? excluded) =>
        new WorkInboxItemV1(ModuleName, KindName, proposalId, AccountingWorkInboxFence.ShortReference(proposalId),
            proposedAtUtc.ToUniversalTime(), AccountingWorkInboxFence.Link(ScreenPath, proposalId),
            AccountingWorkInboxFence.Actor(proposedBy),
            [new WorkApprovalRuleResultV1(ApprovalRequiredRule, null, null, null, null)],
            [
                new WorkApprovalReferenceV1("journal", AccountingWorkInboxFence.ShortReference(sourceJournalId),
                    sourceJournalId, AccountingWorkInboxFence.Link(JournalScreenPath, sourceJournalId)),
                new WorkApprovalReferenceV1("period", AccountingWorkInboxFence.ShortReference(periodId), periodId, null),
            ], excluded);
}
