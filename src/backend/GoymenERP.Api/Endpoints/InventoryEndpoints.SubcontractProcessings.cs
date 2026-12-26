using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using ProcessingApi = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingApiV1;

namespace GoymenERP.Api.Endpoints;

public static partial class InventoryEndpoints
{
    /// <summary>
    /// URT-D127: goods that came back from a subcontractor as other goods. 201 with the return, 200 for the replayed key; 401/403/404/503 are
    /// code-less platform problems, 400/409 carry the owner's code. Each operation needs what the service measures; the read is open to
    /// whoever records a return or decides about its loss, so its permission is measured there alone.
    /// </summary>
    private static void MapSubcontractProcessingEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(ProcessingApi.Path, (Guid subcontractOrderId, HttpContext httpContext, IInventorySubcontractProcessingServiceV1 service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
                ReadSubcontractProcessingsAsync(httpContext, correlation, () => service.ReadAsync(subcontractOrderId, cancellationToken)))
            .WithName(ProcessingApi.ReadOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization()
            .Produces<InventorySubcontractProcessingsV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(InventoryTransferCodesV1.ValidationFailed)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(ProcessingApi.WaitingPath, (HttpContext httpContext, IInventorySubcontractProcessingServiceV1 service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
                ReadSubcontractProcessingsAsync(httpContext, correlation, () => service.ReadWaitingAsync(cancellationToken)))
            .WithName(ProcessingApi.ReadWaitingOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.ManufacturingOrdersCloseExceptionApprove)
            .Produces<InventorySubcontractProcessingsWaitingV1>(StatusCodes.Status200OK)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
        InventoryReferenceEndpoints.MapSubcontractProcessingReferenceEndpoints(endpoints);

        SubcontractProcessingCommand<RecordInventorySubcontractProcessingV1, InventorySubcontractProcessingViewV1>(
            endpoints.MapPost(ProcessingApi.Path, (HttpContext httpContext, IInventorySubcontractProcessingServiceV1 service, ICurrentUser currentUser,
                    ICorrelationContext correlation, CancellationToken cancellationToken) =>
                RunSubcontractProcessingAsync<RecordInventorySubcontractProcessingV1>(httpContext, currentUser, correlation,
                    ErpPermissions.InventoryStockTransferWrite, service.RecordAsync, cancellationToken)),
            ProcessingApi.RecordOperationId, ErpPermissions.InventoryStockTransferWrite);

        SubcontractProcessingCommand<DecideInventorySubcontractProcessingV1, InventorySubcontractProcessingViewV1>(
            endpoints.MapPost(ProcessingApi.DecisionPath, (Guid processingId, HttpContext httpContext, IInventorySubcontractProcessingServiceV1 service,
                    ICurrentUser currentUser, ICorrelationContext correlation, CancellationToken cancellationToken) =>
                RunSubcontractProcessingAsync<DecideInventorySubcontractProcessingV1>(httpContext, currentUser, correlation,
                    ErpPermissions.ManufacturingOrdersCloseExceptionApprove,
                    (request, transport, token) => service.DecideAsync(processingId, request, transport, token), cancellationToken)),
            ProcessingApi.DecideOperationId, ErpPermissions.ManufacturingOrdersCloseExceptionApprove);

        SubcontractProcessingCommand<ReverseInventorySubcontractProcessingV1, InventorySubcontractProcessingViewV1>(
            endpoints.MapPost(ProcessingApi.ReversePath, (Guid processingId, HttpContext httpContext, IInventorySubcontractProcessingServiceV1 service,
                    ICurrentUser currentUser, ICorrelationContext correlation, CancellationToken cancellationToken) =>
                RunSubcontractProcessingAsync<ReverseInventorySubcontractProcessingV1>(httpContext, currentUser, correlation,
                    ErpPermissions.InventoryStockTransferWrite,
                    (request, transport, token) => service.ReverseAsync(processingId, request, transport, token), cancellationToken)),
            ProcessingApi.ReverseOperationId, ErpPermissions.InventoryStockTransferWrite);

        SubcontractProcessingCommand<LinkInventorySubcontractServiceCostV1, InventorySubcontractServiceCostResultV1>(
            endpoints.MapPost(ProcessingApi.ServiceCostPath, async (HttpContext httpContext, IInventorySubcontractProcessingServiceV1 service, ICurrentUser currentUser,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var read = await ReadTransferBodyAsync<LinkInventorySubcontractServiceCostV1>(httpContext, correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var result = await service.LinkServiceCostAsync(read.Request!,
                        StockCountTransport(currentUser, correlation, read.Key, ErpPermissions.InventoryStockTransferWrite), cancellationToken);
                    if (result.IsReplay) ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
                    return Results.Json(result, TransferJson, statusCode: result.IsReplay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
                }
                catch (InventoryTransferException exception)
                {
                    return TransferProblem(httpContext, exception, correlation, InventoryTransferHttpCodes.SubcontractProcessing);
                }
            }), ProcessingApi.LinkServiceCostOperationId, ErpPermissions.InventoryStockTransferWrite);
    }

    private static async Task<IResult> ReadSubcontractProcessingsAsync<T>(HttpContext httpContext, ICorrelationContext correlation, Func<Task<T>> read)
    {
        SetPrivateNoStore(httpContext.Response);
        try
        {
            return Results.Json(await read(), TransferJson);
        }
        catch (InventoryTransferException exception)
        {
            return TransferProblem(httpContext, exception, correlation, InventoryTransferHttpCodes.SubcontractProcessing);
        }
    }

    private static async Task<IResult> RunSubcontractProcessingAsync<TRequest>(HttpContext httpContext, ICurrentUser currentUser,
        ICorrelationContext correlation, string permission,
        Func<TRequest, InventoryCommandMetadata, CancellationToken, Task<InventorySubcontractProcessingResultV1>> run, CancellationToken cancellationToken)
        where TRequest : class
    {
        SetPrivateNoStore(httpContext.Response);
        var read = await ReadTransferBodyAsync<TRequest>(httpContext, correlation, cancellationToken);
        if (read.Problem is not null) return read.Problem;
        try
        {
            var result = await run(read.Request!, StockCountTransport(currentUser, correlation, read.Key, permission), cancellationToken);
            if (result.IsReplay) ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
            return Results.Json(result.Processing, TransferJson, statusCode: result.IsReplay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
        }
        catch (InventoryTransferException exception)
        {
            return TransferProblem(httpContext, exception, correlation, InventoryTransferHttpCodes.SubcontractProcessing);
        }
    }

    private static void SubcontractProcessingCommand<TRequest, TResponse>(RouteHandlerBuilder route, string operationId, string permission)
        where TRequest : class => route
        .WithName(operationId)
        .WithTags("Inventory")
        .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
        .RequireCompanyContext()
        .RequireAuthorization(permission)
        .WithIdempotencyContract(StatusCodes.Status200OK)
        .Accepts<TRequest>("application/json")
        .Produces<TResponse>(StatusCodes.Status201Created)
        .Produces<TResponse>(StatusCodes.Status200OK)
        .ProducesErpBadRequest(InventoryTransferCodesV1.ValidationFailed)
        .ProducesErpUnsupportedMediaType()
        .ProducesErpCodeLessNotFound()
        .ProducesErpConflict([.. InventoryTransferHttpCodes.SubcontractProcessing.Status409.Order(StringComparer.Ordinal)])
        .ProducesErpServiceUnavailable()
        .ProducesErpAuthenticatedProblems();
}
