using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D264 A2, part 1 (safe hold) on real SQL Server for the manufacturing cost difference event: the event delivered twice
/// into a closed-then-reopened period keeps one proposal; its approval writes no journal, no delivery receipt and no posting
/// exception, answers a 422 and leaves the proposal Prepared and listed; a later redelivery changes nothing. FNS-D265: before
/// any General Manager decision the approval is held first (accounting_cost_correction_general_manager_pending). SENTETIK data only.
/// </summary>
public sealed partial class ManufacturingCostDifferenceSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D264_safe_hold_a_cost_difference_event_into_a_reopened_period_waits_prepared_and_redelivery_adds_nothing()
    {
        await using var run = await Run.StartAsync();
        var period = await run.OpenPeriod();
        await AccountingPeriodCarrySqlFixture.ReopenAfterCloseAsync(run.Factory, Company, period, Maker, Checker);
        var journalsBefore = await run.Count("accounting.Journals");
        var source = Source(); var id = source.CostDifferenceEventId!.Value; var envelope = Envelope(source);
        await using (var scope = run.Scope())
        {
            var consumer = new ManufacturingCostDifferenceInboxConsumerV1(scope.Store, scope.Company);
            await consumer.HandleAsync(envelope, CancellationToken.None);
            await consumer.HandleAsync(envelope, CancellationToken.None);
        }
        await using (var scope = run.Scope())
            Assert.Equal(AccountingApiStatus.Ok, (await scope.Service(Maker).PrepareAsync(Preparation(id, period), "reopened-prepare")).Status);
        var audits = await run.Count("audit.AuditEvents");
        // FNS-D265 GM hold: the user-chosen accounts wait for the General Manager first; nothing is written.
        foreach (var key in new[] { "gm-hold-approve-1", "gm-hold-approve-2" })
        {
            await using var scope = run.Scope();
            var held = await scope.Service(Checker).ApproveAsync(id, 2, key);
            Assert.Equal(AccountingApiStatus.Unprocessable, held.Status); Assert.Null(held.Resource);
            Assert.Equal(AccountingErrorCodes.CostCorrectionGeneralManagerPending, held.Code);
        }
        Assert.Equal(journalsBefore, await run.Count("accounting.Journals"));
        Assert.Equal(audits, await run.Count("audit.AuditEvents"));
        // After a (synthetic) General Manager decision the reopened-period hold still refuses at the posting store.
        using (AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests())
        foreach (var key in new[] { "reopened-approve-1", "reopened-approve-2" })
        {
            await using var scope = run.Scope();
            var refused = await scope.Service(Checker).ApproveAsync(id, 2, key);
            Assert.Equal(AccountingApiStatus.Unprocessable, refused.Status); Assert.Null(refused.Resource);
            Assert.Equal("cost_difference_posting_refused", refused.Code);
        }
        await using (var scope = run.Scope())
        {
            var consumer = new ManufacturingCostDifferenceInboxConsumerV1(scope.Store, scope.Company);
            await consumer.HandleAsync(envelope, CancellationToken.None); // a late redelivery of the same event
        }
        Assert.Equal(journalsBefore, await run.Count("accounting.Journals"));
        Assert.Equal(0, await run.Scalar<int>("SELECT COUNT(*) FROM accounting.Deliveries WHERE Consumer = N'" + ManufacturingCostDifferenceInboxV1.ConsumerName + "'"));
        Assert.Equal(0, await run.Count("accounting.PostingExceptions"));
        Assert.Equal(1, await run.Count("accounting.ManufacturingCostDifferences"));
        Assert.Equal(audits, await run.Count("audit.AuditEvents"));
        await using (var read = run.Scope())
        {
            var waiting = Assert.Single(await read.Store.ListAsync(), x => x.ProposalId == id);
            Assert.Equal(("Prepared", 2L), (waiting.Status, waiting.Version)); Assert.Null(waiting.JournalId);
        }
    }
}
