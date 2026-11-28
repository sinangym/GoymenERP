using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed class InventoryTransferBaseV2EndpointContractTests
{
    [Theory]
    [InlineData("GetInventoryTransferV2", "/api/v2/inventory/transfers/{transferId:guid}", InventoryPermissionManifestV1.StockTransferWrite, false)]
    [InlineData("PlanInventoryTransferV2", "/api/v2/inventory/transfers/", InventoryPermissionManifestV1.StockTransferWrite, true)]
    [InlineData("DispatchInventoryTransferV2", "/api/v2/inventory/transfers/{transferId:guid}/dispatch", InventoryPermissionManifestV1.StockTransferWrite, true)]
    [InlineData("CancelInventoryTransferDispatchV2", "/api/v2/inventory/transfers/{transferId:guid}/cancel-dispatch", InventoryPermissionManifestV1.StockTransferCancel, true)]
    [InlineData("AcceptInventoryTransferLineV2", "/api/v2/inventory/transfers/{transferId:guid}/receive-lines/{lineId:guid}", InventoryPermissionManifestV1.StockTransferWrite, true)]
    [InlineData("ReverseInventoryTransferV2", "/api/v2/inventory/transfers/{transferId:guid}/reverse", InventoryPermissionManifestV1.StockTransferWrite, true)]
    [InlineData("GetInventoryTransferReceiptDocumentV2", "/api/v2/inventory/transfer-receipt-documents/{documentId:guid}", InventoryPermissionManifestV1.StockTransferWrite, false)]
    [InlineData("ListInventoryTransferReceiptDocumentsV2", "/api/v2/inventory/transfer-receipt-documents/by-transfer/{transferId:guid}", InventoryPermissionManifestV1.StockTransferWrite, false)]
    [InlineData("CreateInventoryTransferReceiptDocumentV2", "/api/v2/inventory/transfer-receipt-documents/", InventoryPermissionManifestV1.StockTransferWrite, true)]
    [InlineData("FinalizeInventoryTransferReceiptDocumentV2", "/api/v2/inventory/transfer-receipt-documents/{documentId:guid}/finalize", InventoryPermissionManifestV1.StockTransferWrite, true)]
    public async Task Typed_V2_route_has_exact_native_authority_company_privacy_and_idempotency(string name, string path, string permission, bool command)
    {
        await using var factory = new GoymenErpApiFactory();
        using var client = factory.CreateClient(); using var health = await client.GetAsync("/health/live");
        health.EnsureSuccessStatusCode();
        var route = factory.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Single(endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);
        Assert.Equal(path.TrimEnd('/'), route.RoutePattern.RawText!.TrimEnd('/'));
        Assert.NotNull(route.Metadata.GetMetadata<RequiresCompanyContextAttribute>());
        Assert.NotNull(route.Metadata.GetMetadata<PrivateNoStoreOnAuthorizationFailureMetadata>());
        Assert.Contains(route.Metadata.GetOrderedMetadata<IAuthorizeData>(), data => data.Policy == permission);
        Assert.Equal(command, route.Metadata.Any(metadata => metadata.GetType().Name == "IdempotentCommandMetadata"));
        var statuses = route.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Select(metadata => metadata.StatusCode).ToHashSet();
        foreach (var status in new[] { 200, 400, 401, 403, 404, 503 }) Assert.Contains(status, statuses);
        if (command) Assert.Contains(409, statuses);
    }
}
