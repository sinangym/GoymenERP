using System.Text.Json;
using GoymenERP.Api.Contracts;
using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-c (YOL-D51, YOL-D54, YOL-D55, YOL-D61, KIM-D60, KIM-D61, KIM-D62, KIM-D65): the Cari opening
/// file as a hash-bound batch under the Counterparty group, so the client-contract filter, company context and private
/// no-store apply as for every Cari route. Preview, submit and the preparer's reads name
/// <see cref="ErpPermissions.CounterpartyPartiesCreate"/>; the approver's queue, review reads, decision, pending-line read
/// and exclusion name <see cref="ErpPermissions.CounterpartyOpeningBatchesApprove"/> (registered only; nobody holds it until
/// a human grants it), so deciding never needs the preparer's permission. The owner also measures
/// <c>counterparty.parties.read</c>. The file travels as base64 bytes in JSON. Commands take one canonical
/// <c>Idempotency-Key</c>; 401/403 are code-less; 400/404/409/422/503 carry the owner's closed code
/// (<see cref="CounterpartyOpeningBatchHttpCodesV1"/>), the correlation id and, for refused lines, the issues.
/// </summary>
public static partial class CounterpartyEndpoints
{
    private const string OpeningBatchesPath = "/opening-batches";
    private const string OpeningBatchPath = "/opening-batches/{batchId:guid}";
    private const string OpeningBatchQueryInvalidDetail =
        "Şirket kapsamı yalnız X-Company-Id başlığından belirlenir; bu istek sorgu parametresi kabul etmez.";
    private const int OpeningBatchDefaultLinesPerPage = 100;

    private static readonly string[] OpeningBatch400Codes =
    [
        .. CounterpartyOpeningBatchHttpCodesV1.Status400Codes
            .Append(CounterpartyProblemCodesV1.CommandMetadataInvalid)
            .Append(CounterpartyProblemCodesV1.ValidationFailed)
            .Order(StringComparer.Ordinal),
    ];

    private static readonly string[] OpeningBatch409Codes =
    [
        .. CounterpartyOpeningBatchHttpCodesV1.Status409Codes
            .Append(CounterpartyClientContract.RequiredCode)
            .Append(CounterpartyClientContract.UnsupportedCode)
            .Order(StringComparer.Ordinal),
    ];

    private static readonly string[] OpeningBatchRead409Codes =
        [CounterpartyClientContract.RequiredCode, CounterpartyClientContract.UnsupportedCode];

    /// <summary>The pending-line read also refuses a batch that is not approved and incomplete.</summary>
    private static readonly string[] OpeningBatchPendingLines409Codes =
    [
        .. OpeningBatchRead409Codes.Append(CounterpartyOpeningBatchCodesV1.NotIncomplete).Order(StringComparer.Ordinal),
    ];

    private static readonly string[] OpeningBatch404Codes =
        [.. CounterpartyOpeningBatchHttpCodesV1.Status404Codes.Order(StringComparer.Ordinal)];

    private static readonly string[] OpeningBatch422Codes =
        [.. CounterpartyOpeningBatchHttpCodesV1.Status422Codes.Order(StringComparer.Ordinal)];

    private static readonly string[] OpeningBatch503Codes =
        [.. CounterpartyOpeningBatchHttpCodesV1.Status503Codes.Order(StringComparer.Ordinal)];

