using System.Net;
using System.Text;
using GoymenERP.Api.Ai.Pilot;
using GoymenERP.Api.Errors;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AiExternalReadPilotEndpointTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    [Fact]
    public void Native_read_endpoint_is_current_user_company_scoped_and_does_not_activate_policy_or_protocol()
    {
        using var client = factory.CreateClient();
        var endpoint = Assert.Single(factory.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>(), route => route.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == "ReadExternalAiPilotToolV1");
        Assert.Equal("/api/v1/ai/external-read-pilot/read", endpoint.RoutePattern.RawText);
        Assert.Equal(["POST"], endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
        Assert.Contains(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(), x => x.Policy == ErpPermissions.AiPanelUse);
        Assert.NotNull(endpoint.Metadata.GetMetadata<PrivateNoStoreOnAuthorizationFailureMetadata>());
        using var scope = factory.Services.CreateScope();
        Assert.IsType<ConfiguredAiExternalReadPilotPolicyV1>(scope.ServiceProvider.GetRequiredService<IAiExternalReadPilotPolicyV1>());
        var options = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiExternalReadPilotOptionsV1>>().Value;
        Assert.False(options.Enabled); Assert.Empty(options.Policies);
    }

    [Fact]
    public async Task Anonymous_read_never_receives_external_tool_content_and_is_private()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ai/external-read-pilot/read")
        { Content = new StringContent("{\"toolId\":\"counterparty.role-counts.v1\",\"toolVersion\":\"1\",\"arguments\":{}}", Encoding.UTF8, "application/json") };
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }
}
