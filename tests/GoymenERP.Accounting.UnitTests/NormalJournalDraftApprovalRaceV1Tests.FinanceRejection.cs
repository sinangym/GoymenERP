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

    private sealed partial class Book
    {
        internal Task<(int Status, Guid? ProposalId)> RejectionAsync(Guid eventId) => ReadAsync(async dbContext =>
        {
            var row = await dbContext.FinanceRejectionReversals.SingleAsync(x => x.EventId == eventId);
            return (row.Status, row.ProposalId);
        });

        internal Task<AccountingJournalReversalProposalRow> ProposalAsync(Guid id) =>
            ReadAsync(dbContext => dbContext.JournalReversalProposals.SingleAsync(x => x.Id == id));
    }
}
