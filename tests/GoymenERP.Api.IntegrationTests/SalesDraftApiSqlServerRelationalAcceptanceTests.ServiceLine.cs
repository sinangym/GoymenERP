using System.Net;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// B2c-1, SINAN-CEVAP 2026-12-09 on Issue #1189 (comment 7560369948; KIM-D108) on a REAL SQL Server through the real host:
/// the Product owner answers a service (HZM) card with no stock unit; the sales draft is stored with the line's four
/// stock-unit columns null, nothing is written to any Inventory table, a half binding is refused by the table's check,
/// and the migration's Down guard refuses (52553) while that line exists. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesDraftApiSqlServerRelationalAcceptanceTests
{
    private const string InventoryRows = """
        SELECT COALESCE(SUM(p.[rows]), 0) FROM sys.partitions p
        JOIN sys.tables t ON t.[object_id] = p.[object_id] JOIN sys.schemas s ON s.[schema_id] = t.[schema_id]
        WHERE s.[name] = N'inventory' AND p.[index_id] IN (0, 1)
        """;

    [SqlServerFact]
    public async Task A_service_line_without_a_stock_unit_is_stored_moves_no_stock_and_holds_the_migration_down()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<ISalesPartyAccountPortV1>();
            services.AddScoped<ISalesPartyAccountPortV1, SyntheticAccounts>();
            services.RemoveAll<ISettingsPrerequisiteProvider>();
            services.AddScoped<ISettingsPrerequisiteProvider, SyntheticSettings>();
            services.RemoveAll<IProductSalesEligibilityV1>();
            services.AddSingleton<SyntheticGate>();
            services.AddScoped<IProductSalesEligibilityV1, SyntheticProducts>();
            services.RemoveAll<ISettingsProductItemTypeSourceV1>();
            services.AddScoped<ISettingsProductItemTypeSourceV1, SyntheticItemTypes>();
        });
        var saver = await run.GrantAsync(TestUsers.CompanyA, CompanyA, DraftGrants);
        using var client = run.Factory.CreateClientFor(saver, CompanyA);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Remove("X-Correlation-Id");
        var guard = Assert.IsType<SqlOperation>(new AllowServiceLineWithoutStockUnit().DownOperations[0]).Sql;
        var inventoryBefore = await run.ScalarAsync<long>(InventoryRows);

        // A stocked line first: the Down guard passes with only stocked lines (inside a rolled-back transaction).
        using (var stocked = await client.SendAsync(Post("SENTETIK-stocked-line", Json(FixedProduct), Guid.NewGuid().ToString("N"))))
            Assert.Equal(HttpStatusCode.Created, stocked.StatusCode);
        await run.ExecuteAsync("BEGIN TRANSACTION; " + guard + " ROLLBACK TRANSACTION;");

        // SINAN-CEVAP 2026-12-09 (#1189 7564357876): the service line is in the card's own sales unit (here saat).
        var hour = SettingsUnitIdentitiesV1.Hour;
        using var created = await client.SendAsync(Post("SENTETIK-service-line", Json(ServiceProduct, unitId: hour),
            Guid.NewGuid().ToString("N")));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draftId = (await Result(created)).GetProperty("detail").GetProperty("draft").GetProperty("id").GetGuid();

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sales.DraftLines WHERE DraftId = @id AND ProductId = @product AND StockUnitCompanyId IS NULL "
            + "AND StockUnitId IS NULL AND StockUnitProfileId IS NULL AND StockUnitProfileVersion IS NULL AND SalesUnitId = @unit",
            ("@id", draftId), ("@product", ServiceProduct), ("@unit", hour)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sales.DraftLines WHERE ProductId = @product AND StockUnitId = @unit", ("@product", FixedProduct), ("@unit", FixedUnit)));
        Assert.Equal(inventoryBefore, await run.ScalarAsync<long>(InventoryRows));

        // The stored service line reads back through the real store.
        using (var detail = await client.GetAsync($"{Api.Endpoints.SalesEndpoints.DraftsPath}/{draftId:D}"))
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);

        // A half binding is refused by the table itself.
        var half = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE sales.DraftLines SET StockUnitId = @unit WHERE DraftId = @id", ("@unit", FixedUnit), ("@id", draftId)));
        Assert.Contains("CK_DraftLines_StockUnit", half.Message, StringComparison.Ordinal);

        // Down refuses while the service line exists, and the line is still there.
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52553, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftLines WHERE StockUnitId IS NULL"));
    }

    [SqlServerFact]
    public async Task A_service_line_is_stored_in_kg_and_saat_at_the_unit_scale_while_ton_is_refused_on_every_card()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<ISalesPartyAccountPortV1>();
            services.AddScoped<ISalesPartyAccountPortV1, SyntheticAccounts>();
            services.RemoveAll<ISettingsPrerequisiteProvider>();
            services.AddScoped<ISettingsPrerequisiteProvider, SyntheticSettings>();
            services.RemoveAll<IProductSalesEligibilityV1>();
            services.AddSingleton<SyntheticGate>();
            services.AddScoped<IProductSalesEligibilityV1, SyntheticProducts>();
            services.RemoveAll<ISettingsProductItemTypeSourceV1>();
            services.AddScoped<ISettingsProductItemTypeSourceV1, SyntheticItemTypes>();
        });
        var saver = await run.GrantAsync(TestUsers.CompanyA, CompanyA, DraftGrants);
        using var client = run.Factory.CreateClientFor(saver, CompanyA);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Remove("X-Correlation-Id");
        var inventoryBefore = await run.ScalarAsync<long>(InventoryRows);

        // SINAN-CEVAP 7568477609 ("Hizmette de kg olsun", replacing ton): kg carries 3 decimals and saat 2, stored exactly.
        foreach (var (unit, quantity, code, scale, kilogram) in new[]
                 {
                     (SettingsUnitIdentitiesV1.Kilogram, "2.125", "kg", 3, 1),
                     (SettingsUnitIdentitiesV1.Hour, "7.25", "saat", 2, 0),
                 })
        {
            using var created = await client.SendAsync(Post($"SENTETIK-service-{code}", Json(ServiceProduct, unitId: unit, quantity: quantity),
                Guid.NewGuid().ToString("N")));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var draftId = (await Result(created)).GetProperty("detail").GetProperty("draft").GetProperty("id").GetGuid();
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM sales.DraftLines WHERE DraftId = @id AND StockUnitId IS NULL AND OrderUnitId = @unit "
                + "AND OrderUnitCode = @code AND OrderUnitIsKilogram = @kilogram AND OrderUnitScale = @scale AND Quantity = @quantity "
                + "AND QuantityText = @text",
                ("@id", draftId), ("@unit", unit), ("@code", code), ("@scale", scale), ("@kilogram", kilogram),
                ("@quantity", decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture)), ("@text", quantity)));
            using var detail = await client.GetAsync($"{Api.Endpoints.SalesEndpoints.DraftsPath}/{draftId:D}");
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
            Assert.Equal(quantity, (await Result(detail)).GetProperty("lines")[0].GetProperty("quantity").GetString());
        }

        var drafts = await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.Drafts");
        // Beyond the unit's scale: refused, never rounded.
        using (var tooFine = await client.SendAsync(Post("SENTETIK-service-saat-too-fine",
                   Json(ServiceProduct, unitId: SettingsUnitIdentitiesV1.Hour, quantity: "7.255"), Guid.NewGuid().ToString("N"))))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, tooFine.StatusCode);
        // SINAN-CEVAP 7568477609: a ton answer (Settings has no ton profile any more) is refused on a service card too.
        using (var serviceTon = await client.SendAsync(Post("SENTETIK-service-ton",
                   Json(ServiceProduct, unitId: SettingsUnitIdentitiesV1.Tonne, quantity: "1"), Guid.NewGuid().ToString("N"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, serviceTon.StatusCode);
            Assert.Equal("unsupported_unit", (await Result(serviceTon)).GetProperty("code").GetString());
        }
        // SAT-D443 unchanged: a stocked card is never sold in ton.
        using (var stockedTon = await client.SendAsync(Post("SENTETIK-stocked-ton",
                   Json(FixedProduct, unitId: SettingsUnitIdentitiesV1.Tonne, quantity: "1"), Guid.NewGuid().ToString("N"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, stockedTon.StatusCode);
            Assert.Equal("unsupported_unit", (await Result(stockedTon)).GetProperty("code").GetString());
        }
        Assert.Equal(drafts, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.Drafts"));
        Assert.Equal(inventoryBefore, await run.ScalarAsync<long>(InventoryRows));
    }
}
