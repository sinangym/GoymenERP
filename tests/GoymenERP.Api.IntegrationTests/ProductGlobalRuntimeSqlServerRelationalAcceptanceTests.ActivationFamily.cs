using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SINAN-CEVAP 2026-12-09 on Issue #1189 ("Aile gelmeden aktif olmasın"; KIM-D108, DEC-PRD-010) on a REAL SQL Server:
/// a family-less card of a stockable group (SAC, BRP, INS, HAD) is created as a draft but its activation is refused
/// with 422 <c>familyId</c> <c>product_family_required_for_activation</c> and nothing changes; a family-less HRD card
/// (not named by the decision) still activates. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class ProductGlobalRuntimeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task A_family_less_card_of_a_stockable_group_stays_a_draft_and_a_family_less_scrap_card_still_activates() =>
        WithDatabaseAsync(async (factory, _) =>
        {
            using var client = factory.CreateClientFor("group-bootstrap-admin", CompanyA);

            async Task<ProductMutationResponse> CreateAsync(Guid groupId, string key)
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/products")
                { Content = JsonContent.Create(new CreateProductDraftRequest($"SENTETIK ailesiz {key}", groupId)) };
                message.Headers.Add(ProductApiV1.IdempotencyHeader, key);
                using var response = await client.SendAsync(message);
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                return (await response.Content.ReadFromJsonAsync<ProductMutationResponse>())!;
            }

            async Task<HttpResponseMessage> ActivateAsync(Guid productId, string key)
            {
                var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/products/{productId:D}/activation")
                { Content = JsonContent.Create(new ActivateProductRequest("1")) };
                message.Headers.Add(ProductApiV1.IdempotencyHeader, key);
                return await client.SendAsync(message);
            }

            foreach (var groupId in new[]
                     {
                         ProductInitialCodeGroupV1.SacGroupId, ProductInitialCodeGroupV1.BrpGroupId,
                         ProductInitialCodeGroupV1.InsGroupId, ProductInitialCodeGroupV1.HadGroupId,
                     })
            {
                var created = await CreateAsync(groupId, $"b2b-stockable-{groupId:N}");
                Assert.Equal(("Draft", "1"), (created.Card.Product.Lifecycle, created.Card.Product.Version));
                var before = await SnapshotAsync(factory.DatabaseConnectionString);
                using var refused = await ActivateAsync(created.Card.Product.Id, $"b2b-stockable-activate-{groupId:N}");
                Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
                var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal(ProductApiV1.ValidationFailed, problem.GetProperty("code").GetString());
                var error = Assert.Single(problem.GetProperty("errors").EnumerateArray());
                Assert.Equal(("familyId", ProductFamilyPolicyCodesV1.RequiredForActivation),
                    (error.GetProperty("field").GetString(), error.GetProperty("code").GetString()));
                Assert.Equal(before, await SnapshotAsync(factory.DatabaseConnectionString));
            }

            var scrap = await CreateAsync(ProductInitialCodeGroupV1.HrdGroupId, "b2b-scrap-familyless");
            using var activated = await ActivateAsync(scrap.Card.Product.Id, "b2b-scrap-familyless-activate");
            Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
            var body = (await activated.Content.ReadFromJsonAsync<ProductMutationResponse>())!;
            Assert.Equal(("Active", "2"), (body.Card.Product.Lifecycle, body.Card.Product.Version));
        });
}
