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
    /// LOJ-D33: goods that came back from a subcontractor, and whether they came back unprocessed. 201 with the return, 200 for the
    /// replayed key; 401/403/404/503 are code-less platform problems, 400/409 carry the owner's code.
    /// </summary>
    private static void MapSubcontractReturnEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(InventorySubcontractReturnApiV1.ReviewPath, async (Guid transferId, Guid lineId, HttpContext httpContext,
                IInventorySubcontractReturnServiceV1 service, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var read = await ReadTransferBodyAsync<ReviewInventorySubcontractReturnV1>(httpContext, correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var result = await service.ReviewAsync(transferId, lineId, read.Request!,
                        StockCountTransport(currentUser, correlation, read.Key, ErpPermissions.InventoryStockTransferWrite), cancellationToken);
                    if (result.IsReplay) ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
                    return Results.Json(result.Return, TransferJson,
                        statusCode: result.IsReplay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
                }
                catch (InventoryTransferException exception)
                {
                    return TransferProblem(httpContext, exception, correlation, InventoryTransferHttpCodes.SubcontractReturn);
                }
            })
            .WithName(InventorySubcontractReturnApiV1.ReviewOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryStockTransferWrite)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<ReviewInventorySubcontractReturnV1>("application/json")
            .Produces<InventorySubcontractReturnV1>(StatusCodes.Status201Created)
            .Produces<InventorySubcontractReturnV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(InventoryTransferCodesV1.ValidationFailed)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict([.. InventoryTransferHttpCodes.SubcontractReturn.Status409.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(InventorySubcontractReturnApiV1.ListPath, async (HttpContext httpContext, IInventorySubcontractReturnServiceV1 service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                try
                {
                    return Results.Json(await service.ReadOpenAsync(cancellationToken), TransferJson);
                }
                catch (InventoryTransferException exception)
                {
                    return TransferProblem(httpContext, exception, correlation, InventoryTransferHttpCodes.SubcontractReturn);
                }
            })
            .WithName(InventorySubcontractReturnApiV1.ListOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryStockTransferWrite)
            .Produces<InventoryOpenSubcontractReturnsV1>(StatusCodes.Status200OK)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }
}
