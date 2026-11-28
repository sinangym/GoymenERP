using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed class InventoryPhysicalAllocationV2EndpointContractTests
{
    [Theory]
    [InlineData("CreateInventoryPhysicalAllocationV2", "/api/v2/inventory/physical-allocations", 201)]
    [InlineData("ReleaseInventoryPhysicalAllocationV2", "/api/v2/inventory/physical-allocations/{allocationId:guid}/release", 200)]
    [InlineData("ChangeInventoryPhysicalAllocationV2", "/api/v2/inventory/physical-allocations/{allocationId:guid}/change", 200)]
    public async Task Base_routes_reuse_only_the_native_allocation_permission_and_versioned_error_contract(string name, string path, int status)
    {
        await using var factory = new GoymenErpApiFactory(); using var client = factory.CreateClient();
        using var health = await client.GetAsync("/health/live"); health.EnsureSuccessStatusCode();
        var endpoint = Assert.Single(factory.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>(),
            candidate => candidate.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);
        Assert.Equal(path, endpoint.RoutePattern.RawText);
        Assert.Equal(new[] { ErpPermissions.InventoryPhysicalAllocationWrite }, endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Where(data => !string.IsNullOrEmpty(data.Policy)).Select(data => data.Policy!));
        var statuses = endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Select(metadata => metadata.StatusCode).ToHashSet();
        Assert.All(new[] { status, 400, 401, 403, 404, 409, 415, 422, 503 }, value => Assert.Contains(value, statuses));
    }

    [Theory]
    [InlineData("quantityKg", "1")]
    [InlineData("productId", "11111111-1111-1111-1111-111111111111")]
    public void Base_wire_refuses_legacy_kg_and_caller_supplied_owner_product_proof(string member, string value)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?> {
            ["allocationId"] = Guid.NewGuid(), ["salesOrderId"] = Guid.NewGuid(), ["salesOrderLineId"] = Guid.NewGuid(),
            ["labelId"] = Guid.NewGuid(), ["expectedLabelVersion"] = "9007199254740993", ["quantity"] = "1", ["reason"] = "SENTETIK",
            ["reservedUntilUtc"] = null, [member] = value });
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CreateInventoryPhysicalAllocationRequestV2>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }
}
