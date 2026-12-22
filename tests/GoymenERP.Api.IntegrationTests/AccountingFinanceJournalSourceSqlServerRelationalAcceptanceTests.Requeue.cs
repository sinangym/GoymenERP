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
}
