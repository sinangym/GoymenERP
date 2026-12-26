using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S9p / FNS-D223/D235/D236/D237: a Finance party payment reversal through the S9a machinery (in-memory provider; the SQL
/// constraints, the source voucher approval hook and the Down guard are covered by the SQL Server relational suite).
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    private static readonly Guid PaymentReverser = Guid.Parse("e1000000-0000-4000-8000-0000000000b1");
    private static readonly Guid PaymentRecorder = Guid.Parse("e1000000-0000-4000-8000-0000000000b2");
    private static readonly Guid PartyTry = Guid.Parse(AccountingFinancePartyMovementInboxConsumerV1Tests.TryCurrency);

    [Fact]
    public async Task A_posted_payment_reversal_proposes_once_on_its_own_day_excludes_reverser_and_original_recorder_and_the_read_port_links_it()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-party-payment");
        var original = Guid.NewGuid();
        var reversal = Guid.NewGuid();
        await book.SeedPartyVoucherAsync(original, 1, source.Id);
        var eventId = Guid.NewGuid();

        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.PaymentReversalEvent(eventId, "Bank", "100.00", book.Company,
            original, reversal, day: "2026-09-20", reverser: PaymentReverser));
        // Redelivery and the same movement republished under a new event id replay the one row.
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.PaymentReversalEvent(eventId, "Bank", "100.00", book.Company,
            original, reversal, day: "2026-09-20", reverser: PaymentReverser));
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.PaymentReversalEvent(Guid.NewGuid(), "Bank", "100.00", book.Company,
            original, reversal, day: "2026-09-20", reverser: PaymentReverser));

        var row = await book.RejectionRowAsync(eventId);
        Assert.Equal((AccountingFinanceRejectionReversalInboxV1.PartyPaymentKind, original, (Guid?)reversal, (long?)1, (long?)1,
                (int)AccountingFinanceRejectionReversalStatusV1.Proposed, (Guid?)PaymentRecorder),
            (row.SourceKind, row.SourceId, row.ReversalSourceId, row.ReversalSourceVersion, row.OriginalSourceVersion, row.Status, row.OriginalRecordedBy));
        Assert.Equal(1, await book.PartyRowCountAsync());
        Assert.Equal(1, await book.ProposalCountAsync());
        var proposal = await book.ProposalRowAsync(row.ProposalId!.Value);
        Assert.Equal((source.Id, PaymentReverser, RejectionDay, RejectionDay), (proposal.SourceJournalId, proposal.ProposedByUserId,
            proposal.TransactionDate, proposal.AccountingDate));

        var before = Assert.Single(await book.PartyLinksAsync(reversal));
        Assert.Equal((original, 1L, "Proposed", row.ProposalId, "Pending", (Guid?)null),
            (before.ReversesSourceId, before.ReversesSourceVersion, before.Status, before.ProposalId, before.ProposalStatus, before.ReversalJournalId));
        foreach (var excluded in new[] { PaymentReverser, PaymentRecorder })
            AssertExcludedActor((await book.ApproveAsync(excluded, proposal.Id, 1, $"party-excluded-{excluded:N}")));
        await book.AssertUndecidedAsync(proposal.Id);
        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, proposal.Id, 1, "party-approve")).Status);
        var journal = Assert.Single(await book.ReversalsOfAsync(source.Id));
        var after = Assert.Single(await book.PartyLinksAsync(reversal, Guid.NewGuid()));
        Assert.Equal(("Approved", (Guid?)journal), (after.ProposalStatus, after.ReversalJournalId));
    }

    [Fact]
    public async Task A_payment_reversal_waits_for_its_original_period_or_review_and_the_posted_original_proposes_once()
    {
        var book = await Book.CreateAsync();
        // Not admitted yet (or a draft): waits for the original; the approval hook then proposes exactly once.
        var waiting = Guid.NewGuid();
        var waitingEvent = Guid.NewGuid();
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.PaymentReversalEvent(waitingEvent, "Cash", "100.00", book.Company,
            waiting, Guid.NewGuid(), day: "2026-09-20", reverser: PaymentReverser));
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, (await book.RejectionRowAsync(waitingEvent)).Status);
        var posted = await book.PostSourceAsync("SENTETIK-party-later");
        await book.AdvancePartyAsync(waiting, 1, posted.Id);
        await book.AdvancePartyAsync(waiting, 1, posted.Id);
        var advanced = await book.RejectionRowAsync(waitingEvent);
        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.Proposed, (Guid?)PaymentRecorder), (advanced.Status, advanced.OriginalRecordedBy));
        Assert.Equal(1, await book.ProposalCountAsync());

        // A posted original of another version: review, nothing proposed (fail-closed). One posted source per book.
        book = await Book.CreateAsync();
        var other = Guid.NewGuid();
        await book.SeedPartyVoucherAsync(other, 2, (await book.PostSourceAsync("SENTETIK-party-v2")).Id);
        var reviewEvent = Guid.NewGuid();
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.PaymentReversalEvent(reviewEvent, "Cash", "100.00", book.Company,
            other, Guid.NewGuid(), day: "2026-09-20", reverser: PaymentReverser));
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.WaitingReview, (await book.RejectionRowAsync(reviewEvent)).Status);
        Assert.Equal(0, await book.ProposalCountAsync());

        // The reversal's own day in a closed period: waits for a period.
        book = await Book.CreateAsync();
        var closedOriginal = Guid.NewGuid();
        await book.SeedPartyVoucherAsync(closedOriginal, 1, (await book.PostSourceAsync("SENTETIK-party-closed")).Id);
        await book.ClosePeriodAsync(book.September);
        var closedEvent = Guid.NewGuid();
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.PaymentReversalEvent(closedEvent, "Cash", "100.00", book.Company,
            closedOriginal, Guid.NewGuid(), day: "2026-09-20", reverser: PaymentReverser));
        var period = await book.RejectionRowAsync(closedEvent);
        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.WaitingPeriod, (Guid?)PaymentRecorder), (period.Status, period.OriginalRecordedBy));
        Assert.Equal(0, await book.ProposalCountAsync());
    }

    private sealed partial class Book
    {
        /// <summary>The admission's source voucher of a party payment (posted: its id is the journal's); seeded directly.</summary>
        public async Task SeedPartyVoucherAsync(Guid paymentId, long version, Guid journalId,
            string kind = AccountingSourceDocumentKindsV1.PartyPayment, decimal amount = 100m, Guid? currency = null)
        {
            await using var scope = Open(Maker);
            scope.Db.SourceDocumentVoucherDrafts.Add(PartyVoucher(paymentId, version, journalId, kind, amount, currency));
            await scope.Db.SaveChangesAsync();
        }

        /// <summary>The store's source voucher approval hook, given the voucher as the approval just posted it.</summary>
        public async Task AdvancePartyAsync(Guid paymentId, long version, Guid journalId)
        {
            await using var scope = Open(Checker);
            await scope.Store.AdvanceWaitingPartyReversalsAsync(PartyVoucher(paymentId, version, journalId), Metadata() with
            {
                ActorId = Checker.ToString("D"),
            }, CancellationToken.None);
            await scope.Db.SaveChangesAsync();
        }

        public Task<int> PartyRowCountAsync() => ReadAsync(db => db.FinanceRejectionReversals.CountAsync(x => x.ReversalSourceId != null));

        /// <summary>A stand-in for the missing Finance recorder field of a bank receipt (SENTETIK): writes it into the waiting row.</summary>
        public async Task KnowPartyRecorderAsync(Guid eventId, Guid recorder)
        {
            await using var scope = Open(Maker);
            (await scope.Db.FinanceRejectionReversals.SingleAsync(x => x.EventId == eventId)).OriginalRecordedBy = recorder;
            await scope.Db.SaveChangesAsync();
        }

        public async Task<IReadOnlyList<AccountingFinancePartyReversalLinkV1>> PartyLinksAsync(params Guid[] reversals)
        {
            await using var scope = Open(Maker);
            return await ((IAccountingFinancePartyReversalLinkReaderV1)scope.Store).ReadPartyReversalLinksAsync(reversals);
        }

        private AccountingSourceDocumentVoucherDraftRow PartyVoucher(Guid paymentId, long version, Guid journalId,
            string kind = AccountingSourceDocumentKindsV1.PartyPayment, decimal amount = 100m, Guid? currency = null) => new()
        {
            CompanyId = Company, Id = journalId, DocumentKind = kind,
            SourceDocumentId = Guid.NewGuid(), InvoiceId = paymentId, FinalizedVersion = version, SourceActorId = PaymentRecorder,
            PartyId = Guid.NewGuid(), CurrencyId = currency ?? PartyTry, DocumentDate = new DateOnly(2026, 9, 10), PeriodId = September,
            MappingVersion = 1, Status = 2, JournalId = journalId, ApprovedBy = Checker, ApprovedAtUtc = Now, DocumentNet = amount,
            DocumentPayable = amount, FunctionalNet = amount, FunctionalPayable = amount, Version = 2, CreatedAtUtc = Now, UpdatedAtUtc = Now,
        };
    }
}
