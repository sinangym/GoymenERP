using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// FNS-D224/D235/D236/D237 over the real <see cref="AccountingStore"/> (in-memory provider, so not race proof; the
/// draft-row fence and the SQL constraints are covered by the SQL Server relational acceptance suite).
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    private static readonly Guid Rejecter = Guid.Parse("e1000000-0000-4000-8000-0000000000a1");
    private static readonly Guid Recorder = Guid.Parse("e1000000-0000-4000-8000-0000000000a2");
    private static readonly DateOnly RejectionDay = new(2026, 9, 20);

    [Fact]
    public async Task A_finance_rejection_of_a_posted_source_becomes_a_rejection_day_proposal_that_neither_rejecter_nor_recorder_approves()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-rejection-posted");
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        var rejection = Rejection(payment);

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await book.AcceptRejectionAsync(rejection));

        var stored = await book.RejectionRowAsync(rejection.EventId);
        var proposal = await book.ProposalRowAsync(stored.ProposalId!.Value);
        Assert.Equal((source.Id, Rejecter, RejectionDay, RejectionDay, book.September),
            (proposal.SourceJournalId, proposal.ProposedByUserId, proposal.TransactionDate, proposal.AccountingDate, proposal.PeriodId));
        Assert.StartsWith("Finans reddi: ", proposal.Reason, StringComparison.Ordinal);
        await book.AssertUndecidedAsync(proposal.Id);

        foreach (var excluded in new[] { Recorder, Rejecter })
        {
            var refused = await book.ApproveAsync(excluded, proposal.Id, 1, $"excluded-{excluded:N}");
            AssertExcludedActor(refused, excluded == Recorder ? "excluded_actor:recorder" : "excluded_actor:rejecter");
            await book.AssertUndecidedAsync(proposal.Id);
        }

        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        var approved = await book.ApproveAsync(Checker, proposal.Id, 1, "finance-rejection-approve");
        Assert.Equal(AccountingApiStatus.Ok, approved.Status);
        Assert.Single(await book.ReversalsOfAsync(source.Id));
        await book.AssertSourceAccountsNetAsync(0m);
    }

    [Fact]
    public async Task A_finance_rejection_before_the_original_journal_is_posted_waits_and_is_kept_once()
    {
        var book = await Book.CreateAsync();
        var payment = Guid.NewGuid();
        var rejection = Rejection(payment);

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, await book.AcceptRejectionAsync(rejection));
        // The same event again is a replay, not a second rejection.
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, await book.AcceptRejectionAsync(rejection));
        Assert.Equal(0, await book.ProposalCountAsync());
        Assert.Null((await book.RejectionRowAsync(rejection.EventId)).ProposalId);

        // Another event for the same source, or the same event with other content, is refused permanently.
        var other = await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            book.AcceptRejectionAsync(rejection with { EventId = Guid.NewGuid() }));
        Assert.Equal("finance_rejection_conflict", other.Code);
        var changed = await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            book.AcceptRejectionAsync(rejection with { Reason = "SENTETIK başka gerekçe" }));
        Assert.Equal("finance_rejection_conflict", changed.Code);
    }

    [Fact]
    public async Task A_finance_rejection_whose_original_is_still_a_draft_waits_and_leaves_the_draft_as_it_was()
    {
        var book = await Book.CreateAsync();
        var payment = Guid.NewGuid();
        var draftId = await book.SeedDraftAsync(payment, postedJournalId: null);

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, await book.AcceptRejectionAsync(Rejection(payment)));

        var draft = await book.DraftRowAsync(draftId);
        Assert.Equal(((int)NormalJournalDraftStatusV1.Draft, 1L, (Guid?)null), (draft.Status, draft.Version, draft.PostedJournalId));
        Assert.Equal(0, await book.ProposalCountAsync());
    }

    [Fact]
    public async Task A_finance_rejection_whose_rejection_day_period_is_closed_waits_for_an_accountant_and_proposes_nothing()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-rejection-closed");
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        await book.ClosePeriodAsync(book.September);

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingPeriod, await book.AcceptRejectionAsync(Rejection(payment)));
        Assert.Equal(0, await book.ProposalCountAsync());

        // A day no period covers waits the same way; the system neither opens a period nor picks a date.
        var other = await Book.CreateAsync();
        var otherSource = await other.PostSourceAsync("SENTETIK-rejection-no-period");
        var later = Guid.NewGuid();
        await other.SeedDraftAsync(later, postedJournalId: otherSource.Id);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingPeriod,
            await other.AcceptRejectionAsync(Rejection(later) with { ReversalOn = new DateOnly(2027, 1, 4) }));
        Assert.Equal(0, await other.ProposalCountAsync());
    }

    [Fact]
    public async Task An_accountant_turns_a_period_waiting_rejection_into_a_proposal_in_a_chosen_open_period_and_none_of_three_people_approve_it()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-rejection-accountant");
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        await book.ClosePeriodAsync(book.September);
        var rejection = Rejection(payment);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingPeriod, await book.AcceptRejectionAsync(rejection));
        var october = Guid.NewGuid();
        await book.ProposePeriodAsync(october, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31));
        await book.ApprovePeriodAsync(october);
        var accountant = Maker;

        // The closed period and a date outside the chosen period are refused; nothing is staged.
        foreach (var (period, day) in new[] { (book.September, new DateOnly(2026, 9, 28)), (october, new DateOnly(2026, 11, 2)) })
        {
            var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => book.ProposeRejectionAsync(accountant,
                rejection.EventId, new(Guid.NewGuid(), period, day, day, null, "SENTETIK açık dönem")));
            Assert.Equal(AccountingFinanceRejectionCodesV1.PeriodNotOpen, refused.Code);
        }
        Assert.Equal(0, await book.ProposalCountAsync());

        var proposalId = Guid.NewGuid();
        var day2 = new DateOnly(2026, 10, 2);
        var view = await book.ProposeRejectionAsync(accountant, rejection.EventId,
            new(proposalId, october, day2, day2, null, "SENTETIK açık dönem"));
        Assert.Equal(("Proposed", proposalId), (view.Status, view.ProposalId!.Value));
        var proposal = await book.ProposalRowAsync(proposalId);
        Assert.Equal((source.Id, accountant, day2, october), (proposal.SourceJournalId, proposal.ProposedByUserId, proposal.AccountingDate, proposal.PeriodId));

        var again = await Assert.ThrowsAsync<AccountingStoreException>(() => book.ProposeRejectionAsync(accountant, rejection.EventId,
            new(Guid.NewGuid(), october, day2, day2, null, "SENTETIK açık dönem")));
        Assert.Equal(AccountingFinanceRejectionCodesV1.NotWaitingForPeriod, again.Code);

        foreach (var excluded in new[] { accountant, Rejecter, Recorder })
        {
            AssertExcludedActor((await book.ApproveAsync(excluded, proposalId, 1, $"accountant-excluded-{excluded:N}")));
            await book.AssertUndecidedAsync(proposalId);
        }
        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, proposalId, 1, "accountant-approve")).Status);
        Assert.Equal(new DateOnly(2026, 10, 2), await book.ReversalDateAsync(source.Id));
        await book.AssertSourceAccountsNetAsync(0m);
    }

    [Fact]
    public async Task A_finance_rejection_of_a_journal_with_a_standing_proposal_joins_it_instead_of_reversing_twice()
    {
        var book = await Book.CreateAsync();
        book.CancelledInvoiceSources = true; // FNS-D264: an automatic reversal keeps the one-step approval.
        var source = await book.PostSourceAsync("SENTETIK-rejection-reversed");
        await book.ProposeAndApproveAsync(Guid.NewGuid(), source.Id);
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);

        // The approved proposal still stands for this journal: the rejection joins it rather than proposing again.
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await book.AcceptRejectionAsync(Rejection(payment)));
        Assert.Equal(1, await book.ProposalCountAsync());
        Assert.Single(await book.ReversalsOfAsync(source.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_finance_rejection_joining_a_proposal_approved_before_the_link_keeps_Proposed_and_audits_the_unchecked_approver(
        bool approverIsRejecter)
    {
        // S9 review: the proposal was approved before this rejection linked to it, so its FNS-D237 exclusions were never
        // applied. No status or column changes; the link's audit note and approval context name the case and the approver.
        var book = await Book.CreateAsync();
        book.CancelledInvoiceSources = true; // FNS-D264: an automatic reversal keeps the one-step approval.
        var source = await book.PostSourceAsync("SENTETIK-rejection-approved-before-link");
        var proposalId = Guid.NewGuid();
        await book.ProposeAndApproveAsync(proposalId, source.Id);
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        var rejection = approverIsRejecter ? Rejection(payment) with { RejectedBy = Checker } : Rejection(payment);

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await book.AcceptRejectionAsync(rejection));

        Assert.Equal(proposalId, (await book.RejectionRowAsync(rejection.EventId)).ProposalId);
        var link = Assert.Single(book.Audit.DraftsFor(rejection.EventId), draft => draft.Operation == "Advance");
        Assert.Equal(approverIsRejecter ? AccountingStore.ApprovedBeforeLinkByExcludedReason : AccountingStore.ApprovedBeforeLinkReason,
            link.Reason);
        using var context = System.Text.Json.JsonDocument.Parse(link.ApprovalContextJson!);
        var root = context.RootElement;
        Assert.Equal((proposalId.ToString("D"), "Approved", Checker.ToString("D"), "FNS-D237"),
            (root.GetProperty("proposal").GetString(), root.GetProperty("proposalStatus").GetString(),
                root.GetProperty("approvedBy").GetString(), root.GetProperty("policy").GetString()));
        Assert.Equal(approverIsRejecter ? "excluded_actor:rejecter" : null, root.GetProperty("approverExcludedAs").GetString());
        Assert.Equal(1, await book.ProposalCountAsync());
        Assert.Single(await book.ReversalsOfAsync(source.Id));
    }

    [Fact]
    public async Task A_finance_rejection_of_an_original_reversed_another_way_is_kept_for_review_and_writes_no_journal()
    {
        // S9 inceleme: before, the event was refused permanently and no Accounting row kept it.
        var book = await Book.CreateAsync();
        book.CancelledInvoiceSources = true; // FNS-D264: an automatic reversal keeps the one-step approval.
        var source = await book.PostSourceAsync("SENTETIK-rejection-reversed-elsewhere");
        var proposalId = Guid.NewGuid();
        await book.ProposeAndApproveAsync(proposalId, source.Id);
        await book.LeaveReversalWithoutStandingProposalAsync(proposalId);
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        var journals = await book.JournalCountAsync();
        var rejection = Rejection(payment);

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await book.AcceptRejectionAsync(rejection));
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await book.AcceptRejectionAsync(rejection));

        var row = await book.RejectionRowAsync(rejection.EventId);
        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.WaitingReview, (Guid?)null), (row.Status, row.ProposalId));
        Assert.Contains(AccountingStore.AlreadyReversedElsewhereReason, book.Audit.ReasonsFor(rejection.EventId));
        Assert.Equal((journals, 1), (await book.JournalCountAsync(), await book.ProposalCountAsync()));
        Assert.Single(await book.ReversalsOfAsync(source.Id));
        var listed = Assert.Single(await book.ListRejectionsAsync(), x => x.EventId == rejection.EventId);
        Assert.Equal(("WaitingReview", AccountingStore.AlreadyReversedElsewhereReason, AccountingFinanceRejectionReviewReasonSourcesV1.Derived),
            (listed.Status, listed.ReviewReason, listed.ReviewReasonSource));
    }

    [Fact]
    public async Task A_finance_rejection_of_a_source_with_two_posted_journals_waits_for_review_and_the_accountant_names_the_journal()
    {
        // S9a review P2-1: the manual create command takes SourceId from the caller, so two posted drafts can share it.
        var book = await Book.CreateAsync();
        // One original per fact in this book: the second posted draft names a journal id of its own (its posting is not
        // the subject here; only the choice is).
        var chosen = await book.PostSourceAsync("SENTETIK-rejection-two-a");
        var otherPosted = Guid.NewGuid();
        var unrelated = Guid.NewGuid();
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: otherPosted);
        await book.SeedDraftAsync(payment, postedJournalId: chosen.Id);
        var rejection = Rejection(payment);

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await book.AcceptRejectionAsync(rejection));
        Assert.Equal(0, await book.ProposalCountAsync());

        var accountant = Maker;
        var day = RejectionDay;
        // Without a named journal, or with a journal of another source, nothing is proposed.
        foreach (var journal in new Guid?[] { null, unrelated })
        {
            var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => book.ProposeRejectionAsync(accountant,
                rejection.EventId, new(Guid.NewGuid(), book.September, day, day, null, "SENTETIK inceleme", journal)));
            Assert.Equal(AccountingFinanceRejectionCodesV1.OriginalUnavailable, refused.Code);
        }
        Assert.Equal(0, await book.ProposalCountAsync());

        var proposalId = Guid.NewGuid();
        var view = await book.ProposeRejectionAsync(accountant, rejection.EventId,
            new(proposalId, book.September, day, day, null, "SENTETIK inceleme", chosen.Id));
        Assert.Equal(("Proposed", proposalId), (view.Status, view.ProposalId!.Value));
        var proposal = await book.ProposalRowAsync(proposalId);
        Assert.Equal((chosen.Id, accountant), (proposal.SourceJournalId, proposal.ProposedByUserId));
        foreach (var excluded in new[] { accountant, Rejecter, Recorder })
            AssertExcludedActor((await book.ApproveAsync(excluded, proposalId, 1, $"review-excluded-{excluded:N}")));
        await book.AssertUndecidedAsync(proposalId);
    }

    [Fact]
    public async Task A_finance_rejection_of_an_original_with_a_linked_correction_waits_for_review_and_proposes_nothing()
    {
        // Fail-closed: no amount rule; a correction linked to the original stops the automatic proposal.
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-rejection-corrected");
        await book.SeedLinkedCorrectionAsync(source.Id);
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await book.AcceptRejectionAsync(Rejection(payment)));
        Assert.Equal(0, await book.ProposalCountAsync());
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
    }

    [Fact]
    public async Task A_second_finance_rejection_that_would_join_a_proposal_already_carrying_one_waits_for_review_instead_of_retrying()
    {
        // S9a review P3-1: the unique ProposalId index made this a retry loop (2601); now it is visible and terminal.
        var book = await Book.CreateAsync();
        book.CancelledInvoiceSources = true; // FNS-D264: an automatic reversal keeps the one-step approval.
        var source = await book.PostSourceAsync("SENTETIK-rejection-held");
        var proposalId = Guid.NewGuid();
        await book.ProposeAndApproveAsync(proposalId, source.Id);
        await book.SeedRejectionHoldingAsync(proposalId);
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        var rejection = Rejection(payment);

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await book.AcceptRejectionAsync(rejection));
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await book.AcceptRejectionAsync(rejection));
        Assert.Null((await book.RejectionRowAsync(rejection.EventId)).ProposalId);
        Assert.Equal(1, await book.ProposalCountAsync());
        Assert.Single(await book.ReversalsOfAsync(source.Id));
    }

    [Fact]
    public async Task The_reversal_candidates_of_a_rejection_in_review_list_the_sources_posted_journals_and_mark_a_standing_reversal()
    {
        // UX request: the accountant picks from a list, never types a journal id. Read-only; nothing is picked.
        var book = await Book.CreateAsync();
        book.CancelledInvoiceSources = true; // FNS-D264: an automatic reversal keeps the one-step approval.
        var chosen = await book.PostSourceAsync("SENTETIK-candidates-a");
        var otherPosted = Guid.NewGuid();
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: otherPosted);
        await book.SeedDraftAsync(payment, postedJournalId: chosen.Id);
        await book.SeedDraftAsync(payment, postedJournalId: null);
        var rejection = Rejection(payment);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, await book.AcceptRejectionAsync(rejection));

        var candidates = await book.CandidatesAsync(rejection.EventId);
        // Only journals that exist are listed (the seeded id without a journal row is not one); the draft is not.
        var only = Assert.Single(candidates!.Items);
        Assert.Equal((chosen.Id, "100", false), (only.JournalId, only.TotalDebit, only.AlreadyReversedOrProposed));

        await book.ProposeAndApproveAsync(Guid.NewGuid(), chosen.Id);
        Assert.True(Assert.Single((await book.CandidatesAsync(rejection.EventId))!.Items).AlreadyReversedOrProposed);
        Assert.Null(await book.CandidatesAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task The_reversal_candidates_answer_denied_without_the_read_permission_or_company_access_and_empty_for_a_rejection_without_posted_journals()
    {
        var book = await Book.CreateAsync();
        var payment = Guid.NewGuid();
        var rejection = Rejection(payment);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, await book.AcceptRejectionAsync(rejection));

        var empty = await book.CandidatesViaServiceAsync(rejection.EventId, granted: true, userCompany: null);
        Assert.Equal(AccountingApiStatus.Ok, empty.Status);
        Assert.Empty(empty.Resource!.Items);
        Assert.Equal((book.Company, rejection.EventId), (empty.Resource.CompanyId, empty.Resource.EventId));

        Assert.Equal(AccountingApiStatus.Denied, (await book.CandidatesViaServiceAsync(rejection.EventId, granted: false, userCompany: null)).Status);
        Assert.Equal(AccountingApiStatus.Denied,
            (await book.CandidatesViaServiceAsync(rejection.EventId, granted: true, userCompany: Guid.NewGuid())).Status);
        Assert.Equal(AccountingApiStatus.NotFound, (await book.CandidatesViaServiceAsync(Guid.NewGuid(), granted: true, userCompany: null)).Status);
        Assert.Equal(AccountingApiStatus.Invalid, (await book.CandidatesViaServiceAsync(Guid.Empty, granted: true, userCompany: null)).Status);
    }

    [Theory]
    [InlineData("{\"eventId\":\"__ID__\",\"source\":{\"id\":\"__PAY__\",\"companyId\":\"__CO__\",\"recordedBy\":\"__REJ__\",\"recordApproval\":{\"decidedBy\":\"__REJ__\",\"decidedAtUtc\":\"2026-09-20T09:00:00Z\",\"rejectionReason\":\"r\",\"reversalOn\":\"2026-09-20\"}}}")]
    [InlineData("{\"eventId\":\"__ID__\",\"source\":{\"id\":\"__PAY__\",\"companyId\":\"__CO__\",\"recordedBy\":\"not-a-user-id\",\"recordApproval\":{\"decidedBy\":\"__REJ__\",\"decidedAtUtc\":\"2026-09-20T09:00:00Z\",\"rejectionReason\":\"r\",\"reversalOn\":\"2026-09-20\"}}}")]
    [InlineData("{\"eventId\":\"__ID__\",\"source\":{\"id\":\"__PAY__\",\"companyId\":\"__CO__\",\"recordedBy\":\"__REC__\",\"recordApproval\":{\"decidedBy\":\"__REJ__\",\"decidedAtUtc\":\"2026-09-20T09:00:00Z\",\"rejectionReason\":\" \",\"reversalOn\":\"2026-09-20\"}}}")]
    [InlineData("{\"eventId\":\"__ID__\",\"source\":{\"id\":\"__PAY__\",\"companyId\":\"__CO__\",\"recordedBy\":\"__REC__\",\"recordApproval\":{\"decidedBy\":\"__REJ__\",\"decidedAtUtc\":\"2026-09-20T09:00:00Z\",\"rejectionReason\":\"r\"}}}")]
    [InlineData("{\"eventId\":\"__OTHER__\",\"source\":{\"id\":\"__PAY__\",\"companyId\":\"__CO__\",\"recordedBy\":\"__REC__\",\"recordApproval\":{\"decidedBy\":\"__REJ__\",\"decidedAtUtc\":\"2026-09-20T09:00:00Z\",\"rejectionReason\":\"r\",\"reversalOn\":\"2026-09-20\"}}}")]
    public void A_finance_rejection_event_without_two_distinct_people_a_reason_a_day_or_its_own_id_is_refused_permanently(string template)
    {
        var company = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext();
        var companyId = Guid.NewGuid();
        company.Set(companyId);
        var eventId = Guid.NewGuid();
        var json = template.Replace("__ID__", eventId.ToString("D"), StringComparison.Ordinal)
            .Replace("__OTHER__", Guid.NewGuid().ToString("D"), StringComparison.Ordinal)
            .Replace("__PAY__", Guid.NewGuid().ToString("D"), StringComparison.Ordinal)
            .Replace("__CO__", companyId.ToString("D"), StringComparison.Ordinal)
            .Replace("__REJ__", Rejecter.ToString("D"), StringComparison.Ordinal)
            .Replace("__REC__", Recorder.ToString("D"), StringComparison.Ordinal);
        var envelope = Envelope(eventId, companyId, json);

        var refused = Assert.Throws<OutboxPermanentFailureException>(() =>
            AccountingFinanceRejectionReversalInboxConsumerV1.Read(envelope, company));
        Assert.Equal("finance_rejection_payload_invalid", refused.Code);
    }

    [Fact]
    public void A_finance_rejection_event_is_read_into_the_rejecter_the_recorder_the_day_and_the_trimmed_reason()
    {
        var company = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext();
        var companyId = Guid.NewGuid();
        company.Set(companyId);
        var eventId = Guid.NewGuid();
        var payment = Guid.NewGuid();
        // Unknown Finance fields (status, version, preparation) are ignored; only the decision is read.
        var json = "{\"eventId\":\"" + eventId.ToString("D") + "\",\"source\":{\"id\":\"" + payment.ToString("D")
            + "\",\"companyId\":\"" + companyId.ToString("D") + "\",\"status\":2,\"version\":\"7\",\"recordedBy\":\""
            + Recorder.ToString("D") + "\",\"recordApproval\":{\"status\":3,\"decidedBy\":\"" + Rejecter.ToString("D")
            + "\",\"decidedAtUtc\":\"2026-09-20T12:30:00+03:00\",\"rejectionReason\":\"  SENTETIK yanlış kasa  \","
            + "\"reversalOn\":\"2026-09-20\"}}}";

        var read = AccountingFinanceRejectionReversalInboxConsumerV1.Read(Envelope(eventId, companyId, json), company);

        Assert.Equal((companyId, eventId, "expense-payment", payment, Rejecter, Recorder, RejectionDay, "SENTETIK yanlış kasa"),
            (read.CompanyId, read.EventId, read.SourceKind, read.SourceId, read.RejectedBy, read.RecordedBy, read.ReversalOn, read.Reason));
        Assert.Equal(DateTimeOffset.Parse("2026-09-20T09:30:00Z"), read.RejectedAtUtc);
        Assert.Equal(TimeSpan.Zero, read.RejectedAtUtc.Offset);
    }

    private static WorkInboxEventV1 Envelope(Guid eventId, Guid companyId, string json) => new(
        AccountingFinanceRejectionReversalInboxV1.SourceName, eventId, companyId,
        AccountingFinanceRejectionReversalInboxV1.ExpensePaymentRejectionReversed, 1, json,
        DateTimeOffset.Parse("2026-09-20T09:00:00Z"), "corr-SENTETIK", null);

    private static AccountingFinanceRejectionV1 Rejection(Guid payment) => new(Guid.Empty, Guid.NewGuid(),
        AccountingFinanceRejectionReversalInboxV1.ExpensePaymentKind, payment, Rejecter, Recorder,
        DateTimeOffset.Parse("2026-09-20T09:00:00Z"), RejectionDay, "SENTETIK yanlış kasa", "corr-SENTETIK", "cause-SENTETIK");

    private sealed class DeniedAuthority : GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService
    {
        public Task<GoymenERP.BuildingBlocks.Security.PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(GoymenERP.BuildingBlocks.Security.PermissionScope.Denied);
    }

    private sealed partial class Book
    {
        public async Task<AccountingFinanceRejectionReversalStatusV1> AcceptRejectionAsync(AccountingFinanceRejectionV1 rejection)
        {
            await using var scope = Open(Maker);
            return await scope.Store.AcceptAsync(rejection with { CompanyId = Company });
        }

        /// <summary>
        /// The proposal's reversal journal stays posted but the proposal no longer stands (as when the original was reversed
        /// another way): only its stored status moves to Rejected.
        /// </summary>
        public async Task LeaveReversalWithoutStandingProposalAsync(Guid proposalId)
        {
            await using var scope = Open(Maker);
            var proposal = await scope.Db.JournalReversalProposals.SingleAsync(row => row.Id == proposalId);
            proposal.Status = (int)AccountingJournalReversalProposalStatusV1.Rejected;
            await scope.Db.SaveChangesAsync();
        }

        /// <summary>A normal draft of the Finance source; posted when a journal id is given (the store's posting is separate).</summary>
        public async Task<Guid> SeedDraftAsync(Guid sourceId, Guid? postedJournalId)
        {
            await using var scope = Open(Maker);
            var id = postedJournalId ?? Guid.NewGuid();
            scope.Db.NormalJournalDrafts.Add(new NormalJournalDraftRow
            {
                Id = id, CompanyId = Company, SourceId = sourceId, Version = 1, PreparedByUserId = Maker, PreparedAtUtc = Now,
                Status = (int)(postedJournalId is null ? NormalJournalDraftStatusV1.Draft : NormalJournalDraftStatusV1.Approved),
                ApprovedByUserId = postedJournalId is null ? null : Checker, ApprovedAtUtc = postedJournalId is null ? null : Now,
                PeriodId = postedJournalId is null ? null : September, PostedJournalId = postedJournalId,
                Consumer = "SENTETIK", MessageId = "SENTETIK-" + id.ToString("N"), PostingPurpose = "SENTETIK",
                PostingRuleVersion = "1", ContentHash = "SENTETIK", AccountPlanSourceVersion = "1", AccountPlanSourceSha256 = "SENTETIK",
                TransactionDate = new DateOnly(2026, 9, 10), AccountingDate = new DateOnly(2026, 9, 10), RecordedAtUtc = Now,
                CreatedAtUtc = Now, UpdatedAtUtc = Now,
            });
            await scope.Db.SaveChangesAsync();
            return id;
        }

        public async Task<AccountingFinanceRejectionViewV1> ProposeRejectionAsync(Guid actor, Guid eventId,
            ProposeAccountingFinanceRejectionReversalV1 request)
        {
            await using var scope = Open(actor);
            return await scope.Store.ProposeFinanceRejectionReversalAsync(eventId, request, actor, static _ => Task.CompletedTask,
                Metadata() with { ActorId = actor.ToString("D") });
        }

        public Task<Guid> SeedLinkedCorrectionAsync(Guid originalJournalId) =>
            SeedLinkedJournalAsync(originalJournalId, GoymenERP.Modules.Accounting.Domain.Journals.JournalKind.Correction);

        /// <summary>A posted reversal journal (header only) linked to the journal, e.g. the general reversal of a correction.</summary>
        public Task<Guid> SeedReversalOfAsync(Guid journalId) =>
            SeedLinkedJournalAsync(journalId, GoymenERP.Modules.Accounting.Domain.Journals.JournalKind.Reversal);

        private async Task<Guid> SeedLinkedJournalAsync(Guid linkedJournalId, GoymenERP.Modules.Accounting.Domain.Journals.JournalKind kind)
        {
            await using var scope = Open(Maker);
            var original = await scope.Db.Journals.AsNoTracking().SingleAsync(row => row.Id == linkedJournalId);
            var id = Guid.NewGuid();
            scope.Db.Journals.Add(new JournalRow
            {
                Id = id, CompanyId = Company, Kind = (int)kind,
                SourceId = Guid.NewGuid(), PostingPurpose = original.PostingPurpose, PostingRuleVersion = original.PostingRuleVersion,
                CurrencyId = original.CurrencyId, TransactionDate = original.TransactionDate, AccountingDate = original.AccountingDate,
                RecordedAtUtc = Now, LinkedJournalId = linkedJournalId,
                CorrectionId = kind == GoymenERP.Modules.Accounting.Domain.Journals.JournalKind.Correction ? Guid.NewGuid() : null,
                PeriodId = original.PeriodId, StoredAtUtc = Now, StoredBy = "SENTETIK", CorrelationId = "SENTETIK",
            });
            await scope.Db.SaveChangesAsync();
            return id;
        }

        /// <summary>Another rejection already bound to the proposal (only reachable with more source kinds; seeded directly).</summary>
        public async Task SeedRejectionHoldingAsync(Guid proposalId)
        {
            await using var scope = Open(Maker);
            scope.Db.FinanceRejectionReversals.Add(new AccountingFinanceRejectionReversalRow
            {
                CompanyId = Company, EventId = Guid.NewGuid(), SourceKind = AccountingFinanceRejectionReversalInboxV1.ExpensePaymentKind,
                SourceId = Guid.NewGuid(), RejectedBy = Rejecter, RecordedBy = Recorder, RejectedAtUtc = Now, ReversalOn = RejectionDay,
                Reason = "SENTETIK", RequestHash = new string('A', 64), CorrelationId = "SENTETIK", ReceivedAtUtc = Now,
                Status = (int)AccountingFinanceRejectionReversalStatusV1.Proposed, ProposalId = proposalId, UpdatedAtUtc = Now,
            });
            await scope.Db.SaveChangesAsync();
        }

        public async Task<AccountingFinanceRejectionReversalCandidatesV1?> CandidatesAsync(Guid eventId)
        {
            await using var scope = Open(Maker);
            return await scope.Store.ListFinanceRejectionReversalCandidatesAsync(eventId);
        }

        public async Task<AccountingApiResult<AccountingFinanceRejectionReversalCandidatesV1>> CandidatesViaServiceAsync(Guid eventId,
            bool granted, Guid? userCompany)
        {
            await using var scope = Open(Maker);
            var company = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext();
            company.Set(Company);
            var service = new AccountingFinanceRejectionServiceV1(scope.Store, scope.Store,
                granted ? new FixedAuthority() : new DeniedAuthority(), company, new FixedUser(Maker, userCompany ?? Company),
                new FixedCorrelation("SENTETIK-candidates"));
            return await service.ListCandidatesAsync(eventId);
        }

        internal Task<DateOnly> ReversalDateAsync(Guid journalId) => ReadAsync(dbContext => dbContext.Journals
            .Where(row => row.LinkedJournalId == journalId).Select(row => row.AccountingDate).SingleAsync());

        internal Task<AccountingFinanceRejectionReversalRow> RejectionRowAsync(Guid eventId) =>
            ReadAsync(dbContext => dbContext.FinanceRejectionReversals.SingleAsync(row => row.EventId == eventId));

        internal Task<NormalJournalDraftRow> DraftRowAsync(Guid id) =>
            ReadAsync(dbContext => dbContext.NormalJournalDrafts.SingleAsync(row => row.Id == id));
    }
}
