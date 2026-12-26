using System.Net;
using System.Net.Http.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Infrastructure.Seeding;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Domain.PriceLists;
using GoymenERP.Modules.Product.Infrastructure.PriceLists;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-039 (KLN-D152): the product list and the price list list as files, through the real API on real SQL Server. SENTETIK / NOT_ENV.</summary>
public sealed partial class ProductGlobalRuntimeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Product_and_price_lists_leave_with_their_filters_and_read_rights_and_without_any_price() => WithDatabaseAsync(async (factory, _) =>
    {
        using var client = factory.CreateClientFor("group-bootstrap-admin", CompanyA);
        using var denied = factory.CreateClientFor("company-a-user", CompanyA);
        for (var number = 1; number <= 103; number++)
        {
            using var created = await CreateAsync(client, "list-export-" + number, number % 50 == 0 ? $"SENTETIK Levha {number}" : $"SENTETIK Boru {number}");
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        // More rows than one page of the read, then the filter and the sort of the screen.
        var all = await ListExportEvidence.CsvAsync(client, "/api/v1/products/export?format=csv");
        Assert.Equal((104, "Kod,Ad,Grup,Aile,Birim,ADET birimi,Durum"), (all.Length, all[0]));
        Assert.Equal(103, all.Skip(1).Distinct(StringComparer.Ordinal).Count());
        Assert.EndsWith(",Isolated SQL product group,,,Yok,Taslak", all[1], StringComparison.Ordinal);
        var filtered = await ListExportEvidence.CsvAsync(client, "/api/v1/products/export?format=csv&q=Levha&lifecycle=Draft&sort=name&direction=desc");
        Assert.Equal(["SENTETIK Levha 50", "SENTETIK Levha 100"], filtered.Skip(1).Select(line => line.Split(',')[1]));

        // The list and its file resolve the card's own units: kg in stock, and whether the card has the ADET unit.
        using (var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/products")
        {
            Content = JsonContent.Create(new CreateProductDraftRequest("SENTETIK Uzun Profil", GroupId, References: new ProductReferences(
                Units: new ProductUnitReferences(Stock: SettingsUnitIdentitiesV1.Kilogram, Sales: SettingsUnitIdentitiesV1.Piece)))),
        })
        {
            message.Headers.Add("Idempotency-Key", "list-export-unit");
            using var created = await client.SendAsync(message);
            Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        }

        var screen = (await client.GetFromJsonAsync<ProductPage>("/api/v1/products?q=Uzun"))!;
        Assert.Equal(("kg", true), (Assert.Single(screen.Items).Labels.PrimaryStockUnit, screen.Items[0].Labels.HasPieceUnit));
        var units = await ListExportEvidence.CsvAsync(client, "/api/v1/products/export?format=csv&q=Uzun");
        Assert.EndsWith(",kg,Var,Taslak", Assert.Single(units.Skip(1)), StringComparison.Ordinal);

        var product = await AnyProductIdAsync(factory.DatabaseConnectionString);
        await SeedPriceListAsync(factory, CompanyA, "SENTETIK Liste A", product);
        await SeedPriceListAsync(factory, CompanyB, "SENTETIK Liste B", product);
        using var priceReader = factory.CreateClientFor("company-a-user", CompanyA);
        var lists = await ListExportEvidence.CsvAsync(priceReader, "/api/v1/price-lists/export?format=csv");
        Assert.Equal(["Liste,Para birimi,Kapsam,Geçerli sürüm,Geçerlilik başlangıcı,Taslak sürüm,Sürüm sayısı", "SENTETIK Liste A,TRY,Şirket geneli,,,1,1"], lists);
        Assert.DoesNotContain(lists, line => line.Contains("987654", StringComparison.Ordinal));

        foreach (var (asked, path, status) in new[]
        {
            (client, "/api/v1/products/export", HttpStatusCode.BadRequest), (client, "/api/v1/products/export?format=pdf", HttpStatusCode.BadRequest),
            (client, "/api/v1/products/export?format=csv&pageSize=10", HttpStatusCode.BadRequest),
            (client, "/api/v1/products/export?format=csv&sort=price", HttpStatusCode.BadRequest),
            (client, "/api/v1/products/export?format=csv&companyId=" + CompanyB, HttpStatusCode.BadRequest),
            (denied, "/api/v1/products/export?format=csv", HttpStatusCode.Forbidden),
            (priceReader, "/api/v1/price-lists/export?format=csv&cursor=x", HttpStatusCode.BadRequest),
        })
        {
            await ListExportEvidence.RefusedAsync(asked, path, status);
        }

        using var viewer = factory.CreateClientFor(TestUsers.CompanyAViewer, CompanyA);
        await ListExportEvidence.RefusedAsync(viewer, "/api/v1/price-lists/export?format=csv", HttpStatusCode.Forbidden);

        Assert.Equal(
        [
            ("list.urunler", 103, "{}", "product.master.read"),
            ("list.urunler", 2, """{"direction":"desc","lifecycle":"Draft","q":"Levha","sort":"name"}""", "product.master.read"),
            ("list.urunler", 1, """{"q":"Uzun"}""", "product.master.read"),
            ("list.fiyat-listeleri", 1, "{}", "product.price-lists.read"),
        ], (await ListExportEvidence.RecordsAsync(factory.DatabaseConnectionString)).Select(record => (record.List, record.Rows, record.Filters, record.Right)));
    }, services => services.PostConfigure<IdentitySeedOptions>(options =>
        // Test-only grant on the disposable database.
        options.Roles.Single(role => role.Code == "ORGANIZATION_OPERATOR").Permissions.Add(ErpPermissions.ProductPriceListsRead)));

    private static async Task<Guid> AnyProductIdAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT TOP (1) [Id] FROM [product].[Products]", connection);
        return (Guid)(await command.ExecuteScalarAsync())!;
    }

    private static async Task SeedPriceListAsync(SqlServerRelationalApiFactory factory, Guid company, string name, Guid product)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
        var database = scope.ServiceProvider.GetRequiredService<ProductPriceListDbContext>();
        var (list, now, actor) = (Guid.NewGuid(), DateTimeOffset.UtcNow, ActorId.ToString("D"));
        database.PriceLists.Add(new PriceListRow
        {
            Id = list, CompanyId = company, Name = name, CurrencyCode = "TRY", Channel = (int)PriceListChannel.Sales, VatBasis = (int)PriceListVatBasis.ExcludingVat,
            ScopeKind = (int)PriceListScope.Company.Kind, Version = 1, CreatedAtUtc = now, UpdatedAtUtc = now, CreatedBy = actor, CorrelationId = "sentetik",
        });
        database.Versions.Add(new PriceListVersionRow
        {
            CompanyId = company, PriceListId = list, VersionNo = 1, VersionId = Guid.NewGuid(), ValidFrom = new DateOnly(2026, 1, 1),
            State = (int)PriceListVersionState.Draft, CreatedAtUtc = now, CreatedBy = actor, PreparerActorIdsJson = $"[\"{actor}\"]",
        });
        database.Lines.Add(new PriceListLineRow
        {
            CompanyId = company, PriceListId = list, VersionNo = 1, LineNo = 1, LineId = Guid.NewGuid(), ProductId = product, PriceUnitId = Guid.NewGuid(),
            UnitPrice = 987654m,
        });
        await database.SaveChangesAsync();
    }
}
