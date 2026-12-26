using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// UX contract: the list says where the review reason comes from (<c>recorded</c>: the proposal's
/// stored decision reason; <c>derived</c>: re-derived from current facts) and which step rejected the shown proposal
/// (<c>general-manager</c> when its General Manager step row is Rejected, else <c>manager</c>). Nothing is stored.
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    [Fact]
    public async Task A_general_manager_rejection_is_listed_as_a_recorded_reason_rejected_by_the_general_manager_step()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (_, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-source-gm");
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "source-gm-manager")).Resource!.Status);
        var awaiting = Assert.Single(await book.ListRejectionsAsync());
        Assert.Equal(((string?)null, (string?)null), (awaiting.ReviewReasonSource, awaiting.RejectedByStep));
        Assert.Equal(AccountingApiStatus.Ok,
            (await book.GeneralManagerRejectAsync(GeneralManager, proposalId, 2, "SENTETIK tutar yuksek", "source-gm")).Status);

        var listed = Assert.Single(await book.ListRejectionsAsync());

        Assert.Equal(("ReversalRejected", "SENTETIK tutar yuksek", AccountingFinanceRejectionReviewReasonSourcesV1.Recorded,
                AccountingFinanceRejectionRejectedByStepsV1.GeneralManager),
            (listed.Status, listed.ReviewReason, listed.ReviewReasonSource, listed.RejectedByStep));
    }

    [Fact]
    public async Task A_system_closure_is_recorded_and_names_the_step_whose_approval_found_the_correction()
    {
        var managerBook = await Book.CreateAsync();
        var (managerSource, managerProposal) = await managerBook.FinanceRejectionProposalAsync("SENTETIK-source-closed-manager");
        await managerBook.SeedLinkedCorrectionAsync(managerSource.Id);
        Assert.Equal(AccountingFinanceRejectionCodesV1.CorrectionLinked,
            (await managerBook.ApproveAsync(Checker, managerProposal, 1, "source-closed-manager")).Code);
        var closedByManager = Assert.Single(await managerBook.ListRejectionsAsync());
        Assert.Equal((AccountingFinanceRejectionProposalStatusesV1.ClosedBySystem, AccountingFinanceRejectionReviewReasonSourcesV1.Recorded,
                AccountingFinanceRejectionRejectedByStepsV1.Manager),
            (closedByManager.ProposalStatus, closedByManager.ReviewReasonSource, closedByManager.RejectedByStep));

        var gmBook = await Book.CreateAsync();
        gmBook.GeneralManagerLimits.Limit = null;
        var (gmSource, gmProposal) = await gmBook.FinanceRejectionProposalAsync("SENTETIK-source-closed-gm");
        Assert.Equal("AwaitingGeneralManager", (await gmBook.ApproveAsync(Checker, gmProposal, 1, "source-closed-gm-manager")).Resource!.Status);
        await gmBook.SeedLinkedCorrectionAsync(gmSource.Id);
        Assert.Equal(AccountingFinanceRejectionCodesV1.CorrectionLinked,
            (await gmBook.GeneralManagerApproveAsync(GeneralManager, gmProposal, 2, "source-closed-gm")).Code);
        var closedByGm = Assert.Single(await gmBook.ListRejectionsAsync());
        Assert.Equal((AccountingFinanceRejectionProposalStatusesV1.ClosedBySystem, AccountingFinanceRejectionReviewReasonSourcesV1.Recorded,
                AccountingFinanceRejectionRejectedByStepsV1.GeneralManager),
            (closedByGm.ProposalStatus, closedByGm.ReviewReasonSource, closedByGm.RejectedByStep));
    }

    [Fact]
    public async Task A_review_cause_from_current_facts_is_derived_with_no_step_and_no_reason_means_no_source()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-source-derived");
        await book.SeedLinkedCorrectionAsync(source.Id);
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        var rejection = Rejection(payment);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await book.AcceptRejectionAsync(rejection));
        var waiting = Rejection(Guid.NewGuid());
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, await book.AcceptRejectionAsync(waiting));

        var items = await book.ListRejectionsAsync();

        var derived = Assert.Single(items, x => x.EventId == rejection.EventId);
        Assert.Equal((AccountingStore.CorrectionLinkedAtAdmissionReason, AccountingFinanceRejectionReviewReasonSourcesV1.Derived, (string?)null),
            (derived.ReviewReason, derived.ReviewReasonSource, derived.RejectedByStep));
        var none = Assert.Single(items, x => x.EventId == waiting.EventId);
        Assert.Equal(((string?)null, (string?)null, (string?)null), (none.ReviewReason, none.ReviewReasonSource, none.RejectedByStep));
    }
}
