using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Api.Errors;
using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Logistics.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>AG-081: request, decide and list the cancellations of definite shipments.</summary>
public static class LogisticsShipmentCancellationEndpoints
{
    public const string Path = "/api/v1/logistics/shipment-cancellations";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };

    public static IEndpointRouteBuilder MapLogisticsShipmentCancellationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Path).WithTags("Logistics").RequireAuthorization().RequireCompanyContext()
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata());
        group.MapGet("/{instructionId:guid}", ListAsync).RequireAuthorization(LogisticsPermissionManifestV1.InstructionsRead)
            .WithName("ListLogisticsShipmentCancellationsV1").Produces<ShipmentCancellationListV1>()
            .ProducesErpBadRequest().ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        Command(group.MapPost("/{instructionId:guid}", RequestAsync)
            .RequireAuthorization(LogisticsPermissionManifestV1.ShipmentCancellationsRequest)
            .WithName("RequestLogisticsShipmentCancellationV1").Accepts<RequestShipmentCancellationV1>("application/json"));
        Command(group.MapPost("/{cancellationId:guid}/approve", ApproveAsync)
            .RequireAuthorization(LogisticsPermissionManifestV1.ShipmentCancellationsDecision)
            .WithName("ApproveLogisticsShipmentCancellationV1").Accepts<ApproveShipmentCancellationV1>("application/json"));
        Command(group.MapPost("/{cancellationId:guid}/reject", RejectAsync)
            .RequireAuthorization(LogisticsPermissionManifestV1.ShipmentCancellationsDecision)
            .WithName("RejectLogisticsShipmentCancellationV1").Accepts<RejectShipmentCancellationV1>("application/json"));
        return endpoints;
    }

    private static void Command(RouteHandlerBuilder route) => route.Produces<ShipmentCancellationViewV1>().WithIdempotencyContract(200, 409)
        .ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody().ProducesErpCodeLessNotFound().ProducesErpUnsupportedMediaType()
        .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();

    private static async Task<IResult> ListAsync(Guid instructionId, HttpContext http,
        [FromServices] LogisticsShipmentCancellationHost? host, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        if (host is null) return Results.Problem(statusCode: 503);
        try { return Results.Json(await host.ListAsync(instructionId, token), Json); }
        catch (LogisticsInstructionServiceException error) { return Problem(error); }
    }

    private static Task<IResult> RequestAsync(Guid instructionId, HttpContext http, ICorrelationContext correlation,
        [FromServices] LogisticsShipmentCancellationHost? host, CancellationToken token) =>
        WriteAsync<RequestShipmentCancellationV1>(http, correlation, host,
            (body, metadata) => host!.RequestAsync(instructionId, body, metadata, token), token);

    private static Task<IResult> ApproveAsync(Guid cancellationId, HttpContext http, ICorrelationContext correlation,
        [FromServices] LogisticsShipmentCancellationHost? host, CancellationToken token) =>
        WriteAsync<ApproveShipmentCancellationV1>(http, correlation, host,
            (body, metadata) => host!.ApproveAsync(cancellationId, body, metadata, token), token);

    private static Task<IResult> RejectAsync(Guid cancellationId, HttpContext http, ICorrelationContext correlation,
        [FromServices] LogisticsShipmentCancellationHost? host, CancellationToken token) =>
        WriteAsync<RejectShipmentCancellationV1>(http, correlation, host,
            (body, metadata) => host!.RejectAsync(cancellationId, body, metadata, token), token);

    private static async Task<IResult> WriteAsync<T>(HttpContext http, ICorrelationContext correlation,
        LogisticsShipmentCancellationHost? host, Func<T, LogisticsCommandMetadata, Task<ShipmentCancellationViewV1>> action,
        CancellationToken token)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        if (host is null) return Results.Problem(statusCode: 503);
        if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
        var keys = http.Request.Headers["Idempotency-Key"];
        if (http.Request.Query.Count != 0 || !correlation.IsResolved || keys.Count != 1 || keys[0]?.Trim() is not { Length: > 0 and <= 128 } key
            || key.Contains(',') || key.Any(char.IsControl)) return Results.Problem(statusCode: 400);
        try
        {
            var body = await JsonSerializer.DeserializeAsync<T>(http.Request.Body, Json, token) ?? throw new JsonException();
            var response = await action(body, new(key, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow));
            if (response.IsReplay)
            {
                http.Response.Headers["Idempotency-Replayed"] = "true";
                http.Response.Headers["Idempotency-Original-Correlation-Id"] = response.OriginalCorrelationId;
            }

            return Results.Json(response, Json);
        }
        catch (JsonException) { return Results.Problem(statusCode: 400); }
        catch (LogisticsInstructionServiceException error) { return Problem(error); }
    }

    private static IResult Problem(LogisticsInstructionServiceException error) =>
        error.Status is 400 or 401 or 403 or 404 or 503
            ? Results.Problem(statusCode: error.Status)
            : Results.Problem(statusCode: error.Status, extensions: new Dictionary<string, object?> { ["code"] = error.Code });
}
