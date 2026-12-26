using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S9a/S26b approval-time re-check (in-memory provider, not race proof; the serializable lock is covered by the SQL Server
/// relational acceptance suite): a correction journal linked to the source journal after the Finance rejection became a
/// proposal closes the proposal at the Accounting Manager's or the General Manager's approval. No journal is written, the
/// rejection returns to WaitingReview without a proposal, the reason is audited and the 409 is recorded (same key replays).
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    [Fact]
    public async Task A_correction_linked_before_the_manager_approval_closes_the_finance_rejection_reversal_and_returns_it_to_review()
    {
        var book = await Book.CreateAsync();
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-recheck-manager");
        var eventId = (await book.RejectionByProposalAsync(proposalId)).EventId;
        await book.SeedLinkedCorrectionAsync(source.Id);

        var refused = await book.ApproveAsync(Checker, proposalId, 1, "recheck-manager", correlation: "recheck-manager-first");

        Assert.Equal((AccountingApiStatus.Conflict, AccountingFinanceRejectionCodesV1.CorrectionLinked, false),
            (refused.Status, refused.Code, refused.IsReplay));
        Assert.Null(refused.Resource);
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        Assert.Equal(0, await book.DeliveryCountAsync(proposalId));
        await book.AssertSourceAccountsNetAsync(100m);
        var proposal = await book.ProposalRowAsync(proposalId);
        Assert.Equal(((int)AccountingJournalReversalProposalStatusV1.Rejected, 2, Checker, AccountingStore.FinanceRejectionCorrectionLinkedReason),
            (proposal.Status, proposal.Version, proposal.DecidedByUserId!.Value, proposal.DecisionReason));
        Assert.Null(proposal.ReversalJournalId);
        Assert.Equal(0, await book.GeneralManagerStepCountAsync());
        var row = await book.RejectionRowAsync(eventId);
        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.WaitingReview, (Guid?)null), (row.Status, row.ProposalId));
        Assert.Contains(AccountingStore.FinanceRejectionCorrectionLinkedReason, book.Audit.ReasonsFor(eventId));
        Assert.Contains(AccountingStore.FinanceRejectionCorrectionLinkedReason, book.Audit.ReasonsFor(proposalId));

        // Recorded terminal outcome: the same key replays the same 409 with the original correlation.
        var replay = await book.ApproveAsync(Checker, proposalId, 1, "recheck-manager");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingFinanceRejectionCodesV1.CorrectionLinked, true, "recheck-manager-first"),
            (replay.Status, replay.Code, replay.IsReplay, replay.OriginalCorrelationId));
        // The closed proposal is not approvable any more.
        var late = await book.ApproveAsync(SecondChecker, proposalId, 2, "recheck-manager-late");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingJournalReversalPolicyCodesV1.NotPending), (late.Status, late.Code));
        Assert.Empty(await book.ReversalsOfAsync(source.Id));

        // The accountant may open a new proposal from review with the S9a-2 command; the closed one stays.
        var newProposal = Guid.NewGuid();
        var view = await book.ProposeRejectionAsync(Maker, eventId,
            new(newProposal, book.September, RejectionDay, RejectionDay, null, "SENTETIK yeniden inceleme"));
        Assert.Equal(("Proposed", newProposal), (view.Status, view.ProposalId!.Value));
        Assert.Equal(2, await book.ProposalCountAsync());
    }

    [Fact]
    public async Task A_correction_linked_after_the_manager_approval_closes_the_reversal_at_the_general_manager_approval_and_returns_it_to_review()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-recheck-gm");
        var eventId = (await book.RejectionByProposalAsync(proposalId)).EventId;
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "recheck-gm-manager")).Resource!.Status);
        await book.SeedLinkedCorrectionAsync(source.Id);

        var refused = await book.GeneralManagerApproveAsync(GeneralManager, proposalId, 2, "recheck-gm");

        Assert.Equal((AccountingApiStatus.Conflict, AccountingFinanceRejectionCodesV1.CorrectionLinked), (refused.Status, refused.Code));
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        Assert.Equal(0, await book.DeliveryCountAsync(proposalId));
        await book.AssertSourceAccountsNetAsync(100m);
        var proposal = await book.ProposalRowAsync(proposalId);
        Assert.Equal(((int)AccountingJournalReversalProposalStatusV1.Rejected, 3, GeneralManager, AccountingStore.FinanceRejectionCorrectionLinkedReason),
            (proposal.Status, proposal.Version, proposal.DecidedByUserId!.Value, proposal.DecisionReason));
        var step = await book.GeneralManagerStepAsync(proposalId);
        Assert.Equal(((int)AccountingGeneralManagerStepStatusV1.Rejected, GeneralManager, AccountingStore.FinanceRejectionCorrectionLinkedReason),
            (step.Status, step.DecidedBy!.Value, step.DecisionReason));
        var row = await book.RejectionRowAsync(eventId);
        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.WaitingReview, (Guid?)null), (row.Status, row.ProposalId));
        Assert.Contains(AccountingStore.FinanceRejectionCorrectionLinkedReason, book.Audit.ReasonsFor(eventId));

        var replay = await book.GeneralManagerApproveAsync(GeneralManager, proposalId, 2, "recheck-gm");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingFinanceRejectionCodesV1.CorrectionLinked, true),
            (replay.Status, replay.Code, replay.IsReplay));
        var late = await book.GeneralManagerApproveAsync(SecondChecker, proposalId, 3, "recheck-gm-late");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingJournalReversalPolicyCodesV1.NotAwaitingGeneralManager), (late.Status, late.Code));
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
    }

    [Fact]
    public async Task An_excluded_approver_is_refused_before_the_correction_recheck_and_changes_nothing()
    {
        var book = await Book.CreateAsync();
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-recheck-excluded");
        await book.SeedLinkedCorrectionAsync(source.Id);

        AssertExcludedActor((await book.ApproveAsync(Recorder, proposalId, 1, "recheck-excluded")));

        await book.AssertUndecidedAsync(proposalId);
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.Proposed, (await book.RejectionByProposalAsync(proposalId)).Status);
    }
}
