using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.Endpoints;

public static class InventoryLabelPhysicalEndpointsV2
{
    public static void MapInventoryLabelPhysicalV2(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(InventoryLabelPhysicalApiV2.Path, async Task<IResult> (Guid labelId, HttpContext context,
            IInventoryLabelPhysicalV2 physical, CancellationToken cancellationToken) =>
        {
            context.Response.Headers.CacheControl = "private, no-store";
            context.Response.Headers.Pragma = "no-cache";
            try { return Results.Ok(await physical.GetPhysicalAsync(labelId, cancellationToken)); }
            catch (InventoryLabelDetailException exception)
            {
                var status = exception.StatusCode is 401 or 403 or 404 or 409 ? exception.StatusCode : 503;
                return status is 409 or 503 ? Results.Problem(statusCode: status,
                    extensions: new Dictionary<string, object?> { ["code"] = status == 409
                        ? InventoryLabelDetailCodesV1.ReadConflict : InventoryLabelDetailCodesV1.Unavailable })
                    : Results.Problem(statusCode: status);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception) { return Results.Problem(statusCode: 503,
                extensions: new Dictionary<string, object?> { ["code"] = InventoryLabelDetailCodesV1.Unavailable }); }
        }).WithName(InventoryLabelPhysicalApiV2.OperationId).WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata()).RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead)
            .Produces<InventoryLabelPhysicalViewV2>(StatusCodes.Status200OK).ProducesErpCodeLessNotFound()
            .ProducesErpConflict(InventoryLabelDetailCodesV1.ReadConflict)
            .ProducesErpServiceUnavailable(InventoryLabelDetailCodesV1.Unavailable).ProducesErpAuthenticatedProblems();
    }
}
