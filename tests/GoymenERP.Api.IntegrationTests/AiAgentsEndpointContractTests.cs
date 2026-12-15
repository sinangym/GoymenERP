using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AI-D81/AI-D87: the actual host maps <c>GET /api/v1/ai/agents</c> behind authentication and the server company context,
/// answers without a session or company with the declared problems, and with the shipped (closed) flags answers AI off.
/// </summary>
public sealed class AiAgentsEndpointContractTests
{
    private const string Path = "/api/v1/ai/agents";

    [Fact]
    public async Task The_actual_host_maps_the_agents_snapshot_behind_authentication()
    {
        await using var factory = new GoymenErpApiFactory();
        using var client = factory.CreateClient();
        var route = Assert.Single(factory.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>(), endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == "GetAiAgentsV1");
        Assert.Equal(Path, route.RoutePattern.RawText);
        Assert.NotEmpty(route.Metadata.GetOrderedMetadata<IAuthorizeData>());
        var statuses = route.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Select(item => item.StatusCode).ToHashSet();
        Assert.Subset(statuses, new HashSet<int> { 200, 400, 401 });
    }

    [Fact]
    public async Task Without_a_session_the_answer_is_unauthorized()
    {
        await using var factory = new GoymenErpApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(Path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Without_a_company_context_the_request_is_refused()
    {
        await using var factory = new GoymenErpApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Add("X-Development-User", TestUsers.CompanyA);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task With_the_shipped_configuration_ai_is_off_and_no_agent_is_open()
    {
        await using var factory = new GoymenErpApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Add("X-Development-User", TestUsers.CompanyA);
        request.Headers.Add("X-Company-Id", TestCompanyIds.CompanyA.ToString("D"));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("ai-agents.v1", body.RootElement.GetProperty("contractVersion").GetString());
        Assert.False(body.RootElement.GetProperty("aiOn").GetBoolean());
        Assert.All(body.RootElement.GetProperty("agents").EnumerateArray(),
            agent => Assert.True(agent.GetProperty("useNormalForm").GetBoolean()));
    }
}
