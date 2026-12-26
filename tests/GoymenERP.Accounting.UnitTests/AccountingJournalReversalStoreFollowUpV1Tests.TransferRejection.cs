using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S9b / FNS-D220/D221/D223/D226/D237: virman and exchange rejections through the same consumer and store as S9a (in-memory
/// provider; the SQL constraints and the Down guard are covered by the SQL Server relational acceptance suite).
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    [Fact]
    public async Task A_virman_rejection_of_a_posted_transfer_becomes_a_rejection_day_proposal_that_neither_rejecter_nor_recorder_approves()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-virman-posted");
        var transfer = Guid.NewGuid();
        await book.SeedDraftAsync(transfer, postedJournalId: source.Id);
        var eventId = Guid.NewGuid();

        await book.HandleAsync(FinanceTransferRejectionEventsV1.Virman(eventId,
            FinanceTransferRejectionEventsV1.Transfer(book.Company, transfer, Recorder, Rejecter, RejectionDay, exchange: false)));

        var row = await book.RejectionRowAsync(eventId);
        Assert.Equal((AccountingFinanceRejectionReversalInboxV1.CashTransferKind, transfer, (int)AccountingFinanceRejectionReversalStatusV1.Proposed,
                (Guid?)null), (row.SourceKind, row.SourceId, row.Status, row.ParentEventId));
        var proposal = await book.ProposalRowAsync(row.ProposalId!.Value);
        Assert.Equal((source.Id, Rejecter, RejectionDay, RejectionDay, book.September),
            (proposal.SourceJournalId, proposal.ProposedByUserId, proposal.TransactionDate, proposal.AccountingDate, proposal.PeriodId));
        foreach (var excluded in new[] { Recorder, Rejecter })
            AssertExcludedActor((await book.ApproveAsync(excluded, proposal.Id, 1, $"virman-excluded-{excluded:N}")));
        await book.AssertUndecidedAsync(proposal.Id);
        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, proposal.Id, 1, "virman-approve")).Status);
        Assert.Single(await book.ReversalsOfAsync(source.Id));
        await book.AssertSourceAccountsNetAsync(0m);
    }

    [Fact]
    public async Task A_virman_rejection_whose_original_has_a_linked_correction_waits_for_review_and_proposes_nothing()
    {
        // AG-007 negative: a correction journal linked to the original stops the automatic proposal; no amount rule.
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-virman-corrected");
        await book.SeedLinkedCorrectionAsync(source.Id);
        var transfer = Guid.NewGuid();
        await book.SeedDraftAsync(transfer, postedJournalId: source.Id);
        var eventId = Guid.NewGuid();

        await book.HandleAsync(FinanceTransferRejectionEventsV1.Virman(eventId,
            FinanceTransferRejectionEventsV1.Transfer(book.Company, transfer, Recorder, Rejecter, RejectionDay, exchange: false)));

        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.WaitingReview, (await book.RejectionRowAsync(eventId)).Status);
        Assert.Equal(0, await book.ProposalCountAsync());
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
    }

    [Fact]
    public async Task A_virman_rejection_waits_for_its_period_or_its_original_and_proposes_nothing_by_itself()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-virman-closed");
        var transfer = Guid.NewGuid();
        await book.SeedDraftAsync(transfer, postedJournalId: source.Id);
        await book.ClosePeriodAsync(book.September);
        var closed = Guid.NewGuid();
        await book.HandleAsync(FinanceTransferRejectionEventsV1.Virman(closed,
            FinanceTransferRejectionEventsV1.Transfer(book.Company, transfer, Recorder, Rejecter, RejectionDay, exchange: false)));
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.WaitingPeriod, (await book.RejectionRowAsync(closed)).Status);

        var unposted = Guid.NewGuid();
        var draftTransfer = Guid.NewGuid();
        await book.SeedDraftAsync(draftTransfer, postedJournalId: null);
        await book.HandleAsync(FinanceTransferRejectionEventsV1.Virman(unposted,
            FinanceTransferRejectionEventsV1.Transfer(book.Company, draftTransfer, Recorder, Rejecter, RejectionDay, exchange: false)));
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, (await book.RejectionRowAsync(unposted)).Status);
        Assert.Equal(0, await book.ProposalCountAsync());
    }

    [Fact]
    public async Task An_exchange_rejection_without_a_book_value_and_without_any_journal_of_its_own_proposes_nothing_and_is_not_offered_to_the_accountant()
    {
        // FNS-D226: Finance closed the undecided book value; recording an exchange alone is not postable. Nothing waits for a
        // journal that cannot come, and nothing is proposed.
        var book = await Book.CreateAsync();
        var transfer = Guid.NewGuid();
        var eventId = Guid.NewGuid();

        await book.HandleAsync(FinanceTransferRejectionEventsV1.Exchange(eventId,
            FinanceTransferRejectionEventsV1.Transfer(book.Company, transfer, Recorder, Rejecter, RejectionDay, exchange: true), null));

        var row = await book.RejectionRowAsync(eventId);
        Assert.Equal((AccountingFinanceRejectionReversalInboxV1.CashExchangeKind, (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal),
            (row.SourceKind, row.Status));
        Assert.Equal(1, await book.RejectionCountAsync());
        Assert.Equal(0, await book.ProposalCountAsync());
        Assert.Empty((await book.CandidatesAsync(eventId))!.Items);
        var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => book.ProposeRejectionAsync(Maker, eventId,
            new(Guid.NewGuid(), book.September, RejectionDay, RejectionDay, null, "SENTETIK", null)));
        Assert.Equal(AccountingFinanceRejectionCodesV1.NotWaitingForPeriod, refused.Code);
        Assert.Equal("NoOriginalJournal", Assert.Single(await book.ListRejectionsAsync()).Status);
    }

    [Fact]
    public async Task An_exchange_rejection_with_an_approved_book_value_turns_the_book_value_journal_around_on_its_own_row()
    {
        var book = await Book.CreateAsync();
        var bookValueJournal = await book.PostSourceAsync("SENTETIK-exchange-book-value");
        var transfer = Guid.NewGuid();
        var bookValueId = Guid.NewGuid();
        await book.SeedDraftAsync(bookValueId, postedJournalId: bookValueJournal.Id);
        var eventId = Guid.NewGuid();

        await book.HandleAsync(FinanceTransferRejectionEventsV1.Exchange(eventId,
            FinanceTransferRejectionEventsV1.Transfer(book.Company, transfer, Recorder, Rejecter, RejectionDay, exchange: true),
            FinanceTransferRejectionEventsV1.BookValue(book.Company, bookValueId, transfer)));

        var parent = await book.RejectionRowAsync(eventId);
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal, parent.Status);
        var child = await book.RejectionRowAsync(AccountingStore.BookValueRowId(eventId, bookValueId));
        Assert.Equal((AccountingFinanceRejectionReversalInboxV1.CashExchangeBookValueKind, bookValueId, (Guid?)eventId,
                (int)AccountingFinanceRejectionReversalStatusV1.Proposed, Rejecter, Recorder),
            (child.SourceKind, child.SourceId, child.ParentEventId, child.Status, child.RejectedBy, child.RecordedBy));
        var proposal = await book.ProposalRowAsync(child.ProposalId!.Value);
        Assert.Equal((bookValueJournal.Id, Rejecter, RejectionDay), (proposal.SourceJournalId, proposal.ProposedByUserId, proposal.AccountingDate));
        foreach (var excluded in new[] { Recorder, Rejecter })
            AssertExcludedActor((await book.ApproveAsync(excluded, proposal.Id, 1, $"bv-excluded-{excluded:N}")));
        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, proposal.Id, 1, "bv-approve")).Status);
        Assert.Single(await book.ReversalsOfAsync(bookValueJournal.Id));
        var views = await book.ListRejectionsAsync();
        Assert.Equal(eventId, Assert.Single(views, x => x.SourceKind == AccountingFinanceRejectionReversalInboxV1.CashExchangeBookValueKind).ParentEventId);
    }

    [Fact]
    public async Task An_exchange_rejection_with_both_originals_posted_gets_two_rejection_day_proposals_and_a_replay_adds_none()
    {
        // FNS-D223 "karşı kayıtla düzelir": each posted original of the rejected exchange gets its own proposal.
        var book = await Book.CreateAsync();
        var exchangeJournal = await book.PostDistinctSourceAsync("s9b-exchange-own");
        var bookValueJournal = await book.PostDistinctSourceAsync("s9b-exchange-bv");
        var transfer = Guid.NewGuid();
        var bookValueId = Guid.NewGuid();
        await book.SeedDraftAsync(transfer, postedJournalId: exchangeJournal.Id);
        await book.SeedDraftAsync(bookValueId, postedJournalId: bookValueJournal.Id);
        var eventId = Guid.NewGuid();
        var source = FinanceTransferRejectionEventsV1.Transfer(book.Company, transfer, Recorder, Rejecter, RejectionDay, exchange: true);
        var envelope = FinanceTransferRejectionEventsV1.Exchange(eventId, source,
            FinanceTransferRejectionEventsV1.BookValue(book.Company, bookValueId, transfer));

        await book.HandleAsync(envelope);
        await book.HandleAsync(envelope);

        var parent = await book.RejectionRowAsync(eventId);
        var child = await book.RejectionRowAsync(AccountingStore.BookValueRowId(eventId, bookValueId));
        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.Proposed, (int)AccountingFinanceRejectionReversalStatusV1.Proposed),
            (parent.Status, child.Status));
        Assert.Equal(2, await book.RejectionCountAsync());
        Assert.Equal(2, await book.ProposalCountAsync());
        Assert.Equal((exchangeJournal.Id, RejectionDay), await book.ProposalJournalAsync(parent.ProposalId!.Value));
        Assert.Equal((bookValueJournal.Id, RejectionDay), await book.ProposalJournalAsync(child.ProposalId!.Value));

        // The same event id with another book value is a conflict, not a third row.
        var other = await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => book.HandleAsync(
            FinanceTransferRejectionEventsV1.Exchange(eventId, source, FinanceTransferRejectionEventsV1.BookValue(book.Company, Guid.NewGuid(), transfer))));
        Assert.Equal("finance_rejection_conflict", other.Code);
        Assert.Equal(2, await book.RejectionCountAsync());
    }

    [Fact]
    public async Task A_virman_rejection_envelope_of_another_company_is_refused_before_anything_is_stored()
    {
        var book = await Book.CreateAsync();
        var eventId = Guid.NewGuid();
        await book.HandleAsync(FinanceTransferRejectionEventsV1.Virman(eventId,
            FinanceTransferRejectionEventsV1.Transfer(book.Company, Guid.NewGuid(), Recorder, Rejecter, RejectionDay, exchange: false)));
        Assert.Single(await book.ListRejectionsAsync());

        // An envelope of another company is refused before anything is stored.
        var foreign = FinanceTransferRejectionEventsV1.Virman(Guid.NewGuid(),
            FinanceTransferRejectionEventsV1.Transfer(Guid.NewGuid(), Guid.NewGuid(), Recorder, Rejecter, RejectionDay, exchange: false));
        var refused = await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => book.HandleAsync(foreign));
        Assert.Equal("finance_rejection_envelope_invalid", refused.Code);
        Assert.Equal(1, await book.RejectionCountAsync());
    }

    public static TheoryData<string> InvalidTransferRejections => new()
    {
        "virman-with-exchange-kind", "exchange-with-same-currency-kind", "virman-with-book-value", "book-value-of-another-transfer",
        "book-value-not-approved", "book-value-of-another-company", "approval-not-rejected", "recorder-is-rejecter", "no-reason",
    };

    [Theory]
    [MemberData(nameof(InvalidTransferRejections))]
    public void A_virman_or_exchange_rejection_event_that_does_not_match_its_kind_its_book_value_or_its_two_people_is_refused_permanently(string shape)
    {
        var company = new CompanyContext();
        var companyId = Guid.NewGuid();
        company.Set(companyId);
        var transfer = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        CashTransferView Source(bool exchange) => FinanceTransferRejectionEventsV1.Transfer(companyId, transfer, Recorder, Rejecter,
            RejectionDay, exchange);
        var bookValue = FinanceTransferRejectionEventsV1.BookValue(companyId, Guid.NewGuid(), transfer);
        var envelope = shape switch
        {
            "virman-with-exchange-kind" => FinanceTransferRejectionEventsV1.Virman(eventId, Source(true)),
            "exchange-with-same-currency-kind" => FinanceTransferRejectionEventsV1.Exchange(eventId, Source(false), null),
            "virman-with-book-value" => FinanceTransferRejectionEventsV1.Exchange(eventId, Source(false), bookValue) with
            {
                EventType = AccountingFinanceRejectionReversalInboxV1.CashTransferRejectionReversed,
            },
            "book-value-of-another-transfer" => FinanceTransferRejectionEventsV1.Exchange(eventId, Source(true),
                bookValue with { TransferId = Guid.NewGuid() }),
            "book-value-not-approved" => FinanceTransferRejectionEventsV1.Exchange(eventId, Source(true),
                bookValue with { Status = CashExchangeBookValueStatusV1.Pending }),
            "book-value-of-another-company" => FinanceTransferRejectionEventsV1.Exchange(eventId, Source(true),
                bookValue with { CompanyId = Guid.NewGuid() }),
            "approval-not-rejected" => FinanceTransferRejectionEventsV1.Virman(eventId, FinanceTransferRejectionEventsV1.Transfer(companyId,
                transfer, Recorder, Rejecter, RejectionDay, exchange: false, status: "Approved")),
            "recorder-is-rejecter" => FinanceTransferRejectionEventsV1.Virman(eventId, FinanceTransferRejectionEventsV1.Transfer(companyId,
                transfer, Rejecter, Rejecter, RejectionDay, exchange: false)),
            "no-reason" => FinanceTransferRejectionEventsV1.Virman(eventId, FinanceTransferRejectionEventsV1.Transfer(companyId,
                transfer, Recorder, Rejecter, RejectionDay, exchange: false, reason: " ")),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        var refused = Assert.Throws<OutboxPermanentFailureException>(() => AccountingFinanceRejectionReversalInboxConsumerV1.Read(envelope, company));
        Assert.Equal("finance_rejection_payload_invalid", refused.Code);
    }

    [Fact]
    public void A_virman_and_an_exchange_rejection_event_are_read_into_their_kind_source_people_day_and_book_value()
    {
        var company = new CompanyContext();
        var companyId = Guid.NewGuid();
        company.Set(companyId);
        var transfer = Guid.NewGuid();
        var bookValueId = Guid.NewGuid();

        var virman = AccountingFinanceRejectionReversalInboxConsumerV1.Read(FinanceTransferRejectionEventsV1.Virman(Guid.NewGuid(),
            FinanceTransferRejectionEventsV1.Transfer(companyId, transfer, Recorder, Rejecter, RejectionDay, exchange: false)), company);
        Assert.Equal((AccountingFinanceRejectionReversalInboxV1.CashTransferKind, transfer, Rejecter, Recorder, RejectionDay, (Guid?)null),
            (virman.SourceKind, virman.SourceId, virman.RejectedBy, virman.RecordedBy, virman.ReversalOn, virman.ReversedBookValueId));

        var exchange = AccountingFinanceRejectionReversalInboxConsumerV1.Read(FinanceTransferRejectionEventsV1.Exchange(Guid.NewGuid(),
            FinanceTransferRejectionEventsV1.Transfer(companyId, transfer, Recorder, Rejecter, RejectionDay, exchange: true),
            FinanceTransferRejectionEventsV1.BookValue(companyId, bookValueId, transfer)), company);
        Assert.Equal((AccountingFinanceRejectionReversalInboxV1.CashExchangeKind, transfer, (Guid?)bookValueId, "SENTETIK yanlış hesap"),
            (exchange.SourceKind, exchange.SourceId, exchange.ReversedBookValueId, exchange.Reason));
        Assert.Equal(3, AccountingFinanceRejectionReversalInboxV1.RejectionSubscriptions.Count);
    }

    private sealed partial class Book
    {
        public async Task HandleAsync(WorkInboxEventV1 envelope)
        {
            await using var scope = Open(Maker);
            var company = new CompanyContext();
            company.Set(Company);
            await new AccountingFinanceRejectionReversalInboxConsumerV1(scope.Store, company).HandleAsync(envelope, CancellationToken.None);
        }

        /// <summary>One original per source fact in this book: a distinct posting purpose makes a distinct fact (S9b, several originals).</summary>
        public async Task<GoymenERP.Modules.Accounting.Domain.Journals.Journal> PostDistinctSourceAsync(string messageId)
        {
            await using var scope = Open(PeriodPreparer);
            var outcome = await scope.Store.ReceiveAsync(World.Request(messageId, amount: 100m, purpose: "synthetic-purpose-" + messageId),
                September, Metadata());
            Assert.Equal(GoymenERP.Modules.Accounting.Domain.Posting.PostingOutcomeKind.Posted, outcome.Kind);
            return outcome.Journal!;
        }

        public Task<int> RejectionCountAsync() => ReadAsync(dbContext => dbContext.FinanceRejectionReversals.CountAsync());

        public Task<(Guid JournalId, DateOnly AccountingDate)> ProposalJournalAsync(Guid proposalId) => ReadAsync(async dbContext =>
        {
            var row = await dbContext.JournalReversalProposals.SingleAsync(x => x.Id == proposalId);
            return (row.SourceJournalId, row.AccountingDate);
        });

        public async Task<IReadOnlyList<AccountingFinanceRejectionViewV1>> ListRejectionsAsync()
        {
            await using var scope = Open(Maker);
            return await scope.Store.ListFinanceRejectionsAsync();
        }
    }
}
