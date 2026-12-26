using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.Endpoints;

public static partial class InventoryEndpoints
{
    /// <summary>
    /// ALS-D174: the origin and the declared quality of every lot the goods of a label came from, and what a lot waits for. It rides the
    /// label-detail permissions. A missing or another company's label is the same code-less 404. The facts are recorded by the receipt.
    /// </summary>
    private static void MapLotTraceEndpoint(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet(InventoryLotTraceApiV1.LabelPath, async (
                Guid labelId,
                HttpContext httpContext,
                IInventoryLotTraceReadPortV1 traces,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                try
                {
                    return await traces.ReadLabelAsync(labelId, cancellationToken) is { } trace
                        ? Results.Ok(trace) : Results.Problem(statusCode: StatusCodes.Status404NotFound);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
                }
            })
            .WithName(InventoryLotTraceApiV1.GetLabelOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead)
            .Produces<InventoryLabelLotTraceV1>(StatusCodes.Status200OK)
            .ProducesErpCodeLessNotFound()
            .ProducesErpAuthenticatedProblems();
}
