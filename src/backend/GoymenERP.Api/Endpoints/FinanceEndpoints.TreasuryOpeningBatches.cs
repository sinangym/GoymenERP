using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// Q-04 B (YOL-D51, YOL-D55, YOL-D61, YOL-D83, YOL-D93, FNS-D23): the cash/bank opening balance file as a hash-bound batch.
/// Preview, submit and the preparer's reads name <see cref="ErpPermissions.FinanceOpeningBalancesPropose"/>; the approver's
/// queue, review reads, decision, pending-line read and exclusion name <see cref="ErpPermissions.FinanceOpeningBalancesApprove"/>,
/// the same names as the single-amount openings (no new permission). The file travels as base64 bytes in JSON. Commands
/// take one canonical <c>Idempotency-Key</c>; 401/403 are code-less; 400/404/409/422/503 carry the owner's closed code
/// (<see cref="FinanceTreasuryOpeningBatchHttpCodesV1"/>), the correlation id and, for refused lines, the issues. There is
/// no batch reversal route: a recorded opening is reversed on the single-amount reversal route (FNS-D85).
/// </summary>
public static partial class FinanceEndpoints
{
    private const string TreasuryOpeningBatchRoute = FinanceTreasuryOpeningBatchHttpCodesV1.Path + "/{batchId:guid}";
    private const int TreasuryOpeningBatchDefaultLinesPerPage = 100;

    public static IEndpointRouteBuilder MapFinanceTreasuryOpeningBatchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        const string path = FinanceTreasuryOpeningBatchHttpCodesV1.Path;

