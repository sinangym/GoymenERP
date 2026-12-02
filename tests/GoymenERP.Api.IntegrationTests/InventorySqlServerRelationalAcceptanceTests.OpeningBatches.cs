using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// W5-MIGRASYON/CUTOVER P2-b (YOL-D51, DEC-MIG-001) on real SQL: a preview writes nothing and names every refused line;
    /// the submitted batch stores its lines but records no stock; the preparer cannot decide it; a stale version is refused;
    /// the approval records one opening count per location through the opening core (book = count) and its replay records
    /// nothing more; the same source records cannot be loaded again; a rejection needs a reason and records nothing; and
    /// the migration's Down refuses (52540) while a batch exists. SENTETIK codes only.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_is_previewed_submitted_decided_by_another_person_and_recorded_once()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-OLD-1", Product));
        var submitter = run.Actor;
        var approver = Guid.NewGuid();
        var file = Csv(locationCode, ("STOKERP", "S-1", "SYN-BATCH-1", "SYN-OLD-1", "1250.5"),
            ("STOKERP", "S-2", "SYN-BATCH-2", "SYN-OLD-1", "980"), ("STOKERP", "S-3", "SYN-BATCH-3", "SYN-OLD-1", "12.125"));

        InventoryOpeningBatchPreviewV1 preview;
        await using (var scope = BatchService(run, submitter, codes))
            preview = await scope.Service.PreviewAsync("SYN-acilis.csv", file, CountedOn, default);
        Assert.Empty(preview.Issues);
        Assert.Equal((3, "2242.625"), (preview.LineCount, preview.TotalKg));
        Assert.Equal((locationCode, 3, "2242.625"), (preview.Locations.Single().LocationCode, preview.Locations.Single().Pieces, preview.Locations.Single().TotalKg));

        var refused = Csv(locationCode, ("STOKERP", "B-1", "SYN-BAD-1", "SYN-OLD-1", "1"), ("STOKERP", "B-1", "SYN-BAD-1", "SYN-OLD-9", "0"))
            .Concat(Encoding.UTF8.GetBytes($"STOKERP,B-3,NOWHERE,SYN-BAD-3,SYN-OLD-1,,,5,,\nSTOKERP,B-4,{locationCode},SYN-BAD-4,SYN-OLD-1,,,,7,CARI-1\n")).ToArray();
        await using (var scope = BatchService(run, submitter, codes))
        {
            var bad = await scope.Service.PreviewAsync("SYN-hatali.csv", refused, CountedOn, default);
            Assert.Equal([
                    (3, "labelCode", InventoryOpeningBatchCodesV1.Duplicate), (3, "productLegacyCode", InventoryOpeningBatchCodesV1.ProductUnknown),
                    (3, "quantityKg", InventoryOpeningBatchCodesV1.QuantityInvalid), (3, "sourceId", InventoryOpeningBatchCodesV1.Duplicate),
                    (4, "locationCode", InventoryOpeningBatchCodesV1.LocationUnknown), (5, "baseQuantity", InventoryOpeningBatchCodesV1.BaseUnitNotSupported),
                    (5, "ownerPartyCode", InventoryOpeningBatchCodesV1.OwnerNotSupported), (5, "quantityKg", InventoryOpeningBatchCodesV1.QuantityInvalid)],
                bad.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal(422, (await Assert.ThrowsAsync<InventoryOpeningBatchException>(() => scope.Service.SubmitAsync("SYN-hatali.csv",
                refused, CountedOn, bad.ContentSha256, Metadata(run, "batch-bad", "corr-bad"), default))).Status);
        }

        Assert.Equal((0, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatches"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatchLines")));

        InventoryOpeningBatchViewV1 submitted;
        await using (var scope = BatchService(run, submitter, codes))
        {
            Assert.Equal(InventoryOpeningBatchCodesV1.HashMismatch, (await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.SubmitAsync("SYN-acilis.csv", file, CountedOn, new string('0', 64), Metadata(run, "batch-1", "corr-submit"), default))).Code);
            submitted = await scope.Service.SubmitAsync("SYN-acilis.csv", file, CountedOn, preview.ContentSha256,
                Metadata(run, "batch-1", "corr-submit"), default);
        }

        Assert.Equal((InventoryOpeningBatchStatusesV1.Submitted, 1L, 3), (submitted.Status, submitted.Version, submitted.LineCount));
        Assert.Equal((3, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatchLines"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts")));

        var approve = new DecideInventoryOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
        await using (var scope = BatchService(run, submitter, codes))
            Assert.Equal((403, InventoryOpeningBatchCodesV1.SelfDecision), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, Metadata(run, "self", "corr-self") with { ActorId = submitter.ToString("D") }, default))));
        await using (var scope = BatchService(run, approver, codes))
        {
            // The approver finds the batch in the queue and reads it on the review route (approve name); an unknown id is 404.
            Assert.Equal([submitted.BatchId], (await scope.Service.ListForDecisionAsync(default)).Items.Select(item => item.BatchId));
            var reviewed = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal((InventoryOpeningBatchStatusesV1.Submitted, submitted.ContentSha256, "2242.625", submitter.ToString("D")),
                (reviewed.Status, reviewed.ContentSha256, reviewed.TotalKg, reviewed.SubmittedBy));
            Assert.Equal((404, InventoryOpeningBatchCodesV1.NotFound), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ReadAsync(Guid.NewGuid(), forDecision: true, default))));
            Assert.Equal((409, InventoryOpeningBatchCodesV1.VersionConflict), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve with { ExpectedVersion = 7 }, Approver(run, approver, "stale"), default))));
            var decided = await scope.Service.DecideAsync(submitted.BatchId, approve, Approver(run, approver, "approve"), default);
            Assert.Equal((InventoryOpeningBatchStatusesV1.Approved, approver.ToString("D"), 3, 3),
                (decided.Batch.Status, decided.Batch.DecidedBy, decided.RecordedPieces, decided.TotalPieces));
            var replay = await scope.Service.DecideAsync(submitted.BatchId, approve, Approver(run, approver, "approve"), default);
            Assert.Equal(decided.Batch.Version, replay.Batch.Version);
        }

        Assert.Equal((1, 3, "2242.625"), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceKind = N'inventory.opening-count'"),
            (await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LocationId = @location", ("@location", location)))
                .ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)));

        await using (var scope = BatchService(run, submitter, codes))
        {
            Assert.Equal((InventoryOpeningBatchStatusesV1.Approved, approver.ToString("D")),
                (await scope.Service.ReadAsync(submitted.BatchId, forDecision: false, default)) is var read ? (read.Status, read.DecidedBy) : default);
            var again = await scope.Service.PreviewAsync("SYN-acilis-tekrar.csv", file.Concat(Encoding.UTF8.GetBytes("\n")).ToArray(), CountedOn, default);
            Assert.Contains(again.Issues, issue => issue is { LineNumber: 2, Code: InventoryOpeningBatchCodesV1.SourceAlreadyLoaded });
            Assert.Contains(again.Issues, issue => issue is { LineNumber: 2, Code: InventoryOpeningBatchCodesV1.LabelCodeTaken });
        }

        var second = Csv(locationCode, ("STOKERP", "R-1", "SYN-REJECT-1", "SYN-OLD-1", "4"));
        InventoryOpeningBatchViewV1 toReject;
        await using (var scope = BatchService(run, submitter, codes))
        {
            var previewSecond = await scope.Service.PreviewAsync("SYN-ret.csv", second, CountedOn, default);
            toReject = await scope.Service.SubmitAsync("SYN-ret.csv", second, CountedOn, previewSecond.ContentSha256, Metadata(run, "batch-2", "corr-2"), default);
        }

        await using (var scope = BatchService(run, approver, codes))
        {
            var reject = new DecideInventoryOpeningBatchV1(false, toReject.Version, toReject.ContentSha256, null);
            Assert.Equal((400, InventoryOpeningBatchCodesV1.ReasonRequired), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(toReject.BatchId, reject, Approver(run, approver, "reject-empty"), default))));
            var rejected = await scope.Service.DecideAsync(toReject.BatchId, reject with { Reason = "SENTETIK: sayım tekrarlanacak" },
                Approver(run, approver, "reject"), default);
            Assert.Equal((InventoryOpeningBatchStatusesV1.Rejected, 0), (rejected.Batch.Status, rejected.RecordedPieces));
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"));
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
            new GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations.AddInventoryOpeningBatches().DownOperations[0]).Sql;
        Assert.Equal(52540, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    private static (int, string) Batch(InventoryOpeningBatchException exception) => (exception.Status, exception.Code);

    private static InventoryCommandMetadata Approver(Run run, Guid approver, string key) =>
        Metadata(run, key, "corr-" + key) with { ActorId = approver.ToString("D") };

    private static byte[] Csv(string locationCode, params (string System, string Source, string Label, string Product, string Kg)[] lines) =>
        Encoding.UTF8.GetBytes(string.Join(',', InventoryOpeningBatchFormatV1.Columns) + "\n"
            + string.Concat(lines.Select(line => $"{line.System},{line.Source},{locationCode},{line.Label},{line.Product},,,{line.Kg},,\n")));

    private static BatchScope BatchService(Run run, Guid actor, BatchCodes codes)
    {
        var store = run.Store(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        var user = new FixedCurrentUser(actor, CompanyA);
        var authority = new BatchAuthority();
        var counts = new InventoryOpeningCommandService(store.DbContext, store.Store, new Locations((codes.LocationId, InventoryLocationStatus.Active)),
            new Products(), company, user, authority, TimeProvider.System, new OwnerAccounts());
        return new BatchScope(store, new InventoryOpeningBatchService(store.Store, counts, codes, new Products(), company, user, authority));
    }

    private sealed class BatchScope(StoreScope store, InventoryOpeningBatchService service) : IAsyncDisposable
    {
        public InventoryOpeningBatchService Service => service;

        public ValueTask DisposeAsync() => store.DisposeAsync();
    }

    /// <summary>Both opening names granted company-wide; any other name is a test fault.</summary>
    private sealed class BatchAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Contains(permission, new[] { InventoryPermissionManifestV1.OpeningStockRecord, InventoryPermissionManifestV1.OpeningStockApprove });
            return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(StringComparer.Ordinal) { "SYNTHETIC-OPENING" },
                new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }

    /// <summary>The test's own code resolution: one active internal location and the named old product codes at version "1".</summary>
    private sealed class BatchCodes(string locationCode, Guid locationId, params (string Code, Guid Product)[] products) : IInventoryOpeningCodeResolutionPortV1
    {
        public Guid LocationId => locationId;

        public Task<IReadOnlyList<InventoryOpeningLocationCodeV1>> ResolveLocationsAsync(Guid companyId, IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<InventoryOpeningLocationCodeV1>>(codes.Contains(locationCode, StringComparer.OrdinalIgnoreCase)
                ? [new InventoryOpeningLocationCodeV1(locationCode, locationId, true, false)] : []);

        public Task<IReadOnlyList<InventoryOpeningProductCodeV1>> ResolveProductsAsync(IReadOnlyCollection<string> legacyCodes,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<InventoryOpeningProductCodeV1>>([.. products.Where(product => legacyCodes.Contains(product.Code))
                .Select(product => new InventoryOpeningProductCodeV1(product.Code, product.Product, "1"))]);
    }
}
