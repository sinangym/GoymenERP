using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Api.Ai.Pilot;
using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>Native authenticated exact-read surface, not MCP/OAuth registration or an enabled external provider.</summary>
public static class AiExternalReadPilotEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true };
    public static IEndpointRouteBuilder MapAiExternalReadPilotEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/ai/external-read-pilot/read", async (HttpContext http,
            [FromServices] AiExternalReadPilotServiceV1 service, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.Pragma = "no-cache";
            if (http.Request.Query.Count != 0) return Problem(400);
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            AiExternalReadPilotRequestV1? request;
            try
            {
                using var body = await JsonDocument.ParseAsync(http.Request.Body, new JsonDocumentOptions { MaxDepth = 32 }, token);
                if (body.RootElement.ValueKind != JsonValueKind.Object) return Problem(400);
                _ = AiCanonicalJson.Canonicalize(body.RootElement.GetRawText());
                request = body.RootElement.Deserialize<AiExternalReadPilotRequestV1>(Json);
            }
            catch (JsonException) { return Problem(400); }
            if (request is null || string.IsNullOrWhiteSpace(request.ToolId) || string.IsNullOrWhiteSpace(request.ToolVersion)
                || request.Arguments.ValueKind != JsonValueKind.Object) return Problem(400);
            var result = await service.ReadAsync(request, token);
            return result.Status switch
            {
                AiExternalReadPilotStatusV1.Read when result.Response is not null => Results.Json(result.Response),
                AiExternalReadPilotStatusV1.Invalid => Problem(400),
                AiExternalReadPilotStatusV1.Refused => Problem(403),
                AiExternalReadPilotStatusV1.NotFound => Problem(404),
                _ => Problem(503)
            };
        }).WithName("ReadExternalAiPilotToolV1").WithTags("Ai").RequireAuthorization(ErpPermissions.AiPanelUse).RequireCompanyContext()
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .Accepts<AiExternalReadPilotRequestV1>("application/json").Produces<AiExternalReadPilotResponseV1>()
            .ProducesErpBadRequest("ai_external_read_invalid").AllowsEmptyErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound("not_found").ProducesErpAuthenticatedProblems()
            .ProducesErpServiceUnavailable();
        return endpoints;
    }
    private static IResult Problem(int status) => Results.Problem(statusCode: status,
        extensions: new Dictionary<string, object?> { ["code"] = status == 400 ? "ai_external_read_invalid"
            : status == 403 ? "forbidden" : status == 404 ? "not_found" : "service_unavailable" });
}
