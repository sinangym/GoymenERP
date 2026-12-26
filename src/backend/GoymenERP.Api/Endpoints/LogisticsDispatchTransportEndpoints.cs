using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Logistics.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>LOJ-D31 / YOL-D271: a sales dispatch note's vehicle, driver and carrier. The phone and TC identity number leave masked.</summary>
public static class LogisticsDispatchTransportEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public static IEndpointRouteBuilder MapLogisticsDispatchTransportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/logistics/dispatch-notes/{dispatchNoteId:guid}/transport")
            .WithTags("Logistics").RequireAuthorization().RequireCompanyContext();

        group.MapGet("", async (Guid dispatchNoteId, HttpContext http, [FromServices] ILogisticsDispatchTransportServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            NoStore(http.Response);
            try { return Results.Json(await service.GetAsync(dispatchNoteId, token), Json); }
            catch (LogisticsCustomerReturnServiceException exception) { return Problem(exception, correlation); }
        }).WithName("GetLogisticsDispatchTransportV1").Produces<DispatchTransportViewV1>()
            .ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();

        group.MapPost("", async (Guid dispatchNoteId, HttpContext http, [FromServices] ILogisticsDispatchTransportServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            NoStore(http.Response);
            if (!correlation.IsResolved || !http.Request.Headers.TryGetValue("Idempotency-Key", out var keys) || keys.Count != 1
                || keys[0] is not { Length: > 0 and <= 128 } key || string.IsNullOrWhiteSpace(key) || key.Trim() != key || key.Contains(','))
                return Problem(new(400, "command_metadata_invalid"), correlation);
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            RecordDispatchTransportV1 request;
            try
            {
                request = await JsonSerializer.DeserializeAsync<RecordDispatchTransportV1>(http.Request.Body, Json, token)
                    ?? throw new JsonException();
            }
            catch (JsonException) { return Problem(new(400, "validation_failed"), correlation); }
            try
            {
                var result = await service.RecordAsync(dispatchNoteId, request,
                    new(key, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow), token);
                if (result.IsReplay)
                {
                    http.Response.Headers["Idempotency-Replayed"] = "true";
                    http.Response.Headers["Idempotency-Original-Correlation-Id"] = result.OriginalCorrelationId;
                }
                return Results.Json(result, Json);
            }
            catch (LogisticsCustomerReturnServiceException exception) { return Problem(exception, correlation); }
        }).WithName("RecordLogisticsDispatchTransportV1").WithIdempotencyContract(200)
            .Accepts<RecordDispatchTransportV1>("application/json").Produces<DispatchTransportResponseV1>()
            .ProducesErpBadRequest("validation_failed", "command_metadata_invalid").AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsDispatchTransportCodesV1.NoteNotDraft, LogisticsDispatchTransportCodesV1.VersionConflict,
                LogisticsProblemCodesV1.SameKeyPayloadMismatch, LogisticsProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed").ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        return endpoints;
    }

    private static IResult Problem(LogisticsCustomerReturnServiceException exception, ICorrelationContext correlation) =>
        exception.Status is 401 or 403 or 404 or 503 ? Results.Problem(statusCode: exception.Status)
        : Results.Problem(statusCode: exception.Status, extensions: new Dictionary<string, object?>
        {
            ["code"] = exception.Code,
            ["errors"] = exception.Errors.Select(error => new { field = error.Field, code = error.Code }).ToArray(),
            ["correlationId"] = correlation.IsResolved ? correlation.CorrelationId : null,
        });

    private static void NoStore(HttpResponse response) { response.Headers.CacheControl = "private, no-store"; response.Headers.Pragma = "no-cache"; }
}
