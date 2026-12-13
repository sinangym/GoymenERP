using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-f2 (YOL-D51, YOL-D53, YOL-D55, FNS-D23): the cheque / note opening file (<c>Cek_Senet</c>, template
/// v2) as a hash-bound batch, the P2-e route shape. Preview, submit and the preparer's reads name
/// <see cref="ErpPermissions.FinanceOpeningBalancesPropose"/>; the approver's queue, review reads, decision, pending-line
/// read, exclusion and reversal name <see cref="ErpPermissions.FinanceOpeningBalancesApprove"/>. The file travels as base64
/// bytes in JSON. Commands take one canonical <c>Idempotency-Key</c>; 401/403 are code-less; 400/404/409/422/503 carry the
/// owner's closed code (<see cref="FinanceInstrumentOpeningBatchHttpCodesV1"/>), the correlation id and, for refused lines,
/// the issues.
/// </summary>
public static partial class FinanceEndpoints
{
    private const string InstrumentOpeningBatchRoute = FinanceInstrumentOpeningBatchHttpCodesV1.Path + "/{batchId:guid}";
    private const int InstrumentOpeningBatchDefaultLinesPerPage = 100;

    public static IEndpointRouteBuilder MapFinanceInstrumentOpeningBatchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        const string path = FinanceInstrumentOpeningBatchHttpCodesV1.Path;

        endpoints.MapPost($"{path}/preview", async (
                HttpContext httpContext,
                IFinanceInstrumentOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!httpContext.Request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                if (await ReadBodyAsync<PreviewFinanceInstrumentOpeningBatchV1>(httpContext, cancellationToken) is not { } request)
                    return InstrumentOpeningBatchProblem(StatusCodes.Status400BadRequest,
                        FinanceInstrumentOpeningBatchCodesV1.ValidationFailed, correlation, []);
                return await InstrumentOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.PreviewAsync(request.FileName, request.Content, cancellationToken), ContractJson));
            })
            .WithName("PreviewFinanceInstrumentOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesPropose)
            .Accepts<PreviewFinanceInstrumentOpeningBatchV1>("application/json")
            .Produces<FinanceInstrumentOpeningPreviewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(path, async (
                HttpContext httpContext,
                IFinanceInstrumentOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadInstrumentOpeningBatchCommandAsync<SubmitFinanceInstrumentOpeningBatchV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await InstrumentOpeningBatchAsync(correlation, async () =>
                {
                    var submitted = await service.SubmitAsync(read.Request!.FileName, read.Request.Content,
                        read.Request.ExpectedContentSha256, Context(companyContext, currentUser, correlation),
                        new CommandMetadata(read.Key), cancellationToken);
                    // ADR-011: the first apply is 201; a replay of the same key and payload is 200 with the replay headers.
                    if (!submitted.Replayed) return Results.Json(submitted.View, ContractJson, statusCode: StatusCodes.Status201Created);
                    ApplyInstrumentOpeningBatchReplay(httpContext, submitted.OriginalCorrelationId);
                    return Results.Json(submitted.View, ContractJson, statusCode: StatusCodes.Status200OK);
                });
            })
            .WithName("SubmitFinanceInstrumentOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesPropose)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<SubmitFinanceInstrumentOpeningBatchV1>("application/json")
            .Produces<FinanceInstrumentOpeningBatchViewV1>(StatusCodes.Status201Created)
            .Produces<FinanceInstrumentOpeningBatchViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpUnprocessableEntity(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status422Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(InstrumentOpeningBatchRoute + "/decision", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceInstrumentOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadInstrumentOpeningBatchCommandAsync<DecideFinanceInstrumentOpeningBatchV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await InstrumentOpeningBatchAsync(correlation, async () =>
                {
                    var decided = await service.DecideAsync(batchId, read.Request!, Context(companyContext, currentUser, correlation),
                        new CommandMetadata(read.Key), cancellationToken);
                    if (decided.Replayed) ApplyInstrumentOpeningBatchReplay(httpContext, decided.OriginalCorrelationId);
                    return Results.Json(decided.Result, ContractJson);
                });
            })
            .WithName("DecideFinanceInstrumentOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<DecideFinanceInstrumentOpeningBatchV1>("application/json")
            .Produces<FinanceInstrumentOpeningDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(InstrumentOpeningBatchRoute + "/exclusions", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceInstrumentOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadInstrumentOpeningBatchCommandAsync<ExcludeFinanceInstrumentOpeningLinesV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await InstrumentOpeningBatchAsync(correlation, async () =>
                {
                    var excluded = await service.ExcludeLinesAsync(batchId, read.Request!,
                        Context(companyContext, currentUser, correlation), new CommandMetadata(read.Key), cancellationToken);
                    if (excluded.Replayed) ApplyInstrumentOpeningBatchReplay(httpContext, excluded.OriginalCorrelationId);
                    return Results.Json(excluded.Result, ContractJson);
                });
            })
            .WithName("ExcludeFinanceInstrumentOpeningLinesV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<ExcludeFinanceInstrumentOpeningLinesV1>("application/json")
            .Produces<FinanceInstrumentOpeningDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpUnprocessableEntity(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status422Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(InstrumentOpeningBatchRoute + "/reversals", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceInstrumentOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadInstrumentOpeningBatchCommandAsync<ReverseFinanceInstrumentOpeningLinesV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await InstrumentOpeningBatchAsync(correlation, async () =>
                {
                    var reversed = await service.ReverseLinesAsync(batchId, read.Request!,
                        Context(companyContext, currentUser, correlation), new CommandMetadata(read.Key), cancellationToken);
                    if (reversed.Replayed) ApplyInstrumentOpeningBatchReplay(httpContext, reversed.OriginalCorrelationId);
                    return Results.Json(reversed.Result, ContractJson);
                });
            })
            .WithName("ReverseFinanceInstrumentOpeningLinesV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<ReverseFinanceInstrumentOpeningLinesV1>("application/json")
            .Produces<FinanceInstrumentOpeningDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpUnprocessableEntity(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status422Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet($"{path}/review-queue", async (
                HttpContext httpContext,
                IFinanceInstrumentOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (httpContext.Request.Query.Count != 0)
                    return InstrumentOpeningBatchProblem(StatusCodes.Status400BadRequest,
                        FinanceInstrumentOpeningBatchCodesV1.ValidationFailed, correlation, []);
                return await InstrumentOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ListForDecisionAsync(cancellationToken), ContractJson));
            })
            .WithName("ListFinanceInstrumentOpeningBatchReviewQueueV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .Produces<FinanceInstrumentOpeningQueueV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(InstrumentOpeningBatchRoute + "/pending-lines", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceInstrumentOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return await InstrumentOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ReadPendingLinesAsync(batchId, cancellationToken), ContractJson));
            })
            .WithName("ListFinanceInstrumentOpeningPendingLinesV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .Produces<FinanceInstrumentOpeningPendingLinesV1>(StatusCodes.Status200OK)
            .ProducesErpNotFound(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        MapInstrumentOpeningBatchReads(endpoints, InstrumentOpeningBatchRoute, "GetFinanceInstrumentOpeningBatchV1",
            "ListFinanceInstrumentOpeningLinesV1", ErpPermissions.FinanceOpeningBalancesPropose, forDecision: false);
        MapInstrumentOpeningBatchReads(endpoints, InstrumentOpeningBatchRoute + "/review",
            "ReviewFinanceInstrumentOpeningBatchV1", "ReviewFinanceInstrumentOpeningLinesV1",
            ErpPermissions.FinanceOpeningBalancesApprove, forDecision: true);
        return endpoints;
    }

    /// <summary>The batch and its line pages: the preparer's routes under the propose name, the approver's under the approve name.</summary>
    private static void MapInstrumentOpeningBatchReads(IEndpointRouteBuilder endpoints, string route, string name,
        string linesName, string permission, bool forDecision)
    {
        endpoints.MapGet(route, async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceInstrumentOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return await InstrumentOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ReadAsync(batchId, forDecision, cancellationToken), ContractJson));
            })
            .WithName(name)
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .Produces<FinanceInstrumentOpeningBatchViewV1>(StatusCodes.Status200OK)
            .ProducesErpNotFound(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(route + "/lines", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceInstrumentOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken,
                int? offset,
                int? limit) =>
            {
                SetPrivateNoStore(httpContext);
                return await InstrumentOpeningBatchAsync(correlation, async () => Results.Json(
                    await service.ReadLinesAsync(batchId, forDecision, offset ?? 0, limit ?? InstrumentOpeningBatchDefaultLinesPerPage,
                        cancellationToken), ContractJson));
            })
            .WithName(linesName)
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .Produces<FinanceInstrumentOpeningLinesV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpNotFound(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceInstrumentOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();
    }

    private static async Task<(T? Request, string Key, IResult? Problem)> ReadInstrumentOpeningBatchCommandAsync<T>(
        HttpContext httpContext, ICorrelationContext correlation, CancellationToken cancellationToken) where T : class
    {
        if (!httpContext.Request.HasJsonContentType())
            return (null, string.Empty, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        if (httpContext.Request.Query.Count != 0 || !TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
            return (null, string.Empty, InstrumentOpeningBatchProblem(StatusCodes.Status400BadRequest,
                FinanceInstrumentOpeningBatchCodesV1.ValidationFailed, correlation, []));
        return await ReadBodyAsync<T>(httpContext, cancellationToken) is { } request
            ? (request, key, null)
            : (null, key, InstrumentOpeningBatchProblem(StatusCodes.Status400BadRequest,
                FinanceInstrumentOpeningBatchCodesV1.ValidationFailed, correlation, []));
    }

    private static async Task<IResult> InstrumentOpeningBatchAsync(ICorrelationContext correlation, Func<Task<IResult>> run)
    {
        try
        {
            return await run();
        }
        catch (FinanceInstrumentOpeningBatchException exception)
        {
            return InstrumentOpeningBatchProblem(exception, correlation);
        }
    }

    private static void ApplyInstrumentOpeningBatchReplay(HttpContext httpContext, string? originalCorrelationId)
    {
        httpContext.Response.Headers["Idempotency-Replayed"] = "true";
        if (!string.IsNullOrEmpty(originalCorrelationId))
            httpContext.Response.Headers["Idempotency-Original-Correlation-Id"] = originalCorrelationId;
    }

    /// <summary>The owner's refusal as a problem: 401/403 code-less, a closed-set code with its correlation (and issues) otherwise.</summary>
    private static IResult InstrumentOpeningBatchProblem(FinanceInstrumentOpeningBatchException exception, ICorrelationContext correlation)
    {
        var accepted = exception.Status switch
        {
            StatusCodes.Status400BadRequest => FinanceInstrumentOpeningBatchHttpCodesV1.Status400Codes.Contains(exception.Code),
            StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden => true,
            StatusCodes.Status404NotFound => FinanceInstrumentOpeningBatchHttpCodesV1.Status404Codes.Contains(exception.Code),
            StatusCodes.Status409Conflict => FinanceInstrumentOpeningBatchHttpCodesV1.Status409Codes.Contains(exception.Code),
            StatusCodes.Status422UnprocessableEntity => FinanceInstrumentOpeningBatchHttpCodesV1.Status422Codes.Contains(exception.Code),
            StatusCodes.Status503ServiceUnavailable => FinanceInstrumentOpeningBatchHttpCodesV1.Status503Codes.Contains(exception.Code),
            _ => false,
        };
        if (!accepted) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        return exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
            ? Results.Problem(statusCode: exception.Status)
            : InstrumentOpeningBatchProblem(exception.Status, exception.Code, correlation, exception.Issues);
    }

    private static IResult InstrumentOpeningBatchProblem(int status, string code, ICorrelationContext correlation,
        IReadOnlyList<FinanceInstrumentOpeningIssueV1> issues)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code, ["correlationId"] = correlation.CorrelationId };
        if (issues.Count > 0) extensions["issues"] = issues;
        return Results.Problem(statusCode: status, extensions: extensions);
    }
}
