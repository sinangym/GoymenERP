using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// W5-MIGRASYON/CUTOVER YOL-D76 (YOL-D51, YOL-D55, YOL-D78): the customer credit limit opening file as a hash-bound batch.
/// Preview, submit and the preparer's reads name <see cref="ErpPermissions.FinanceCreditLimitsPropose"/>; the approver's
/// queue, review reads, decision, pending-line read and exclusion name <see cref="ErpPermissions.FinanceCreditLimitsApprove"/>
/// (Critical; registered only, nobody holds it until a human grants it), so deciding never needs the preparer's permission.
/// The file travels as base64 bytes in JSON. Commands take one canonical <c>Idempotency-Key</c>; 401/403 are code-less;
/// 400/404/409/422/503 carry the owner's closed code (<see cref="FinanceCreditLimitOpeningBatchHttpCodesV1"/>), the
/// correlation id and, for refused lines, the issues.
/// </summary>
public static partial class FinanceEndpoints
{
    private const string CreditLimitOpeningBatchRoute = FinanceCreditLimitOpeningBatchHttpCodesV1.Path + "/{batchId:guid}";
    private const int CreditLimitOpeningBatchDefaultLinesPerPage = 100;

    private static string[] Sorted(IReadOnlyList<string> codes) => [.. codes.Order(StringComparer.Ordinal)];

    public static IEndpointRouteBuilder MapFinanceCreditLimitOpeningBatchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        const string path = FinanceCreditLimitOpeningBatchHttpCodesV1.Path;

