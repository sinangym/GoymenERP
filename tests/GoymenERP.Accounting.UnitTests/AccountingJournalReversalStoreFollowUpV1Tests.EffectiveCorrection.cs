using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// Q1: only an EFFECTIVE correction blocks the reversal of a Finance-rejected original,
/// i.e. a correction journal with no posted reversal journal linked to it. The accountant's path is to reverse the correction
/// through the general journal reversal first, then propose the original's reversal. One shared predicate drives admission,
/// the manager's and the General Manager's approval re-check and the list's review reason (in-memory provider).
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    [Fact]
    public async Task A_reversed_correction_does_not_stop_the_admission_and_the_rejection_becomes_its_proposal()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-effective-admission");
        var correction = await book.SeedLinkedCorrectionAsync(source.Id);
        await book.SeedReversalOfAsync(correction);
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        var rejection = Rejection(payment);

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await book.AcceptRejectionAsync(rejection));

        var proposalId = (await book.RejectionRowAsync(rejection.EventId)).ProposalId!.Value;
        Assert.Equal(source.Id, (await book.ProposalRowAsync(proposalId)).SourceJournalId);
    }

    [Fact]
    public async Task A_correction_with_only_a_pending_reversal_proposal_still_stops_the_admission_with_the_path_text()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-effective-pending");
        var correction = await book.SeedLinkedCorrectionAsync(source.Id);
        var pending = Guid.NewGuid();
        Assert.Equal(AccountingApiStatus.Created,
            (await book.ProposeAsync(Maker, Proposal(pending, correction, book.September), $"propose-{pending:N}")).Status);
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        var rejection = Rejection(payment);

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await book.AcceptRejectionAsync(rejection));

        var listed = Assert.Single(await book.ListRejectionsAsync(), x => x.EventId == rejection.EventId);
        Assert.Equal(("WaitingReview", AccountingStore.CorrectionLinkedAtAdmissionReason), (listed.Status, listed.ReviewReason));
        Assert.EndsWith(AccountingStore.FinanceRejectionCorrectionPath, listed.ReviewReason, StringComparison.Ordinal);
        Assert.Contains(AccountingStore.CorrectionLinkedAtAdmissionReason, book.Audit.ReasonsFor(rejection.EventId));
    }

    [Fact]
    public async Task Once_the_correction_is_reversed_the_review_reason_is_gone_and_the_accountants_proposal_is_approved_and_posted()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-effective-review");
        var correction = await book.SeedLinkedCorrectionAsync(source.Id);
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        var rejection = Rejection(payment);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await book.AcceptRejectionAsync(rejection));

        await book.SeedReversalOfAsync(correction);

        // The review reason is derived from current facts: the reversed correction no longer shows.
        var listed = Assert.Single(await book.ListRejectionsAsync());
        Assert.Equal(("WaitingReview", (string?)null), (listed.Status, listed.ReviewReason));

        var proposalId = Guid.NewGuid();
        var view = await book.ProposeRejectionAsync(Maker, rejection.EventId,
            new(proposalId, book.September, RejectionDay, RejectionDay, null, "SENTETIK duzeltme terslendi"));
        Assert.Equal("Proposed", view.Status);
        var approved = await book.ApproveAsync(Checker, proposalId, 1, "effective-review-approve");
        Assert.Equal((AccountingApiStatus.Ok, "Approved"), (approved.Status, approved.Resource!.Status));
        Assert.Single(await book.ReversalsOfAsync(source.Id));
        await book.AssertSourceAccountsNetAsync(0m);
    }

    [Fact]
    public async Task The_manager_approval_recheck_ignores_a_reversed_correction_and_closes_on_a_correction_with_a_pending_reversal()
    {
        var book = await Book.CreateAsync();
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-effective-manager");
        var correction = await book.SeedLinkedCorrectionAsync(source.Id);
        await book.SeedReversalOfAsync(correction);

        var approved = await book.ApproveAsync(Checker, proposalId, 1, "effective-manager");

        Assert.Equal((AccountingApiStatus.Ok, "Approved"), (approved.Status, approved.Resource!.Status));
        Assert.Single(await book.ReversalsOfAsync(source.Id));

        var other = await Book.CreateAsync();
        var (otherSource, otherProposal) = await other.FinanceRejectionProposalAsync("SENTETIK-effective-manager-pending");
        var otherCorrection = await other.SeedLinkedCorrectionAsync(otherSource.Id);
        var pending = Guid.NewGuid();
        Assert.Equal(AccountingApiStatus.Created,
            (await other.ProposeAsync(Maker, Proposal(pending, otherCorrection, other.September), $"propose-{pending:N}")).Status);

        var closed = await other.ApproveAsync(Checker, otherProposal, 1, "effective-manager-pending");

        Assert.Equal((AccountingApiStatus.Conflict, AccountingFinanceRejectionCodesV1.CorrectionLinked), (closed.Status, closed.Code));
        Assert.Empty(await other.ReversalsOfAsync(otherSource.Id));
        Assert.EndsWith(AccountingStore.FinanceRejectionCorrectionPath, AccountingStore.FinanceRejectionCorrectionLinkedReason,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_general_manager_approval_recheck_ignores_a_correction_reversed_after_the_manager_approval()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-effective-gm");
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "effective-gm-manager")).Resource!.Status);
        var correction = await book.SeedLinkedCorrectionAsync(source.Id);
        await book.SeedReversalOfAsync(correction);

        var approved = await book.GeneralManagerApproveAsync(GeneralManager, proposalId, 2, "effective-gm");

        Assert.Equal((AccountingApiStatus.Ok, "Approved"), (approved.Status, approved.Resource!.Status));
        Assert.Single(await book.ReversalsOfAsync(source.Id));
    }
}
