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
    /// Goods get their accounting class, or another one, and go to its average (URT-D128). 201 with the change, 200 for the replayed key; 401/403/404/503 are code-less platform problems, 400/409 carry the owner's code.
    /// </summary>
    private static void MapStockCostClassChangeEndpoints(IEndpointRouteBuilder endpoints)
    {
        MapStockCostClassCommand<GiveInventoryStockCostClassV1>(endpoints, InventoryStockCostClassChangeApiV1.FirstPath,
            InventoryStockCostClassChangeApiV1.FirstOperationId, ErpPermissions.PurchasingGoodsReceiptsRecord,
            (service, labelId, request, transport, token) => service.GiveAsync(labelId, request, transport, token));
        MapStockCostClassCommand<ChangeInventoryStockCostClassV1>(endpoints, InventoryStockCostClassChangeApiV1.Path,
            InventoryStockCostClassChangeApiV1.OperationId, ErpPermissions.InventoryStockCountApprove,
            (service, labelId, request, transport, token) => service.ChangeAsync(labelId, request, transport, token));

        endpoints.MapGet(InventoryStockCostClassChangeApiV1.FirstPath, async (Guid labelId, HttpContext httpContext,
                IInventoryStockCostClassChangeServiceV1 service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                try
                {
                    return Results.Json(await service.ReadAsync(labelId, cancellationToken), TransferJson);
                }
                catch (InventoryTransferException exception)
                {
                    return TransferProblem(httpContext, exception, correlation, InventoryTransferHttpCodes.StockCostClassChange);
                }
            })
            .WithName(InventoryStockCostClassChangeApiV1.ReadOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead)
            .Produces<InventoryStockCostClassViewV1>(StatusCodes.Status200OK)
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }

    private static void MapStockCostClassCommand<TRequest>(IEndpointRouteBuilder endpoints, string path, string operationId, string permission,
        Func<IInventoryStockCostClassChangeServiceV1, Guid, TRequest, InventoryCommandMetadata, CancellationToken,
            Task<InventoryStockCostClassChangeResultV1>> send) where TRequest : class
    {
        endpoints.MapPost(path, async (Guid labelId, HttpContext httpContext,
                IInventoryStockCostClassChangeServiceV1 service, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var read = await ReadTransferBodyAsync<TRequest>(httpContext, correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var result = await send(service, labelId, read.Request!,
                        StockCountTransport(currentUser, correlation, read.Key, permission), cancellationToken);
                    if (result.IsReplay) ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
                    return Results.Json(result.Change, TransferJson,
                        statusCode: result.IsReplay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
                }
                catch (InventoryTransferException exception)
                {
                    return TransferProblem(httpContext, exception, correlation, InventoryTransferHttpCodes.StockCostClassChange);
                }
            })
            .WithName(operationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<TRequest>("application/json")
            .Produces<InventoryStockCostClassChangedAnswerV1>(StatusCodes.Status201Created)
            .Produces<InventoryStockCostClassChangedAnswerV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(InventoryTransferCodesV1.ValidationFailed)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict([.. InventoryTransferHttpCodes.StockCostClassChange.Status409.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }
}
