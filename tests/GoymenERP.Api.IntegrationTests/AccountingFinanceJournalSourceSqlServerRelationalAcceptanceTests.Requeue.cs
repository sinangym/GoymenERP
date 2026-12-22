using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingFinanceJournalSourceSqlServerRelationalAcceptanceTests
{
    /// <summary>AG-064: Finance's recorded expense payment, handed over again by the requeue, stays one Accounting source of the same money.</summary>
    [SqlServerFact]
    public async Task A_requeued_finance_event_leaves_one_accounting_source_with_the_same_money_in_real_SQL()
    {
        await using var run = await Run.Start();
        var handled = await OutboxRequeueProof.PoisonAndRequeueAsync(run.ConnectionString, Envelope(Source()), FinanceJournalSourceInboxV1.ConsumerName,
            async (item, token) =>
            {
                await using var scope = run.Open(item.CompanyId);
                await new FinanceJournalSourceInboxConsumerV1(scope.Store).HandleAsync(item, token);
            });

        Assert.Equal(3, handled);
        Assert.Equal(1, await run.Count("accounting.FinanceJournalSources"));
        Assert.Equal("100.01", await run.Scalar<string>("SELECT AmountText FROM accounting.FinanceJournalSources"));
        Assert.Equal(1, await run.Scalar<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Accounting.FinanceJournalSource'"));
        Assert.Equal(0, await run.Count("accounting.Journals"));
    }

    /// <summary>
    /// AG-064, end to end: three Finance events wait while no consumer is registered, the authorized list says the dispatcher is stopped,
    /// the consumer is connected, the host restarts and each event leaves one Accounting source; another restart adds nothing.
    /// </summary>
    [SqlServerFact]
    public async Task Three_finance_events_wait_for_their_consumer_and_leave_three_accounting_sources_after_the_restart_in_real_SQL()
    {
        await using var run = await Run.Start();
        WorkInboxEventV1[] events = [Envelope(Source()), Envelope(Source()), Envelope(Source())];
        await OutboxRestartProof.StopConnectAndRestartTwiceAsync(run.ConnectionString, events, FinanceJournalSourceInboxV1.ConsumerName,
            async (item, token) =>
            {
                await using var scope = run.Open(item.CompanyId);
                await new FinanceJournalSourceInboxConsumerV1(scope.Store).HandleAsync(item, token);
            },
            () => run.Count("accounting.FinanceJournalSources"));

        Assert.Equal(3, await run.Scalar<int>("SELECT COUNT(DISTINCT SourceId) FROM accounting.FinanceJournalSources"));
        Assert.Equal(3, await run.Scalar<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Accounting.FinanceJournalSource'"));
    }
}
