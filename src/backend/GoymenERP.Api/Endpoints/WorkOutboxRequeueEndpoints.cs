using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// AG-064: the deliveries that ran out of attempts (<c>GET /api/v1/work/outbox/stuck-deliveries</c>) and one more attempt for one of
/// them (<c>POST …/requeue</c>: expected version, reason, exactly one Idempotency-Key, strict JSON body). Both need
/// <c>work.outbox.requeue</c> company-wide. The event's content is not shown. 401/403/404/503 are code-less.
/// </summary>
public static class WorkOutboxRequeueEndpoints
{
    public const string Path = "/api/v1/work/outbox/stuck-deliveries";

    private static readonly JsonSerializerOptions Json =
        new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public static IEndpointRouteBuilder MapWorkOutboxRequeueEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Path).WithTags("Work").RequireAuthorization().RequireCompanyContext();

        group.MapGet("", async (HttpContext http, [FromServices] IWorkOutboxRequeueServiceV1 service, ICorrelationContext correlation,
                CancellationToken token, int skip = 0, int pageSize = WorkOutboxRequeueLimitsV1.DefaultPageSize) =>
            {
                NoStore(http.Response);
                try { return Results.Json(await service.ListAsync(skip, pageSize, token)); }
                catch (WorkOutboxRequeueException exception) { return Problem(exception, correlation, http); }
            })
            .WithName("GetWorkOutboxStuckDeliveriesV1")
            .Produces<WorkOutboxStuckDeliveryPageV1>()
            .ProducesErpBadRequest(WorkOutboxRequeueProblemCodesV1.ValidationFailed)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/requeue", (HttpContext http, [FromServices] IWorkOutboxRequeueServiceV1 service, ICorrelationContext correlation,
                CancellationToken token) => RequeueAsync(http, service, correlation, token))
            .WithName("RequeueWorkOutboxDeliveryV1")
            .Accepts<RequeueWorkOutboxDeliveryRequestV1>("application/json")
            .WithIdempotencyContract(200, 409)
            .Produces<WorkOutboxStuckDeliveryV1>()
            .ProducesErpBadRequest(WorkOutboxRequeueProblemCodesV1.ValidationFailed, WorkOutboxRequeueProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnprocessableEntity([WorkOutboxRequeueProblemCodesV1.ValidationFailed])
            .ProducesErpConflict(WorkOutboxRequeueProblemCodesV1.NotPoisoned, WorkOutboxRequeueProblemCodesV1.VersionConflict,
                WorkOutboxRequeueProblemCodesV1.SameKeyPayloadMismatch, WorkOutboxRequeueProblemCodesV1.ConcurrentChange)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        return endpoints;
    }

    private static async Task<IResult> RequeueAsync(HttpContext http, IWorkOutboxRequeueServiceV1 service, ICorrelationContext correlation,
        CancellationToken token)
    {
        NoStore(http.Response);
        if (!correlation.IsResolved || !http.Request.Headers.TryGetValue("Idempotency-Key", out var keys) || keys.Count != 1
            || keys[0] is not { Length: > 0 and <= 128 } key || string.IsNullOrWhiteSpace(key) || key.Trim() != key || key.Contains(','))
        {
            return Problem(new(400, WorkOutboxRequeueProblemCodesV1.CommandMetadataInvalid), correlation, http);
        }

        if (!http.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        try
        {
            var request = await JsonSerializer.DeserializeAsync<RequeueWorkOutboxDeliveryRequestV1>(http.Request.Body, Json, token)
                ?? throw new JsonException();
            var result = await service.RequeueAsync(request, new(key, correlation.CorrelationId, correlation.CausationId), token);
            if (result.Replayed) Replayed(http.Response, result.CorrelationId);
            return Results.Json(result.Delivery);
        }
        catch (JsonException)
        {
            return Problem(new(400, WorkOutboxRequeueProblemCodesV1.ValidationFailed), correlation, http);
        }
        catch (WorkOutboxRequeueException exception)
        {
            return Problem(exception, correlation, http);
        }
    }

    private static IResult Problem(WorkOutboxRequeueException exception, ICorrelationContext correlation, HttpContext http)
    {
        if (exception is { IsReplay: true, OriginalCorrelationId: { } original }) Replayed(http.Response, original);
        return exception.Status is 401 or 403 or 404 or 503
            ? Results.Problem(statusCode: exception.Status)
            : Results.Problem(statusCode: exception.Status, extensions: new Dictionary<string, object?>
                { ["code"] = exception.Code, ["correlationId"] = correlation.IsResolved ? correlation.CorrelationId : null });
    }

    private static void Replayed(HttpResponse response, string original)
    {
        response.Headers["Idempotency-Replayed"] = "true";
        response.Headers["Idempotency-Original-Correlation-Id"] = original;
    }

    private static void NoStore(HttpResponse response)
    {
        response.Headers.CacheControl = "private, no-store";
        response.Headers.Pragma = "no-cache";
    }
}
