using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The single opening-count route closed by default (T07=A tekil stok açılışı için değişti, kural, proje
/// aktarımı; karar dosyası henüz yok): against a REAL SQL Server, an authorized user's direct record is refused 409
/// <c>inventory_opening_single_entry_disabled</c> and writes nothing (no count, key, movement, label, balance or audit row),
/// whether the setting is unset, off or unreadable; the refusal is not kept under the key, so the same key records once the
/// setting is on; and the approved file path still records stock with the setting off.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Opening_single_entry_is_closed_by_default_an_authorized_direct_record_is_refused_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var request = OpeningRequest(location, ("SYN-GATE-1", Product, "125.5"));
        var authority = new Authority();
        var locations = new Locations((location, InventoryLocationStatus.Active));

        IOptions<InventoryOpeningCountOptions>?[] closed =
        [
            null,
            Options.Create(new InventoryOpeningCountOptions()),
            Options.Create(new InventoryOpeningCountOptions { SingleEntryEnabled = false }),
            new UnreadableOptions(),
        ];
        foreach (var setting in closed)
        {
            await using var scope = Command(run, CompanyA, authority, locations, new Products(), setting);
            Assert.Equal((409, InventoryOpeningCodesV1.SingleEntryDisabled), Refusal(await Assert.ThrowsAsync<InventoryOpeningServiceException>(
                () => scope.Service.RecordAsync(request, Metadata(run, "gate-key", "corr-gate"), default))));
        }

        // Refused before any owner read, and nothing at all is written.
        Assert.Empty(locations.Reads);
        Assert.Equal((0, 0, 0, 0, 0, 0), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Balances"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = N'corr-gate'")));

        // Not kept under the key: once a human opens the route, the same key records the count once.
        await using (var open = Command(run, CompanyA, authority, locations, new Products(),
            Options.Create(new InventoryOpeningCountOptions { SingleEntryEnabled = true })))
        {
            var recorded = await open.Service.RecordAsync(request, Metadata(run, "gate-key", "corr-open"), default);
            Assert.Equal((false, "corr-open"), (recorded.IsReplay, recorded.OriginalCorrelationId));
        }

        Assert.Equal((1, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands")));
    }

    [SqlServerFact]
    public async Task Opening_batch_approval_records_stock_while_the_single_entry_route_is_closed()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-OLD-1", Product));
        var approver = Guid.NewGuid();
        var file = Csv(locationCode, ("STOKERP", "G-1", "SYN-GATE-B1", "SYN-OLD-1", "40"), ("STOKERP", "G-2", "SYN-GATE-B2", "SYN-OLD-1", "2.5"));

        InventoryOpeningBatchViewV1 submitted;
        await using (var scope = BatchService(run, run.Actor, codes))
        {
            // The batch service's core is built without the setting (closed): its direct route call is refused.
            Assert.Equal((409, InventoryOpeningCodesV1.SingleEntryDisabled), Refusal(await Assert.ThrowsAsync<InventoryOpeningServiceException>(
                () => scope.Counts.RecordAsync(OpeningRequest(location, ("SYN-GATE-DIRECT", Product, "1")),
                    Metadata(run, "direct", "corr-direct"), default))));
            var preview = await scope.Service.PreviewAsync("SYN-kapi.csv", file, CountedOn, default);
            submitted = (await scope.Service.SubmitAsync("SYN-kapi.csv", file, CountedOn, preview.ContentSha256,
                Metadata(run, "gate-batch", "corr-gate-batch"), default)).View;
        }

        await using (var scope = BatchService(run, approver, codes))
        {
            var decided = await scope.Service.DecideAsync(submitted.BatchId,
                new DecideInventoryOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null), Approver(run, approver, "gate-approve"), default);
            Assert.Equal((InventoryOpeningBatchStatusesV1.Approved, 2, 2), (decided.Result.Batch.Status, decided.Result.RecordedPieces,
                decided.Result.Batch.AppliedPieces));
        }

        Assert.Equal((1, 42.5m, 0), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels WHERE Code = N'SYN-GATE-DIRECT'")));
    }

    /// <summary>A configuration section that cannot be bound: the gate treats it as closed, never as open or a crash.</summary>
    private sealed class UnreadableOptions : IOptions<InventoryOpeningCountOptions>
    {
        public InventoryOpeningCountOptions Value => throw new OptionsValidationException(InventoryOpeningCountOptions.SectionName,
            typeof(InventoryOpeningCountOptions), ["SENTETIK okunamayan ayar"]);
    }
}
