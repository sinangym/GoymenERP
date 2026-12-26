using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Product.Infrastructure.PriceLists;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-020 on a REAL SQL Server: the released long product families, their "Ebat/kalınlık" row and their activation. SENTETIK / NOT_ENV; the
/// kg/m values are made up and name no real section.
/// </summary>
public sealed partial class ProductGlobalRuntimeSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// The kilograms-per-unit read that Sales, Inventory and Purchasing use gives an HEA 200 card no figure from an HEB 200 row, whether that
    /// row is refused at its save or already stands in the database, and gives the HEA 200 figure once the row is right.
    /// </summary>
    [SqlServerFact]
    public Task Another_section_of_the_same_size_is_not_saved_on_the_card_and_never_weighs_it_on_the_stock_and_sales_read() =>
        WithDatabaseAsync(async (factory, _) =>
        {
            using var client = factory.CreateClientFor("group-bootstrap-admin", CompanyA);
            var card = (await CreateLongAsync(client, "hea-create", "hea-profile",
                ("section-size", "200"), ("length-mm", 6000m), ("steel-grade", "S235JR"))).Card.Product.Id;
            await SqlAsync(factory.DatabaseConnectionString, """
                INSERT INTO product.ProductProfileWeightImports (CompanyId, Version, ImportId, SourceLabel, Reason, FileName, FileSha256, FileSizeBytes, DocumentId,
                    [RowCount], ImportedAtUtc, ImportedBy, CorrelationId)
                VALUES (@company, 1, NEWID(), N'SENTETIK KATALOG', N'SENTETIK', N'katalog.csv', REPLICATE('a', 64), 10, NEWID(), 2, SYSDATETIMEOFFSET(), N'sql', N'corr');
                INSERT INTO product.ProductProfileWeightLines (CompanyId, ImportVersion, [LineNo], SectionKind, KgPerMetre, ProfileSeries, ProfileSize)
                VALUES (@company, 1, 1, 'StructuralProfile', 4.2, 'HEA', '200'), (@company, 1, 2, 'StructuralProfile', 5, 'HEB', '200');
                """, ("@company", CompanyA));
            await using var scope = factory.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var accessor = services.GetRequiredService<IHttpContextAccessor>();
            var previous = accessor.HttpContext;
            try
            {
                accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
                    new Claim(GoymenClaimTypes.UserId, ActorId.ToString("D")),
                    new Claim(GoymenClaimTypes.CompanyAccess, CompanyA.ToString("D"))], "IsolatedSqlFixture")) };
                var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
                var user = services.GetRequiredService<ICurrentUser>();
                var product = services.GetRequiredService<ProductDbContext>();
                var dimensions = new ProductDimensionService(services.GetRequiredService<ProductPriceListDbContext>(), company, user,
                    new DimensionGrant(), services.GetRequiredService<IAuditEventCollector>(), TimeProvider.System, new ProductCardSectionReader(product));
                var fixture = new UnitConversionSourcePolicyFixture();
                var weight = new ProductTheoreticalKilogramsPerUnitReadPort(new ProductPurchaseUnitConversionService(company, user,
                    new SqlProductPurchaseReader(product, services.GetRequiredService<ProductReadStore>()), services.GetRequiredService<IProductDimensionReaderV1>(),
                    services.GetRequiredService<ISettingsPhysicalUnitSemanticsV1>(), new(fixture, company), fixture, new SqlProductFamilyDefinitionSource(product)), company);
                async Task<decimal?> KilogramsPerPieceAsync() =>
                    (await weight.ReadAsync(card, SettingsUnitIdentitiesV1.Piece, UnitConversionSourcePolicyFixture.On)).KilogramsPerUnit;
                Task<ProductDimensionResultV1> SetAsync(string version, string series, string key) => dimensions.SetAsync(card,
                    new(version, ProductDimensionSectionKindsV1.StructuralProfile, null, null, null, null, null, null, "SENTETIK gerekçe", series, "200"),
                    new(CompanyA, ActorId.ToString("D"), "corr-" + key, null, "Web", null, null, key));

                var refused = await SetAsync("0", "HEB", "section-heb");
                Assert.Equal((409, ProductDimensionProblemCodesV1.SectionMismatch), (refused.Answer.StatusCode, refused.Answer.Code));
                Assert.Equal("0", (await dimensions.GetAsync(card)).Version);

                // A row stored before this rule, or before the draft card changed its family.
                await SqlAsync(factory.DatabaseConnectionString, """
                    INSERT INTO product.ProductCardDimensions (ProductId, SectionKind, ProfileSeries, ProfileSize, Version, UpdatedAtUtc, UpdatedBy, UpdatedInCompanyId)
                    VALUES (@id, N'StructuralProfile', 'HEB', '200', 1, SYSDATETIMEOFFSET(), N'sql', @company);
                    """, ("@id", card), ("@company", CompanyA));
                Assert.Null(await KilogramsPerPieceAsync());
                var view = await dimensions.GetAsync(card);
                Assert.Equal((ProductDimensionCardMismatchV1.OtherSection, (decimal?)null, "HEB"), (view.CardMismatch, view.KgPerMetre, view.ProfileSeries));

                Assert.Equal(204, (await SetAsync("1", "HEA", "section-hea")).Answer.StatusCode);
                Assert.Equal(25.2m, await KilogramsPerPieceAsync());
                view = await dimensions.GetAsync(card);
                Assert.Equal(((string?)null, (decimal?)4.2m), (view.CardMismatch, view.KgPerMetre));
            }
            finally { accessor.HttpContext = previous; }
        });

    /// <summary>
    /// KIM-D130: the second card of the same family, measures, length, grade and finish is refused at its activation (422, nothing written), also
    /// when it became the same by a correction of the draft, and an active card cannot be corrected into another one. A card made inactive does not
    /// come back beside the card that replaced it.
    /// </summary>
    [SqlServerFact]
    public Task A_second_active_card_of_the_same_long_product_is_refused_on_activation_correction_and_reactivation() =>
        WithDatabaseAsync(async (factory, _) =>
        {
            using var client = factory.CreateClientFor("group-bootstrap-admin", CompanyA);
            Task<ProductMutationResponse> BarAsync(string key, decimal width) => CreateLongAsync(client, "twin-" + key, "flat-bar",
                ("thickness-mm", 5m), ("width-mm", width), ("length-mm", 6000m), ("steel-grade", "S235JR"));
            var first = await BarAsync("first", 40m);
            var twin = await BarAsync("twin", 40m);
            var other = await BarAsync("other", 50m);
            Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, first, "activation", new ActivateProductRequest("1"), "twin-first-on")).StatusCode);

            await AssertDuplicateAsync(factory, () => PostAsync(client, twin, "activation", new ActivateProductRequest("1"), "twin-twin-on"));

            // The draft of another width is corrected to 40 mm: it is the same product now.
            async Task<HttpStatusCode> CorrectAsync(ProductMutationResponse card, string version, decimal width, string key)
            {
                using var edit = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/products/{card.Card.Product.Id:D}/draft")
                {
                    Content = JsonContent.Create(new { expectedVersion = version, reason = "SENTETIK düzeltme",
                        changes = new { references = LongReferences("flat-bar", ("thickness-mm", 5m), ("width-mm", width), ("length-mm", 6000m), ("steel-grade", "S235JR")) } }),
                };
                edit.Headers.Add(ProductApiV1.IdempotencyHeader, key);
                using var response = await client.SendAsync(edit);
                return response.StatusCode;
            }

            Assert.Equal(HttpStatusCode.OK, await CorrectAsync(other, "1", 40m, "twin-other-correct"));
            await AssertDuplicateAsync(factory, () => PostAsync(client, other, "activation", new ActivateProductRequest("2"), "twin-other-on"));

            // An active card's measures are not corrected at all, so it can never run into another active card.
            Assert.Equal(HttpStatusCode.Conflict, await CorrectAsync(first, "2", 60m, "twin-first-correct"));

            Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, first, "deactivation", new ChangeProductLifecycleRequest("2", "SENTETIK"), "twin-first-off")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, twin, "activation", new ActivateProductRequest("1"), "twin-twin-on-2")).StatusCode);
            await AssertDuplicateAsync(factory, () => PostAsync(client, first, "reactivation", new ChangeProductLifecycleRequest("3", "SENTETIK"), "twin-first-back"));
        });

    /// <summary>Two drafts of one product activated at the same moment: exactly one becomes active, in every round.</summary>
    [SqlServerFact]
    public Task Two_concurrent_activations_of_the_same_long_product_leave_exactly_one_active_card() =>
        WithDatabaseAsync(async (factory, _) =>
        {
            using var client = factory.CreateClientFor("group-bootstrap-admin", CompanyA);
            using var second = factory.CreateClientFor("group-bootstrap-admin", CompanyA);
            for (var round = 1; round <= 5; round++)
            {
                var length = 6000m + round;
                Task<ProductMutationResponse> BarAsync(string key) => CreateLongAsync(client, $"race-{round}-{key}", "square-bar",
                    ("width-mm", 20m), ("length-mm", length), ("steel-grade", "S235JR"));
                var cards = new[] { await BarAsync("a"), await BarAsync("b") };
                var answers = await Task.WhenAll(PostAsync(client, cards[0], "activation", new ActivateProductRequest("1"), $"race-{round}-a-on"),
                    PostAsync(second, cards[1], "activation", new ActivateProductRequest("1"), $"race-{round}-b-on"));
                Assert.Equal([HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity], answers.Select(answer => answer.StatusCode).Order());
                Assert.Equal(1, await CountActiveAsync(factory.DatabaseConnectionString, cards.Select(card => card.Card.Product.Id)));
            }
        });

    private sealed class DimensionGrant : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(companyId == CompanyA && permission == ProductDimensionPermissionsV1.Manage
                ? new PermissionScope(true, true, new HashSet<string>(StringComparer.Ordinal) { "SYNTHETIC-DIMENSION" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
    }

    private static async Task AssertDuplicateAsync(SqlServerRelationalApiFactory factory, Func<Task<HttpResponseMessage>> call)
    {
        var before = await SnapshotAsync(factory.DatabaseConnectionString);
        using var refused = await call();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        var error = Assert.Single((await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").EnumerateArray());
        Assert.Equal(("familyId", ProductFamilyPolicyCodesV1.TechnicalDuplicate), (error.GetProperty("field").GetString(), error.GetProperty("code").GetString()));
        Assert.Equal(before, await SnapshotAsync(factory.DatabaseConnectionString));
    }

    private static ProductReferences LongReferences(string family, params (string Key, object Value)[] attributes)
    {
        var definition = ProductReleasedTechnicalDefinitionV1.Definition();
        var id = definition.Families.Single(item => item.Code == family).Id;
        var template = definition.Templates.Single(item => item.FamilyIds.Contains(id));
        return new(template.Id, template.Version, attributes.ToDictionary(item => item.Key, item => JsonSerializer.SerializeToElement(item.Value), StringComparer.Ordinal),
            new(Stock: SettingsUnitIdentitiesV1.Kilogram, Sales: SettingsUnitIdentitiesV1.Piece));
    }

    private static async Task<ProductMutationResponse> CreateLongAsync(HttpClient client, string key, string family, params (string Key, object Value)[] attributes)
    {
        using var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/products")
        {
            Content = JsonContent.Create(new CreateProductDraftRequest("SENTETIK " + key, ProductInitialCodeGroupV1.HadGroupId,
                FamilyId: ProductReleasedTechnicalDefinitionV1.Definition().Families.Single(item => item.Code == family).Id, References: LongReferences(family, attributes))),
        };
        create.Headers.Add(ProductApiV1.IdempotencyHeader, key);
        using var response = await client.SendAsync(create);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProductMutationResponse>())!;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, ProductMutationResponse card, string action, object body, string key)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/products/{card.Card.Product.Id:D}/{action}") { Content = JsonContent.Create(body, body.GetType()) };
        message.Headers.Add(ProductApiV1.IdempotencyHeader, key);
        return client.SendAsync(message);
    }

    private static async Task SqlAsync(string connectionString, string text, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<int> CountActiveAsync(string connectionString, IEnumerable<Guid> cards)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM product.Products WHERE Lifecycle = 1 AND Id IN (SELECT CONVERT(uniqueidentifier, value) FROM STRING_SPLIT(@ids, ','))";
        command.Parameters.AddWithValue("@ids", string.Join(',', cards));
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
