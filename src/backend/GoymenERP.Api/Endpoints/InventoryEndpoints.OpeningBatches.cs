using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;

namespace GoymenERP.Api.Endpoints;

public static partial class InventoryEndpoints
{
    private const string OpeningBatchRoute = "/api/v1/inventory/opening-batches/{batchId:guid}";
    private const string OpeningBatchDecisionRoute = "/api/v1/inventory/opening-batches/{batchId:guid}/decision";
    private const string OpeningBatchReviewRoute = "/api/v1/inventory/opening-batches/{batchId:guid}/review";

    /// <summary>
    /// W5-MIGRASYON/CUTOVER P2-b (YOL-D51, YOL-D54): the opening-count file as a hash-bound batch. Preview and submit name
    /// <see cref="ErpPermissions.InventoryOpeningStockRecord"/>; the whole-batch decision names
    /// <see cref="ErpPermissions.InventoryOpeningStockApprove"/> (registered only; nobody holds it until a human grants it), and so
    /// do the approver's queue and review read, so deciding never needs the preparer's permission.
    /// The file travels as base64 bytes in JSON (the finance CSV import shape). Submit and decide take one canonical
    /// <c>Idempotency-Key</c>; 401/403 are platform problems; 400/404/409/422/503 carry the owner's closed code
    /// (<see cref="InventoryOpeningBatchHttpCodesV1"/>), the correlation id and, for refused lines, the issues.
    /// </summary>
    public static IEndpointRouteBuilder MapInventoryOpeningBatchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost($"{InventoryOpeningBatchHttpCodesV1.Path}/preview", async (
                HttpContext httpContext,
                InventoryOpeningBatchService service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                if (!httpContext.Request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                PreviewInventoryOpeningBatchV1? request;
                try
                {
                    request = await System.Text.Json.JsonSerializer.DeserializeAsync<PreviewInventoryOpeningBatchV1>(
                        httpContext.Request.Body, StockCountJson, cancellationToken);
                }
                catch (System.Text.Json.JsonException)
                {
                    request = null;
                }

                if (request is null) return OpeningBatchProblem(StatusCodes.Status400BadRequest, InventoryOpeningCodesV1.ValidationFailed, correlation, []);
                try
                {
                    return Results.Json(await service.PreviewAsync(request.FileName, request.Content, request.CountedOn, cancellationToken),
                        StockCountJson);
                }
                catch (InventoryOpeningBatchException exception)
                {
                    return OpeningBatchProblem(exception, correlation);
                }
                catch (InventoryOpeningServiceException exception)
                {
                    return OpeningBatchProblem(new InventoryOpeningBatchException(exception.Status, exception.Code), correlation);
                }
            })
            .WithName("PreviewInventoryOpeningBatchV1")
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryOpeningStockRecord)
            .Accepts<PreviewInventoryOpeningBatchV1>("application/json")
            .Produces<InventoryOpeningBatchPreviewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest([.. InventoryOpeningBatchHttpCodesV1.Status400Codes.Order(StringComparer.Ordinal)])
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable([.. InventoryOpeningBatchHttpCodesV1.Status503Codes.Order(StringComparer.Ordinal)])
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(InventoryOpeningBatchHttpCodesV1.Path, async (
                HttpContext httpContext,
                InventoryOpeningBatchService service,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var read = await ReadStockScrapBodyAsync<SubmitInventoryOpeningBatchV1>(httpContext, correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var view = await service.SubmitAsync(read.Request!.FileName, read.Request.Content, read.Request.CountedOn,
                        read.Request.ExpectedContentSha256,
                        StockCountTransport(currentUser, correlation, read.Key, ErpPermissions.InventoryOpeningStockRecord),
                        cancellationToken);
                    return Results.Json(view, StockCountJson, statusCode: StatusCodes.Status201Created);
                }
                catch (InventoryOpeningBatchException exception)
                {
                    return OpeningBatchProblem(exception, correlation);
                }
                catch (InventoryOpeningServiceException exception)
                {
                    return OpeningBatchProblem(new InventoryOpeningBatchException(exception.Status, exception.Code), correlation);
                }
            })
            .WithName("SubmitInventoryOpeningBatchV1")
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryOpeningStockRecord)
            .WithIdempotencyContract(StatusCodes.Status201Created)
            .Accepts<SubmitInventoryOpeningBatchV1>("application/json")
            .Produces<InventoryOpeningBatchViewV1>(StatusCodes.Status201Created)
            .ProducesErpBadRequest([.. InventoryOpeningBatchHttpCodesV1.Status400Codes.Order(StringComparer.Ordinal)])
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict([.. InventoryOpeningBatchHttpCodesV1.Status409Codes.Order(StringComparer.Ordinal)])
            .ProducesErpUnprocessableEntity([.. InventoryOpeningBatchHttpCodesV1.Status422Codes.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable([.. InventoryOpeningBatchHttpCodesV1.Status503Codes.Order(StringComparer.Ordinal)])
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(OpeningBatchDecisionRoute, async (
                Guid batchId,
                HttpContext httpContext,
                InventoryOpeningBatchService service,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var read = await ReadStockScrapBodyAsync<DecideInventoryOpeningBatchV1>(httpContext, correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var result = await service.DecideAsync(batchId, read.Request!,
                        StockCountTransport(currentUser, correlation, read.Key, ErpPermissions.InventoryOpeningStockApprove),
                        cancellationToken);
                    return Results.Json(result, StockCountJson);
                }
                catch (InventoryOpeningBatchException exception)
                {
                    return OpeningBatchProblem(exception, correlation);
                }
                catch (InventoryOpeningServiceException exception)
                {
                    return OpeningBatchProblem(new InventoryOpeningBatchException(exception.Status, exception.Code), correlation);
                }
            })
            .WithName("DecideInventoryOpeningBatchV1")
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryOpeningStockApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<DecideInventoryOpeningBatchV1>("application/json")
            .Produces<InventoryOpeningBatchDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest([.. InventoryOpeningBatchHttpCodesV1.Status400Codes.Order(StringComparer.Ordinal)])
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound([.. InventoryOpeningBatchHttpCodesV1.Status404Codes.Order(StringComparer.Ordinal)])
            .ProducesErpConflict([.. InventoryOpeningBatchHttpCodesV1.Status409Codes.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable([.. InventoryOpeningBatchHttpCodesV1.Status503Codes.Order(StringComparer.Ordinal)])
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet($"{InventoryOpeningBatchHttpCodesV1.Path}/review-queue", async (
                HttpContext httpContext,
                InventoryOpeningBatchService service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                try
                {
                    return Results.Json(await service.ListForDecisionAsync(cancellationToken), StockCountJson);
                }
                catch (InventoryOpeningBatchException exception)
                {
                    return OpeningBatchProblem(exception, correlation);
                }
                catch (InventoryOpeningServiceException exception)
                {
                    return OpeningBatchProblem(new InventoryOpeningBatchException(exception.Status, exception.Code), correlation);
                }
            })
            .WithName("ListInventoryOpeningBatchReviewQueueV1")
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryOpeningStockApprove)
            .Produces<InventoryOpeningBatchQueueV1>(StatusCodes.Status200OK)
            .ProducesErpServiceUnavailable([.. InventoryOpeningBatchHttpCodesV1.Status503Codes.Order(StringComparer.Ordinal)])
            .ProducesErpAuthenticatedProblems();

        MapOpeningBatchRead(endpoints, OpeningBatchRoute, "GetInventoryOpeningBatchV1", ErpPermissions.InventoryOpeningStockRecord,
            forDecision: false);
        MapOpeningBatchRead(endpoints, OpeningBatchReviewRoute, "ReviewInventoryOpeningBatchV1",
            ErpPermissions.InventoryOpeningStockApprove, forDecision: true);
        return endpoints;
    }

    /// <summary>The batch read: the preparer's route under the record name, the approver's review route under the approve name.</summary>
    private static void MapOpeningBatchRead(IEndpointRouteBuilder endpoints, string route, string name, string permission,
        bool forDecision) =>
        endpoints.MapGet(route, async (
                Guid batchId,
                HttpContext httpContext,
                InventoryOpeningBatchService service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                try
                {
                    return Results.Json(await service.ReadAsync(batchId, forDecision, cancellationToken), StockCountJson);
                }
                catch (InventoryOpeningBatchException exception)
                {
                    return OpeningBatchProblem(exception, correlation);
                }
                catch (InventoryOpeningServiceException exception)
                {
                    return OpeningBatchProblem(new InventoryOpeningBatchException(exception.Status, exception.Code), correlation);
                }
            })
            .WithName(name)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .Produces<InventoryOpeningBatchViewV1>(StatusCodes.Status200OK)
            .ProducesErpNotFound([.. InventoryOpeningBatchHttpCodesV1.Status404Codes.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable([.. InventoryOpeningBatchHttpCodesV1.Status503Codes.Order(StringComparer.Ordinal)])
            .ProducesErpAuthenticatedProblems();

    /// <summary>The owner's refusal as a problem: 401/403 code-less, a closed-set code with its correlation (and issues) otherwise.</summary>
    private static IResult OpeningBatchProblem(InventoryOpeningBatchException exception, ICorrelationContext correlation)
    {
        var accepted = exception.Status switch
        {
            StatusCodes.Status400BadRequest => InventoryOpeningBatchHttpCodesV1.Status400Codes.Contains(exception.Code),
            StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden => true,
            StatusCodes.Status404NotFound => InventoryOpeningBatchHttpCodesV1.Status404Codes.Contains(exception.Code),
            StatusCodes.Status409Conflict => InventoryOpeningBatchHttpCodesV1.Status409Codes.Contains(exception.Code),
            StatusCodes.Status422UnprocessableEntity => InventoryOpeningBatchHttpCodesV1.Status422Codes.Contains(exception.Code),
            StatusCodes.Status503ServiceUnavailable => InventoryOpeningBatchHttpCodesV1.Status503Codes.Contains(exception.Code),
            _ => false,
        };
        if (!accepted) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        return exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
            ? Results.Problem(statusCode: exception.Status)
            : OpeningBatchProblem(exception.Status, exception.Code, correlation, exception.Issues);
    }

    private static IResult OpeningBatchProblem(int status, string code, ICorrelationContext correlation,
        IReadOnlyList<InventoryOpeningBatchIssueV1> issues)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code, ["correlationId"] = correlation.CorrelationId };
        if (issues.Count > 0) extensions["issues"] = issues;
        return Results.Problem(statusCode: status, extensions: extensions);
    }
}
