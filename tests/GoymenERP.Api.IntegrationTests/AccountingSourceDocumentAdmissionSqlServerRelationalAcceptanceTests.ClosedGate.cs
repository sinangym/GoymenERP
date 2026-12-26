using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Contracts;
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

    /// <summary>
    /// The four invoice kinds while Mikro makes their official voucher: the return event waits behind the closed switch, arrives once when
    /// it opens, and is handed over twice more as a requeue would; the other three are offered three times each. One waiting document per
    /// invoice, no draft and no journal: a retry never makes a second voucher beside Mikro's.
    /// </summary>
    [SqlServerFact]
    public async Task A_document_Mikro_owns_gets_no_voucher_after_the_switch_was_closed_and_its_event_is_handed_over_again()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            await scope.ServiceProvider.GetRequiredService<SalesDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<WorkDbContext>().Database.MigrateAsync();
        }

        await run.ConfigureMappingAsync(customerReturn: true);
        string[] kinds = [AccountingSourceDocumentKindsV1.SalesInvoice, AccountingSourceDocumentKindsV1.PurchaseInvoice,
            AccountingSourceDocumentKindsV1.SalesReturnInvoice, AccountingSourceDocumentKindsV1.SupplierReturnInvoice];
        foreach (var kind in kinds) run.Owners.Kinds[kind] = AccountingVoucherOwnerV1.Mikro;
        var gate = run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue;
        var dispatcher = SalesDispatcher(run);
        await PublishSalesAsync(run, 1, AccountingSalesReturnInvoiceFinalizedInboxV1.EventType, CustomerReturnPayload(CompanyA, 1, 100m, 20m));

        gate.InboxAdmissionEnabled = false;
        Assert.Equal(0, (await dispatcher.RunOnceAsync(default)).Delivered);
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyA));
        gate.InboxAdmissionEnabled = true;
        await Task.Delay(50);
        Assert.Equal(1, (await dispatcher.RunOnceAsync(default)).Delivered);

        var sales = Request(CompanyA);
        var purchase = FiscalSqlPurchase();
        purchase = purchase with { SourceDocumentId = Guid.Parse("e0420000-0000-4000-8000-0000000000d1") };
        var supplier = Guid.Parse("e0420000-0000-4000-8000-0000000000d2");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0) await HandOverDeliveredAsync(run);
            Assert.True((await run.AdmitAsync(CompanyA, sales)).Parked);
            Assert.True((await run.AdmitAsync(CompanyA, purchase)).Parked);
            await WithAdmissionAsync(run, loseAnswer: false, (admission, company) => new AccountingSupplierReturnInvoiceFinalizedInboxConsumerV1(admission, company).HandleAsync(
                new(AccountingSupplierReturnInvoiceFinalizedInboxV1.SourceName, supplier, CompanyA, AccountingSupplierReturnInvoiceFinalizedInboxV1.EventType, 1, $$"""
                    {"returnInvoiceId":"{{supplier}}","version":1,"companyId":"{{CompanyA}}","partyId":"{{supplier}}",
                    "currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a","net":100,"vat":20,"withholding":0,"payable":120,"officialDocumentNo":"SENTETIK-IADE-1",
                    "officialDocumentDate":"2026-11-08","finalizedBy":"a7800000-0000-4000-8000-0000000000aa",
                    "lines":[{"lineNo":1,"itemType":"RawMaterial","linePurpose":"Stock","vatPercent":20,"net":100,"vat":20,"withholding":0}]}
                    """, DateTimeOffset.UnixEpoch, "SENTETIK-return", null), CancellationToken.None));
        }

        foreach (var kind in kinds)
        {
            Assert.Equal((kind, 1, 1), (kind, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE DocumentKind = @k", ("@k", kind)),
                await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE DocumentKind = @k AND Status = 1 "
                    + "AND ReasonCode = N'voucher_owner_mikro'", ("@k", kind))));
        }

        Assert.Equal((0, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals")));
    }

    /// <summary>The delivered event once more at its own consumer, as the dispatcher does after a requeue.</summary>
    private static async Task HandOverDeliveredAsync(Run run)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var done = await scope.ServiceProvider.GetRequiredService<WorkDbContext>().OutboxDeliveries.AsNoTracking().SingleAsync();
        var source = scope.ServiceProvider.GetServices<IOutboxSourceV1>().Single(item => item.SourceName == done.SourceName);
        var message = Assert.Single(await source.ReadAfterAsync(null, 10, CancellationToken.None), item => item.MessageId == done.MessageId);
        await scope.ServiceProvider.GetServices<IOutboxConsumerV1>().Single(item => item.ConsumerName == done.ConsumerName)
            .HandleAsync(message, CancellationToken.None);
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
