using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// proje item A (in-memory provider; the serializable lock is covered on SQL): the first approver rejects a Pending
/// reversal proposal under the existing approval permission. Same refusals as approval, no journal, the reason is kept, the
/// answer is recorded (same key replays), a Finance-linked rejection becomes ReversalRejected and may be proposed again.
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    [Fact]
    public async Task The_first_approver_rejects_a_pending_general_proposal_with_a_reason_and_the_proposer_cannot()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-manager-reject");
        var proposalId = Guid.NewGuid();
        Assert.Equal(AccountingApiStatus.Created,
            (await book.ProposeAsync(Maker, Proposal(proposalId, source.Id, book.September), $"propose-{proposalId:N}")).Status);

        Assert.Equal(AccountingApiStatus.Denied, (await book.ManagerRejectAsync(Maker, proposalId, 1, "SENTETIK kendi", "reject-own")).Status);
        Assert.Equal((AccountingApiStatus.Invalid, "reason"), Pair(await book.ManagerRejectAsync(Checker, proposalId, 1, "  ", "reject-blank")));
        await book.AssertUndecidedAsync(proposalId);

        var rejected = await book.ManagerRejectAsync(Checker, proposalId, 1, " SENTETIK yanlis fis ", "reject-checker");

        Assert.Equal((AccountingApiStatus.Ok, "Rejected", "SENTETIK yanlis fis", (Guid?)null, 2),
            (rejected.Status, rejected.Resource!.Status, rejected.Resource.DecisionReason, rejected.Resource.ReversalJournalId,
                rejected.Resource.Version));
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        var row = await book.ProposalRowAsync(proposalId);
        Assert.Equal(((int)AccountingJournalReversalProposalStatusV1.Rejected, Checker), (row.Status, row.DecidedByUserId!.Value));
        var replay = await book.ManagerRejectAsync(Checker, proposalId, 1, " SENTETIK yanlis fis ", "reject-checker");
        Assert.Equal((AccountingApiStatus.Ok, true), (replay.Status, replay.IsReplay));
        var stale = await book.ManagerRejectAsync(SecondChecker, proposalId, 1, "SENTETIK", "reject-stale");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.VersionConflict), (stale.Status, stale.Code));
        var late = await book.ManagerRejectAsync(SecondChecker, proposalId, 2, "SENTETIK", "reject-late");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingJournalReversalPolicyCodesV1.NotPending), (late.Status, late.Code));
        Assert.Equal(AccountingApiStatus.Conflict, (await book.ApproveAsync(SecondChecker, proposalId, 2, "approve-after-reject")).Status);
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
    }

    [Fact]
    public async Task A_finance_linked_proposal_rejected_by_the_manager_returns_the_rejection_for_a_new_proposal()
    {
        var book = await Book.CreateAsync();
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-manager-reject-finance");
        var eventId = (await book.RejectionByProposalAsync(proposalId)).EventId;
        foreach (var excluded in new[] { Rejecter, Recorder })
            AssertExcludedActor(await book.ManagerRejectAsync(excluded, proposalId, 1, "SENTETIK", $"reject-excluded-{excluded:N}"));
        await book.AssertUndecidedAsync(proposalId);

        Assert.Equal(AccountingApiStatus.Ok, (await book.ManagerRejectAsync(Checker, proposalId, 1, "SENTETIK eksik belge", "reject-finance")).Status);

        var row = await book.RejectionRowAsync(eventId);
        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.ReversalRejected, (Guid?)proposalId), (row.Status, row.ProposalId));
        Assert.Contains("Muhasebe müdürü ters fişi reddetti; Finans reddi çözülmedi, muhasebe yeni bir ters fiş önerebilir.",
            book.Audit.ReasonsFor(eventId));
        var listed = Assert.Single(await book.ListRejectionsAsync());
        Assert.Equal(("ReversalRejected", "Rejected", "SENTETIK eksik belge", AccountingFinanceRejectionReviewReasonSourcesV1.Recorded,
                AccountingFinanceRejectionRejectedByStepsV1.Manager),
            (listed.Status, listed.ProposalStatus, listed.ReviewReason, listed.ReviewReasonSource, listed.RejectedByStep));
        Assert.Empty(await book.ReversalsOfAsync(source.Id));

        var again = Guid.NewGuid();
        var view = await book.ProposeRejectionAsync(Maker, eventId, new(again, book.September, RejectionDay, RejectionDay, null, "SENTETIK yeniden"));
        Assert.Equal(("Proposed", again), (view.Status, view.ProposalId!.Value));
    }

    [Fact]
    public async Task The_first_approver_can_no_longer_reject_a_proposal_waiting_for_the_general_manager()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (_, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-manager-reject-awaiting");
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "awaiting-manager")).Resource!.Status);

        var refused = await book.ManagerRejectAsync(SecondChecker, proposalId, 2, "SENTETIK", "reject-awaiting");

        Assert.Equal((AccountingApiStatus.Conflict, AccountingJournalReversalStoreCodesV1.AwaitingGeneralManager), (refused.Status, refused.Code));
        var row = await book.ProposalRowAsync(proposalId);
        Assert.Equal(((int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager, 2), (row.Status, row.Version));
    }

    [Fact]
    public async Task A_proposal_whose_period_has_closed_is_still_rejected_and_no_journal_is_written()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-manager-reject-closed");
        var proposalId = Guid.NewGuid();
        Assert.Equal(AccountingApiStatus.Created,
            (await book.ProposeAsync(Maker, Proposal(proposalId, source.Id, book.September), $"propose-{proposalId:N}")).Status);
        await book.ClosePeriodAsync(book.September);
        var journals = await book.JournalCountAsync();

        var rejected = await book.ManagerRejectAsync(Checker, proposalId, 1, "SENTETIK donem kapandi", "reject-closed");

        Assert.Equal((AccountingApiStatus.Ok, "Rejected"), (rejected.Status, rejected.Resource!.Status));
        Assert.Equal(journals, await book.JournalCountAsync());
    }

    private static (AccountingApiStatus, string?) Pair(AccountingApiResult<AccountingJournalReversalProposalViewV1> answer) =>
        (answer.Status, answer.Field);

    private sealed partial class Book
    {
        public async Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> ManagerRejectAsync(Guid actor, Guid proposalId,
            int expectedVersion, string reason, string key)
        {
            await using var scope = Open(actor);
            return await ((IAccountingJournalReversalRejectionV1)scope.GeneralManager).RejectAsync(proposalId,
                new RejectAccountingJournalReversalRequestV1(expectedVersion, reason), key);
        }
    }
}