    private static void MapOpeningBatchEndpoints(RouteGroupBuilder group)
    {
        group.MapPost($"{OpeningBatchesPath}/preview", async (
                HttpContext httpContext,
                ICounterpartyOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0) return OpeningBatchQueryInvalid();
                var read = await ReadOpeningBatchBodyAsync<PreviewCounterpartyOpeningBatchV1>(httpContext, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    return Results.Ok(await service.PreviewAsync(read.Request!.FileName, read.Request.Content, cancellationToken));
                }
                catch (CounterpartyOpeningBatchException exception)
                {
                    return CounterpartyOpeningBatchProblem(exception, correlation);
                }
            })
            .WithName("PreviewCounterpartyOpeningBatchV1")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesCreate)
            .Accepts<PreviewCounterpartyOpeningBatchV1>("application/json")
            .Produces<CounterpartyOpeningBatchPreviewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(OpeningBatch400Codes)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(OpeningBatchRead409Codes)
            .ProducesErpServiceUnavailable(OpeningBatch503Codes)
            .ProducesErpAuthenticatedProblems();

        group.MapPost(OpeningBatchesPath, async (
                HttpContext httpContext,
                ICounterpartyOpeningBatchServiceV1 service,
                ICurrentUser currentUser,
                ICompanyContext companyContext,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0) return OpeningBatchQueryInvalid();
                if (!TryReadCommandMetadata(httpContext, currentUser, companyContext, correlation, out var metadata))
                    return InvalidCommandMetadata();
                var read = await ReadOpeningBatchBodyAsync<SubmitCounterpartyOpeningBatchV1>(httpContext, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var submitted = await service.SubmitAsync(read.Request!.FileName, read.Request.Content,
                        read.Request.ExpectedContentSha256, metadata, cancellationToken);
                    // ADR-011: the first apply is 201; a replay of the same key and payload is 200 with the replay headers.
                    if (!submitted.Replayed) return Results.Json(submitted.View, statusCode: StatusCodes.Status201Created);
                    ApplyOpeningBatchReplayHeaders(httpContext, submitted.OriginalCorrelationId);
                    return Results.Ok(submitted.View);
                }
                catch (CounterpartyOpeningBatchException exception)
                {
                    return CounterpartyOpeningBatchProblem(exception, correlation);
                }
            })
            .WithName("SubmitCounterpartyOpeningBatchV1")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesCreate)
            // The first apply is 201; only its replay (200) carries the replay headers.
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<SubmitCounterpartyOpeningBatchV1>("application/json")
            .Produces<CounterpartyOpeningBatchViewV1>(StatusCodes.Status201Created)
            .Produces<CounterpartyOpeningBatchViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(OpeningBatch400Codes)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(OpeningBatch409Codes)
            .ProducesErpUnprocessableEntity(OpeningBatch422Codes)
            .ProducesErpServiceUnavailable(OpeningBatch503Codes)
            .ProducesErpAuthenticatedProblems();

        group.MapPost($"{OpeningBatchPath}/decision", async (
                Guid batchId,
                HttpContext httpContext,
                ICounterpartyOpeningBatchServiceV1 service,
                ICurrentUser currentUser,
                ICompanyContext companyContext,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0) return OpeningBatchQueryInvalid();
                if (!TryReadCommandMetadata(httpContext, currentUser, companyContext, correlation, out var metadata))
                    return InvalidCommandMetadata();
                var read = await ReadOpeningBatchBodyAsync<DecideCounterpartyOpeningBatchV1>(httpContext, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var decided = await service.DecideAsync(batchId, read.Request!, metadata, cancellationToken);
                    if (decided.Replayed) ApplyOpeningBatchReplayHeaders(httpContext, decided.OriginalCorrelationId);
                    return Results.Ok(decided.Result);
                }
                catch (CounterpartyOpeningBatchException exception)
                {
                    return CounterpartyOpeningBatchProblem(exception, correlation);
                }
            })
            .WithName("DecideCounterpartyOpeningBatchV1")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyOpeningBatchesApprove)
            .RequiresNonEmptyGuidPathParameter("batchId")
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<DecideCounterpartyOpeningBatchV1>("application/json")
            .Produces<CounterpartyOpeningBatchDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(OpeningBatch400Codes)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(OpeningBatch404Codes)
            .ProducesErpConflict(OpeningBatch409Codes)
            .ProducesErpServiceUnavailable(OpeningBatch503Codes)
            .ProducesErpAuthenticatedProblems();

        group.MapGet($"{OpeningBatchesPath}/review-queue", async (
                HttpContext httpContext,
                ICounterpartyOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0) return OpeningBatchQueryInvalid();
                try
                {
                    return Results.Ok(await service.ListForDecisionAsync(cancellationToken));
                }
                catch (CounterpartyOpeningBatchException exception)
                {
                    return CounterpartyOpeningBatchProblem(exception, correlation);
                }
            })
            .WithName("ListCounterpartyOpeningBatchReviewQueueV1")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyOpeningBatchesApprove)
            .Produces<CounterpartyOpeningBatchQueueV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed)
            .ProducesErpConflict(OpeningBatchRead409Codes)
            .ProducesErpServiceUnavailable(OpeningBatch503Codes)
            .ProducesErpAuthenticatedProblems();

        group.MapGet($"{OpeningBatchPath}/pending-lines", async (
                Guid batchId,
                HttpContext httpContext,
                ICounterpartyOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0) return OpeningBatchQueryInvalid();
                try
                {
                    return Results.Ok(await service.ReadPendingLinesAsync(batchId, cancellationToken));
                }
                catch (CounterpartyOpeningBatchException exception)
                {
                    return CounterpartyOpeningBatchProblem(exception, correlation);
                }
            })
            .WithName("ListCounterpartyOpeningBatchPendingLinesV1")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyOpeningBatchesApprove)
            .RequiresNonEmptyGuidPathParameter("batchId")
            .Produces<CounterpartyOpeningBatchPendingLinesV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed)
            .ProducesErpNotFound(OpeningBatch404Codes)
            .ProducesErpConflict(OpeningBatchPendingLines409Codes)
            .ProducesErpServiceUnavailable(OpeningBatch503Codes)
            .ProducesErpAuthenticatedProblems();

        group.MapPost($"{OpeningBatchPath}/exclusions", async (
                Guid batchId,
                HttpContext httpContext,
                ICounterpartyOpeningBatchServiceV1 service,
                ICurrentUser currentUser,
                ICompanyContext companyContext,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0) return OpeningBatchQueryInvalid();
                if (!TryReadCommandMetadata(httpContext, currentUser, companyContext, correlation, out var metadata))
                    return InvalidCommandMetadata();
                var read = await ReadOpeningBatchBodyAsync<ExcludeCounterpartyOpeningBatchLinesV1>(httpContext, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var excluded = await service.ExcludeLinesAsync(batchId, read.Request!, metadata, cancellationToken);
                    if (excluded.Replayed) ApplyOpeningBatchReplayHeaders(httpContext, excluded.OriginalCorrelationId);
                    return Results.Ok(excluded.Result);
                }
                catch (CounterpartyOpeningBatchException exception)
                {
                    return CounterpartyOpeningBatchProblem(exception, correlation);
                }
            })
            .WithName("ExcludeCounterpartyOpeningBatchLinesV1")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyOpeningBatchesApprove)
            .RequiresNonEmptyGuidPathParameter("batchId")
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<ExcludeCounterpartyOpeningBatchLinesV1>("application/json")
            .Produces<CounterpartyOpeningBatchDecisionResultV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(OpeningBatch400Codes)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(OpeningBatch404Codes)
            .ProducesErpConflict(OpeningBatch409Codes)
            .ProducesErpUnprocessableEntity(OpeningBatch422Codes)
            .ProducesErpServiceUnavailable(OpeningBatch503Codes)
            .ProducesErpAuthenticatedProblems();

        MapOpeningBatchRead(group, OpeningBatchPath, "GetCounterpartyOpeningBatchV1",
            ErpPermissions.CounterpartyPartiesCreate, forDecision: false);
        MapOpeningBatchRead(group, $"{OpeningBatchPath}/review", "ReviewCounterpartyOpeningBatchV1",
            ErpPermissions.CounterpartyOpeningBatchesApprove, forDecision: true);
        MapOpeningBatchLinesRead(group, $"{OpeningBatchPath}/lines", "ListCounterpartyOpeningBatchLinesV1",
            ErpPermissions.CounterpartyPartiesCreate, forDecision: false);
        MapOpeningBatchLinesRead(group, $"{OpeningBatchPath}/review/lines", "ReviewCounterpartyOpeningBatchLinesV1",
            ErpPermissions.CounterpartyOpeningBatchesApprove, forDecision: true);
    }

    /// <summary>The batch read: the preparer's route under the create name, the approver's review route under the approve name.</summary>
    private static void MapOpeningBatchRead(RouteGroupBuilder group, string route, string name, string permission,
        bool forDecision) =>
        group.MapGet(route, async (
                Guid batchId,
                HttpContext httpContext,
                ICounterpartyOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0) return OpeningBatchQueryInvalid();
                try
                {
                    return Results.Ok(await service.ReadAsync(batchId, forDecision, cancellationToken));
                }
                catch (CounterpartyOpeningBatchException exception)
                {
                    return CounterpartyOpeningBatchProblem(exception, correlation);
                }
            })
            .WithName(name)
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .RequiresNonEmptyGuidPathParameter("batchId")
            .Produces<CounterpartyOpeningBatchViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed)
            .ProducesErpNotFound(OpeningBatch404Codes)
            .ProducesErpConflict(OpeningBatchRead409Codes)
            .ProducesErpServiceUnavailable(OpeningBatch503Codes)
            .ProducesErpAuthenticatedProblems();

    /// <summary>
    /// A page of the batch's lines in line order: <c>offset</c> (default 0) and <c>limit</c> (default 100, at most
    /// <see cref="CounterpartyOpeningBatchFormatV1.MaximumLinesPerPage"/>) are the only query parameters, each once; a value
    /// out of range is 400 <c>counterparty_opening_batch_page_invalid</c>.
    /// </summary>
    private static void MapOpeningBatchLinesRead(RouteGroupBuilder group, string route, string name, string permission,
        bool forDecision) =>
        group.MapGet(route, async (
                Guid batchId,
                int? offset,
                int? limit,
                HttpContext httpContext,
                ICounterpartyOpeningBatchServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (!IsOpeningBatchPageQuery(httpContext.Request.Query))
                    return CounterpartyOpeningBatchProblem(new CounterpartyOpeningBatchException(
                        StatusCodes.Status400BadRequest, CounterpartyOpeningBatchCodesV1.PageInvalid), correlation);
                try
                {
                    return Results.Ok(await service.ReadLinesAsync(batchId, forDecision, offset ?? 0,
                        limit ?? OpeningBatchDefaultLinesPerPage, cancellationToken));
                }
                catch (CounterpartyOpeningBatchException exception)
                {
                    return CounterpartyOpeningBatchProblem(exception, correlation);
                }
            })
            .WithName(name)
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .RequiresNonEmptyGuidPathParameter("batchId")
            .Produces<CounterpartyOpeningBatchLinesV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CounterpartyOpeningBatchCodesV1.PageInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpNotFound(OpeningBatch404Codes)
            .ProducesErpConflict(OpeningBatchRead409Codes)
            .ProducesErpServiceUnavailable(OpeningBatch503Codes)
            .ProducesErpAuthenticatedProblems();

    /// <summary>
    /// Only <c>offset</c> and <c>limit</c>, each at most once; the owner refuses a value out of range with the same code.
    /// A value that is not an integer never reaches here (the binder answers 400).
    /// </summary>
    private static bool IsOpeningBatchPageQuery(IQueryCollection query) =>
        query.All(pair => pair.Value.Count == 1 && (pair.Key is "offset" or "limit"));

    /// <summary>
    /// The JSON body: 415 unless the request says JSON; 400 <c>validation_failed</c> for a body that is not the request's
    /// exact shape (unknown members, missing required members, bad base64).
    /// </summary>
    private static async Task<(T? Request, IResult? Problem)> ReadOpeningBatchBodyAsync<T>(HttpContext httpContext,
        CancellationToken cancellationToken)
        where T : class
    {
        if (!httpContext.Request.HasJsonContentType())
            return (null, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        try
        {
            var request = await httpContext.Request.ReadFromJsonAsync<T>(cancellationToken);
            return request is null ? (null, OpeningBatchBodyInvalid()) : (request, null);
        }
        catch (JsonException)
        {
            return (null, OpeningBatchBodyInvalid());
        }
    }

    private static IResult OpeningBatchBodyInvalid() => ValidationProblem("Cari açılış dosyası isteği geçersiz.",
        "İstek gövdesi beklenen alanları içeren geçerli bir JSON olmalıdır.");

    private static IResult OpeningBatchQueryInvalid() => ValidationProblem("Cari açılış dosyası isteği geçersiz.",
        OpeningBatchQueryInvalidDetail);

    private static void ApplyOpeningBatchReplayHeaders(HttpContext httpContext, string? originalCorrelationId)
    {
        httpContext.Response.Headers["Idempotency-Replayed"] = "true";
        if (!string.IsNullOrEmpty(originalCorrelationId))
            httpContext.Response.Headers["Idempotency-Original-Correlation-Id"] = originalCorrelationId;
    }

    /// <summary>The owner's refusal as a problem: 401/403 code-less, a closed-set code with its correlation (and issues) otherwise.</summary>
    private static IResult CounterpartyOpeningBatchProblem(CounterpartyOpeningBatchException exception,
        ICorrelationContext correlation)
    {
        var accepted = exception.Status switch
        {
            StatusCodes.Status400BadRequest => CounterpartyOpeningBatchHttpCodesV1.Status400Codes.Contains(exception.Code),
            StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden => true,
            StatusCodes.Status404NotFound => CounterpartyOpeningBatchHttpCodesV1.Status404Codes.Contains(exception.Code),
            StatusCodes.Status409Conflict => CounterpartyOpeningBatchHttpCodesV1.Status409Codes.Contains(exception.Code),
            StatusCodes.Status422UnprocessableEntity => CounterpartyOpeningBatchHttpCodesV1.Status422Codes.Contains(exception.Code),
            StatusCodes.Status503ServiceUnavailable => CounterpartyOpeningBatchHttpCodesV1.Status503Codes.Contains(exception.Code),
            _ => false,
        };
        if (!accepted) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        if (exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden)
            return Results.Problem(statusCode: exception.Status);
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = exception.Code,
            ["correlationId"] = correlation.CorrelationId,
        };
        if (exception.Issues.Count > 0) extensions["issues"] = exception.Issues;
        return Results.Problem(statusCode: exception.Status, extensions: extensions);
    }
}
