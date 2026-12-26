using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S9a end to end on real SQL Server and the real host composition: Finance's own rejection of a recorded virman writes
/// <c>finance.cash-transfer.rejection-reversed.v1</c> to the Finance outbox (a rejected expense payment no longer moves its money
/// back since FNS-D249; its receivable event is in the lost-answer fact); the Work dispatcher (invoked by the test only,
/// never enabled by configuration) reads it through the registered <see cref="FinanceCreditOutboxEventSourceV1"/> and hands it
/// to the registered <see cref="AccountingFinanceRejectionReversalInboxConsumerV1"/>, which opens exactly one reversal
/// proposal once the Accounting admission switch is open (while it is closed the source is held and nothing is used up). A second dispatch and a direct redelivery of the same event add nothing. The Accounting side's posted journal and
/// its posted Finance draft are seeded (synthetic accounts; the draft row the way the S9a SQL facts seed it). SENTETIK.
/// </summary>
public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    private static readonly Guid DispatchPreparer = Guid.Parse("ae9a0000-0000-4000-8000-000000000001");
    private static readonly Guid DispatchRecorder = Guid.Parse("ae9a0000-0000-4000-8000-000000000002");
    private static readonly Guid DispatchRejecter = Guid.Parse("ae9a0000-0000-4000-8000-000000000003");

    [SqlServerFact]
    public async Task Finance_rejection_event_waits_behind_a_closed_admission_switch_then_reaches_accounting_through_the_dispatcher_once_as_one_proposal()
    {
        await using var run = await Run.StartAsync();

        // Accounting: the open month of the rejection day and one posted journal for the virman. Finance: a virman recorded and
        // then rejected by another person (the real service and save).
        var (period, day) = await InboxOpenBusinessMonthAsync(run);
        var virman = await InboxRecordedVirmanAsync(run, "dispatch");
        var journal = await InboxPostOriginalAsync(run, virman.Id, period, day);
        await InboxRejectTransferAsync(run, virman, "dispatch-reject");
        var counter = await InboxCounterEventAsync(run, virman.Id, FinanceFinancialMovementEventsV1.CashTransferRejectionReversed);
        var reversalOn = await InboxReversalDayAsync(run, virman.Id);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals"));

        const int maxAttempts = 3;
        var backoff = TimeSpan.FromMilliseconds(1);
        var log = new HeldSourceLog();
        var dispatcher = new WorkOutboxDispatcher(run.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkOutboxDispatcherOptions
            {
                // Manual test invocation only; no hosted service, no configuration or production activation.
                Enabled = false, BatchSize = 50, MaxAttempts = maxAttempts, InitialBackoff = backoff,
                MaxBackoff = backoff, PollInterval = backoff,
            }), TimeProvider.System, log);

        // (a) The planned opening order is admission first, then the dispatcher. If the dispatcher runs while the Accounting
        // admission switch is closed, C's hold (bd11b706) does not read the Finance source at all, for more rounds than a delivery
        // has attempts: the rejection event is not processed, no attempt is counted, nothing is poisoned, the cursor stays, and
        // the dispatcher logs an error naming the held source and the switch.
        var gate = run.Factory.Services.GetRequiredService<IOptionsMonitor<GoymenERP.Api.AccountingRuntime.AccountingInvoiceJournalHostOptions>>()
            .CurrentValue;
        gate.InboxAdmissionEnabled = false;
        for (var round = 0; round < maxAttempts + 2; round++)
        {
            await Task.Delay(20);
            var closed = await dispatcher.RunOnceAsync(default);
            // Other (not held) sources may deliver their own events; nothing retries or is poisoned.
            Assert.Equal((0, 0), (closed.Retrying, closed.Poisoned));
        }
        Assert.Contains(log.Errors, error => error.Contains("'finance.outbox.v1' is held", StringComparison.Ordinal)
            && error.Contains("Accounting:InvoiceJournal:InboxAdmissionEnabled", StringComparison.Ordinal));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM work.OutboxDeliveries WHERE MessageId=@m", ("@m", counter)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM work.OutboxSourceCursors WHERE SourceName=N'finance.outbox.v1'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"));

        // (b) Admission opened: the same event reaches the rejection consumer exactly once, on its first attempt, as one proposal.
        gate.InboxAdmissionEnabled = true;
        await Task.Delay(50);
        var first = await dispatcher.RunOnceAsync(default);
        Assert.True(first.Delivered >= 1);
        Assert.Equal(0, first.Poisoned);

        await AssertOneProposal();
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM work.OutboxDeliveries WHERE CompanyId=@c AND ConsumerName=@n AND MessageId=@m AND Status=@s AND AttemptCount=1",
            ("@c", CompanyA), ("@n", AccountingFinanceRejectionReversalInboxV1.ConsumerName), ("@m", counter),
            ("@s", (int)WorkOutboxDeliveryStatus.Delivered)));

        // Dispatch again: the cursor has passed the event; nothing is delivered to the rejection consumer again.
        await dispatcher.RunOnceAsync(default);
        await AssertOneProposal();

        // Redeliver the same persisted event to the registered consumer: the inbox keeps one rejection and one proposal.
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var source = Assert.Single(scope.ServiceProvider.GetServices<IOutboxSourceV1>(),
                item => item.SourceName == AccountingFinanceRejectionReversalInboxV1.SourceName);
            var envelope = Assert.Single(await source.ReadAfterAsync(null, 50, default), item => item.MessageId == counter);
            var consumer = Assert.Single(scope.ServiceProvider.GetServices<IOutboxConsumerV1>(),
                item => item.ConsumerName == AccountingFinanceRejectionReversalInboxV1.ConsumerName);
            await consumer.HandleAsync(envelope, default);
        }

        await AssertOneProposal();
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM work.OutboxDeliveries WHERE CompanyId=@c AND ConsumerName=@n AND MessageId=@m",
            ("@c", CompanyA), ("@n", AccountingFinanceRejectionReversalInboxV1.ConsumerName), ("@m", counter)));

        async Task AssertOneProposal()
        {
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals"));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals f JOIN accounting.JournalReversalProposals p "
                + "ON p.CompanyId=f.CompanyId AND p.Id=f.ProposalId WHERE f.CompanyId=@c AND f.EventId=@e AND f.SourceKind=N'cash-transfer' "
                + "AND f.SourceId=@s AND f.Status=@proposed AND f.RejectedBy=@x AND f.RecordedBy=@r AND p.SourceJournalId=@j "
                + "AND p.Status=1 AND p.ProposedByUserId=@x AND p.AccountingDate=@d",
                ("@c", CompanyA), ("@e", counter), ("@s", virman.Id), ("@proposed", (int)AccountingFinanceRejectionReversalStatusV1.Proposed),
                ("@x", InboxRejecter), ("@r", InboxRecorder), ("@j", journal),
                ("@d", reversalOn.ToDateTime(TimeOnly.MinValue))));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE Kind=2"));
        }
    }

    /// <summary>Collects the dispatcher's errors: the visible trace of a source held behind the closed admission switch.</summary>
    private sealed class HeldSourceLog : Microsoft.Extensions.Logging.ILogger<WorkOutboxDispatcher>
    {
        public List<string> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= Microsoft.Extensions.Logging.LogLevel.Error) Errors.Add($"{formatter(state, exception)} {exception?.Message}");
        }
    }
}