        endpoints.MapPost($"{path}/preview", async (
                HttpContext httpContext,
                IFinanceCreditLimitOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!httpContext.Request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                if (await ReadBodyAsync<PreviewFinanceCreditLimitOpeningBatchV1>(httpContext, cancellationToken) is not { } request)
                    return CreditLimitOpeningBatchProblem(StatusCodes.Status400BadRequest,
                        FinanceCreditLimitOpeningBatchCodesV1.ValidationFailed, correlation, []);
                return await CreditLimitOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.PreviewAsync(request.FileName, request.Content, cancellationToken), ContractJson));
            })
            .WithName("PreviewFinanceCreditLimitOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceCreditLimitsPropose)
            .Accepts<PreviewFinanceCreditLimitOpeningBatchV1>("application/json")
            .Produces<FinanceCreditLimitOpeningBatchPreviewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(path, async (
                HttpContext httpContext,
                IFinanceCreditLimitOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadCreditLimitOpeningBatchCommandAsync<SubmitFinanceCreditLimitOpeningBatchV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await CreditLimitOpeningBatchAsync(correlation, async () =>
                {
                    var submitted = await service.SubmitAsync(read.Request!.FileName, read.Request.Content,
                        read.Request.ExpectedContentSha256, Context(companyContext, currentUser, correlation),
                        new CommandMetadata(read.Key), cancellationToken);
                    // ADR-011: the first apply is 201; a replay of the same key and payload is 200 with the replay headers.
                    if (!submitted.Replayed) return Results.Json(submitted.View, ContractJson, statusCode: StatusCodes.Status201Created);
                    ApplyCreditLimitOpeningBatchReplay(httpContext, submitted.OriginalCorrelationId);
                    return Results.Json(submitted.View, ContractJson, statusCode: StatusCodes.Status200OK);
                });
            })
            .WithName("SubmitFinanceCreditLimitOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceCreditLimitsPropose)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<SubmitFinanceCreditLimitOpeningBatchV1>("application/json")
            .Produces<FinanceCreditLimitOpeningBatchViewV1>(StatusCodes.Status201Created)
            .Produces<FinanceCreditLimitOpeningBatchViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpUnprocessableEntity(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status422Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(CreditLimitOpeningBatchRoute + "/decision", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceCreditLimitOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadCreditLimitOpeningBatchCommandAsync<DecideFinanceCreditLimitOpeningBatchV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await CreditLimitOpeningBatchAsync(correlation, async () =>
                {
                    var decided = await service.DecideAsync(batchId, read.Request!, Context(companyContext, currentUser, correlation),
                        new CommandMetadata(read.Key), cancellationToken);
                    if (decided.Replayed) ApplyCreditLimitOpeningBatchReplay(httpContext, decided.OriginalCorrelationId);
                    return Results.Json(decided.Result, ContractJson);
                });
            })
            .WithName("DecideFinanceCreditLimitOpeningBatchV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceCreditLimitsApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<DecideFinanceCreditLimitOpeningBatchV1>("application/json")
            .Produces<FinanceCreditLimitOpeningBatchDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(CreditLimitOpeningBatchRoute + "/exclusions", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceCreditLimitOpeningBatchServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var read = await ReadCreditLimitOpeningBatchCommandAsync<ExcludeFinanceCreditLimitOpeningBatchLinesV1>(httpContext,
                    correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                return await CreditLimitOpeningBatchAsync(correlation, async () =>
                {
                    var excluded = await service.ExcludeLinesAsync(batchId, read.Request!,
                        Context(companyContext, currentUser, correlation), new CommandMetadata(read.Key), cancellationToken);
                    if (excluded.Replayed) ApplyCreditLimitOpeningBatchReplay(httpContext, excluded.OriginalCorrelationId);
                    return Results.Json(excluded.Result, ContractJson);
                });
            })
            .WithName("ExcludeFinanceCreditLimitOpeningBatchLinesV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceCreditLimitsApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<ExcludeFinanceCreditLimitOpeningBatchLinesV1>("application/json")
            .Produces<FinanceCreditLimitOpeningBatchDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpUnprocessableEntity(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status422Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet($"{path}/review-queue", async (
                HttpContext httpContext,
                IFinanceCreditLimitOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (httpContext.Request.Query.Count != 0)
                    return CreditLimitOpeningBatchProblem(StatusCodes.Status400BadRequest,
                        FinanceCreditLimitOpeningBatchCodesV1.ValidationFailed, correlation, []);
                return await CreditLimitOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ListForDecisionAsync(cancellationToken), ContractJson));
            })
            .WithName("ListFinanceCreditLimitOpeningBatchReviewQueueV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceCreditLimitsApprove)
            .Produces<FinanceCreditLimitOpeningBatchQueueV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(CreditLimitOpeningBatchRoute + "/pending-lines", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceCreditLimitOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return await CreditLimitOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ReadPendingLinesAsync(batchId, cancellationToken), ContractJson));
            })
            .WithName("ListFinanceCreditLimitOpeningBatchPendingLinesV1")
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.FinanceCreditLimitsApprove)
            .Produces<FinanceCreditLimitOpeningBatchPendingLinesV1>(StatusCodes.Status200OK)
            .ProducesErpNotFound(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status409Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        MapCreditLimitOpeningBatchReads(endpoints, CreditLimitOpeningBatchRoute, "GetFinanceCreditLimitOpeningBatchV1",
            "ListFinanceCreditLimitOpeningBatchLinesV1", ErpPermissions.FinanceCreditLimitsPropose, forDecision: false);
        MapCreditLimitOpeningBatchReads(endpoints, CreditLimitOpeningBatchRoute + "/review",
            "ReviewFinanceCreditLimitOpeningBatchV1", "ReviewFinanceCreditLimitOpeningBatchLinesV1",
            ErpPermissions.FinanceCreditLimitsApprove, forDecision: true);
        return endpoints;
    }

    /// <summary>The batch and its line pages: the preparer's routes under the propose name, the approver's under the approve name.</summary>
    private static void MapCreditLimitOpeningBatchReads(IEndpointRouteBuilder endpoints, string route, string name,
        string linesName, string permission, bool forDecision)
    {
        endpoints.MapGet(route, async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceCreditLimitOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return await CreditLimitOpeningBatchAsync(correlation,
                    async () => Results.Json(await service.ReadAsync(batchId, forDecision, cancellationToken), ContractJson));
            })
            .WithName(name)
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .Produces<FinanceCreditLimitOpeningBatchViewV1>(StatusCodes.Status200OK)
            .ProducesErpNotFound(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(route + "/lines", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceCreditLimitOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken,
                int? offset,
                int? limit) =>
            {
                SetPrivateNoStore(httpContext);
                return await CreditLimitOpeningBatchAsync(correlation, async () => Results.Json(
                    await service.ReadLinesAsync(batchId, forDecision, offset ?? 0, limit ?? CreditLimitOpeningBatchDefaultLinesPerPage,
                        cancellationToken), ContractJson));
            })
            .WithName(linesName)
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .Produces<FinanceCreditLimitOpeningBatchLinesV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status400Codes))
            .ProducesErpNotFound(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status404Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceCreditLimitOpeningBatchHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();
    }

    private static async Task<(T? Request, string Key, IResult? Problem)> ReadCreditLimitOpeningBatchCommandAsync<T>(
        HttpContext httpContext, ICorrelationContext correlation, CancellationToken cancellationToken) where T : class
    {
        if (!httpContext.Request.HasJsonContentType())
            return (null, string.Empty, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        if (httpContext.Request.Query.Count != 0 || !TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
            return (null, string.Empty, CreditLimitOpeningBatchProblem(StatusCodes.Status400BadRequest,
                FinanceCreditLimitOpeningBatchCodesV1.ValidationFailed, correlation, []));
        return await ReadBodyAsync<T>(httpContext, cancellationToken) is { } request
            ? (request, key, null)
            : (null, key, CreditLimitOpeningBatchProblem(StatusCodes.Status400BadRequest,
                FinanceCreditLimitOpeningBatchCodesV1.ValidationFailed, correlation, []));
    }

    private static async Task<IResult> CreditLimitOpeningBatchAsync(ICorrelationContext correlation, Func<Task<IResult>> run)
    {
        try
        {
            return await run();
        }
        catch (FinanceCreditLimitOpeningBatchException exception)
        {
            return CreditLimitOpeningBatchProblem(exception, correlation);
        }
    }

    private static void ApplyCreditLimitOpeningBatchReplay(HttpContext httpContext, string? originalCorrelationId)
    {
        httpContext.Response.Headers["Idempotency-Replayed"] = "true";
        if (!string.IsNullOrEmpty(originalCorrelationId))
            httpContext.Response.Headers["Idempotency-Original-Correlation-Id"] = originalCorrelationId;
    }

    /// <summary>The owner's refusal as a problem: 401/403 code-less, a closed-set code with its correlation (and issues) otherwise.</summary>
    private static IResult CreditLimitOpeningBatchProblem(FinanceCreditLimitOpeningBatchException exception, ICorrelationContext correlation)
    {
        var accepted = exception.Status switch
        {
            StatusCodes.Status400BadRequest => FinanceCreditLimitOpeningBatchHttpCodesV1.Status400Codes.Contains(exception.Code),
            StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden => true,
            StatusCodes.Status404NotFound => FinanceCreditLimitOpeningBatchHttpCodesV1.Status404Codes.Contains(exception.Code),
            StatusCodes.Status409Conflict => FinanceCreditLimitOpeningBatchHttpCodesV1.Status409Codes.Contains(exception.Code),
            StatusCodes.Status422UnprocessableEntity => FinanceCreditLimitOpeningBatchHttpCodesV1.Status422Codes.Contains(exception.Code),
            StatusCodes.Status503ServiceUnavailable => FinanceCreditLimitOpeningBatchHttpCodesV1.Status503Codes.Contains(exception.Code),
            _ => false,
        };
        if (!accepted) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        return exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
            ? Results.Problem(statusCode: exception.Status)
            : CreditLimitOpeningBatchProblem(exception.Status, exception.Code, correlation, exception.Issues);
    }

    private static IResult CreditLimitOpeningBatchProblem(int status, string code, ICorrelationContext correlation,
        IReadOnlyList<FinanceCreditLimitOpeningBatchIssueV1> issues)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code, ["correlationId"] = correlation.CorrelationId };
        if (issues.Count > 0) extensions["issues"] = issues;
        return Results.Problem(statusCode: status, extensions: extensions);
    }
}