        endpoints.MapPost($"{path}/preview", async (
                HttpContext httpContext,
                IFinanceTreasuryOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!httpContext.Request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                if (await ReadBodyAsync<PreviewFinanceTreasuryOpeningBatchV1>(httpContext, cancellationToken) is not { } request)
                    return TreasuryOpeningBatchProblem(StatusCodes.Status400BadRequest,
                        FinanceTreasuryOpeningBatchCodesV1.ValidationFailed, correlation, []);
                return await TreasuryOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.PreviewAsync(request.FileName, request.Content, cancellationToken), ContractJson));
            })
            .WithName("PreviewFinanceTreasuryOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesPropose)
            .Accepts<PreviewFinanceTreasuryOpeningBatchV1>("application/json")
            .Produces<FinanceTreasuryOpeningBatchPreviewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(path, async (
                HttpContext httpContext,
                IFinanceTreasuryOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadTreasuryOpeningBatchCommandAsync<SubmitFinanceTreasuryOpeningBatchV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await TreasuryOpeningBatchAsync(correlation, async () =>
                {
                    var submitted = await service.SubmitAsync(read.Request!.FileName, read.Request.Content,
                        read.Request.ExpectedContentSha256, Context(companyContext, currentUser, correlation),
                        new CommandMetadata(read.Key), cancellationToken);
                    // ADR-011: the first apply is 201; a replay of the same key and payload is 200 with the replay headers.
                    if (!submitted.Replayed) return Results.Json(submitted.View, ContractJson, statusCode: StatusCodes.Status201Created);
                    ApplyTreasuryOpeningBatchReplay(httpContext, submitted.OriginalCorrelationId);
                    return Results.Json(submitted.View, ContractJson, statusCode: StatusCodes.Status200OK);
                });
            })
            .WithName("SubmitFinanceTreasuryOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesPropose)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<SubmitFinanceTreasuryOpeningBatchV1>("application/json")
            .Produces<FinanceTreasuryOpeningBatchViewV1>(StatusCodes.Status201Created)
            .Produces<FinanceTreasuryOpeningBatchViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpUnprocessableEntity(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status422Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(TreasuryOpeningBatchRoute + "/decision", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceTreasuryOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadTreasuryOpeningBatchCommandAsync<DecideFinanceTreasuryOpeningBatchV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await TreasuryOpeningBatchAsync(correlation, async () =>
                {
                    var decided = await service.DecideAsync(batchId, read.Request!, Context(companyContext, currentUser, correlation),
                        new CommandMetadata(read.Key), cancellationToken);
                    if (decided.Replayed) ApplyTreasuryOpeningBatchReplay(httpContext, decided.OriginalCorrelationId);
                    return Results.Json(decided.Result, ContractJson);
                });
            })
            .WithName("DecideFinanceTreasuryOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<DecideFinanceTreasuryOpeningBatchV1>("application/json")
            .Produces<FinanceTreasuryOpeningDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(TreasuryOpeningBatchRoute + "/exclusions", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceTreasuryOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadTreasuryOpeningBatchCommandAsync<ExcludeFinanceTreasuryOpeningLinesV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await TreasuryOpeningBatchAsync(correlation, async () =>
                {
                    var excluded = await service.ExcludeLinesAsync(batchId, read.Request!,
                        Context(companyContext, currentUser, correlation), new CommandMetadata(read.Key), cancellationToken);
                    if (excluded.Replayed) ApplyTreasuryOpeningBatchReplay(httpContext, excluded.OriginalCorrelationId);
                    return Results.Json(excluded.Result, ContractJson);
                });
            })
            .WithName("ExcludeFinanceTreasuryOpeningLinesV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<ExcludeFinanceTreasuryOpeningLinesV1>("application/json")
            .Produces<FinanceTreasuryOpeningDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpUnprocessableEntity(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status422Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet($"{path}/review-queue", async (
                HttpContext httpContext,
                IFinanceTreasuryOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (httpContext.Request.Query.Count != 0)
                    return TreasuryOpeningBatchProblem(StatusCodes.Status400BadRequest,
                        FinanceTreasuryOpeningBatchCodesV1.ValidationFailed, correlation, []);
                return await TreasuryOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ListForDecisionAsync(cancellationToken), ContractJson));
            })
            .WithName("ListFinanceTreasuryOpeningBatchReviewQueueV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .Produces<FinanceTreasuryOpeningBatchQueueV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(TreasuryOpeningBatchRoute + "/pending-lines", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceTreasuryOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return await TreasuryOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ReadPendingLinesAsync(batchId, cancellationToken), ContractJson));
            })
            .WithName("ListFinanceTreasuryOpeningBatchPendingLinesV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceOpeningBalancesApprove)
            .Produces<FinanceTreasuryOpeningBatchPendingLinesV1>(StatusCodes.Status200OK)
            .ProducesErpNotFound(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        MapTreasuryOpeningBatchReads(endpoints, TreasuryOpeningBatchRoute, "GetFinanceTreasuryOpeningBatchV1",
            "ListFinanceTreasuryOpeningBatchLinesV1", ErpPermissions.FinanceOpeningBalancesPropose, forDecision: false);
        MapTreasuryOpeningBatchReads(endpoints, TreasuryOpeningBatchRoute + "/review",
            "ReviewFinanceTreasuryOpeningBatchV1", "ReviewFinanceTreasuryOpeningBatchLinesV1",
            ErpPermissions.FinanceOpeningBalancesApprove, forDecision: true);
        return endpoints;
    }

    /// <summary>The batch and its line pages: the preparer's routes under the propose name, the approver's under the approve name.</summary>
    private static void MapTreasuryOpeningBatchReads(IEndpointRouteBuilder endpoints, string route, string name,
        string linesName, string permission, bool forDecision)
    {
        endpoints.MapGet(route, async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceTreasuryOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return await TreasuryOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ReadAsync(batchId, forDecision, cancellationToken), ContractJson));
            })
            .WithName(name)
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .Produces<FinanceTreasuryOpeningBatchViewV1>(StatusCodes.Status200OK)
            .ProducesErpNotFound(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(route + "/lines", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceTreasuryOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken,
                int? offset,
                int? limit) =>
            {
                SetPrivateNoStore(httpContext);
                return await TreasuryOpeningBatchAsync(correlation, async () => Results.Json(
                    await service.ReadLinesAsync(batchId, forDecision, offset ?? 0, limit ?? TreasuryOpeningBatchDefaultLinesPerPage,
                        cancellationToken), ContractJson));
            })
            .WithName(linesName)
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .Produces<FinanceTreasuryOpeningBatchLinesV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpNotFound(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceTreasuryOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();
    }

    private static async Task<(T? Request, string Key, IResult? Problem)> ReadTreasuryOpeningBatchCommandAsync<T>(
        HttpContext httpContext, ICorrelationContext correlation, CancellationToken cancellationToken) where T : class
    {
        if (!httpContext.Request.HasJsonContentType())
            return (null, string.Empty, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        if (httpContext.Request.Query.Count != 0 || !TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
            return (null, string.Empty, TreasuryOpeningBatchProblem(StatusCodes.Status400BadRequest,
                FinanceTreasuryOpeningBatchCodesV1.ValidationFailed, correlation, []));
        return await ReadBodyAsync<T>(httpContext, cancellationToken) is { } request
            ? (request, key, null)
            : (null, key, TreasuryOpeningBatchProblem(StatusCodes.Status400BadRequest,
                FinanceTreasuryOpeningBatchCodesV1.ValidationFailed, correlation, []));
    }

    private static async Task<IResult> TreasuryOpeningBatchAsync(ICorrelationContext correlation, Func<Task<IResult>> run)
    {
        try
        {
            return await run();
        }
        catch (FinanceTreasuryOpeningBatchException exception)
        {
            return TreasuryOpeningBatchProblem(exception, correlation);
        }
    }

    private static void ApplyTreasuryOpeningBatchReplay(HttpContext httpContext, string? originalCorrelationId)
    {
        httpContext.Response.Headers["Idempotency-Replayed"] = "true";
        if (!string.IsNullOrEmpty(originalCorrelationId))
            httpContext.Response.Headers["Idempotency-Original-Correlation-Id"] = originalCorrelationId;
    }

    /// <summary>The owner's refusal as a problem: 401/403 code-less, a closed-set code with its correlation (and issues) otherwise.</summary>
    private static IResult TreasuryOpeningBatchProblem(FinanceTreasuryOpeningBatchException exception, ICorrelationContext correlation)
    {
        var accepted = exception.Status switch
        {
            StatusCodes.Status400BadRequest => FinanceTreasuryOpeningBatchHttpCodesV1.Status400Codes.Contains(exception.Code),
            StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden => true,
            StatusCodes.Status404NotFound => FinanceTreasuryOpeningBatchHttpCodesV1.Status404Codes.Contains(exception.Code),
            StatusCodes.Status409Conflict => FinanceTreasuryOpeningBatchHttpCodesV1.Status409Codes.Contains(exception.Code),
            StatusCodes.Status422UnprocessableEntity => FinanceTreasuryOpeningBatchHttpCodesV1.Status422Codes.Contains(exception.Code),
            StatusCodes.Status503ServiceUnavailable => FinanceTreasuryOpeningBatchHttpCodesV1.Status503Codes.Contains(exception.Code),
            _ => false,
        };
        if (!accepted) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        return exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
            ? Results.Problem(statusCode: exception.Status)
            : TreasuryOpeningBatchProblem(exception.Status, exception.Code, correlation, exception.Issues);
    }

    private static IResult TreasuryOpeningBatchProblem(int status, string code, ICorrelationContext correlation,
        IReadOnlyList<FinanceTreasuryOpeningBatchIssueV1> issues)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code, ["correlationId"] = correlation.CorrelationId };
        if (issues.Count > 0) extensions["issues"] = issues;
        return Results.Problem(statusCode: status, extensions: extensions);
    }
}
