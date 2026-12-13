using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// B2a on a REAL SQL Server: one card with no family in a stock-display batch is refused on its own
/// <c>familyId</c> field and keeps its exact identity, while a complete cut-sheet card read in the same batch keeps
/// its technical facts. Before, the family-less card turned the whole batch into 503. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class ProductGlobalRuntimeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task A_family_less_card_is_refused_alone_in_a_stock_display_batch_and_the_complete_card_keeps_its_facts() =>
        WithDatabaseAsync(async (factory, _) =>
        {
            using var client = factory.CreateClientFor("group-bootstrap-admin", CompanyA);

            async Task<ProductMutationResponse> CreateAsync(CreateProductDraftRequest draft, string key)
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/products")
                { Content = JsonContent.Create(draft) };
                message.Headers.Add(ProductApiV1.IdempotencyHeader, key);
                using var response = await client.SendAsync(message);
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                return (await response.Content.ReadFromJsonAsync<ProductMutationResponse>())!;
            }

            // Drafts are enough: the stock-display read projects any stored version, lifecycle is not its question.
            var familyLess = await CreateAsync(new CreateProductDraftRequest(
                "SENTETIK ailesiz kart", ProductInitialCodeGroupV1.SacGroupId), "product-b2a-familyless-batch");
            var complete = await CreateAsync(new CreateProductDraftRequest(
                "SENTETIK S235JR 3 x 1250 x 2500 kesilmis sac", ProductInitialCodeGroupV1.SacGroupId,
                FamilyId: ProductInitialTechnicalDefinitionV1.HotRolledCutSheetPlateFamilyId,
                References: new ProductReferences(ProductInitialTechnicalDefinitionV1.HotRolledCutSheetPlateTemplateId, "1",
                    new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                    {
                        ["thickness-mm"] = JsonSerializer.SerializeToElement(3m),
                        ["width-mm"] = JsonSerializer.SerializeToElement(1250m),
                        ["length-mm"] = JsonSerializer.SerializeToElement(2500m),
                        ["steel-grade"] = JsonSerializer.SerializeToElement("S235JR"),
                        ["coating"] = JsonSerializer.SerializeToElement("uncoated"),
                    },
                    new(Stock: SettingsUnitIdentitiesV1.Kilogram, Sales: SettingsUnitIdentitiesV1.Kilogram))),
                "product-b2a-complete-batch");
            Assert.Null(familyLess.Card.Product.FamilyId);

            await using var readScope = factory.Services.CreateAsyncScope();
            var product = readScope.ServiceProvider.GetRequiredService<ProductDbContext>();
            Assert.True(product.Database.IsSqlServer());
            var service = new ProductStockDisplayReferenceService(
                new StockDisplayFixtureCompany(),
                new StockDisplayFixtureUser(),
                new StockDisplayFixtureAuthority(),
                new ProductReadStore(product),
                new SqlProductFamilyDefinitionSource(product));

            var batch = await ((IProductStockDisplayReferencesV2)service).ReadAsync(new([
                new(familyLess.Card.Product.Id, familyLess.Card.Product.Version),
                new(complete.Card.Product.Id, complete.Card.Product.Version),
            ]));

            Assert.Collection(batch.Items,
                refused =>
                {
                    Assert.Equal((familyLess.Card.Product.Id, familyLess.Card.Product.Code),
                        (refused.Identity!.ProductId, refused.Identity.Code));
                    Assert.Null(refused.Technical);
                    Assert.Equal(new ProductFieldError(ProductFamilyDefinitionRulesV2.FamilyIdField,
                        ProductFamilyPolicyCodesV1.Required), Assert.Single(refused.Errors));
                },
                answered =>
                {
                    Assert.Empty(answered.Errors);
                    Assert.Equal(complete.Card.Product.Id, answered.Identity!.ProductId);
                    Assert.Equal((ProductInitialTechnicalDefinitionV1.HotRolledCutSheetPlateFamilyId, 3m, 1250m, 2500m),
                        (answered.Technical!.Family.FamilyId, answered.Technical.ThicknessMm, answered.Technical.WidthMm,
                            answered.Technical.LengthMm));
                });
        });
}
