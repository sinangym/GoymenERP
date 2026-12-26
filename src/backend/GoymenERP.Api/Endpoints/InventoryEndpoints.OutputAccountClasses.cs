using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.Endpoints;

public static partial class InventoryEndpoints
{
    /// <summary>
    /// Outputs of production without an accounting class, and giving one of them its class. 201 with the class, 200 for the replayed key; 401/403/404/503 are code-less platform problems, 400/409 carry the owner's code.
    /// </summary>
    private static void MapOutputAccountClassEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(InventoryOutputAccountClassApiV1.SetPath, async (Guid labelId, HttpContext httpContext,
                IInventoryOutputAccountClassServiceV1 service, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var read = await ReadTransferBodyAsync<SetInventoryOutputAccountClassV1>(httpContext, correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var result = await service.SetAsync(labelId, read.Request!,
                        StockCountTransport(currentUser, correlation, read.Key, ErpPermissions.InventoryStockCountApprove), cancellationToken);
                    if (result.IsReplay) ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
                    return Results.Json(result.Set, TransferJson,
                        statusCode: result.IsReplay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
                }
                catch (InventoryTransferException exception)
                {
                    return TransferProblem(httpContext, exception, correlation, InventoryTransferHttpCodes.OutputAccountClass);
                }
            })
            .WithName(InventoryOutputAccountClassApiV1.SetOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryStockCountApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<SetInventoryOutputAccountClassV1>("application/json")
            .Produces<InventoryOutputAccountClassSetV1>(StatusCodes.Status201Created)
            .Produces<InventoryOutputAccountClassSetV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(InventoryTransferCodesV1.ValidationFailed)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict([.. InventoryTransferHttpCodes.OutputAccountClass.Status409.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(InventoryOutputAccountClassApiV1.ListPath, async (HttpContext httpContext, IInventoryOutputAccountClassServiceV1 service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                try
                {
                    return Results.Json(await service.ReadOpenAsync(cancellationToken), TransferJson);
                }
                catch (InventoryTransferException exception)
                {
                    return TransferProblem(httpContext, exception, correlation, InventoryTransferHttpCodes.OutputAccountClass);
                }
            })
            .WithName(InventoryOutputAccountClassApiV1.ListOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryStockCountApprove)
            .Produces<InventoryOutputsWithoutAccountClassV1>(StatusCodes.Status200OK)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }
}
