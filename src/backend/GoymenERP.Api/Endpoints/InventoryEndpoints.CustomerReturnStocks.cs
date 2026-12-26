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
    /// SAT-D546: accept or reject blocked customer-return goods as a second person, and read what waits. 201 with the return's stock,
    /// 200 for the replayed key; 401/403 are platform problems, 400/404/409/503 carry the owner's code.
    /// </summary>
    private static void MapCustomerReturnStockEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(InventoryCustomerReturnStockApiV1.DecisionPath, async (Guid customerReturnId, HttpContext httpContext,
                IInventoryCustomerReturnStockServiceV1 service, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var read = await ReadStockScrapBodyAsync<DecideInventoryCustomerReturnStockV1>(httpContext, correlation, cancellationToken);
                return read.Problem ?? await CustomerReturnStockAsync(httpContext, correlation, () => service.DecideAsync(customerReturnId,
                    read.Request!, StockCountTransport(currentUser, correlation, read.Key, ErpPermissions.InventoryStockCountApprove), cancellationToken));
            })
            .WithName(InventoryCustomerReturnStockApiV1.DecideOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryStockCountApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<DecideInventoryCustomerReturnStockV1>("application/json")
            .Produces<InventoryCustomerReturnStockV1>(StatusCodes.Status201Created)
            .Produces<InventoryCustomerReturnStockV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(InventoryCustomerReturnStockCodesV1.ValidationFailed)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(InventoryCustomerReturnStockCodesV1.NotFound)
            .ProducesErpConflict(InventoryCustomerReturnStockCodesV1.IdempotencyConflict, InventoryCustomerReturnStockCodesV1.VersionConflict,
                InventoryCustomerReturnStockCodesV1.ExceedsWaiting, InventoryCustomerReturnStockCodesV1.SelfApproval,
                InventoryCustomerReturnStockCodesV1.StockMissing, InventoryLotTraceCodesV1.Hold, InventoryCustomerReturnStockCodesV1.ConcurrentChange)
            .ProducesErpServiceUnavailable(InventoryCustomerReturnStockCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(InventoryCustomerReturnStockApiV1.Path, async (Guid customerReturnId, HttpContext httpContext,
                IInventoryCustomerReturnStockServiceV1 service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                try
                {
                    return Results.Json(await service.ReadAsync(customerReturnId, cancellationToken), StockCountJson);
                }
                catch (InventoryCustomerReturnStockException exception)
                {
                    return CustomerReturnStockProblem(exception, correlation);
                }
            })
            .WithName(InventoryCustomerReturnStockApiV1.ReadOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryBalancesRead)
            .Produces<InventoryCustomerReturnStockV1>(StatusCodes.Status200OK)
            .ProducesErpNotFound(InventoryCustomerReturnStockCodesV1.NotFound)
            .ProducesErpServiceUnavailable(InventoryCustomerReturnStockCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(InventoryCustomerReturnStockApiV1.ListPath, async (HttpContext httpContext,
                IInventoryCustomerReturnStockServiceV1 service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                try
                {
                    return Results.Json(await service.ReadOpenAsync(cancellationToken), StockCountJson);
                }
                catch (InventoryCustomerReturnStockException exception)
                {
                    return CustomerReturnStockProblem(exception, correlation);
                }
            })
            .WithName(InventoryCustomerReturnStockApiV1.ListOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryBalancesRead)
            .Produces<InventoryOpenCustomerReturnStocksV1>(StatusCodes.Status200OK)
            .ProducesErpServiceUnavailable(InventoryCustomerReturnStockCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();
    }

    private static async Task<IResult> CustomerReturnStockAsync(HttpContext httpContext, ICorrelationContext correlation,
        Func<Task<InventoryCustomerReturnStockResultV1>> command)
    {
        try
        {
            var result = await command();
            if (result.IsReplay)
            {
                ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
            }

            return Results.Json(result.Stock, StockCountJson,
                statusCode: result.IsReplay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
        }
        catch (InventoryCustomerReturnStockException exception)
        {
            return CustomerReturnStockProblem(exception, correlation);
        }
    }

    private static IResult CustomerReturnStockProblem(InventoryCustomerReturnStockException exception, ICorrelationContext correlation) =>
        exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
            ? Results.Problem(statusCode: exception.Status)
            : LabelTransformationProblem(exception.Status, exception.Code, correlation);
}
