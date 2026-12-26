using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S9p part 2 on real SQL Server: <c>finance.party-receipt.reversed.v1</c>. A bank receipt's original is the person-prepared
/// normal draft of the receipt (Bank 1,000 / Party 1,000); a cash receipt's original is the admission's source voucher. A
/// reversal becomes one proposal and one net-zero reversal journal, or a visible waiting row, never nothing; a reversal of
/// another amount or currency waits for review with no proposal. The admission's pending row of a bank receipt reversal is
/// the admission's own real row (C, eeb8b7cd). SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid BankReceiptRecorder = Guid.Parse("a7900000-0000-4000-8000-0000000000b4");
    private static readonly Guid BankReceiptPreparer = Guid.Parse("a7900000-0000-4000-8000-0000000000ac");
    // Settings' real TRY id (= VoucherTurkishLira); a const because it is a default argument below.
    private const string Try = "9e60dcf0-f4bd-5bca-b464-f9a2db98e31a";

    [SqlServerFact]
    public async Task Party_bank_receipt_reversal_stays_closed_while_its_finance_recorder_is_unknown_and_once_finance_names_it_refuses_reverser_recorder_and_preparer_at_every_step()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        var receipt = Guid.NewGuid();
        var draft = await PrepareBankReceiptDraftAsync(run, receipt, 1000m);
        var journal = await ApproveBankReceiptDraftAsync(run, draft);
        // The 1,000 TL receipt stands in the ledger: Bank 1,000 / Party 1,000.
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j AND (Debit=1000 OR Credit=1000)",
            ("@c", CompanyA), ("@j", journal)));
        var reversal = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var envelope = PartyReceiptReversal(eventId, "Bank", receipt, reversal, "1000.00");
        await HoldBankReceiptReversalAsAdmissionAsync(run, envelope);

        await DeliverPartyReversalAsync(run, envelope);
        await DeliverPartyReversalAsync(run, envelope);
        await DeliverPartyReversalAsync(run, PartyReceiptReversal(Guid.NewGuid(), "Bank", receipt, reversal, "1000.00"));

        // FNS-D237 (part 2b): no Accounting record carries the Finance recorder of a bank receipt, so the row waits visibly,
        // nothing is proposed and the accountant's proposal is refused as well (never released silently).
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND SourceKind=N'party-bank-receipt' " +
            "AND SourceId=@o AND ReversalSourceId=@r AND Status=4 AND ProposalId IS NULL AND RejectedBy=@x AND OriginalRecordedBy IS NULL " +
            "AND OriginalPreparedBy=@p AND ReversalAmount=1000 AND ReversalCurrencyId=@try",
            ("@c", CompanyA), ("@e", eventId), ("@o", receipt), ("@r", reversal), ("@x", PartyReverser), ("@p", BankReceiptPreparer),
            ("@try", Guid.Parse(Try))));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c", ("@c", CompanyA)));
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var listed = Assert.Single(await scope.ServiceProvider.GetRequiredService<IAccountingFinanceRejectionStoreV1>().ListFinanceRejectionsAsync(),
                x => x.EventId == eventId);
            Assert.Equal(("WaitingReview", AccountingStore.PartyRecorderUnknownReviewReason), (listed.Status, listed.ReviewReason));
        }
        var november = await VoucherPeriodIdAsync(run);
        var closed = await Assert.ThrowsAsync<AccountingStoreException>(() =>
            ProposeFinanceRejectionOnSql(run, CompanyA, eventId, journal, november, PartyReversalDay));
        Assert.Equal(AccountingFinanceRejectionCodesV1.OriginalUnavailable, closed.Code);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));

        // Once Finance names the recorder (optional reversesRecordedBy on the reversal event), a reversal of another posted receipt
        // proposes at once, and the reverser, the recorder and the draft's preparer are refused at the manager approval, the
        // manager rejection, the GM list and the GM decision; a fourth person approves and the GM decides.
        var closedReceipt = receipt;
        receipt = Guid.NewGuid();
        journal = await ApproveBankReceiptDraftAsync(run, await PrepareBankReceiptDraftAsync(run, receipt, 1000m));
        reversal = Guid.NewGuid();
        var plain = PartyReceiptReversal(Guid.NewGuid(), "Bank", receipt, reversal, "1000.00");
        envelope = plain with { PayloadJson = plain.PayloadJson.TrimEnd()[..^1] + $",\"reversesRecordedBy\":\"{BankReceiptRecorder}\"}}" };
        await HoldBankReceiptReversalAsAdmissionAsync(run, envelope);
        await DeliverPartyReversalAsync(run, envelope);
        var proposal = await run.ScalarAsync<Guid>(
            "SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=3 AND OriginalRecordedBy=@by " +
            "AND ReversesRecordedBy=@by AND OriginalPreparedBy=@p", ("@c", CompanyA), ("@e", envelope.EventId), ("@by", BankReceiptRecorder),
            ("@p", BankReceiptPreparer));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND SourceId=@o AND Status=4 AND ProposalId IS NULL",
            ("@c", CompanyA), ("@o", closedReceipt)));
        // S9p lockout: fixed role codes on both sides and on every refused decision (approve, reject, General Manager).
        var codes = new Dictionary<Guid, string>
        {
            [PartyReverser] = "excluded_actor:rejecter", [BankReceiptRecorder] = "excluded_actor:original_recorder",
            [BankReceiptPreparer] = "excluded_actor:original_preparer",
        };
        Guid[] excluded = [PartyReverser, BankReceiptRecorder, BankReceiptPreparer];
        foreach (var person in excluded)
        {
            Assert.Equal(codes[person], await ManagerSideExcludedAsAsync(run, proposal, person));
            AssertExcludedActor(codes[person], await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(
                () => DecideBankReversalAsync(run, proposal, person, BankStep.Approve)));
            AssertExcludedActor(codes[person], await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(
                () => DecideBankReversalAsync(run, proposal, person, BankStep.Reject)));
        }
        Assert.Null(await ManagerSideExcludedAsAsync(run, proposal, ReversalChecker));
        Assert.Equal(AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager,
            (await DecideBankReversalAsync(run, proposal, ReversalChecker, BankStep.Approve)).Status);
        codes[ReversalChecker] = "excluded_actor:first_approver";
        foreach (var person in excluded.Append(ReversalChecker))
        {
            Assert.Equal((false, codes[person]), await BankReversalDecisionAsync(run, person));
            AssertExcludedActor(codes[person], await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(
                () => DecideBankReversalAsync(run, proposal, person, BankStep.GeneralManager)));
        }
        Assert.Equal((true, (string?)null), await BankReversalDecisionAsync(run, OffsetGeneralManager));
        var reversed = await DecideBankReversalAsync(run, proposal, OffsetGeneralManager, BankStep.GeneralManager);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, reversed.Status);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j",
            ("@c", CompanyA), ("@j", journal)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM (SELECT AccountId FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId IN (@j,@r) " +
            "GROUP BY AccountId HAVING SUM(Debit-Credit)<>0) net", ("@c", CompanyA), ("@j", journal), ("@r", reversed.ReversalJournalId!.Value)));

        // The closing test on the admission's real pending row: it names the reversal (InvoiceId) and the original (RequestJson);
        // the read port answers with the same pair and the posted reversal journal, so the pending row can be shown closed.
        var pending = await run.ScalarAsync<Guid>(
            "SELECT CAST(JSON_VALUE(RequestJson, '$.finance.reversesSourceId') AS uniqueidentifier) FROM accounting.SourceDocumentAdmissions " +
            "WHERE CompanyId=@c AND DocumentKind=N'party-bank-receipt' AND InvoiceId=@r AND Status=1 AND ReasonCode=N'finance_reversal_pending' " +
            "AND VoucherDraftId IS NULL", ("@c", CompanyA), ("@r", reversal));
        var link = Assert.Single(await PartyLinksAsync(run, reversal));
        Assert.Equal((pending, AccountingFinanceRejectionReversalInboxV1.PartyBankReceiptKind, "Approved", reversed.ReversalJournalId),
            (link.ReversesSourceId, link.SourceKind, link.ProposalStatus, link.ReversalJournalId));
        // A double delivery after the journal gives no second reversal.
        await DeliverPartyReversalAsync(run, envelope);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Party_bank_receipt_reversal_before_its_draft_is_approved_waits_visibly_leaves_the_draft_untouched_and_the_draft_approval_keeps_it_closed()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        var receipt = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var envelope = PartyReceiptReversal(eventId, "Bank", receipt, Guid.NewGuid(), "1000.00");

        // No original at all: a visible waiting row, never dropped.
        await DeliverPartyReversalAsync(run, envelope);
        Assert.Equal(("WaitingOriginal", (Guid?)null), await ListedPartyAsync(run, eventId));

        // A prepared, unposted draft of the receipt: still waiting, the draft untouched.
        var draft = await PrepareBankReceiptDraftAsync(run, receipt, 1000m);
        var rowVersion = await run.ScalarAsync<byte[]>("SELECT RowVersion FROM accounting.NormalJournalDrafts WHERE CompanyId=@c AND Id=@d",
            ("@c", CompanyA), ("@d", draft));
        await DeliverPartyReversalAsync(run, envelope);
        Assert.Equal(rowVersion, await run.ScalarAsync<byte[]>("SELECT RowVersion FROM accounting.NormalJournalDrafts WHERE CompanyId=@c AND Id=@d",
            ("@c", CompanyA), ("@d", draft)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE CompanyId=@c AND Id=@d AND Status=1 AND Version=1 AND PostedJournalId IS NULL",
            ("@c", CompanyA), ("@d", draft)));
        Assert.Equal(("WaitingOriginal", (Guid?)null), await ListedPartyAsync(run, eventId));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));

        // Another person approves the draft: in the same transaction the row learns the preparer, but the Finance recorder is
        // unknown (FNS-D237), so it waits for review with approval closed: no proposal, no journal.
        await ApproveBankReceiptDraftAsync(run, draft);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=4 AND ProposalId IS NULL " +
            "AND OriginalRecordedBy IS NULL AND OriginalPreparedBy=@p", ("@c", CompanyA), ("@e", eventId), ("@p", BankReceiptPreparer)));
        await DeliverPartyReversalAsync(run, envelope);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
        Assert.Equal("WaitingReview", (await ListedPartyAsync(run, eventId)).Status);
    }

    [SqlServerFact]
    public async Task Party_reversals_of_another_amount_or_currency_wait_for_review_with_no_proposal_or_journal_for_payment_cash_and_bank_receipts()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run);
        // A 1,000 payment reversed for 600 (partial).
        var (payment, _) = await PostedOriginalPaymentAsync(run);
        var fullPayment = PartyPaymentReversal(Guid.NewGuid(), payment, Guid.NewGuid());
        var partialPayment = fullPayment with { PayloadJson = fullPayment.PayloadJson.Replace("\"1000.00\"", "\"600.00\"", StringComparison.Ordinal) };
        // A 1,000 cash receipt reversed in another currency.
        var cash = Guid.NewGuid();
        await DeliverOriginalCashReceiptAsync(run, cash);
        var cashDraft = await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND InvoiceId=@o AND DocumentKind=N'party-cash-receipt' AND Status=1",
            ("@c", CompanyA), ("@o", cash));
        await ApproveVoucher(run, cashDraft, _ => Task.CompletedTask);
        var otherCurrency = PartyReceiptReversal(Guid.NewGuid(), "Cash", cash, Guid.NewGuid(), "1000.00", currency: "a7900000-0000-4000-8000-0000000000c5");
        // A 1,000 bank receipt reversed for 1,000.01.
        var bank = Guid.NewGuid();
        await ApproveBankReceiptDraftAsync(run, await PrepareBankReceiptDraftAsync(run, bank, 1000m));
        var larger = PartyReceiptReversal(Guid.NewGuid(), "Bank", bank, Guid.NewGuid(), "1000.01");

        foreach (var envelope in new[] { partialPayment, otherCurrency, larger })
        {
            await DeliverPartyReversalAsync(run, envelope);
            await DeliverPartyReversalAsync(run, envelope);
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=4 AND ProposalId IS NULL",
                ("@c", CompanyA), ("@e", envelope.EventId)));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var listed = await scope.ServiceProvider.GetRequiredService<IAccountingFinanceRejectionStoreV1>().ListFinanceRejectionsAsync();
            foreach (var envelope in new[] { partialPayment, otherCurrency, larger })
            {
                var row = Assert.Single(listed, x => x.EventId == envelope.EventId);
                Assert.Equal(("WaitingReview", AccountingStore.PartyAmountReviewReason), (row.Status, row.ReviewReason));
            }
        }
        // The accountant cannot turn the partial reversal into a full one either.
        var november = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.Periods WHERE CompanyId=@c AND StartsOn='2026-11-01'", ("@c", CompanyA));
        var refused = await Assert.ThrowsAsync<AccountingStoreException>(() =>
            ProposeFinanceRejectionOnSql(run, CompanyA, larger.EventId, null, november, PartyReversalDay));
        Assert.Equal(AccountingFinanceRejectionCodesV1.OriginalUnavailable, refused.Code);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Party_cash_receipt_reversals_queued_before_dispatch_reach_both_consumers_once_and_the_read_port_closes_the_real_pending_admission()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run);
        await using (var finance = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                         sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema)).Options, CompanyContextOf(CompanyA)))
            await finance.Database.MigrateAsync();
        var cash = Guid.NewGuid();
        await DeliverOriginalCashReceiptAsync(run, cash);
        var cashDraft = await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND InvoiceId=@o AND DocumentKind=N'party-cash-receipt' AND Status=1",
            ("@c", CompanyA), ("@o", cash));
        var journal = (await ApproveVoucher(run, cashDraft, _ => Task.CompletedTask)).JournalId!.Value;
        var reversal = Guid.NewGuid();
        var envelope = PartyReceiptReversal(Guid.NewGuid(), "Cash", cash, reversal, "1000.00");

        // The row commits, the answer is lost; then the event sits in Finance's outbox before any dispatch.
        await Assert.ThrowsAsync<TimeoutException>(() => DeliverPartyReversalAsync(run, envelope, loseAnswer: true));
        run.Factory.Services.GetRequiredService<IOptionsMonitor<GoymenERP.Api.AccountingRuntime.AccountingInvoiceJournalHostOptions>>()
            .CurrentValue.InboxAdmissionEnabled = true;
        await QueueFinanceOutboxAsync(run, envelope);
        var dispatcher = new WorkOutboxDispatcher(run.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkOutboxDispatcherOptions
            {
                // Manual test invocation only; no hosted service, no configuration or production activation.
                Enabled = false, BatchSize = 50, MaxAttempts = 3, InitialBackoff = TimeSpan.FromSeconds(1),
                MaxBackoff = TimeSpan.FromSeconds(4), PollInterval = TimeSpan.FromSeconds(1),
            }), TimeProvider.System, NullLogger<WorkOutboxDispatcher>.Instance);
        await dispatcher.RunOnceAsync(default);
        await dispatcher.RunOnceAsync(default);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM work.OutboxDeliveries WHERE CompanyId=@c AND ConsumerName=@n AND MessageId=@m AND Status=@s",
            ("@c", CompanyA), ("@n", AccountingFinanceRejectionReversalInboxV1.ConsumerName), ("@m", envelope.EventId),
            ("@s", (int)WorkOutboxDeliveryStatus.Delivered)));
        await DeliverPartyReversalAsync(run, PartyReceiptReversal(Guid.NewGuid(), "Cash", cash, reversal, "1000.00"));

        var proposal = await run.ScalarAsync<Guid>(
            "SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND SourceKind=N'party-cash-receipt' AND SourceId=@o " +
            "AND ReversalSourceId=@r AND Status=3 AND OriginalRecordedBy=@by", ("@c", CompanyA), ("@o", cash), ("@r", reversal),
            ("@by", PartyOriginalRecorder));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c", ("@c", CompanyA)));
        var reversed = await ApproveSourceReversal(run, proposal, ReversalChecker);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j",
            ("@c", CompanyA), ("@j", journal)));

        // The admission's real pending row of the reversal (no draft) names the same pair the read port answers with.
        var pending = await run.ScalarAsync<Guid>(
            "SELECT CAST(JSON_VALUE(RequestJson, '$.finance.reversesSourceId') AS uniqueidentifier) FROM accounting.SourceDocumentAdmissions " +
            "WHERE CompanyId=@c AND DocumentKind=N'party-cash-receipt' AND InvoiceId=@r AND Status=1 AND ReasonCode=N'finance_reversal_pending' " +
            "AND VoucherDraftId IS NULL", ("@c", CompanyA), ("@r", reversal));
        var link = Assert.Single(await PartyLinksAsync(run, reversal));
        Assert.Equal(cash, pending);
        Assert.Equal((pending, "Approved", reversed.ReversalJournalId), (link.ReversesSourceId, link.ProposalStatus, link.ReversalJournalId));
        await dispatcher.RunOnceAsync(default);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
    }

    /// <summary>The admission's original cash receipt (1,000 into the movement cash account) as a draft voucher.</summary>
    private static Task DeliverOriginalCashReceiptAsync(Run run, Guid receipt) =>
        WithAdmissionAsync(run, loseAnswer: false, (admission, company) => new AccountingFinancePartyMovementInboxConsumerV1(admission, company).HandleAsync(
            PartyReceiptEvent(Guid.NewGuid(), AccountingFinancePartyMovementEventV1.ReceiptRecorded, "Cash", receipt, null, "1000.00", Try,
                new DateOnly(2026, 11, 8), PartyOriginalRecorder), CancellationToken.None));

    private static WorkInboxEventV1 PartyReceiptReversal(Guid eventId, string treasury, Guid original, Guid reversal, string amount,
        string currency = Try) =>
        PartyReceiptEvent(eventId, AccountingFinancePartyMovementEventV1.ReceiptReversed, treasury, reversal, original, amount, currency,
            PartyReversalDay, PartyReverser);

    /// <summary>A party receipt event exactly as the shared reader reads it (Finance's published V1 keys).</summary>
    private static WorkInboxEventV1 PartyReceiptEvent(Guid eventId, string eventType, string treasury, Guid sourceId, Guid? reverses,
        string amount, string currency, DateOnly day, Guid recordedBy)
    {
        var tl = currency == Try ? $$"""{"state":"NotApplicable","amount":"{{amount}}"}""" : """{"state":"Pending","amount":null}""";
        var json = $$"""
            {"eventId":"{{eventId}}","companyId":"{{CompanyA}}","sourceKind":"receipt","sourceId":"{{sourceId}}","sourceVersion":"1",
            "partyId":"a7800000-0000-4000-8000-000000000003","companyAccountId":"a7800000-0000-4000-8000-000000000004",
            "treasury":{"kind":"{{treasury}}","accountId":"{{(treasury == "Cash" ? MovementCash : MovementBank)}}"},"money":{"amount":"{{amount}}","currencyId":"{{currency}}"},
            "tlEquivalent":{{tl}},"economicDay":"{{day:yyyy-MM-dd}}","recordedAtUtc":"{{day:yyyy-MM-dd}}T09:00:00+00:00",
            "recordedBy":"{{recordedBy}}","profile":{"profileId":"SENTETIK-profile","version":"4"},
            "reversesSourceId":{{(reverses is { } id ? $"\"{id}\"" : "null")}},"reversesSourceVersion":{{(reverses is null ? "null" : "\"1\"")}}}
            """;
        return new(AccountingFinancePartyMovementEventV1.SourceName, eventId, CompanyA, eventType, 1, json,
            new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero), "SENTETIK-party-receipt", null);
    }

    /// <summary>
    /// A person-prepared normal draft of a bank receipt through the store's own create path (synthetic approved mirror and rule):
    /// Bank debit / Party credit, in TRY, on the receipt day, prepared by <see cref="BankReceiptPreparer"/>. Its id is its journal.
    /// </summary>
    private static async Task<Guid> PrepareBankReceiptDraftAsync(Run run, Guid receipt, decimal amount)
    {
        const string purpose = "finance.bank-receipt";
        var (bankAccount, partyAccount) = (new AccountRef(CompanyA, Expense770), new AccountRef(CompanyA, Receivable120));
        var approvedAt = new DateTimeOffset(2026, 1, 2, 9, 0, 0, TimeSpan.Zero);
        var mirror = new AccountPlanMirrorV1(CompanyA, "SENTETIK-plan-v1", new string('a', 64), VoucherChecker, approvedAt,
            [new AccountPlanMirrorRowV1(bankAccount, "102", "SENTETIK banka"), new AccountPlanMirrorRowV1(partyAccount, "120", "SENTETIK cari")]);
        var rule = new NormalJournalPostingRuleV1(mirror, purpose, "SENTETIK-rule-1", VoucherChecker, approvedAt,
            [new NormalJournalMappingV1("bank-receipt.bank", PostingSide.Debit, bankAccount),
             new NormalJournalMappingV1("bank-receipt.party", PostingSide.Credit, partyAccount)]);
        var id = Guid.NewGuid();
        var day = new DateOnly(2026, 11, 8);
        var request = new PostingRequest("SENTETIK-bank-receipt-draft", "SENTETIK-draft-" + id.ToString("N"), id,
            new SourceReference(CompanyA, receipt, purpose), "SENTETIK-rule-1", Guid.Parse(Try),
            new PostingDates(day, day, null, new DateTimeOffset(day.ToDateTime(new TimeOnly(6, 0)), TimeSpan.Zero)),
            [
                new ProposedLine("bank-receipt.bank", bankAccount, PostingSide.Debit, amount),
                new ProposedLine("bank-receipt.party", partyAccount, PostingSide.Credit, amount),
            ]);
        var draft = NormalJournalDraftV1.Prepare(JournalKind.Original, request, 1, BankReceiptPreparer, mirror, rule).Draft!;
        await using var scope = run.Factory.Services.CreateAsyncScope();
        await ReversalPosting(scope.ServiceProvider).CreateNormalDraftAsync(draft, _ => Task.CompletedTask,
            VoucherMetadata(BankReceiptPreparer) with { PermissionCode = NormalJournalPermissionNamesV1.DraftCreate });
        return id;
    }

    /// <summary>Another person (the voucher checker) approves and posts the receipt's draft in November: its journal id.</summary>
    private static async Task<Guid> ApproveBankReceiptDraftAsync(Run run, Guid draft)
    {
        var november = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.Periods WHERE CompanyId=@c AND StartsOn='2026-11-01'", ("@c", CompanyA));
        await using var scope = run.Factory.Services.CreateAsyncScope();
        // S26c: the receipt's TRY draft is far below the synthetic journal limit, so the manager alone posts it (FNS-D136).
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var posting = new AccountingStore(scope.ServiceProvider.GetRequiredService<AccountingDbContext>(), company,
            scope.ServiceProvider.GetRequiredService<GoymenERP.Modules.Audit.Application.Contracts.IAuditEventCollector>(), TimeProvider.System,
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)),
            generalManagerLimits: SyntheticJournalGeneralManagerLimit.Limits(), generalManagerCurrencies: new PartyTlCurrencies());
        var posted = await posting.ApproveAndPostNormalDraftAsync(draft, 1, november, VoucherChecker,
            _ => Task.CompletedTask, VoucherMetadata(VoucherChecker));
        Assert.Equal((NormalJournalDraftStatusV1.Approved, (Guid?)draft), (posted.Status, posted.PostedJournalId));
        return draft;
    }

    /// <summary>
    /// The admission's real pending row of a bank receipt reversal: document kind <c>party-bank-receipt</c>, <c>InvoiceId</c> = the
    /// reversal movement, the original only in the frozen request (<c>finance.reversesSourceId</c>), no draft.
    /// </summary>
    private static async Task HoldBankReceiptReversalAsAdmissionAsync(Run run, WorkInboxEventV1 envelope)
    {
        // C's own admission (eeb8b7cd) holds the bank receipt reversal: its real party-bank-receipt pending row, no draft.
        await WithAdmissionAsync(run, loseAnswer: false, (admission, company) =>
            new AccountingFinancePartyMovementInboxConsumerV1(admission, company).HandleAsync(envelope, CancellationToken.None));
        var reversal = Guid.Parse(System.Text.Json.JsonDocument.Parse(envelope.PayloadJson).RootElement.GetProperty("sourceId").GetString()!);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND DocumentKind=N'party-bank-receipt' AND InvoiceId=@r " +
            "AND Status=1 AND ReasonCode=N'finance_reversal_pending' AND VoucherDraftId IS NULL", ("@c", CompanyA), ("@r", reversal)));
    }

    /// <summary>
    /// The reversal approval with a currency reader that also names the TL currency id of Finance's events (the source voucher
    /// suite's reader names only its synthetic voucher currency; an unknown currency would send it to the General Manager).
    /// </summary>
    private static async Task<AccountingJournalReversalProposalV1> ApproveTlReversalAsync(Run run, Guid id, Guid actor)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var company = provider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var posting = new AccountingStore(provider.GetRequiredService<AccountingDbContext>(), company,
            provider.GetRequiredService<GoymenERP.Modules.Audit.Application.Contracts.IAuditEventCollector>(), TimeProvider.System,
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)),
            generalManagerLimits: new SyntheticGmLimit(9_999_999_999m), generalManagerCurrencies: new PartyTlCurrencies());
        return await posting.ApproveAndReverseAsync(id, 1, actor, _ => Task.CompletedTask,
            VoucherMetadata(actor) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Approve });
    }

    private enum BankStep { Approve, Reject, GeneralManager }

    /// <summary>One call on a store with no recorded GM limit (the GM step always opens) and TL known to its currency reader.</summary>
    private static async Task<T> WithBankReversalStoreAsync<T>(Run run, Func<AccountingStore, Task<T>> call)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var company = provider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        return await call(new AccountingStore(provider.GetRequiredService<AccountingDbContext>(), company,
            provider.GetRequiredService<GoymenERP.Modules.Audit.Application.Contracts.IAuditEventCollector>(), TimeProvider.System,
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)),
            generalManagerLimits: new SyntheticGmLimit(null), generalManagerCurrencies: new PartyTlCurrencies()));
    }

    private static Task<AccountingJournalReversalProposalV1> DecideBankReversalAsync(Run run, Guid id, Guid actor, BankStep step) =>
        WithBankReversalStoreAsync(run, store => step switch
        {
            BankStep.Approve => store.ApproveAndReverseAsync(id, 1, actor, _ => Task.CompletedTask,
                VoucherMetadata(actor) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Approve }),
            BankStep.Reject => store.RejectAsync(id, 1, "SENTETIK muhasebe muduru reddi", actor, _ => Task.CompletedTask,
                VoucherMetadata(actor) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Approve }),
            _ => store.ApproveAsGeneralManagerAsync(id, 2, actor, _ => Task.CompletedTask,
                VoucherMetadata(actor) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove }),
        });

    /// <summary>The General Manager list's answer for <paramref name="actor"/>: CanDecide and its fixed reason code.</summary>
    private static async Task<(bool CanDecide, string? Reason)> BankReversalDecisionAsync(Run run, Guid actor)
    {
        var item = Assert.Single((await WithBankReversalStoreAsync(run, store => store.ListAwaitingGeneralManagerAsync(actor))).Items);
        return (item.CanDecide, item.CannotDecideReason);
    }

    /// <summary>The manager side (the Onaylarım decision read): the caller's fixed excluded-actor code from the stored people.</summary>
    private static async Task<string?> ManagerSideExcludedAsAsync(Run run, Guid proposal, Guid actor)
    {
        var source = await WithBankReversalStoreAsync(run, store => store.ReadJournalReversalDecisionAsync(proposal, _ => Task.CompletedTask));
        return AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(actor, Assert.IsType<AccountingJournalReversalDecidersV1>(source!.FinanceDeciders));
    }

    /// <summary>The coded refusal of an excluded actor: the maker/checker code with the fixed role code as its field.</summary>
    private static void AssertExcludedActor(string expected, AccountingJournalReversalPolicyExceptionV1 refusal) =>
        Assert.Equal((AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, expected), (refusal.Code, refusal.Field));

    private static Task<Guid> VoucherPeriodIdAsync(Run run) => run.ScalarAsync<Guid>(
        "SELECT Id FROM accounting.Periods WHERE CompanyId=@c AND StartsOn='2026-11-01'", ("@c", CompanyA));

    private sealed class PartyTlCurrencies : GoymenERP.Modules.Settings.Application.Contracts.V1.ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<GoymenERP.Modules.Settings.Application.Contracts.V1.MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GoymenERP.Modules.Settings.Application.Contracts.V1.MoneyCurrencyCandidateV1>>(
                [new(Guid.Parse(Try), "TRY", "SENTETIK TL")]);
    }

    private static async Task<(string Status, Guid? ProposalId)> ListedPartyAsync(Run run, Guid eventId,
        string kind = AccountingFinanceRejectionReversalInboxV1.PartyBankReceiptKind)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var listed = Assert.Single(await scope.ServiceProvider.GetRequiredService<IAccountingFinanceRejectionStoreV1>().ListFinanceRejectionsAsync(),
            x => x.EventId == eventId);
        Assert.Equal(kind, listed.SourceKind);
        return (listed.Status, listed.ProposalId);
    }
}
