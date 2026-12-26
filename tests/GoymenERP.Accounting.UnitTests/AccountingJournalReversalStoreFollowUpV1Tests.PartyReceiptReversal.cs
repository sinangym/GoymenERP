using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S9p part 2: receipt reversals (cash: source voucher original; bank: the receipt's person-prepared normal draft) and the
/// fail-closed amount guard of every party reversal (in-memory provider; the normal draft approval hook and the SQL
/// constraints are covered by the SQL Server relational suite). All data is SENTETIK.
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    private static readonly Guid BankReceiptPreparer = Guid.Parse("e1000000-0000-4000-8000-0000000000b3");
    private static readonly Guid BankReceiptRecorder = Guid.Parse("e1000000-0000-4000-8000-0000000000b4");

    [Fact]
    public async Task A_bank_receipt_reversal_waits_closed_while_its_finance_recorder_is_unknown_and_once_known_excludes_reverser_recorder_and_preparer()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-bank-receipt");
        var receipt = Guid.NewGuid();
        var reversal = Guid.NewGuid();
        await book.SeedBankReceiptDraftAsync(receipt, source.Id, 100m);
        var eventId = Guid.NewGuid();

        foreach (var delivery in new[] { eventId, eventId, Guid.NewGuid() })
            await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.ReceiptReversalEvent(delivery, "Bank", "100.00", book.Company,
                receipt, reversal, day: "2026-09-20", reverser: PaymentReverser));

        // FNS-D237 (part 2b): the Finance recorder of a bank receipt is kept nowhere in Accounting, so nothing is proposed.
        var row = await book.RejectionRowAsync(eventId);
        Assert.Equal((AccountingFinanceRejectionReversalInboxV1.PartyBankReceiptKind, receipt, (Guid?)reversal,
                (int)AccountingFinanceRejectionReversalStatusV1.WaitingReview, (Guid?)null, (Guid?)BankReceiptPreparer, (Guid?)null),
            (row.SourceKind, row.SourceId, row.ReversalSourceId, row.Status, row.OriginalRecordedBy, row.OriginalPreparedBy, row.ProposalId));
        Assert.Equal((1, 0), (await book.PartyRowCountAsync(), await book.ProposalCountAsync()));
        var listed = Assert.Single(await book.ListRejectionsAsync(), x => x.EventId == eventId);
        Assert.Equal(("WaitingReview", AccountingStore.PartyRecorderUnknownReviewReason), (listed.Status, listed.ReviewReason));
        var closed = await Assert.ThrowsAsync<AccountingStoreException>(() => book.ProposeRejectionAsync(Maker, eventId,
            new(Guid.NewGuid(), book.September, RejectionDay, RejectionDay, null, "SENTETIK kaydeden bilinmiyor", source.Id)));
        Assert.Equal((AccountingFinanceRejectionCodesV1.OriginalUnavailable, 0), (closed.Code, await book.ProposalCountAsync()));

        // Once the recorder is known (a stand-in for the missing field, SENTETIK), all three people are refused and a fourth approves.
        await book.KnowPartyRecorderAsync(eventId, BankReceiptRecorder);
        var view = await book.ProposeRejectionAsync(Maker, eventId,
            new(Guid.NewGuid(), book.September, RejectionDay, RejectionDay, null, "SENTETIK kaydeden biliniyor", source.Id));
        row = await book.RejectionRowAsync(eventId);
        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.Proposed, (Guid?)BankReceiptRecorder, (Guid?)BankReceiptPreparer),
            (row.Status, row.OriginalRecordedBy, row.OriginalPreparedBy));
        foreach (var excluded in new[] { PaymentReverser, BankReceiptRecorder, BankReceiptPreparer })
            AssertExcludedActor((await book.ApproveAsync(excluded, view.ProposalId!.Value, 1, $"bank-excluded-{excluded:N}")));
        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, view.ProposalId!.Value, 1, "bank-approve")).Status);
        var journal = Assert.Single(await book.ReversalsOfAsync(source.Id));
        var link = Assert.Single(await book.PartyLinksAsync(reversal));
        Assert.Equal((AccountingFinanceRejectionReversalInboxV1.PartyBankReceiptKind, receipt, "Approved", (Guid?)journal),
            (link.SourceKind, link.ReversesSourceId, link.ProposalStatus, link.ReversalJournalId));
    }

    [Fact]
    public async Task A_party_reversal_of_another_amount_or_currency_waits_for_review_without_a_proposal_and_a_missing_bank_original_waits_visibly()
    {
        // A payment reversed for less than its posted voucher (a partial reversal): review, no proposal, no journal.
        var book = await Book.CreateAsync();
        var payment = Guid.NewGuid();
        var paymentJournal = (await book.PostSourceAsync("SENTETIK-partial-payment")).Id;
        await book.SeedPartyVoucherAsync(payment, 1, paymentJournal);
        var partial = Guid.NewGuid();
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.PaymentReversalEvent(partial, "Bank", "60.00", book.Company,
            payment, Guid.NewGuid(), day: "2026-09-20", reverser: PaymentReverser));
        await AssertAmountReviewAsync(book, partial);
        // The accountant cannot turn it into a full reversal either.
        var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => book.ProposeRejectionAsync(Maker, partial,
            new(Guid.NewGuid(), book.September, RejectionDay, RejectionDay, null, "SENTETIK tam ters", paymentJournal)));
        Assert.Equal(AccountingFinanceRejectionCodesV1.OriginalUnavailable, refused.Code);
        Assert.Equal(0, await book.ProposalCountAsync());

        // A cash receipt reversed in another currency than its posted voucher: review.
        book = await Book.CreateAsync();
        var cash = Guid.NewGuid();
        await book.SeedPartyVoucherAsync(cash, 1, (await book.PostSourceAsync("SENTETIK-cash-currency")).Id,
            AccountingSourceDocumentKindsV1.PartyCashReceipt, 100m, Guid.Parse("e1000000-0000-4000-8000-0000000000c5"));
        var currency = Guid.NewGuid();
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.ReceiptReversalEvent(currency, "Cash", "100.00", book.Company,
            cash, Guid.NewGuid(), day: "2026-09-20", reverser: PaymentReverser));
        Assert.Equal(AccountingFinanceRejectionReversalInboxV1.PartyCashReceiptKind, (await book.RejectionRowAsync(currency)).SourceKind);
        await AssertAmountReviewAsync(book, currency);

        // A bank receipt reversed for more than its posted draft: review.
        book = await Book.CreateAsync();
        var bank = Guid.NewGuid();
        await book.SeedBankReceiptDraftAsync(bank, (await book.PostSourceAsync("SENTETIK-bank-partial")).Id, 100m);
        var larger = Guid.NewGuid();
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.ReceiptReversalEvent(larger, "Bank", "100.01", book.Company,
            bank, Guid.NewGuid(), day: "2026-09-20", reverser: PaymentReverser));
        await AssertAmountReviewAsync(book, larger);

        // A bank receipt reversal with no original at all, or only an unposted draft: a visible waiting row, never dropped.
        book = await Book.CreateAsync();
        var missing = Guid.NewGuid();
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.ReceiptReversalEvent(missing, "Bank", "100.00", book.Company,
            Guid.NewGuid(), Guid.NewGuid(), day: "2026-09-20", reverser: PaymentReverser));
        var drafted = Guid.NewGuid();
        var draftedReceipt = Guid.NewGuid();
        await book.SeedBankReceiptDraftAsync(draftedReceipt, null, 100m);
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.ReceiptReversalEvent(drafted, "Bank", "100.00", book.Company,
            draftedReceipt, Guid.NewGuid(), day: "2026-09-20", reverser: PaymentReverser));
        var listed = await book.ListRejectionsAsync();
        foreach (var waiting in new[] { missing, drafted })
            Assert.Equal((AccountingFinanceRejectionReversalInboxV1.PartyBankReceiptKind, "WaitingOriginal", (Guid?)null),
                listed.Where(x => x.EventId == waiting).Select(x => (x.SourceKind, x.Status, x.ProposalId)).Single());
        Assert.Equal(0, await book.ProposalCountAsync());
    }

    [Fact]
    public async Task An_offset_reversal_of_its_posted_offset_voucher_proposes_once_and_excludes_the_reverser_and_the_offset_approver()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-party-offset");
        var offset = Guid.NewGuid();
        var reversal = Guid.NewGuid();
        await book.SeedPartyVoucherAsync(offset, 3, source.Id, AccountingSourceDocumentKindsV1.PartyOffset, 100m);
        var eventId = Guid.NewGuid();

        foreach (var delivery in new[] { eventId, eventId, Guid.NewGuid() })
            await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.OffsetReversalEvent(delivery, "100.00", book.Company, offset,
                reversal, day: "2026-09-20", reverser: PaymentReverser));

        var row = await book.RejectionRowAsync(eventId);
        Assert.Equal((AccountingFinanceRejectionReversalInboxV1.PartyOffsetKind, offset, (long?)3, (int)AccountingFinanceRejectionReversalStatusV1.Proposed,
                (Guid?)PaymentRecorder), (row.SourceKind, row.SourceId, row.OriginalSourceVersion, row.Status, row.OriginalRecordedBy));
        Assert.Equal((1, 1), (await book.PartyRowCountAsync(), await book.ProposalCountAsync()));
        foreach (var excluded in new[] { PaymentReverser, PaymentRecorder })
            AssertExcludedActor((await book.ApproveAsync(excluded, row.ProposalId!.Value, 1, $"offset-excluded-{excluded:N}")));
        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, row.ProposalId!.Value, 1, "offset-approve")).Status);
        Assert.Single(await book.ReversalsOfAsync(source.Id));
    }

    [Fact]
    public async Task Finance_people_on_a_party_reversal_are_all_excluded_and_without_them_approval_stays_open_with_a_visible_notice()
    {
        // A payment reversal naming the original's entry person and proposer and the reversal's proposer: each is refused.
        var book = await Book.CreateAsync();
        var paid = (await book.PostSourceAsync("SENTETIK-people-payment")).Id;
        var payment = Guid.NewGuid();
        await book.SeedPartyVoucherAsync(payment, 1, paid);
        var named = Guid.NewGuid();
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.WithPeople(
            AccountingFinancePartyMovementInboxConsumerV1Tests.PaymentReversalEvent(named, "Bank", "100.00", book.Company, payment, Guid.NewGuid(),
                day: "2026-09-20", reverser: PaymentReverser), AccountingFinancePartyMovementInboxConsumerV1Tests.OriginalEntry,
            AccountingFinancePartyMovementInboxConsumerV1Tests.OriginalProposer, AccountingFinancePartyMovementInboxConsumerV1Tests.ReversalProposer));
        var row = await book.RejectionRowAsync(named);
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.Proposed, row.Status);
        Assert.DoesNotContain(AccountingStore.PartyPeopleMissingNotice, (await book.ProposalRowAsync(row.ProposalId!.Value)).Reason, StringComparison.Ordinal);
        foreach (var excluded in new[] { PaymentReverser, PaymentRecorder, AccountingFinancePartyMovementInboxConsumerV1Tests.OriginalEntry,
                     AccountingFinancePartyMovementInboxConsumerV1Tests.OriginalProposer, AccountingFinancePartyMovementInboxConsumerV1Tests.ReversalProposer })
            AssertExcludedActor((await book.ApproveAsync(excluded, row.ProposalId!.Value, 1, $"people-{excluded:N}")));
        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, row.ProposalId!.Value, 1, "people-approve")).Status);

        // An offset reversal without them: only the known people are excluded, approval is not closed, the reason says so.
        book = await Book.CreateAsync();
        var offsetJournal = (await book.PostSourceAsync("SENTETIK-people-offset")).Id;
        var offset = Guid.NewGuid();
        await book.SeedPartyVoucherAsync(offset, 3, offsetJournal, AccountingSourceDocumentKindsV1.PartyOffset, 100m);
        var plain = Guid.NewGuid();
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.OffsetReversalEvent(plain, "100.00", book.Company, offset,
            Guid.NewGuid(), day: "2026-09-20", reverser: PaymentReverser));
        row = await book.RejectionRowAsync(plain);
        Assert.Contains(AccountingStore.PartyPeopleMissingNotice, (await book.ProposalRowAsync(row.ProposalId!.Value)).Reason, StringComparison.Ordinal);
        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, row.ProposalId!.Value, 1, "offset-plain-approve")).Status);

        // A bank receipt reversal naming its Finance recorder (reversesRecordedBy): no closed wait, the recorder is excluded too.
        book = await Book.CreateAsync();
        var bankJournal = (await book.PostSourceAsync("SENTETIK-people-bank")).Id;
        var receipt = Guid.NewGuid();
        await book.SeedBankReceiptDraftAsync(receipt, bankJournal, 100m);
        var bank = Guid.NewGuid();
        await book.HandleAsync(AccountingFinancePartyMovementInboxConsumerV1Tests.WithPeople(
            AccountingFinancePartyMovementInboxConsumerV1Tests.ReceiptReversalEvent(bank, "Bank", "100.00", book.Company, receipt, Guid.NewGuid(),
                day: "2026-09-20", reverser: PaymentReverser), BankReceiptRecorder, null, null));
        row = await book.RejectionRowAsync(bank);
        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.Proposed, (Guid?)BankReceiptRecorder, (Guid?)BankReceiptPreparer),
            (row.Status, row.OriginalRecordedBy, row.OriginalPreparedBy));
        foreach (var excluded in new[] { PaymentReverser, BankReceiptRecorder, BankReceiptPreparer })
            AssertExcludedActor((await book.ApproveAsync(excluded, row.ProposalId!.Value, 1, $"bank-people-{excluded:N}")));
        Assert.Equal(AccountingApiStatus.Ok, (await book.ApproveAsync(Checker, row.ProposalId!.Value, 1, "bank-people-approve")).Status);
    }

    [Fact]
    public async Task A_republished_party_reversal_with_other_finance_people_is_refused_as_a_content_conflict_and_changes_nothing()
    {
        var book = await Book.CreateAsync();
        var paid = (await book.PostSourceAsync("SENTETIK-replay-payment")).Id;
        var payment = Guid.NewGuid();
        var reversal = Guid.NewGuid();
        await book.SeedPartyVoucherAsync(payment, 1, paid);
        var eventId = Guid.NewGuid();
        var plain = AccountingFinancePartyMovementInboxConsumerV1Tests.PaymentReversalEvent(eventId, "Bank", "100.00", book.Company, payment,
            reversal, day: "2026-09-20", reverser: PaymentReverser);
        await book.HandleAsync(plain);
        var stored = await book.RejectionRowAsync(eventId);

        // Old row without people vs the same event / the same reversal under a new event id with people: refused, nothing changes.
        var withPeople = AccountingFinancePartyMovementInboxConsumerV1Tests.WithPeople(plain, null, null,
            AccountingFinancePartyMovementInboxConsumerV1Tests.ReversalProposer);
        var republished = AccountingFinancePartyMovementInboxConsumerV1Tests.WithPeople(
            AccountingFinancePartyMovementInboxConsumerV1Tests.PaymentReversalEvent(Guid.NewGuid(), "Bank", "100.00", book.Company, payment,
                reversal, day: "2026-09-20", reverser: PaymentReverser), AccountingFinancePartyMovementInboxConsumerV1Tests.OriginalEntry, null, null);
        foreach (var changed in new[] { withPeople, republished })
            Assert.Equal("finance_rejection_conflict",
                (await Assert.ThrowsAsync<GoymenERP.BuildingBlocks.Messaging.OutboxPermanentFailureException>(() => book.HandleAsync(changed))).Code);
        await book.HandleAsync(plain);
        var after = await book.RejectionRowAsync(eventId);
        Assert.Equal((stored.RequestHash, stored.Status, stored.ProposalId, (Guid?)null), (after.RequestHash, after.Status, after.ProposalId, after.ReversalPreparedBy));
        Assert.Equal((1, 1), (await book.PartyRowCountAsync(), await book.ProposalCountAsync()));
    }

    /// <summary>S9p lockout: an excluded actor's refusal is the coded 422 naming a fixed role, never the code-less 403.</summary>
    private static void AssertExcludedActor<T>(AccountingApiResult<T> answer, string? expected = null) where T : class
    {
        Assert.Equal((AccountingApiStatus.Unprocessable, AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired),
            (answer.Status, answer.Code));
        Assert.Contains(answer.Field, AccountingJournalReversalDecisionEligibilityV1.ExcludedActorCodes);
        if (expected is not null) Assert.Equal(expected, answer.Field);
        Assert.Null(answer.Resource);
    }

    private static async Task AssertAmountReviewAsync(Book book, Guid eventId)
    {
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.WaitingReview, (await book.RejectionRowAsync(eventId)).Status);
        Assert.Equal(0, await book.ProposalCountAsync());
        var view = (await book.ListRejectionsAsync()).Single(x => x.EventId == eventId);
        Assert.Equal(("WaitingReview", AccountingStore.PartyAmountReviewReason), (view.Status, view.ReviewReason));
    }

    private sealed partial class Book
    {
        /// <summary>A person-prepared normal draft of a bank receipt (bank debit, party credit), posted when a journal id is given.</summary>
        public async Task SeedBankReceiptDraftAsync(Guid receiptId, Guid? postedJournalId, decimal amount)
        {
            await using var scope = Open(Maker);
            var id = postedJournalId ?? Guid.NewGuid();
            scope.Db.NormalJournalDrafts.Add(new NormalJournalDraftRow
            {
                Id = id, CompanyId = Company, SourceId = receiptId, Version = 1, PreparedByUserId = BankReceiptPreparer, PreparedAtUtc = Now,
                Status = (int)(postedJournalId is null ? NormalJournalDraftStatusV1.Draft : NormalJournalDraftStatusV1.Approved),
                ApprovedByUserId = postedJournalId is null ? null : Checker, ApprovedAtUtc = postedJournalId is null ? null : Now,
                PeriodId = postedJournalId is null ? null : September, PostedJournalId = postedJournalId,
                Consumer = "SENTETIK", MessageId = "SENTETIK-" + id.ToString("N"), PostingPurpose = "finance.bank-receipt",
                PostingRuleVersion = "1", ContentHash = "SENTETIK", AccountPlanSourceVersion = "1", AccountPlanSourceSha256 = "SENTETIK",
                CurrencyId = PartyTry, TransactionDate = new DateOnly(2026, 9, 10), AccountingDate = new DateOnly(2026, 9, 10),
                RecordedAtUtc = Now, CreatedAtUtc = Now, UpdatedAtUtc = Now,
            });
            scope.Db.NormalJournalDraftLines.AddRange(
                new NormalJournalDraftLineRow { CompanyId = Company, DraftId = id, LineNumber = 1, MappingKey = "bank-receipt.bank",
                    Side = (int)PostingSide.Debit, AccountId = Guid.NewGuid(), Amount = amount },
                new NormalJournalDraftLineRow { CompanyId = Company, DraftId = id, LineNumber = 2, MappingKey = "bank-receipt.party",
                    Side = (int)PostingSide.Credit, AccountId = Guid.NewGuid(), Amount = amount });
            await scope.Db.SaveChangesAsync();
        }
    }
}
