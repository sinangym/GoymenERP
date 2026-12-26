using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Duplicate opening record (test only, no code): the same Mikro source line (SourceSystem + SourceId) arriving in a second
/// batch with another label is refused, while several labels (rolls) of the same product at the same location are ordinary
/// and recorded. The closure is <c>UX_OpeningBatchLines_ActiveSource</c> (company + source system + source id, unique while
/// the line is not released): the preview names the line <c>source_already_loaded</c>, the submission refuses the file, and
/// a submission racing past the preview is refused by the index itself in the store's save (409, nothing written). An
/// applied batch keeps holding its sources (only a rejection or an approver's exclusion releases a line, on purpose).
/// <c>UX_Movements_Source</c> keys the count's own movement (the count id), not the Mikro source, so it is not this closure.
/// SENTETIK codes only.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Opening_batch_refuses_a_mikro_source_line_already_applied_under_another_label_and_allows_many_rolls_per_position()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-OLD-1", Product));
        var approver = Guid.NewGuid();
        // Two rolls of the same product at the same location, two Mikro source lines: ordinary.
        var first = Csv(locationCode, ("STOKERP", "SRC-1", "SYN-SRC-A", "SYN-OLD-1", "11"), ("STOKERP", "SRC-2", "SYN-SRC-C", "SYN-OLD-1", "12"));

        InventoryOpeningBatchViewV1 applied;
        await using (var scope = BatchService(run, run.Actor, codes))
        {
            var preview = await scope.Service.PreviewAsync("SYN-kaynak-1.csv", first, CountedOn, default);
            Assert.Empty(preview.Issues);
            applied = (await scope.Service.SubmitAsync("SYN-kaynak-1.csv", first, CountedOn, preview.ContentSha256,
                Metadata(run, "src-1", "corr-src-1"), default)).View;
        }

        await using (var scope = BatchService(run, approver, codes))
            Assert.Equal(2, (await scope.Service.DecideAsync(applied.BatchId,
                new DecideInventoryOpeningBatchV1(true, applied.Version, applied.ContentSha256, null), Approver(run, approver, "src-approve"), default))
                .Result.RecordedPieces);
        Assert.Equal((2, 1), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Balances WHERE ProductId = @p", ("@p", Product)),
            await run.ScalarAsync<int>("SELECT COUNT(DISTINCT LocationId) FROM inventory.Balances WHERE ProductId = @p", ("@p", Product))));

        // The same Mikro source line in a second batch under another label: named in the preview, the file is refused.
        var second = Csv(locationCode, ("STOKERP", "SRC-1", "SYN-SRC-B", "SYN-OLD-1", "11"));
        await using (var scope = BatchService(run, run.Actor, codes))
        {
            var preview = await scope.Service.PreviewAsync("SYN-kaynak-2.csv", second, CountedOn, default);
            Assert.Equal([(2, "sourceId", InventoryOpeningBatchCodesV1.SourceAlreadyLoaded)],
                preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal((422, InventoryOpeningBatchCodesV1.HasIssues), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.SubmitAsync("SYN-kaynak-2.csv", second, CountedOn, preview.ContentSha256,
                    Metadata(run, "src-2", "corr-src-2"), default))));
        }

        // A submission racing past the preview: the index refuses it in the store's own save; nothing is written.
        await using (var scope = BatchService(run, run.Actor, codes))
        {
            var stored = await scope.Store.DbContext.OpeningBatchLines.AsNoTracking()
                .SingleAsync(line => line.BatchId == applied.BatchId && line.SourceId == "SRC-1");
            var batchId = Guid.NewGuid();
            var racing = new InventoryOpeningBatchLineRow
            {
                CompanyId = stored.CompanyId, BatchId = batchId, LineNumber = stored.LineNumber, SourceSystem = stored.SourceSystem,
                SourceId = stored.SourceId, LocationId = stored.LocationId, CountId = Guid.NewGuid(), LabelId = Guid.NewGuid(),
                LabelCode = "SYN-SRC-B", LotId = Guid.NewGuid(), ProductId = stored.ProductId, ProductVersion = stored.ProductVersion,
                QuantityKg = stored.QuantityKg, MikroStockCode = stored.MikroStockCode,
            };
            var refused = await Assert.ThrowsAsync<InventoryOpeningBatchException>(() => scope.Store.Store.SubmitOpeningBatchAsync(
                new InventoryOpeningBatchDraft(batchId, "SYN-kaynak-yaris.csv", new string('a', 64), CountedOn, racing.QuantityKg, [racing]),
                Metadata(run, "src-race", "corr-src-race"), _ => Task.CompletedTask, default));
            Assert.Equal((409, InventoryOpeningBatchCodesV1.SourceAlreadyLoaded), Batch(refused));
            var sql = Assert.IsType<SqlException>(Assert.IsType<DbUpdateException>(refused.InnerException).InnerException);
            Assert.Contains(sql.Number, new[] { 2601, 2627 });
            Assert.Contains("UX_OpeningBatchLines_ActiveSource", sql.Message, StringComparison.Ordinal);
        }

        Assert.Equal((1, 2, 0, 2), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatches"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatchLines"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels WHERE Code = N'SYN-SRC-B'"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCountLines")));
    }
}
