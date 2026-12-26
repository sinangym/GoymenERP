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
    /// SAT-D532: kilograms left without a piece, and taking them to zero. 201 with the approval, 200 for the replayed key; 401/403/503 are
    /// code-less platform problems, 400/409 carry the owner's code and, when one label is the reason, its <c>labelId</c>.
    /// </summary>
    private static void MapWeightResidueEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(InventoryWeightResidueApiV1.ListPath, async (HttpContext httpContext, IInventoryWeightResidueServiceV1 service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                try
                {
                    return Results.Json(await service.ReadOpenAsync(cancellationToken), TransferJson);
                }
                catch (InventoryStockCountException exception)
                {
                    return WeightResidueProblem(exception, correlation);
                }
            })
            .WithName(InventoryWeightResidueApiV1.ListOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryStockCountApprove)
            .Produces<InventoryWeightResiduesV1>(StatusCodes.Status200OK)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(InventoryWeightResidueApiV1.ApprovePath, async (HttpContext httpContext, IInventoryWeightResidueServiceV1 service,
                ICurrentUser currentUser, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var read = await ReadTransferBodyAsync<ApproveInventoryWeightResiduesV1>(httpContext, correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var result = await service.ApproveAsync(read.Request!,
                        StockCountTransport(currentUser, correlation, read.Key, ErpPermissions.InventoryStockCountApprove), cancellationToken);
                    if (result.IsReplay) ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
                    return Results.Json(result.Approved, TransferJson,
                        statusCode: result.IsReplay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
                }
                catch (InventoryStockCountException exception)
                {
                    return WeightResidueProblem(exception, correlation);
                }
            })
            .WithName(InventoryWeightResidueApiV1.ApproveOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryStockCountApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<ApproveInventoryWeightResiduesV1>("application/json")
            .Produces<InventoryWeightResiduesApprovedV1>(StatusCodes.Status201Created)
            .Produces<InventoryWeightResiduesApprovedV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(InventoryStockCountCodesV1.ValidationFailed)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict([.. InventoryWeightResidueCodesV1.Status409Codes.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }

    private static IResult WeightResidueProblem(InventoryStockCountException exception, ICorrelationContext correlation)
    {
        var coded = exception.Status == StatusCodes.Status400BadRequest && exception.Code == InventoryStockCountCodesV1.ValidationFailed
            || exception.Status == StatusCodes.Status409Conflict && InventoryWeightResidueCodesV1.Status409Codes.Contains(exception.Code);
        if (!coded)
            return Results.Problem(statusCode: exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
                ? exception.Status : StatusCodes.Status503ServiceUnavailable);
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = exception.Code,
            ["correlationId"] = correlation.IsResolved ? correlation.CorrelationId : null,
        };
        if (exception.LabelId is { } labelId) extensions["labelId"] = labelId;
        return Results.Problem(statusCode: exception.Status, extensions: extensions);
    }
}
