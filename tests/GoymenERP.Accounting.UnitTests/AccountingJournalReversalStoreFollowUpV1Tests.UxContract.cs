using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S9a/S9b/S26b UX contract (in-memory provider): the Finance rejection list carries the linked proposal's status (including
/// the General Manager's waiting state and the system closure) and the review reason, read in the same list read; the reversal
/// candidates carry the Settings owner's currency code beside the currency id.
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    [Fact]
    public async Task The_finance_rejection_list_follows_the_linked_proposal_through_pending_awaiting_general_manager_and_approved()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (_, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-ux-status");

        var pending = Assert.Single(await book.ListRejectionsAsync());
        Assert.Equal(("Proposed", "Pending", (string?)null), (pending.Status, pending.ProposalStatus, pending.ReviewReason));

        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "ux-status-manager")).Resource!.Status);
        var awaiting = Assert.Single(await book.ListRejectionsAsync());
        Assert.Equal(("Proposed", "AwaitingGeneralManager", (string?)null), (awaiting.Status, awaiting.ProposalStatus, awaiting.ReviewReason));

        Assert.Equal(AccountingApiStatus.Ok, (await book.GeneralManagerApproveAsync(GeneralManager, proposalId, 2, "ux-status-gm")).Status);
        var approved = Assert.Single(await book.ListRejectionsAsync());
        Assert.Equal(("Proposed", "Approved", (string?)null), (approved.Status, approved.ProposalStatus, approved.ReviewReason));
    }

    [Fact]
    public async Task A_general_manager_rejection_is_listed_with_the_rejected_proposal_and_its_recorded_reason()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (_, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-ux-gm-reject");
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "ux-gm-reject-manager")).Resource!.Status);
        Assert.Equal(AccountingApiStatus.Ok,
            (await book.GeneralManagerRejectAsync(GeneralManager, proposalId, 2, "SENTETIK tutar yüksek", "ux-gm-reject")).Status);

        var listed = Assert.Single(await book.ListRejectionsAsync());

        Assert.Equal(("ReversalRejected", proposalId, "Rejected", "SENTETIK tutar yüksek"),
            (listed.Status, listed.ProposalId!.Value, listed.ProposalStatus, listed.ReviewReason));
    }

    [Fact]
    public async Task A_proposal_closed_by_the_correction_recheck_is_listed_as_closed_by_the_system_with_its_reason_until_a_new_proposal()
    {
        var book = await Book.CreateAsync();
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-ux-closed");
        var eventId = (await book.RejectionByProposalAsync(proposalId)).EventId;
        await book.SeedLinkedCorrectionAsync(source.Id);
        Assert.Equal(AccountingFinanceRejectionCodesV1.CorrectionLinked, (await book.ApproveAsync(Checker, proposalId, 1, "ux-closed")).Code);

        var closed = Assert.Single(await book.ListRejectionsAsync());
        Assert.Equal(("WaitingReview", (Guid?)null, AccountingFinanceRejectionProposalStatusesV1.ClosedBySystem,
                AccountingStore.FinanceRejectionCorrectionLinkedReason),
            (closed.Status, closed.ProposalId, closed.ProposalStatus, closed.ReviewReason));

        // A new S9a-2 proposal from review: the 201 view and the list show the new pending proposal, no review reason.
        var newProposal = Guid.NewGuid();
        var view = await book.ProposeRejectionAsync(Maker, eventId,
            new(newProposal, book.September, RejectionDay, RejectionDay, null, "SENTETIK yeniden inceleme"));
        Assert.Equal(("Proposed", newProposal, "Pending", (string?)null), (view.Status, view.ProposalId!.Value, view.ProposalStatus, view.ReviewReason));
        var reproposed = Assert.Single(await book.ListRejectionsAsync());
        Assert.Equal(("Proposed", "Pending", (string?)null), (reproposed.Status, reproposed.ProposalStatus, reproposed.ReviewReason));
    }

    [Fact]
    public async Task A_rejection_waiting_for_review_shows_the_fixed_reason_of_the_cause_and_no_proposal_status()
    {
        // One original per fact in a book: each cause gets its own book.
        // Two posted journals of one source.
        var twoBook = await Book.CreateAsync();
        twoBook.CancelledInvoiceSources = true; // FNS-D264: an automatic reversal keeps the one-step approval.
        var chosen = await twoBook.PostSourceAsync("SENTETIK-ux-review-two");
        var twoJournals = Guid.NewGuid();
        await twoBook.SeedDraftAsync(twoJournals, postedJournalId: Guid.NewGuid());
        await twoBook.SeedDraftAsync(twoJournals, postedJournalId: chosen.Id);
        var two = Rejection(twoJournals);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await twoBook.AcceptRejectionAsync(two));
        await AssertReviewAsync(twoBook, two.EventId,
            "Reddedilen işlemin birden çok kesinleşmiş muhasebe fişi var; sistem seçmez, muhasebe yetkilisi tersleyeceği fişi seçer.");

        // A correction linked to the original at admission.
        var correctedBook = await Book.CreateAsync();
        var corrected = await correctedBook.PostSourceAsync("SENTETIK-ux-review-corrected");
        await correctedBook.SeedLinkedCorrectionAsync(corrected.Id);
        var correctedPayment = Guid.NewGuid();
        await correctedBook.SeedDraftAsync(correctedPayment, postedJournalId: corrected.Id);
        var correction = Rejection(correctedPayment);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await correctedBook.AcceptRejectionAsync(correction));
        await AssertReviewAsync(correctedBook, correction.EventId,
            AccountingStore.CorrectionLinkedAtAdmissionReason);

        // The journal's proposal already carries another rejection.
        var heldBook = await Book.CreateAsync();
        heldBook.CancelledInvoiceSources = true; // FNS-D264: an automatic reversal keeps the one-step approval.
        var held = await heldBook.PostSourceAsync("SENTETIK-ux-review-held");
        var heldProposal = Guid.NewGuid();
        await heldBook.ProposeAndApproveAsync(heldProposal, held.Id);
        await heldBook.SeedRejectionHoldingAsync(heldProposal);
        var heldPayment = Guid.NewGuid();
        await heldBook.SeedDraftAsync(heldPayment, postedJournalId: held.Id);
        var heldRejection = Rejection(heldPayment);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await heldBook.AcceptRejectionAsync(heldRejection));
        await AssertReviewAsync(heldBook, heldRejection.EventId,
            "Bu muhasebe fişinin ters fiş önerisi başka bir Finans reddine bağlı; muhasebe incelemesi bekliyor.");

        static async Task AssertReviewAsync(Book book, Guid eventId, string reason)
        {
            var listed = Assert.Single(await book.ListRejectionsAsync(), x => x.EventId == eventId);
            Assert.Equal(("WaitingReview", (string?)null, reason), (listed.Status, listed.ProposalStatus, listed.ReviewReason));
            // The reason shown is one the audit recorded for that rejection.
            Assert.Contains(reason, book.Audit.ReasonsFor(eventId));
        }
    }

    [Fact]
    public async Task A_rejection_waiting_for_its_original_has_neither_a_proposal_status_nor_a_review_reason()
    {
        var book = await Book.CreateAsync();
        var payment = Guid.NewGuid();
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, await book.AcceptRejectionAsync(Rejection(payment)));

        var listed = Assert.Single(await book.ListRejectionsAsync());

        Assert.Equal(("WaitingOriginal", (string?)null, (string?)null), (listed.Status, listed.ProposalStatus, listed.ReviewReason));
    }

    [Fact]
    public async Task The_reversal_candidates_carry_the_settings_currency_code_beside_the_currency_id()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-ux-currency");
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        await book.SeedDraftAsync(payment, postedJournalId: Guid.NewGuid());
        var rejection = Rejection(payment);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await book.AcceptRejectionAsync(rejection));

        var item = Assert.Single((await book.CandidatesAsync(rejection.EventId))!.Items);
        Assert.Equal((await book.JournalCurrencyAsync(source.Id), "TRY"), (item.CurrencyId, item.CurrencyCode));

        // A currency the owner's candidate list does not name has no code; the id stays.
        book.GeneralManagerCurrencies.LiraCurrency = Guid.NewGuid();
        var unnamed = Assert.Single((await book.CandidatesAsync(rejection.EventId))!.Items);
        Assert.Equal((item.CurrencyId, (string?)null), (unnamed.CurrencyId, unnamed.CurrencyCode));

        // An unreadable source fails the read closed (503 through the service), never a guessed code.
        book.GeneralManagerCurrencies.LiraCurrency = null;
        book.GeneralManagerCurrencies.Refuse = true;
        Assert.Equal(AccountingStoreCodes.ProviderUnavailable,
            (await Assert.ThrowsAsync<AccountingStoreException>(() => book.CandidatesAsync(rejection.EventId))).Code);
        Assert.Equal((AccountingApiStatus.Unavailable, (AccountingFinanceRejectionReversalCandidatesV1?)null),
            await ServiceCandidates());
        book.GeneralManagerCurrencies.Refuse = false;
        Assert.Equal("TRY", Assert.Single((await book.CandidatesAsync(rejection.EventId))!.Items).CurrencyCode);

        async Task<(AccountingApiStatus, AccountingFinanceRejectionReversalCandidatesV1?)> ServiceCandidates()
        {
            var answer = await book.CandidatesViaServiceAsync(rejection.EventId, granted: true, userCompany: null);
            return (answer.Status, answer.Resource);
        }
    }

    [Fact]
    public async Task The_reversal_candidates_of_a_rejection_without_posted_journals_do_not_read_settings()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerCurrencies.Refuse = true;
        var rejection = Rejection(Guid.NewGuid());
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, await book.AcceptRejectionAsync(rejection));

        Assert.Empty((await book.CandidatesAsync(rejection.EventId))!.Items);
    }
}
