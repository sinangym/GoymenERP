using System.Net;
using System.Net.Http.Json;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Sinan 2026-12-07 "Kısa kod da kabul" on a REAL SQL Server, through the composed host: the Product import group cell
/// takes the exact released prefix (BRP, SAC) as well as the group id. Preview and apply resolve it against the
/// code groups read from the database and store the group id; a lower-case prefix and a prefix held by two groups (the
/// harness' PSQL pair) are refused as invalid_group and nothing is written. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class ProductGlobalRuntimeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task ProductImport_ReleasedGroupCodeResolvesToTheStoredGroupIdAndLowercaseOrSharedCodesAreRefused() =>
        WithDatabaseAsync(async (factory, _) =>
        {
            using var client = factory.CreateClientFor("group-bootstrap-admin", CompanyA);
            var before = await SnapshotAsync(factory.DatabaseConnectionString);

            var refusedWorkbook = ImportWorkbookWithGroups(("LEGACY-GROUPCODE-LOWER", "Kod Küçük Harf", "brp"),
                ("LEGACY-GROUPCODE-SHARED", "Kod Ortak Önek", "PSQL"));
            using var refusedPreviewResponse = await PreviewImportAsync(client, refusedWorkbook);
            Assert.Equal(HttpStatusCode.OK, refusedPreviewResponse.StatusCode);
            var refusedPreview = (await refusedPreviewResponse.Content.ReadFromJsonAsync<ProductImportPreviewV1>())!;
            Assert.False(refusedPreview.Ready);
            Assert.Empty(refusedPreview.Rows);
            Assert.Equal(new int?[] { 2, 3 }, refusedPreview.Errors
                .Where(error => error.Field == "groupId" && error.Code == ProductImportCodesV1.InvalidGroup)
                .Select(error => error.RowNumber).ToArray());
            Assert.Equal(2, refusedPreview.Errors.Count);
            using var refusedApply = await ApplyImportAsync(client, refusedWorkbook, refusedPreview,
                "product-import-group-code-refused");
            Assert.Equal(HttpStatusCode.BadRequest, refusedApply.StatusCode);
            Assert.Equal(before, await SnapshotAsync(factory.DatabaseConnectionString));

            var workbook = ImportWorkbookWithGroups(("LEGACY-GROUPCODE-BRP", "Kod Boru", "BRP"),
                ("LEGACY-GROUPCODE-SAC", "Kod Sac", "  SAC "));
            using var previewResponse = await PreviewImportAsync(client, workbook);
            Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
            var preview = (await previewResponse.Content.ReadFromJsonAsync<ProductImportPreviewV1>())!;
            Assert.True(preview.Ready);
            Assert.Equal([ProductInitialCodeGroupV1.BrpGroupId, ProductInitialCodeGroupV1.SacGroupId],
                preview.Rows.Select(row => row.GroupId));
            Assert.Equal(before, await SnapshotAsync(factory.DatabaseConnectionString));

            using var applied = await ApplyImportAsync(client, workbook, preview, "product-import-group-code-once");
            Assert.Equal(HttpStatusCode.Created, applied.StatusCode);
            var result = (await applied.Content.ReadFromJsonAsync<ProductImportResultV1>())!;
            Assert.Equal([ProductInitialCodeGroupV1.BrpGroupId, ProductInitialCodeGroupV1.SacGroupId],
                result.Products.Select(product => product.GroupId));

            await using var sql = new SqlConnection(factory.DatabaseConnectionString);
            await sql.OpenAsync();
            await using var stored = sql.CreateCommand();
            stored.CommandText = """
                SELECT [p].[GroupId], [p].[Code], [g].[Prefix]
                FROM [product].[Products] AS [p]
                JOIN [product].[CodeGroups] AS [g] ON [g].[Id] = [p].[GroupId]
                WHERE [p].[Id] IN (@first, @second)
                ORDER BY [g].[Prefix];
                """;
            stored.Parameters.AddWithValue("@first", result.Products[0].ProductId);
            stored.Parameters.AddWithValue("@second", result.Products[1].ProductId);
            await using var reader = await stored.ExecuteReaderAsync();
            var rows = new List<(Guid GroupId, string Code, string Prefix)>();
            while (await reader.ReadAsync()) rows.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2)));
            Assert.Equal([ProductInitialCodeGroupV1.BrpGroupId, ProductInitialCodeGroupV1.SacGroupId],
                rows.Select(row => row.GroupId));
            Assert.All(rows, row => Assert.StartsWith(row.Prefix + "-", row.Code, StringComparison.Ordinal));
        });
}
