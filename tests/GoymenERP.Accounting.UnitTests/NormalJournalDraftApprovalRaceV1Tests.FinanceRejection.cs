using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// FNS-D236 over the real normal-draft approval: a Finance rejection that arrived while the original was a draft becomes
/// the reversal proposal in the same approval that posts the original. Not race proof (in-memory provider).
/// </summary>
public sealed partial class NormalJournalDraftApprovalRaceV1Tests
{
    private static readonly Guid FinanceRejecter = Guid.Parse("f1000000-0000-4000-8000-0000000000a1");
    private static readonly Guid FinanceRecorder = Guid.Parse("f1000000-0000-4000-8000-0000000000a2");

    [Fact]
    public async Task A_rejection_that_waited_for_the_draft_becomes_its_reversal_proposal_when_another_person_approves_the_draft()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync();
        var rejection = new AccountingFinanceRejectionV1(book.Company, Guid.NewGuid(),
            AccountingFinanceRejectionReversalInboxV1.ExpensePaymentKind, draft.Request.Source.SourceId, FinanceRejecter,
            FinanceRecorder, DateTimeOffset.Parse("2026-09-25T09:00:00Z"), new DateOnly(2026, 9, 25), "SENTETIK yanlış kasa",
            "corr-SENTETIK", "cause-SENTETIK");

