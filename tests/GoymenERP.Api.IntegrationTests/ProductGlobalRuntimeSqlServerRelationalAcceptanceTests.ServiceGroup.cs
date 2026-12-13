using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// B2c-1, SINAN-CEVAP 2026-12-09 on Issue #1189 (comment 7560369948; KIM-D67, KIM-D108, KIM-D125, DEC-PRD-010) on a REAL
/// SQL Server through the real host: (5) a family-less SAC card cannot be reactivated (the same 422 as its first
/// activation, nothing written) while a family-less HZM card can; (1)(2)(3) an HZM card is saved and activated with no
/// stock unit and its own service units, a stock unit or a non-service unit on it is refused, and the real sales
/// eligibility answers it with a null stock unit over the approved Settings profile. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class ProductGlobalRuntimeSqlServerRelationalAcceptanceTests
{
    private static readonly DateOnly ServiceSaleDay = new(2026, 12, 9);

    [SqlServerFact]
    public Task A_family_less_stockable_card_is_not_reactivated_and_nothing_changes_while_a_family_less_service_card_is() =>
        WithDatabaseAsync(async (factory, _) =>
        {
            using var client = factory.CreateClientFor("group-bootstrap-admin", CompanyA);
            var sac = await CreateServiceGroupCardAsync(client, ProductInitialCodeGroupV1.SacGroupId, "b2c-reactivate-sac", null);
            var hzm = await CreateServiceGroupCardAsync(client, ProductInitialCodeGroupV1.HzmGroupId, "b2c-reactivate-hzm", null);
            // A card that became Active before the family rule (or by a past path) and was then deactivated: Inactive, v3.
            await using (var sql = new SqlConnection(factory.DatabaseConnectionString))
            {
                await sql.OpenAsync();
                await using var legacy = sql.CreateCommand();
                legacy.CommandText = "UPDATE [product].[Products] SET [Lifecycle] = 2, [Version] = 3 WHERE [Id] IN (@sac, @hzm);";
                legacy.Parameters.AddWithValue("@sac", sac);
                legacy.Parameters.AddWithValue("@hzm", hzm);
                Assert.Equal(2, await legacy.ExecuteNonQueryAsync());
            }

            var before = await SnapshotAsync(factory.DatabaseConnectionString);
            using (var stale = await ReactivateAsync(client, sac, "2", "b2c-reactivate-sac-stale"))
            {
                // A stale version still answers first, as on the activation path.
                Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
                Assert.Equal(ProductApiV1.VersionConflict, (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
            }
            using (var refused = await ReactivateAsync(client, sac, "3", "b2c-reactivate-sac-current"))
            {
                Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
                var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal(ProductApiV1.ValidationFailed, problem.GetProperty("code").GetString());
                var error = Assert.Single(problem.GetProperty("errors").EnumerateArray());
                Assert.Equal(("familyId", ProductFamilyPolicyCodesV1.RequiredForActivation),
                    (error.GetProperty("field").GetString(), error.GetProperty("code").GetString()));
            }
            Assert.Equal(before, await SnapshotAsync(factory.DatabaseConnectionString));

            using var reactivated = await ReactivateAsync(client, hzm, "3", "b2c-reactivate-hzm-current");
            Assert.Equal(HttpStatusCode.OK, reactivated.StatusCode);
            var body = (await reactivated.Content.ReadFromJsonAsync<ProductMutationResponse>())!;
            Assert.Equal(("Active", "4"), (body.Card.Product.Lifecycle, body.Card.Product.Version));
        });

    [SqlServerFact]
    public Task A_service_card_has_no_stock_unit_activates_without_a_family_and_is_sellable_with_a_null_stock_unit() =>
        WithDatabaseAsync(async (factory, _) =>
        {
            using var client = factory.CreateClientFor("group-bootstrap-admin", CompanyA);

            // A stock unit, a family or a unit outside kg/sefer/saat/adet (SINAN-CEVAP 7568477609 replaced ton with kg) on an HZM card
            // is refused; nothing is stored.
            var empty = await SnapshotAsync(factory.DatabaseConnectionString);
            using (var stocked = await PostServiceGroupCardAsync(client, ProductInitialCodeGroupV1.HzmGroupId, "b2c-hzm-stock",
                       new(Stock: SettingsUnitIdentitiesV1.Kilogram, Sales: SettingsUnitIdentitiesV1.Piece)))
            {
                Assert.Equal(HttpStatusCode.BadRequest, stocked.StatusCode);
                Assert.Equal(["references.units.stock:invalid_reference"], await ServiceGroupErrorsAsync(stocked));
            }
            using (var tonne = await PostServiceGroupCardAsync(client, ProductInitialCodeGroupV1.HzmGroupId, "b2c-hzm-ton",
                       new(Purchase: SettingsUnitIdentitiesV1.Tonne, Sales: SettingsUnitIdentitiesV1.Metre)))
            {
                Assert.Equal(HttpStatusCode.BadRequest, tonne.StatusCode);
                Assert.Equal(["references.units.purchase:invalid_reference", "references.units.sales:invalid_reference"],
                    await ServiceGroupErrorsAsync(tonne));
            }
            Assert.Equal(empty, await SnapshotAsync(factory.DatabaseConnectionString));

            var service = await CreateServiceGroupCardAsync(client, ProductInitialCodeGroupV1.HzmGroupId, "b2c-hzm-card",
                new(Purchase: SettingsUnitIdentitiesV1.Trip, Sales: SettingsUnitIdentitiesV1.Piece));
            using (var activated = await client.SendAsync(Keyed(HttpMethod.Post, $"/api/v1/products/{service:D}/activation",
                       new ActivateProductRequest("1"), "b2c-hzm-card-activate")))
            {
                Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
                var card = (await activated.Content.ReadFromJsonAsync<ProductMutationResponse>())!.Card;
                Assert.Equal(("Active", "2", null), (card.Product.Lifecycle, card.Product.Version, card.Product.FamilyId));
                Assert.Null(card.References.Units!.Stock);
                Assert.Equal((SettingsUnitIdentitiesV1.Trip, SettingsUnitIdentitiesV1.Piece),
                    (card.References.Units.Purchase, card.References.Units.Sales));
            }

            // The real eligibility chain over the stored card and the approved Settings profiles of the company.
            await using var scope = factory.Services.CreateAsyncScope();
            var context = new CompanyContext();
            context.Set(CompanyA);
            var user = new ServiceGroupUser(CompanyA);
            var product = scope.ServiceProvider.GetRequiredService<ProductDbContext>();
            var eligibility = new ProductSalesEligibilityService(context, user, new ServiceGroupGrant(CompanyA),
                new ProductReadStore(product), new ProductFamilyRequirementPolicyV2(new SqlProductFamilyDefinitionSource(product)),
                new ProductUnitProfileAdapter(new ApprovedSettingsPrerequisiteProvider(context, user), context));

            var answer = await eligibility.EvaluateAsync(new(service, "2", SettingsUnitIdentitiesV1.Piece, ServiceSaleDay), default);

            Assert.Empty(answer.Errors);
            var snapshot = Assert.IsType<ProductSalesSnapshotV1>(answer.Snapshot);
            Assert.Null(snapshot.StockUnit);
            Assert.Equal((service, "2", CompanyA, SettingsUnitIdentitiesV1.Piece, ApprovedUnitProfileCatalog.GdcPieceV1.ProfileId, "1"),
                (snapshot.ProductId, snapshot.ProductVersion, snapshot.SalesUnit.CompanyId, snapshot.SalesUnit.UnitId,
                    snapshot.SalesUnit.ProfileId, snapshot.SalesUnit.Version));
            Assert.Equal(snapshot.SalesUnit, snapshot.OrderUnit);
        });

    private static HttpRequestMessage Keyed(HttpMethod method, string path, object body, string key)
    {
        var message = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        message.Headers.Add(ProductApiV1.IdempotencyHeader, key);
        return message;
    }

    private static Task<HttpResponseMessage> ReactivateAsync(HttpClient client, Guid id, string version, string key) =>
        client.SendAsync(Keyed(HttpMethod.Post, $"/api/v1/products/{id:D}/reactivation",
            new ChangeProductLifecycleRequest(version, "SENTETIK yeniden etkinlestirme"), key));

    private static Task<HttpResponseMessage> PostServiceGroupCardAsync(HttpClient client, Guid groupId, string key,
        ProductUnitReferences? units) =>
        client.SendAsync(Keyed(HttpMethod.Post, "/api/v1/products", new CreateProductDraftRequest($"SENTETIK {key}", groupId,
            Roles: new(Purchasable: new(true, "manual"), Sellable: new(true, "manual")),
            References: units is null ? null : new ProductReferences(Units: units)), key));

    private static async Task<Guid> CreateServiceGroupCardAsync(HttpClient client, Guid groupId, string key,
        ProductUnitReferences? units)
    {
        using var created = await PostServiceGroupCardAsync(client, groupId, key, units);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<ProductMutationResponse>())!.Card.Product.Id;
    }

    private static async Task<string[]> ServiceGroupErrorsAsync(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ProductApiV1.ValidationFailed, problem.GetProperty("code").GetString());
        return [.. problem.GetProperty("errors").EnumerateArray()
            .Select(error => $"{error.GetProperty("field").GetString()}:{error.GetProperty("code").GetString()}").Order(StringComparer.Ordinal)];
    }

    private sealed class ServiceGroupGrant(Guid company) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(companyId == company && permission == ProductPermissionManifestV1.OperationalSelectionRead
                ? new PermissionScope(true, true, new HashSet<string>(StringComparer.Ordinal) { "SYNTHETIC-SELECTION" },
                    new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
    }

    private sealed class ServiceGroupUser(Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "synthetic-service-seller";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
