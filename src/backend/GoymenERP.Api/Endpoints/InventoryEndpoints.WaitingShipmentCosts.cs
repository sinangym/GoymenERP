using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.Endpoints;

public static partial class InventoryEndpoints
{
    /// <summary>The shipments that left without a cost. Optional query: <c>after</c>, the previous page's <c>nextAfter</c>.</summary>
    private static void MapWaitingShipmentCostEndpoint(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(InventoryWaitingShipmentCostApiV1.Path, async (
                HttpContext httpContext,
                IInventoryWaitingShipmentCostListV1 list,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var query = httpContext.Request.Query;
                Guid after = default;
                if (query.Keys.Any(name => name != "after") || query.TryGetValue("after", out var values)
                    && (values.Count != 1 || !Guid.TryParseExact(values[0], "D", out after)))
                {
                    return ShortageWarningProblem(StatusCodes.Status400BadRequest, InventoryWaitingShipmentCostCodesV1.InvalidQuery);
                }

                try
                {
                    return Results.Ok(await list.ReadAsync(query.Count == 0 ? null : after, cancellationToken));
                }
                catch (InventoryWaitingShipmentCostException exception)
                {
                    return ShortageWarningProblem(exception.StatusCode, exception.Code);
                }
            })
            .WithName(InventoryWaitingShipmentCostApiV1.ListOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryAverageCostRead)
            .Produces<InventoryWaitingShipmentCostPageV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(InventoryWaitingShipmentCostCodesV1.InvalidQuery)
            .ProducesErpServiceUnavailable(InventoryWaitingShipmentCostCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();
    }
}
