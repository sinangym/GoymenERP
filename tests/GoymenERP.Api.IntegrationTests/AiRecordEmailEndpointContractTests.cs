using GoymenERP.Api.Ai.Email;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.Errors;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

// Real Program route metadata, not SQL/account/provider/delivery acceptance.
public sealed class AiRecordEmailEndpointContractTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    [Theory]
    [InlineData("GetOwnAiRecordEmailRecipientV1", "GET", "/api/v1/ai/record-emails/recipient")]
    [InlineData("ClassifyOwnArchivedEmailReplyV1", "POST", "/api/v1/ai/record-emails/classify-reply")]
    [InlineData("PreviewAiRecordEmailV1", "POST", "/api/v1/ai/record-emails/preview")]
    [InlineData("GetOwnAiRecordEmailV1", "GET", "/api/v1/ai/record-emails/{operationId:guid}")]
    [InlineData("ApproveOwnAiRecordEmailV1", "POST", "/api/v1/ai/record-emails/{operationId:guid}/approve")]
    public void Native_routes_require_send_permission_and_expose_exact_typed_success(string name, string method, string path)
    {
        using var client = factory.CreateClient();
        var route = Assert.Single(factory.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>(), endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);
        Assert.Equal(path, route.RoutePattern.RawText);
        Assert.NotNull(route.Metadata.GetMetadata<PrivateNoStoreOnAuthorizationFailureMetadata>());
        Assert.Contains(method, route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
        Assert.Contains(route.Metadata.GetOrderedMetadata<IAuthorizeData>(), metadata => metadata.Policy == ErpPermissions.AiEmailSend);
        var success = Assert.Single(route.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>(), metadata => metadata.StatusCode == 200);
        Assert.Equal(name == "GetOwnAiRecordEmailRecipientV1" ? typeof(AiEndpoints.AiRecordEmailRecipientApiV1)
            : name == "ClassifyOwnArchivedEmailReplyV1" ? typeof(AiArchivedEmailClassificationV1)
            : name == "ApproveOwnAiRecordEmailV1" ? typeof(AiEmailReceiptV1) : typeof(AiEndpoints.AiRecordEmailPreviewApiV1), success.Type);
    }
    [Fact]
    public async Task Anonymous_native_email_read_is_denied_without_releasing_private_content()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/v1/ai/record-emails/recipient?partyId=11111111-1111-4111-8111-111111111111");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.DoesNotContain("recipient", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

}
