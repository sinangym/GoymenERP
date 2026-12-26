using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-e (YOL-D51, YOL-D52, YOL-D55, FNS-D23): the open receivables and payables files as hash-bound
/// batches. Preview, submit and the preparer's reads name <see cref="ErpPermissions.FinanceOpeningBalancesPropose"/>; the
/// approver's queue, review reads, decision, pending-line read and exclusion name
/// <see cref="ErpPermissions.FinanceOpeningBalancesApprove"/>, the same names as the single-amount openings. The file travels
/// as base64 bytes in JSON with its template kind (<c>receivables</c> or <c>payables</c>). Commands take one canonical
/// <c>Idempotency-Key</c>; 401/403 are code-less; 400/404/409/422/503 carry the owner's closed code
/// (<see cref="FinanceOpenItemOpeningBatchHttpCodesV1"/>), the correlation id and, for refused lines, the issues.
/// </summary>
public static partial class FinanceEndpoints
{
    private const string OpenItemOpeningBatchRoute = FinanceOpenItemOpeningBatchHttpCodesV1.Path + "/{batchId:guid}";
    private const int OpenItemOpeningBatchDefaultLinesPerPage = 100;

    public static IEndpointRouteBuilder MapFinanceOpenItemOpeningBatchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        const string path = FinanceOpenItemOpeningBatchHttpCodesV1.Path;

