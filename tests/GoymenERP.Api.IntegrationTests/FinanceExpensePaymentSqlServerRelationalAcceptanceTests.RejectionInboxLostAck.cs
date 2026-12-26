using System.Data.Common;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S9a/S9b lost acknowledgement on real SQL Server and the real host composition, for the three rejection events Finance
/// writes: the two counter events (virman, currency exchange with an approved book value) and, since FNS-D249, a rejected
/// expense payment's receivable event, which Accounting's employee expense consumer admits instead. The realistic failure is the one between two
/// databases' commits: the consumer's Accounting transaction (rejection row or admission row, proposal, audit) commits, and then the answer is
/// lost before the dispatcher records the delivery in <c>work.OutboxDeliveries</c>. It is produced with an EF
/// <see cref="DbTransactionInterceptor"/> on the host's <see cref="AccountingDbContext"/> that throws right after the commit
/// of a save that added a rejection row or the receivable's admission row (once per event): the dispatcher's own code then sees a consumer failure and records
/// the delivery as <c>Failing</c>, holding its cursor, exactly as if the process had lost the answer. No delivery row is
/// edited by the test. The retry after the backoff redelivers the same event; the inbox replays it (same event id, same
/// hash) and adds no second rejection row, admission row, voucher draft, proposal, audit record or journal. SENTETIK.
/// </summary>
public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    /// <summary>Accounting's consumer of the employee expense events (its contract name) and the receivable's document kind.</summary>
    private const string EmployeeExpenseConsumer = "accounting.employee-expense-journal";
    private const string RejectedExpenseReceivableKind = "rejected-expense-receivable";

    [SqlServerFact]
    public async Task Rejection_events_whose_delivery_answer_is_lost_after_the_accounting_commit_are_redelivered_without_a_second_row_proposal_or_journal()
    {
        var lost = new InboxAnswerLostAfterCommit();
        await using var run = await Run.StartAsync(services => services.AddScoped(provider => new AccountingDbContext(
            new DbContextOptionsBuilder<AccountingDbContext>(provider.GetRequiredService<DbContextOptions<AccountingDbContext>>())
                .AddInterceptors(lost.Saving, lost.Committed).Options, provider.GetRequiredService<ICompanyContext>())));
        // The expense payment's record-first clock and the transfers' rejection clock both decide on RecordFirstRejectionDay
        // (December 2026): one open month serves all three originals.
        var (period, day) = await InboxOpenBusinessMonthAsync(run);

        // Expense payment: recorded by one person and rejected by another (the real record-first service).
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK lost ack bank");
        await run.FundBankAsync(bank, "2000");
        ExpensePaymentView payment;
        await using (var maker = run.OpenRecordFirst(CompanyA, DispatchPreparer.ToString("D"), RecordFirstRecordedAt))
        {
            var saved = await maker.Payments.DraftSaveAsync(maker.Context, Key("lost-ack-d"), Draft(bank), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
            await using var recorder = run.OpenRecordFirst(CompanyA, DispatchRecorder.ToString("D"), RecordFirstRecordedAt);
            var answer = await recorder.Payments.RecordAsync(recorder.Context, Key("lost-ack-r"),
                new RecordExpensePaymentRequest(saved.Resource!.Id, saved.Resource.Version, PaymentConfirmed: true), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, answer.Outcome);
            payment = answer.Resource!;
        }
        var virman = await InboxRecordedVirmanAsync(run, "lost-ack-virman", bank);
        var (exchange, bookValue) = await InboxRecordedExchangeAsync(run, "lost-ack-exchange");
        await InboxPostOriginalAsync(run, payment.Id, period, day);
        await InboxPostOriginalAsync(run, virman.Id, period, day);
        await InboxPostOriginalAsync(run, bookValue, period, day);

        await using (var checker = run.OpenRecordFirst(CompanyA, DispatchRejecter.ToString("D"), RecordFirstDecidedAt))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Payments.RejectRecordedAsync(checker.Context, Key("lost-ack-x"),
                new RejectRecordedExpensePaymentRequest(payment.Id, payment.Version, "SENTETIK yanlis kasa"), CancellationToken.None)).Outcome);
        await InboxRejectTransferAsync(run, virman, "lost-ack-virman-reject");
        await InboxRejectTransferAsync(run, exchange, "lost-ack-exchange-reject");
        // FNS-D249: the rejected expense payment writes its receivable event, never the earlier counter event.
        var receivable = await InboxCounterEventAsync(run, payment.Id, FinanceFinancialMovementEventsV1.ExpensePaymentRejectedToReceivable);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType=@t",
            ("@t", FinanceFinancialMovementEventsV1.ExpensePaymentRejectionReversed)));
        Guid[] counters =
        [
            await InboxCounterEventAsync(run, virman.Id, FinanceFinancialMovementEventsV1.CashTransferRejectionReversed),
            await InboxCounterEventAsync(run, exchange.Id, FinanceFinancialMovementEventsV1.CashExchangeRejectionReversed),
        ];
        Guid[] rejections = [receivable, .. counters];
        Assert.Equal(0, lost.Fired);

        // First cycle: the first rejection event is handled, its Accounting save commits, the answer is lost. The dispatcher
        // records a failing delivery and holds the source there; nothing of the later events is handled yet.
        var dispatcher = InboxDispatcher(run);
        await dispatcher.RunOnceAsync(default);
        Assert.Equal(1, lost.Fired);
        var first = await run.ScalarAsync<Guid>(
            "SELECT MessageId FROM work.OutboxDeliveries WHERE CompanyId=@c AND ConsumerName IN (@n, @m) AND Status=@s AND AttemptCount=1 AND LastErrorCode=N'consumer_exception'",
            ("@c", CompanyA), ("@n", AccountingFinanceRejectionReversalInboxV1.ConsumerName), ("@m", EmployeeExpenseConsumer),
            ("@s", (int)WorkOutboxDeliveryStatus.Failing));
        Assert.Contains(first, rejections);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM work.OutboxDeliveries WHERE CompanyId=@c AND ConsumerName IN (@n, @m)",
            ("@c", CompanyA), ("@n", AccountingFinanceRejectionReversalInboxV1.ConsumerName), ("@m", EmployeeExpenseConsumer)));
        // Exactly the first event's own receipt is durable: the receivable's admission row, or a counter event's rejection row.
        Assert.Equal(first == receivable ? 1 : 0, await AdmissionsAsync());
        Assert.Equal(first == receivable ? 0 : 1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e", ("@c", CompanyA), ("@e", first)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId<>@e AND (ParentEventId IS NULL OR ParentEventId<>@e)",
            ("@c", CompanyA), ("@e", first)));

        // Later cycles after the backoff: every event is redelivered once after its lost answer, then acknowledged.
        for (var cycle = 0; cycle < 30 && await AllAcknowledgedAsync() < rejections.Length; cycle++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500));
            await dispatcher.RunOnceAsync(default);
        }
        Assert.Equal(rejections.Length, await AllAcknowledgedAsync());
        Assert.Equal(rejections.Length, lost.Fired);
        await AssertOnce(receivableAttempts: 2);

        // Neither another cycle nor a direct redelivery of each persisted event changes anything.
        await dispatcher.RunOnceAsync(default);
        foreach (var counter in counters)
            await InboxRedeliverAsync(run, counter);
        await RedeliverReceivableAsync();
        Assert.Equal(rejections.Length, lost.Fired);
        await AssertOnce(receivableAttempts: 3);

        // Each event was handled twice (the lost answer and the retry) and acknowledged once, on the retry.
        Task<int> AcknowledgedAsync(string consumer) => run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM work.OutboxDeliveries WHERE CompanyId=@c AND ConsumerName=@n AND Status=@s AND AttemptCount=2",
            ("@c", CompanyA), ("@n", consumer), ("@s", (int)WorkOutboxDeliveryStatus.Delivered));

        async Task<int> AllAcknowledgedAsync() => await AcknowledgedAsync(AccountingFinanceRejectionReversalInboxV1.ConsumerName)
            + await AcknowledgedAsync(EmployeeExpenseConsumer);

        Task<int> AdmissionsAsync() => run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND DocumentKind=@k AND InvoiceId=@p",
            ("@c", CompanyA), ("@k", RejectedExpenseReceivableKind), ("@p", payment.Id));

        async Task RedeliverReceivableAsync()
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var source = Assert.Single(scope.ServiceProvider.GetServices<IOutboxSourceV1>(),
                item => item.SourceName == AccountingFinanceRejectionReversalInboxV1.SourceName);
            var envelope = Assert.Single(await source.ReadAfterAsync(null, 50, default), item => item.MessageId == receivable);
            await Assert.Single(scope.ServiceProvider.GetServices<IOutboxConsumerV1>(),
                item => item.ConsumerName == EmployeeExpenseConsumer).HandleAsync(envelope, default);
        }

        async Task AssertOnce(int receivableAttempts)
        {
            foreach (var (consumer, count) in new[]
                { (AccountingFinanceRejectionReversalInboxV1.ConsumerName, counters.Length), (EmployeeExpenseConsumer, 1) })
            {
                Assert.Equal(count, await AcknowledgedAsync(consumer));
                Assert.Equal(count, await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM work.OutboxDeliveries WHERE CompanyId=@c AND ConsumerName=@n", ("@c", CompanyA), ("@n", consumer)));
            }

            // The receivable: this suite's synthetic currency is not TL and Finance states its TL side as Missing, so Accounting waits
            // (it never estimates a rate) in ONE admission row; every offer of the same event
            // is one more attempt on that row, with its own audit record. No voucher draft is opened, and the rejection consumer
            // never sees this payment.
            Assert.Equal(1, await AdmissionsAsync());
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE DocumentKind=@k",
                ("@k", RejectedExpenseReceivableKind)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind=@k",
                ("@k", RejectedExpenseReceivableKind)));
            Assert.Equal($"waiting:1 reason:finance_tl_pending draft:- attempts:{receivableAttempts}", await run.ScalarAsync<string>(
                "SELECT CONCAT('waiting:', Status, ' reason:', ReasonCode, ' draft:', ISNULL(CONVERT(varchar(36), VoucherDraftId), '-'), "
                + "' attempts:', AttemptCount) FROM accounting.SourceDocumentAdmissions WHERE DocumentKind=@k", ("@k", RejectedExpenseReceivableKind)));
            Assert.Equal(receivableAttempts, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM audit.AuditEvents a JOIN accounting.SourceDocumentAdmissions s ON s.CompanyId=a.CompanyId "
                + "AND a.EntityId=CONVERT(nvarchar(36), s.SourceDocumentId) WHERE s.DocumentKind=@k AND a.EventType LIKE N'accounting.source-document-admission.%'",
                ("@k", RejectedExpenseReceivableKind)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE EventId=@e OR SourceId=@p",
                ("@e", receivable), ("@p", payment.Id)));
            // Virman: one proposed row; the exchange: its own row without an original and its book value's proposed row.
            Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals"));
            Assert.Equal(2, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE Status=@s AND ProposalId IS NOT NULL",
                ("@s", (int)AccountingFinanceRejectionReversalStatusV1.Proposed)));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE EventId=@e AND Status=@s AND ProposalId IS NULL",
                ("@e", counters[1]), ("@s", (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal)));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE EventId=@e AND Status=@s",
                ("@e", counters[0]), ("@s", (int)AccountingFinanceRejectionReversalStatusV1.Proposed)));
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE Status=1"));
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"));
            Assert.Equal(3, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId=@c AND EventType=N'accounting.finance-rejection-reversal.received.v1'",
                ("@c", CompanyA)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE Kind=2"));
        }
    }

    /// <summary>
    /// After the commit of each Accounting save that added a rejection row or a receivable's admission row (a first receipt, never a replay), throws
    /// once, so the receipt is durable and the dispatcher never hears the answer.
    /// </summary>
    private sealed class InboxAnswerLostAfterCommit
    {
        public const string Message = "SENTETIK inbox answer lost after the Accounting commit";
        private int seen;
        public int Fired;
        public SavingObserver Saving { get; }
        public CommitObserver Committed { get; }

        public InboxAnswerLostAfterCommit() { Saving = new(this); Committed = new(this); }

        private void Observe(DbContext? context)
        {
            if (context is not null && context.ChangeTracker.Entries().Any(entry =>
                    entry.State == EntityState.Added && (entry.Entity.GetType().Name == "AccountingFinanceRejectionReversalRow"
                        || (entry.Entity.GetType().Name == "AccountingSourceDocumentAdmissionRow"
                            && Equals(entry.Property("DocumentKind").CurrentValue, RejectedExpenseReceivableKind)))))
                Volatile.Write(ref seen, 1);
        }

        private void AfterCommit()
        {
            if (Interlocked.CompareExchange(ref seen, 0, 1) != 1) return;
            Interlocked.Increment(ref Fired);
            throw new InvalidOperationException(Message);
        }

        public sealed class SavingObserver(InboxAnswerLostAfterCommit owner) : SaveChangesInterceptor
        {
            public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
            { owner.Observe(eventData.Context); return result; }

            public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
                InterceptionResult<int> result, CancellationToken cancellationToken = default)
            { owner.Observe(eventData.Context); return ValueTask.FromResult(result); }
        }

        public sealed class CommitObserver(InboxAnswerLostAfterCommit owner) : DbTransactionInterceptor
        {
            public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => owner.AfterCommit();

            public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
                CancellationToken cancellationToken = default)
            { owner.AfterCommit(); return Task.CompletedTask; }
        }
    }
}
