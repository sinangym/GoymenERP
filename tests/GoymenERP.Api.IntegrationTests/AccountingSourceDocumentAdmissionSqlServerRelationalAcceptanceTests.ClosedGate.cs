using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// AG-078: the dispatcher runs while the Accounting admission switch is closed, for more rounds than a delivery has attempts. Nothing
    /// is delivered, attempted or poisoned, the cursor stays and an error names the closed switch. Opening it delivers the waiting events
    /// in order and once; closing it again holds the next event behind the cursor already reached.
    /// </summary>
    [SqlServerFact]
    public async Task An_open_dispatcher_with_a_closed_admission_switch_uses_up_no_delivery_and_opening_it_delivers_in_order_once()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            await scope.ServiceProvider.GetRequiredService<SalesDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<WorkDbContext>().Database.MigrateAsync();
            Assert.Equal(["finance.outbox.v1", "purchasing", "sales"], scope.ServiceProvider.GetServices<IOutboxSourceV1>()
                .Where(source => source is AccountingAdmissionHeldOutboxSource).Select(source => source.SourceName).Order(StringComparer.Ordinal));
        }

        await run.ConfigureMappingAsync(customerReturn: true);
        for (var number = 1; number <= 3; number++)
        {
            await PublishSalesAsync(run, number, AccountingSalesReturnInvoiceFinalizedInboxV1.EventType, CustomerReturnPayload(CompanyA, number, 100m, 20m));
        }

        var gate = run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue;
        var log = new ErrorLog();
        const int maxAttempts = 2;
        var backoff = TimeSpan.FromMilliseconds(1);
        var dispatcher = new WorkOutboxDispatcher(run.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkOutboxDispatcherOptions
            {
                Enabled = false, BatchSize = 10, MaxAttempts = maxAttempts, InitialBackoff = backoff, MaxBackoff = backoff, PollInterval = backoff,
            }), TimeProvider.System, log);

        await RunClosedAsync();
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM work.OutboxDeliveries"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM work.OutboxSourceCursors WHERE SourceName = N'sales'"));
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyA));

        gate.InboxAdmissionEnabled = true;
        await Task.Delay(50);
        var opened = await dispatcher.RunOnceAsync(default);
        Assert.Equal((3, 0, 0), (opened.Delivered, opened.Retrying, opened.Poisoned));
        Assert.Equal(new Counts(3, 3, 9, 3), await run.CountsAsync(CompanyA));
        Assert.Equal("1,2,3", await run.ScalarAsync<string>("SELECT STRING_AGG(CONVERT(nvarchar(10), m.Sequence), N',') WITHIN GROUP "
            + "(ORDER BY d.FirstAttemptAtUtc, m.Sequence) FROM work.OutboxDeliveries d JOIN sales.OutboxMessages m ON m.Id = d.MessageId "
            + "WHERE d.Status = 1 AND d.AttemptCount = 1"));
        Assert.Equal(0, (await dispatcher.RunOnceAsync(default)).Delivered);

        gate.InboxAdmissionEnabled = false;
        var cursor = await CursorAsync();
        await PublishSalesAsync(run, 4, AccountingSalesReturnInvoiceFinalizedInboxV1.EventType, CustomerReturnPayload(CompanyA, 4, 100m, 20m));
        await RunClosedAsync();
        Assert.Equal(cursor, await CursorAsync());
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM work.OutboxDeliveries"));

        gate.InboxAdmissionEnabled = true;
        await Task.Delay(50);
        Assert.Equal(1, (await dispatcher.RunOnceAsync(default)).Delivered);
        Assert.Equal(new Counts(4, 4, 12, 4), await run.CountsAsync(CompanyA));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM work.OutboxDeliveries WHERE Status <> 1 OR AttemptCount <> 1"));

        async Task RunClosedAsync()
        {
            log.Errors.Clear();
            for (var round = 0; round < maxAttempts + 3; round++)
            {
                await Task.Delay(20);
                var closed = await dispatcher.RunOnceAsync(default);
                Assert.Equal((0, 0, 0), (closed.Delivered, closed.Retrying, closed.Poisoned));
            }

            Assert.Contains(log.Errors, error => error.Contains("'sales' is held", StringComparison.Ordinal)
                && error.Contains("Accounting:InvoiceJournal:InboxAdmissionEnabled", StringComparison.Ordinal));
        }

        Task<string> CursorAsync() => run.ScalarAsync<string>("SELECT Position FROM work.OutboxSourceCursors WHERE SourceName = N'sales'");
    }

    private sealed class ErrorLog : ILogger<WorkOutboxDispatcher>
    {
        public List<string> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
            {
                Errors.Add($"{formatter(state, exception)} {exception?.Message}");
            }
        }
    }
}