        endpoints.MapPost($"{path}/preview", async (
                HttpContext httpContext,
                IFinanceOpenItemOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!httpContext.Request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                if (await ReadBodyAsync<PreviewFinanceOpenItemOpeningBatchV1>(httpContext, cancellationToken) is not { } request)
                    return OpenItemOpeningBatchProblem(StatusCodes.Status400BadRequest,
                        FinanceOpenItemOpeningBatchCodesV1.ValidationFailed, correlation, []);
                return await OpenItemOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.PreviewAsync(request.TemplateKind, request.FileName, request.Content, cancellationToken), ContractJson));
            })
            .WithName("PreviewFinanceOpenItemOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesPropose)
            .Accepts<PreviewFinanceOpenItemOpeningBatchV1>("application/json")
            .Produces<FinanceOpenItemOpeningPreviewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(path, async (
                HttpContext httpContext,
                IFinanceOpenItemOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadOpenItemOpeningBatchCommandAsync<SubmitFinanceOpenItemOpeningBatchV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await OpenItemOpeningBatchAsync(correlation, async () =>
                {
                    var submitted = await service.SubmitAsync(read.Request!.TemplateKind, read.Request.FileName, read.Request.Content,
                        read.Request.ExpectedContentSha256, Context(companyContext, currentUser, correlation),
                        new CommandMetadata(read.Key), cancellationToken);
                    // ADR-011: the first apply is 201; a replay of the same key and payload is 200 with the replay headers.
                    if (!submitted.Replayed) return Results.Json(submitted.View, ContractJson, statusCode: StatusCodes.Status201Created);
                    ApplyOpenItemOpeningBatchReplay(httpContext, submitted.OriginalCorrelationId);
                    return Results.Json(submitted.View, ContractJson, statusCode: StatusCodes.Status200OK);
                });
            })
            .WithName("SubmitFinanceOpenItemOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesPropose)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<SubmitFinanceOpenItemOpeningBatchV1>("application/json")
            .Produces<FinanceOpenItemOpeningBatchViewV1>(StatusCodes.Status201Created)
            .Produces<FinanceOpenItemOpeningBatchViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpUnprocessableEntity(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status422Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(OpenItemOpeningBatchRoute + "/decision", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceOpenItemOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadOpenItemOpeningBatchCommandAsync<DecideFinanceOpenItemOpeningBatchV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await OpenItemOpeningBatchAsync(correlation, async () =>
                {
                    var decided = await service.DecideAsync(batchId, read.Request!, Context(companyContext, currentUser, correlation),
                        new CommandMetadata(read.Key), cancellationToken);
                    if (decided.Replayed) ApplyOpenItemOpeningBatchReplay(httpContext, decided.OriginalCorrelationId);
                    return Results.Json(decided.Result, ContractJson);
                });
            })
            .WithName("DecideFinanceOpenItemOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<DecideFinanceOpenItemOpeningBatchV1>("application/json")
            .Produces<FinanceOpenItemOpeningDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(OpenItemOpeningBatchRoute + "/exclusions", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceOpenItemOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadOpenItemOpeningBatchCommandAsync<ExcludeFinanceOpenItemOpeningLinesV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await OpenItemOpeningBatchAsync(correlation, async () =>
                {
                    var excluded = await service.ExcludeLinesAsync(batchId, read.Request!,
                        Context(companyContext, currentUser, correlation), new CommandMetadata(read.Key), cancellationToken);
                    if (excluded.Replayed) ApplyOpenItemOpeningBatchReplay(httpContext, excluded.OriginalCorrelationId);
                    return Results.Json(excluded.Result, ContractJson);
                });
            })
            .WithName("ExcludeFinanceOpenItemOpeningLinesV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<ExcludeFinanceOpenItemOpeningLinesV1>("application/json")
            .Produces<FinanceOpenItemOpeningDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpUnprocessableEntity(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status422Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet($"{path}/review-queue", async (
                HttpContext httpContext,
                IFinanceOpenItemOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (httpContext.Request.Query.Count != 0)
                    return OpenItemOpeningBatchProblem(StatusCodes.Status400BadRequest,
                        FinanceOpenItemOpeningBatchCodesV1.ValidationFailed, correlation, []);
                return await OpenItemOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ListForDecisionAsync(cancellationToken), ContractJson));
            })
            .WithName("ListFinanceOpenItemOpeningBatchReviewQueueV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .Produces<FinanceOpenItemOpeningQueueV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(OpenItemOpeningBatchRoute + "/pending-lines", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceOpenItemOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return await OpenItemOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ReadPendingLinesAsync(batchId, cancellationToken), ContractJson));
            })
            .WithName("ListFinanceOpenItemOpeningPendingLinesV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .Produces<FinanceOpenItemOpeningPendingLinesV1>(StatusCodes.Status200OK)
            .ProducesErpNotFound(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        // kural: the batch's completion lines with the server's five numbers, for the approver's acknowledgement.
        endpoints.MapGet(OpenItemOpeningBatchRoute + "/review/completions", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceOpenItemOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return await OpenItemOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ReadCompletionsAsync(batchId, cancellationToken), ContractJson));
            })
            .WithName("ListFinanceOpenItemOpeningCompletionsV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .Produces<FinanceOpenItemOpeningCompletionsV1>(StatusCodes.Status200OK)
            .ProducesErpNotFound(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        MapOpenItemOpeningBatchReads(endpoints, OpenItemOpeningBatchRoute, "GetFinanceOpenItemOpeningBatchV1",
            "ListFinanceOpenItemOpeningLinesV1", ErpPermissions.FinanceOpeningBalancesPropose, forDecision: false);
        MapOpenItemOpeningBatchReads(endpoints, OpenItemOpeningBatchRoute + "/review",
            "ReviewFinanceOpenItemOpeningBatchV1", "ReviewFinanceOpenItemOpeningLinesV1",
            ErpPermissions.FinanceOpeningBalancesApprove, forDecision: true);
        return endpoints;
    }

    /// <summary>The batch and its line pages: the preparer's routes under the propose name, the approver's under the approve name.</summary>
    private static void MapOpenItemOpeningBatchReads(IEndpointRouteBuilder endpoints, string route, string name,
        string linesName, string permission, bool forDecision)
    {
        endpoints.MapGet(route, async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceOpenItemOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return await OpenItemOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ReadAsync(batchId, forDecision, cancellationToken), ContractJson));
            })
            .WithName(name)
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .Produces<FinanceOpenItemOpeningBatchViewV1>(StatusCodes.Status200OK)
            .ProducesErpNotFound(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(route + "/lines", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceOpenItemOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken,
                int? offset,
                int? limit) =>
            {
                SetPrivateNoStore(httpContext);
                return await OpenItemOpeningBatchAsync(correlation, async () => Results.Json(
                    await service.ReadLinesAsync(batchId, forDecision, offset ?? 0, limit ?? OpenItemOpeningBatchDefaultLinesPerPage,
                        cancellationToken), ContractJson));
            })
            .WithName(linesName)
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .Produces<FinanceOpenItemOpeningLinesV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpNotFound(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceOpenItemOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();
    }

    private static async Task<(T? Request, string Key, IResult? Problem)> ReadOpenItemOpeningBatchCommandAsync<T>(
        HttpContext httpContext, ICorrelationContext correlation, CancellationToken cancellationToken) where T : class
    {
        if (!httpContext.Request.HasJsonContentType())
            return (null, string.Empty, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        if (httpContext.Request.Query.Count != 0 || !TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
            return (null, string.Empty, OpenItemOpeningBatchProblem(StatusCodes.Status400BadRequest,
                FinanceOpenItemOpeningBatchCodesV1.ValidationFailed, correlation, []));
        return await ReadBodyAsync<T>(httpContext, cancellationToken) is { } request
            ? (request, key, null)
            : (null, key, OpenItemOpeningBatchProblem(StatusCodes.Status400BadRequest,
                FinanceOpenItemOpeningBatchCodesV1.ValidationFailed, correlation, []));
    }

    private static async Task<IResult> OpenItemOpeningBatchAsync(ICorrelationContext correlation, Func<Task<IResult>> run)
    {
        try
        {
            return await run();
        }
        catch (FinanceOpenItemOpeningBatchException exception)
        {
            return OpenItemOpeningBatchProblem(exception, correlation);
        }
    }

    private static void ApplyOpenItemOpeningBatchReplay(HttpContext httpContext, string? originalCorrelationId)
    {
        httpContext.Response.Headers["Idempotency-Replayed"] = "true";
        if (!string.IsNullOrEmpty(originalCorrelationId))
            httpContext.Response.Headers["Idempotency-Original-Correlation-Id"] = originalCorrelationId;
    }

    /// <summary>The owner's refusal as a problem: 401/403 code-less, a closed-set code with its correlation (and issues) otherwise.</summary>
    private static IResult OpenItemOpeningBatchProblem(FinanceOpenItemOpeningBatchException exception, ICorrelationContext correlation)
    {
        var accepted = exception.Status switch
        {
            StatusCodes.Status400BadRequest => FinanceOpenItemOpeningBatchHttpCodesV1.Status400Codes.Contains(exception.Code),
            StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden => true,
            StatusCodes.Status404NotFound => FinanceOpenItemOpeningBatchHttpCodesV1.Status404Codes.Contains(exception.Code),
            StatusCodes.Status409Conflict => FinanceOpenItemOpeningBatchHttpCodesV1.Status409Codes.Contains(exception.Code),
            StatusCodes.Status422UnprocessableEntity => FinanceOpenItemOpeningBatchHttpCodesV1.Status422Codes.Contains(exception.Code),
            StatusCodes.Status503ServiceUnavailable => FinanceOpenItemOpeningBatchHttpCodesV1.Status503Codes.Contains(exception.Code),
            _ => false,
        };
        if (!accepted) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        return exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
            ? Results.Problem(statusCode: exception.Status)
            : OpenItemOpeningBatchProblem(exception.Status, exception.Code, correlation, exception.Issues);
    }

    private static IResult OpenItemOpeningBatchProblem(int status, string code, ICorrelationContext correlation,
        IReadOnlyList<FinanceOpenItemOpeningIssueV1> issues)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code, ["correlationId"] = correlation.CorrelationId };
        if (issues.Count > 0) extensions["issues"] = issues;
        return Results.Problem(statusCode: status, extensions: extensions);
    }
}
