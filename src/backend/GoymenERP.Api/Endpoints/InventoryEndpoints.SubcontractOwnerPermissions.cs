using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using OwnerPermissionApi = GoymenERP.Modules.Inventory.Application.InventorySubcontractOwnerPermissionApiV1;

namespace GoymenERP.Api.Endpoints;

public static partial class InventoryEndpoints
{
    /// <summary>
    /// Q06: a customer's permission to send its goods to a subcontractor for one job, and the second person's decision. 201 with the
    /// permission, 200 for the replayed key; 401/403/404/503 are code-less platform problems, 400/409/422 carry the owner's code. The read
    /// is open to whoever prepares the dispatch or decides, so its permission is measured in the service.
    /// </summary>
    private static void MapSubcontractOwnerPermissionEndpoints(IEndpointRouteBuilder endpoints)
    {
        ReadOwnerPermissions(endpoints.MapGet(OwnerPermissionApi.Path, (Guid subcontractOrderId, HttpContext httpContext,
                IInventorySubcontractOwnerPermissionServiceV1 service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
                ReadSubcontractOwnerPermissionsAsync(httpContext, correlation, () => service.ReadAsync(subcontractOrderId, cancellationToken))),
            OwnerPermissionApi.ListOperationId).RequireAuthorization();
        ReadOwnerPermissions(endpoints.MapGet(OwnerPermissionApi.WaitingPath, (HttpContext httpContext,
                IInventorySubcontractOwnerPermissionServiceV1 service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
                ReadSubcontractOwnerPermissionsAsync(httpContext, correlation, () => service.ReadWaitingAsync(cancellationToken))),
            OwnerPermissionApi.WaitingOperationId).RequireAuthorization(ErpPermissions.PurchasingOrdersApprove);

        OwnerPermissionCommand<RecordInventorySubcontractOwnerPermissionV1>(endpoints.MapPost(OwnerPermissionApi.Path, (HttpContext httpContext,
                IInventorySubcontractOwnerPermissionServiceV1 service, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
                RunSubcontractOwnerPermissionAsync<RecordInventorySubcontractOwnerPermissionV1>(httpContext, currentUser, correlation,
                    ErpPermissions.InventoryStockTransferWrite, service.RecordAsync, cancellationToken)),
            OwnerPermissionApi.RecordOperationId, ErpPermissions.InventoryStockTransferWrite)
            .ProducesErpUnprocessableEntity([.. InventoryTransferHttpCodes.SubcontractOwnerPermission.Status422]);
        OwnerPermissionCommand<DecideInventorySubcontractOwnerPermissionV1>(endpoints.MapPost(OwnerPermissionApi.DecisionPath, (Guid permissionId,
                HttpContext httpContext, IInventorySubcontractOwnerPermissionServiceV1 service, ICurrentUser currentUser,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
                RunSubcontractOwnerPermissionAsync<DecideInventorySubcontractOwnerPermissionV1>(httpContext, currentUser, correlation,
                    ErpPermissions.PurchasingOrdersApprove, (request, transport, token) => service.DecideAsync(permissionId, request, transport, token),
                    cancellationToken)),
            OwnerPermissionApi.DecideOperationId, ErpPermissions.PurchasingOrdersApprove);
    }

    private static async Task<IResult> ReadSubcontractOwnerPermissionsAsync(HttpContext httpContext, ICorrelationContext correlation,
        Func<Task<InventorySubcontractOwnerPermissionsV1>> read)
    {
        SetPrivateNoStore(httpContext.Response);
        try
        {
            return Results.Json(await read(), TransferJson);
        }
        catch (InventoryTransferException exception)
        {
            return TransferProblem(httpContext, exception, correlation, InventoryTransferHttpCodes.SubcontractOwnerPermission);
        }
    }

    private static async Task<IResult> RunSubcontractOwnerPermissionAsync<TRequest>(HttpContext httpContext, ICurrentUser currentUser,
        ICorrelationContext correlation, string permission,
        Func<TRequest, InventoryCommandMetadata, CancellationToken, Task<InventorySubcontractOwnerPermissionResultV1>> run,
        CancellationToken cancellationToken) where TRequest : class
    {
        SetPrivateNoStore(httpContext.Response);
        var read = await ReadTransferBodyAsync<TRequest>(httpContext, correlation, cancellationToken);
        if (read.Problem is not null) return read.Problem;
        try
        {
            var result = await run(read.Request!, StockCountTransport(currentUser, correlation, read.Key, permission), cancellationToken);
            if (result.IsReplay) ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
            return Results.Json(result.Permission, TransferJson, statusCode: result.IsReplay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
        }
        catch (InventoryTransferException exception)
        {
            return TransferProblem(httpContext, exception, correlation, InventoryTransferHttpCodes.SubcontractOwnerPermission);
        }
    }

    private static RouteHandlerBuilder ReadOwnerPermissions(RouteHandlerBuilder route, string operationId) => route
        .WithName(operationId)
        .WithTags("Inventory")
        .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
        .RequireCompanyContext()
        .Produces<InventorySubcontractOwnerPermissionsV1>(StatusCodes.Status200OK)
        .ProducesErpServiceUnavailable()
        .ProducesErpAuthenticatedProblems();

    private static RouteHandlerBuilder OwnerPermissionCommand<TRequest>(RouteHandlerBuilder route, string operationId, string permission)
        where TRequest : class => route
        .WithName(operationId)
        .WithTags("Inventory")
        .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
        .RequireCompanyContext()
        .RequireAuthorization(permission)
        .WithIdempotencyContract(StatusCodes.Status200OK)
        .Accepts<TRequest>("application/json")
        .Produces<InventorySubcontractOwnerPermissionV1>(StatusCodes.Status201Created)
        .Produces<InventorySubcontractOwnerPermissionV1>(StatusCodes.Status200OK)
        .ProducesErpBadRequest(InventoryTransferCodesV1.ValidationFailed)
        .ProducesErpUnsupportedMediaType()
        .ProducesErpCodeLessNotFound()
        .ProducesErpConflict([.. InventoryTransferHttpCodes.SubcontractOwnerPermission.Status409.Order(StringComparer.Ordinal)])
        .ProducesErpServiceUnavailable()
        .ProducesErpAuthenticatedProblems();
}
