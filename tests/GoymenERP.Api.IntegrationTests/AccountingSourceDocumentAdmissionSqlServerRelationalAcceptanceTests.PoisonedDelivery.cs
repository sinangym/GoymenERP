using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// AG-064, the Accounting half: a store fault uses up the attempts of one return event. Nothing of it is stored, and repairing the
    /// store alone delivers nothing. The same stored event handed to its consumer again makes one draft, and a further time none.
    /// The hand-over stands in for the requeue command and its dispatcher step, which live in Work and are not in this tree.
    /// </summary>
    [SqlServerFact]
    public async Task A_poisoned_return_event_leaves_nothing_and_handing_it_over_again_after_the_repair_makes_one_draft()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            await scope.ServiceProvider.GetRequiredService<SalesDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<WorkDbContext>().Database.MigrateAsync();
        }

        await run.ConfigureMappingAsync(customerReturn: true);
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        await run.ExecuteAsync("ALTER TABLE accounting.SourceDocumentVoucherDraftLines WITH NOCHECK ADD CONSTRAINT CK_SENTETIK_Fault CHECK (1 = 0)");
        await PublishSalesAsync(run, 1, AccountingSalesReturnInvoiceFinalizedInboxV1.EventType, CustomerReturnPayload(CompanyA, 1, 100m, 20m));
        var dispatcher = SalesDispatcher(run);

        var poisoned = 0;
        for (var round = 0; round < 10 && poisoned == 0; round++)
        {
            poisoned = (await dispatcher.RunOnceAsync(default)).Poisoned;
            await Task.Delay(50);
        }

        Assert.Equal(1, poisoned);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM work.OutboxDeliveries WHERE Status = 3"));
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyA));

        await run.ExecuteAsync("ALTER TABLE accounting.SourceDocumentVoucherDraftLines DROP CONSTRAINT CK_SENTETIK_Fault");
        var repaired = await dispatcher.RunOnceAsync(default);
        Assert.Equal((0, 0, 0), (repaired.Delivered, repaired.Retrying, repaired.Poisoned));
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyA));

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await HandOverPoisonedAsync(run);
            Assert.Equal(new Counts(1, 1, 3, 1), await run.CountsAsync(CompanyA));
        }

        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyB));
    }

    private static async Task HandOverPoisonedAsync(Run run)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var stuck = await scope.ServiceProvider.GetRequiredService<WorkDbContext>().OutboxDeliveries.AsNoTracking().SingleAsync(row => row.Status == 3);
        var source = scope.ServiceProvider.GetServices<IOutboxSourceV1>().Single(item => item.SourceName == stuck.SourceName);
        var message = Assert.Single(await source.ReadAfterAsync(null, 10, CancellationToken.None), item => item.MessageId == stuck.MessageId);
        await scope.ServiceProvider.GetServices<IOutboxConsumerV1>().Single(item => item.ConsumerName == stuck.ConsumerName)
            .HandleAsync(message, CancellationToken.None);
    }
}
