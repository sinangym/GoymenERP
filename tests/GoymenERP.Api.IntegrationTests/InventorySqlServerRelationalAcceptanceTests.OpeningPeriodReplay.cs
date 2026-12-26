using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ADR-011 before the opening period (real SQL Server): a command is recorded while the period is open, its answer is lost
/// (never read), the period closes and the client retries with the same key. The stored first answer comes back as a replay
/// and nothing is recorded a second time; the period gate runs only for new work. One fact per path: the single count, the
/// batch submission and decision, the opening cost submission and decision.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Opening_period_closed_after_a_lost_answer_replays_the_single_count_and_records_nothing_more()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var period = new OpeningPeriod();
        var request = OpeningRequest(location, ("SYN-RPL-1", Product, "8"));

        await using (var scope = PeriodCommand(run, location, period))
            _ = await scope.Service.RecordAsync(request, Metadata(run, "rpl-single", "corr-rpl-single"), default);

        period.State = InventoryOpeningPeriodStateV1.Closed;
        await using (var scope = PeriodCommand(run, location, period))
        {
            var replay = await scope.Service.RecordAsync(request, Metadata(run, "rpl-single", "corr-rpl-again"), default);
            Assert.Equal((true, "corr-rpl-single", request.CountId), (replay.IsReplay, replay.OriginalCorrelationId, replay.Count.CountId));
        }

        Assert.Equal((1, 1, 1), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceKind = N'inventory.opening-count'")));
    }

    [SqlServerFact]
    public async Task Opening_period_closed_after_a_lost_answer_replays_the_batch_submission_and_decision_and_records_nothing_more()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-OLD-1", Product));
        var approver = Guid.NewGuid();
        var period = new OpeningPeriod();
        var file = Csv(locationCode, ("STOKERP", "R-1", "SYN-RPL-B1", "SYN-OLD-1", "6"));

        string sha;
        InventoryOpeningBatchViewV1 submitted;
        await using (var scope = BatchService(run, run.Actor, codes, openingPeriod: period))
        {
            sha = (await scope.Service.PreviewAsync("SYN-tekrar.csv", file, CountedOn, default)).ContentSha256;
            submitted = (await scope.Service.SubmitAsync("SYN-tekrar.csv", file, CountedOn, sha, Metadata(run, "rpl-submit", "corr-rpl-submit"),
                default)).View;
        }

        period.State = InventoryOpeningPeriodStateV1.Closed;
        await using (var scope = BatchService(run, run.Actor, codes, openingPeriod: period))
        {
            var replay = await scope.Service.SubmitAsync("SYN-tekrar.csv", file, CountedOn, sha, Metadata(run, "rpl-submit", "corr-rpl-submit-2"),
                default);
            Assert.Equal((true, "corr-rpl-submit", submitted.BatchId), (replay.Replayed, replay.OriginalCorrelationId, replay.View.BatchId));
        }

        var approve = new DecideInventoryOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
        period.State = InventoryOpeningPeriodStateV1.Open;
        await using (var scope = BatchService(run, approver, codes, openingPeriod: period))
            _ = await scope.Service.DecideAsync(submitted.BatchId, approve, Approver(run, approver, "rpl-decide"), default);

        period.State = InventoryOpeningPeriodStateV1.Closed;
        await using (var scope = BatchService(run, approver, codes, openingPeriod: period))
        {
            var replay = await scope.Service.DecideAsync(submitted.BatchId, approve, Approver(run, approver, "rpl-decide"), default);
            Assert.Equal((true, "corr-rpl-decide", InventoryOpeningBatchStatusesV1.Approved, 1),
                (replay.Replayed, replay.OriginalCorrelationId, replay.Result.Batch.Status, replay.Result.Batch.AppliedPieces));
        }

        Assert.Equal((1, 1, 1), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatches"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceKind = N'inventory.opening-count'")));
    }

    [SqlServerFact]
    public async Task Opening_period_closed_after_a_lost_answer_replays_the_cost_submission_and_decision_and_records_nothing_more()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var period = new OpeningPeriod();
        await using (var scope = PeriodCommand(run, location, period))
            _ = await scope.Service.RecordAsync(OpeningRequest(location, ("SYN-RPL-C1", Product, "20")), Metadata(run, "rpl-cost-count", "corr-rpl-cost-count"),
                default);

        var approver = Guid.NewGuid();
        var request = new SubmitInventoryOpeningCostV1(Guid.NewGuid(), location, Product, "12.5", "SENTETIK acilis maliyeti");
        _ = await CostCommandAsync(run, run.Actor, period, service => service.SubmitAsync(request, CostTransport(run.Actor, "rpl-cost", "corr-rpl-cost")));

        period.State = InventoryOpeningPeriodStateV1.Closed;
        var submitReplay = await CostCommandAsync(run, run.Actor, period,
            service => service.SubmitAsync(request, CostTransport(run.Actor, "rpl-cost", "corr-rpl-cost-2")));
        Assert.Equal((true, "corr-rpl-cost", request.OpeningCostId), (submitReplay.IsReplay, submitReplay.OriginalCorrelationId,
            submitReplay.OpeningCost.OpeningCostId));

        var approve = new DecideInventoryOpeningCostV1(InventoryOpeningCostDecisionKindV1.Approve, "SENTETIK onay");
        period.State = InventoryOpeningPeriodStateV1.Open;
        _ = await CostCommandAsync(run, approver, period,
            service => service.DecideAsync(request.OpeningCostId, approve, CostTransport(approver, "rpl-cost-decide", "corr-rpl-cost-decide")));

        period.State = InventoryOpeningPeriodStateV1.Closed;
        var decideReplay = await CostCommandAsync(run, approver, period,
            service => service.DecideAsync(request.OpeningCostId, approve, CostTransport(approver, "rpl-cost-decide", "corr-rpl-cost-decide-2")));
        Assert.Equal((true, "corr-rpl-cost-decide", InventoryOpeningCostStatusesV1.Approved),
            (decideReplay.IsReplay, decideReplay.OriginalCorrelationId, decideReplay.OpeningCost.Status));

        // A new submission while closed is still refused (the gate is for new work only).
        Assert.Equal(409, (await Assert.ThrowsAsync<InventoryOpeningCostException>(() => CostCommandAsync(run, run.Actor, period,
            service => service.SubmitAsync(request with { OpeningCostId = Guid.NewGuid() }, CostTransport(run.Actor, "rpl-cost-new", "corr-rpl-cost-new"))))).Status);

        Assert.Equal((1, 1, 1), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCosts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCostDecisions"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.AverageCostLedger WHERE ProductId = @p", ("@p", Product))));
    }

    private static InventoryCommandMetadata CostTransport(Guid actor, string key, string correlation) =>
        new(actor.ToString("D"), string.Empty, [], correlation, null, key, "Web");

    private static async Task<InventoryOpeningCostResultV1> CostCommandAsync(Run run, Guid actor, IInventoryOpeningPeriodReaderV1 period,
        Func<InventoryOpeningCostCommandService, Task<InventoryOpeningCostResultV1>> call)
    {
        await using var scope = run.Store(CompanyA);
        var context = new CompanyContext();
        context.Set(CompanyA);
        return await call(new InventoryOpeningCostCommandService(context, new FixedCurrentUser(actor, CompanyA), new CostAuthority(), scope.Store,
            period));
    }

    /// <summary>Both opening-cost names granted company-wide; any other name is a test fault.</summary>
    private sealed class CostAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Contains(permission, new[] { InventoryPermissionManifestV1.OpeningCostSubmit, InventoryPermissionManifestV1.OpeningCostApprove });
            return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(StringComparer.Ordinal) { "SYNTHETIC-COST" },
                new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
}