        await using (var scope = book.Open(Preparer))
            Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, await scope.Store.AcceptAsync(rejection));

        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, draft.Id, "approve-after-rejection")).Status);
        await book.AssertPostedOnceAsync(draft, Checker);

        var (status, proposalId) = await book.RejectionAsync(rejection.EventId);
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.Proposed, status);
        var proposal = await book.ProposalAsync(proposalId!.Value);
        Assert.Equal((draft.Id, FinanceRejecter, new DateOnly(2026, 9, 25), book.September,
                (int)AccountingJournalReversalProposalStatusV1.Pending),
            (proposal.SourceJournalId, proposal.ProposedByUserId, proposal.AccountingDate, proposal.PeriodId, proposal.Status));
    }

    [Fact]
    public async Task A_rejection_of_a_source_with_one_posted_and_one_draft_journal_moves_to_review_when_the_draft_is_approved()
    {
        // S9a review P2-1: before, the rejection stayed WaitingOriginal for ever once the second draft was approved.
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync();
        await book.SeedPostedSiblingAsync(draft.Request.Source.SourceId);
        var rejection = new AccountingFinanceRejectionV1(book.Company, Guid.NewGuid(),
            AccountingFinanceRejectionReversalInboxV1.ExpensePaymentKind, draft.Request.Source.SourceId, FinanceRejecter,
            FinanceRecorder, DateTimeOffset.Parse("2026-09-25T09:00:00Z"), new DateOnly(2026, 9, 25), "SENTETIK yanlış kasa",
            "corr-SENTETIK", "cause-SENTETIK");

        await using (var scope = book.Open(Preparer))
            Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, await scope.Store.AcceptAsync(rejection));

        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, draft.Id, "approve-second-draft")).Status);
        await book.AssertPostedOnceAsync(draft, Checker);

        // Nothing is picked for the accountant: no proposal, visible as waiting for review.
        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.WaitingReview, (Guid?)null), await book.RejectionAsync(rejection.EventId));
    }

    [Fact]
    public async Task A_virman_rejection_that_waited_for_the_draft_becomes_its_reversal_proposal_when_another_person_approves_the_draft()
    {
        // S9b / FNS-D236 for a virman: the transfer's own draft carries the transfer id.
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync();
        var rejection = new AccountingFinanceRejectionV1(book.Company, Guid.NewGuid(),
            AccountingFinanceRejectionReversalInboxV1.CashTransferKind, draft.Request.Source.SourceId, FinanceRejecter,
            FinanceRecorder, DateTimeOffset.Parse("2026-09-25T09:00:00Z"), new DateOnly(2026, 9, 25), "SENTETIK yanlış hesap",
            "corr-SENTETIK", "cause-SENTETIK");

        await using (var scope = book.Open(Preparer))
            Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, await scope.Store.AcceptAsync(rejection));
        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, draft.Id, "approve-virman-after-rejection")).Status);
        await book.AssertPostedOnceAsync(draft, Checker);

        var (status, proposalId) = await book.RejectionAsync(rejection.EventId);
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.Proposed, status);
        var proposal = await book.ProposalAsync(proposalId!.Value);
        Assert.Equal((draft.Id, FinanceRejecter, new DateOnly(2026, 9, 25)),
            (proposal.SourceJournalId, proposal.ProposedByUserId, proposal.AccountingDate));
    }

    [Fact]
    public async Task An_exchange_rejection_kept_without_a_journal_moves_to_review_when_a_journal_of_its_source_is_posted_later()
    {
        // S9b fail-closed: status 6 is never silently resolved; an unexpected journal of the exchange's own source goes to review.
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync();
        var eventId = await book.SeedNoOriginalExchangeRejectionAsync(draft.Request.Source.SourceId);

        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, draft.Id, "approve-unexpected-exchange-journal")).Status);
        await book.AssertPostedOnceAsync(draft, Checker);

        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.WaitingReview, (Guid?)null), await book.RejectionAsync(eventId));
    }

    private sealed partial class Book
    {
        internal async Task SeedPostedSiblingAsync(Guid sourceId)
        {
            await using var scope = Open(Preparer);
            var id = Guid.NewGuid();
            scope.Db.NormalJournalDrafts.Add(new NormalJournalDraftRow
            {
                Id = id, CompanyId = Company, SourceId = sourceId, Version = 1, PreparedByUserId = Preparer, PreparedAtUtc = Now,
                Status = (int)NormalJournalDraftStatusV1.Approved, ApprovedByUserId = Checker, ApprovedAtUtc = Now,
                PeriodId = September, PostedJournalId = id, Consumer = "SENTETIK", MessageId = "SENTETIK-" + id.ToString("N"),
                PostingPurpose = "SENTETIK", PostingRuleVersion = "1", ContentHash = "SENTETIK", AccountPlanSourceVersion = "1",
                AccountPlanSourceSha256 = "SENTETIK", TransactionDate = new DateOnly(2026, 9, 10),
                AccountingDate = new DateOnly(2026, 9, 10), RecordedAtUtc = Now, CreatedAtUtc = Now, UpdatedAtUtc = Now,
            });
            await scope.Db.SaveChangesAsync();
        }

        internal async Task<Guid> SeedNoOriginalExchangeRejectionAsync(Guid transferId)
        {
            await using var scope = Open(Preparer);
            var eventId = Guid.NewGuid();
            scope.Db.FinanceRejectionReversals.Add(new AccountingFinanceRejectionReversalRow
            {
                CompanyId = Company, EventId = eventId, SourceKind = AccountingFinanceRejectionReversalInboxV1.CashExchangeKind,
                SourceId = transferId, RejectedBy = FinanceRejecter, RecordedBy = FinanceRecorder, RejectedAtUtc = Now,
                ReversalOn = new DateOnly(2026, 9, 25), Reason = "SENTETIK", RequestHash = new string('A', 64), CorrelationId = "SENTETIK",
                ReceivedAtUtc = Now, Status = (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal, UpdatedAtUtc = Now,
            });
            await scope.Db.SaveChangesAsync();
            return eventId;
        }

        internal Task<(int Status, Guid? ProposalId)> RejectionAsync(Guid eventId) => ReadAsync(async dbContext =>
        {
            var row = await dbContext.FinanceRejectionReversals.SingleAsync(x => x.EventId == eventId);
            return (row.Status, row.ProposalId);
        });

        internal Task<AccountingJournalReversalProposalRow> ProposalAsync(Guid id) =>
            ReadAsync(dbContext => dbContext.JournalReversalProposals.SingleAsync(x => x.Id == id));
    }
}
