using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The company opening period (Settings' policy through <see cref="IInventoryOpeningPeriodReaderV1"/>) against a REAL SQL
/// Server: a closed period refuses the single count, the batch submission and the batch approval with 409
/// <c>inventory_opening_period_closed</c>; an unreadable one with 503 <c>inventory_opening_period_unavailable</c>; nothing is
/// written and no key keeps the refusal, so once the period opens the same keys record as before. A period open at the
/// submission and closed at the approval refuses the approval; a period closed while an approved batch is applied stops the
/// application in the core (the batch keeps the code) and an open period continues it. Settings holds no opening date or
/// cut-off, so no "date outside the period" rule exists to test (only open/closed). SENTETIK codes only.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Opening_period_closed_or_unreadable_refuses_the_single_count_and_the_batch_submit_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-OLD-1", Product));
        var request = OpeningRequest(location, ("SYN-PER-1", Product, "10"));
        var period = new OpeningPeriod { State = InventoryOpeningPeriodStateV1.Closed };
        var file = Csv(locationCode, ("STOKERP", "P-1", "SYN-PER-B1", "SYN-OLD-1", "7"));

        await using (var scope = PeriodCommand(run, location, period))
            Assert.Equal((409, InventoryOpeningCodesV1.PeriodClosed), Refusal(await Assert.ThrowsAsync<InventoryOpeningServiceException>(
                () => scope.Service.RecordAsync(request, Metadata(run, "per-single", "corr-per"), default))));
        period.Throws = true;
        await using (var scope = PeriodCommand(run, location, period))
            Assert.Equal((503, InventoryOpeningCodesV1.PeriodUnavailable), Refusal(await Assert.ThrowsAsync<InventoryOpeningServiceException>(
                () => scope.Service.RecordAsync(request, Metadata(run, "per-single", "corr-per"), default))));
        await using (var scope = PeriodCommand(run, location, null))
            Assert.Equal((503, InventoryOpeningCodesV1.PeriodUnavailable), Refusal(await Assert.ThrowsAsync<InventoryOpeningServiceException>(
                () => scope.Service.RecordAsync(request, Metadata(run, "per-single", "corr-per"), default))));

        period.Throws = false;
        string sha;
        await using (var scope = BatchService(run, run.Actor, codes, openingPeriod: period))
        {
            sha = (await scope.Service.PreviewAsync("SYN-donem.csv", file, CountedOn, default)).ContentSha256;
            Assert.Equal((409, InventoryOpeningCodesV1.PeriodClosed), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.SubmitAsync("SYN-donem.csv", file, CountedOn, sha, Metadata(run, "per-batch", "corr-per-batch"), default))));
            period.State = InventoryOpeningPeriodStateV1.Unavailable;
            Assert.Equal((503, InventoryOpeningCodesV1.PeriodUnavailable), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.SubmitAsync("SYN-donem.csv", file, CountedOn, sha, Metadata(run, "per-batch", "corr-per-batch"), default))));
        }

        Assert.Equal((0, 0, 0, 0, 0, 0), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatches"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatchLines"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId IN (N'corr-per', N'corr-per-batch')")));

        // Open: the same keys record as before (the refusals were kept under no key).
        period.State = InventoryOpeningPeriodStateV1.Open;
        await using (var scope = PeriodCommand(run, location, period))
            Assert.False((await scope.Service.RecordAsync(request, Metadata(run, "per-single", "corr-per"), default)).IsReplay);
        await using (var scope = BatchService(run, run.Actor, codes, openingPeriod: period))
            Assert.Equal(InventoryOpeningBatchStatusesV1.Submitted, (await scope.Service.SubmitAsync("SYN-donem.csv", file, CountedOn, sha,
                Metadata(run, "per-batch", "corr-per-batch"), default)).View.Status);
        Assert.Equal((1, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatches")));
    }

    [SqlServerFact]
    public async Task Opening_period_closed_after_the_submission_refuses_the_approval_and_stops_an_application_until_it_opens()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-OLD-1", Product));
        var approver = Guid.NewGuid();
        var period = new OpeningPeriod();
        var file = Csv(locationCode, ("STOKERP", "Q-1", "SYN-PER-Q1", "SYN-OLD-1", "3"), ("STOKERP", "Q-2", "SYN-PER-Q2", "SYN-OLD-1", "4"));

        InventoryOpeningBatchViewV1 submitted;
        await using (var scope = BatchService(run, run.Actor, codes, openingPeriod: period))
        {
            var preview = await scope.Service.PreviewAsync("SYN-donem-2.csv", file, CountedOn, default);
            submitted = (await scope.Service.SubmitAsync("SYN-donem-2.csv", file, CountedOn, preview.ContentSha256,
                Metadata(run, "per-submit", "corr-per-submit"), default)).View;
        }

        // Open at the submission, closed at the approval: refused; the batch waits unchanged.
        var approve = new DecideInventoryOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
        period.State = InventoryOpeningPeriodStateV1.Closed;
        await using (var scope = BatchService(run, approver, codes, openingPeriod: period))
        {
            Assert.Equal((409, InventoryOpeningCodesV1.PeriodClosed), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, Approver(run, approver, "per-approve"), default))));
            period.Throws = true;
            Assert.Equal((503, InventoryOpeningCodesV1.PeriodUnavailable), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, Approver(run, approver, "per-approve"), default))));
            Assert.Equal((InventoryOpeningBatchStatusesV1.Submitted, 1L), (await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default))
                is var waiting ? (waiting.Status, waiting.Version) : default);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"));

        // The period closes between the approval and the core's recording (the core checks it again): the batch is approved,
        // its application stops with the period code and nothing is stocked.
        period.Throws = false;
        period.State = InventoryOpeningPeriodStateV1.Open;
        var coreClosed = new OpeningPeriod { State = InventoryOpeningPeriodStateV1.Closed };
        await using (var scope = BatchService(run, approver, codes, openingPeriod: period, corePeriod: coreClosed))
        {
            var stopped = await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, Approver(run, approver, "per-approve-2"), default));
            Assert.Equal((409, InventoryOpeningBatchCodesV1.ApplyRefused), Batch(stopped));
            Assert.Equal([InventoryOpeningCodesV1.PeriodClosed], stopped.Issues.Select(issue => issue.Code).Distinct());
            Assert.Equal((InventoryOpeningBatchStatusesV1.Approved, InventoryOpeningCodesV1.PeriodClosed),
                (await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default)) is var held ? (held.Status, held.ApplyFailureCode) : default);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"));

        // Open again: another approver continues the application and the stock is recorded once (the current behaviour).
        var second = Guid.NewGuid();
        await using (var scope = BatchService(run, second, codes, openingPeriod: period))
        {
            var decided = await scope.Service.DecideAsync(submitted.BatchId, approve with { ExpectedVersion = 2 }, Approver(run, second, "per-continue"), default);
            Assert.Equal((2, null), (decided.Result.RecordedPieces, decided.Result.Batch.ApplyFailureCode));
        }

        Assert.Equal((1, 7m), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances")));
    }

    /// <summary>The single command with the route open and the opening period as the test says (<c>null</c> = no reader).</summary>
    private static CommandScope PeriodCommand(Run run, Guid location, IInventoryOpeningPeriodReaderV1? period)
    {
        var store = run.Store(CompanyA);
        var context = new CompanyContext();
        context.Set(CompanyA);
        return new CommandScope(store, new InventoryOpeningCommandService(store.DbContext, store.Store,
            new Locations((location, InventoryLocationStatus.Active)), new Products(), context,
            new FixedCurrentUser(run.Actor, CompanyA), new Authority(), TimeProvider.System, new OwnerAccounts(),
            Options.Create(new InventoryOpeningCountOptions { SingleEntryEnabled = true }), period));
    }

    /// <summary>Settings' opening period as the test says: open unless told otherwise; <see cref="Throws"/> is an unreadable owner.</summary>
    private sealed class OpeningPeriod : IInventoryOpeningPeriodReaderV1
    {
        public InventoryOpeningPeriodStateV1 State { get; set; } = InventoryOpeningPeriodStateV1.Open;
        public bool Throws { get; set; }

        public Task<InventoryOpeningPeriodAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken)
        {
            if (Throws) throw new InvalidOperationException("SENTETIK okunamayan dönem");
            return Task.FromResult(new InventoryOpeningPeriodAnswerV1(State, State == InventoryOpeningPeriodStateV1.Unavailable ? null : "finance.opening-period:1"));
        }
    }
}

/// <summary>
/// For disposable hosts whose journey records an opening through the real route: the Settings opening period answered as open
/// (a real host answers "never opened" until a person opens it in Settings).
/// </summary>
internal sealed class SyntheticOpenInventoryOpeningPeriod : IInventoryOpeningPeriodReaderV1
{
    public Task<InventoryOpeningPeriodAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken) =>
        Task.FromResult(new InventoryOpeningPeriodAnswerV1(InventoryOpeningPeriodStateV1.Open, "finance.opening-period:1"));
}
