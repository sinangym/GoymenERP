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
    /// SAT-D531: ask for a shipment weight far below the reserved kilograms, decide it as a second person, and read what waits.
    /// 201 with the record, 200 for the replayed key; 401/403 are platform problems, 400/404/409/503 carry the owner's code.
    /// </summary>
    private static void MapShipmentShortfallEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(InventoryShipmentShortfallApiV1.Path, async (HttpContext httpContext, IInventoryShipmentShortfallServiceV1 service,
                ICurrentUser currentUser, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var read = await ReadStockScrapBodyAsync<RecordInventoryShipmentShortfallV1>(httpContext, correlation, cancellationToken);
                return read.Problem ?? await ShipmentShortfallAsync(httpContext, correlation, () => service.RecordAsync(read.Request!,
                    StockCountTransport(currentUser, correlation, read.Key, ErpPermissions.LogisticsShipmentsRecord), cancellationToken));
            })
            .WithName(InventoryShipmentShortfallApiV1.RecordOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.LogisticsShipmentsRecord)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<RecordInventoryShipmentShortfallV1>("application/json")
            .Produces<InventoryShipmentShortfallViewV1>(StatusCodes.Status201Created)
            .Produces<InventoryShipmentShortfallViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(InventoryShipmentShortfallCodesV1.ValidationFailed)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(InventoryShipmentShortfallCodesV1.AllocationNotFound)
            .ProducesErpConflict(InventoryShipmentShortfallCodesV1.IdempotencyConflict,
                InventoryShipmentShortfallCodesV1.AllocationVersionConflict, InventoryShipmentShortfallCodesV1.ConcurrentChange,
                InventoryShipmentShortfallCodesV1.AlreadyRecorded, InventoryShipmentShortfallCodesV1.NotApplicable)
            .ProducesErpServiceUnavailable(InventoryShipmentShortfallCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(InventoryShipmentShortfallApiV1.DecisionPath, async (Guid shortfallId, HttpContext httpContext,
                IInventoryShipmentShortfallServiceV1 service, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var read = await ReadStockScrapBodyAsync<DecideInventoryShipmentShortfallV1>(httpContext, correlation, cancellationToken);
                return read.Problem ?? await ShipmentShortfallAsync(httpContext, correlation, () => service.DecideAsync(shortfallId, read.Request!,
                    StockCountTransport(currentUser, correlation, read.Key, ErpPermissions.LogisticsWeighingDifferencesApprove), cancellationToken));
            })
            .WithName(InventoryShipmentShortfallApiV1.DecideOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.LogisticsWeighingDifferencesApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<DecideInventoryShipmentShortfallV1>("application/json")
            .Produces<InventoryShipmentShortfallViewV1>(StatusCodes.Status201Created)
            .Produces<InventoryShipmentShortfallViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(InventoryShipmentShortfallCodesV1.ValidationFailed)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(InventoryShipmentShortfallCodesV1.NotFound)
            .ProducesErpConflict(InventoryShipmentShortfallCodesV1.IdempotencyConflict, InventoryShipmentShortfallCodesV1.ConcurrentChange,
                InventoryShipmentShortfallCodesV1.AlreadyDecided, InventoryShipmentShortfallCodesV1.SelfApproval,
                InventoryShipmentShortfallCodesV1.Stale)
            .ProducesErpServiceUnavailable(InventoryShipmentShortfallCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(InventoryShipmentShortfallApiV1.PendingPath, async (HttpContext httpContext,
                IInventoryShipmentShortfallServiceV1 service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                try
                {
                    return Results.Json(await service.ReadPendingAsync(cancellationToken), StockCountJson);
                }
                catch (InventoryShipmentShortfallException exception)
                {
                    return ShipmentShortfallProblem(exception, correlation);
                }
            })
            .WithName(InventoryShipmentShortfallApiV1.PendingOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.LogisticsWeighingDifferencesApprove)
            .Produces<InventoryPendingShipmentShortfallsV1>(StatusCodes.Status200OK)
            .ProducesErpServiceUnavailable(InventoryShipmentShortfallCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();
    }

    private static async Task<IResult> ShipmentShortfallAsync(HttpContext httpContext, ICorrelationContext correlation,
        Func<Task<InventoryShipmentShortfallResultV1>> command)
    {
        try
        {
            var result = await command();
            if (result.IsReplay)
            {
                ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
            }

            return Results.Json(result.Shortfall, StockCountJson,
                statusCode: result.IsReplay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
        }
        catch (InventoryShipmentShortfallException exception)
        {
            return ShipmentShortfallProblem(exception, correlation);
        }
    }

    private static IResult ShipmentShortfallProblem(InventoryShipmentShortfallException exception, ICorrelationContext correlation) =>
        exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
            ? Results.Problem(statusCode: exception.Status)
            : LabelTransformationProblem(exception.Status, exception.Code, correlation);
}
