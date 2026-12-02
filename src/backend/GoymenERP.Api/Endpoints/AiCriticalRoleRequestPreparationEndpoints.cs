using System.Text.Json;
using GoymenERP.Api.Ai.Preparation;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.Endpoints;

public static class AiCriticalRoleRequestPreparationEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static IEndpointRouteBuilder MapAiCriticalRoleRequestPreparationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/ai/preparations/critical-role-requests")
            .RequireAuthorization(ErpPermissions.AiPanelUse).RequireCompanyContext().WithTags("Ai");
        group.MapPost("/from-text", async (HttpContext http, AiCriticalRoleRequestPreparationServiceV1 service, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            if (http.Request.Query.Count != 0) return Results.Problem(statusCode: 400);
            try
            {
                using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: token);
                if (!Exact(doc.RootElement, ["userId", "roleId", "question"])) return Results.Problem(statusCode: 400);
                return Response(await service.FromTextAsync(doc.RootElement.Deserialize<AiCriticalRoleRequestNaturalV1>(Json), token));
            }
            catch (JsonException) { return Results.Problem(statusCode: 400); }
        }).WithName("PrepareCriticalRoleRequestFromTextV1").Accepts<AiCriticalRoleRequestNaturalV1>("application/json")
            .Produces<AiCriticalRoleRequestHandoffV1>().ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpUnprocessableEntity("ai_critical_request_untrusted_output").ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
        group.MapPost("/preview", async (HttpContext http, AiCriticalRoleRequestPreparationServiceV1 service, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            if (http.Request.Query.Count != 0) return Results.Problem(statusCode: 400);
            try
            {
                using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: token);
                if (!Exact(doc.RootElement, ["proposal", "sourceSha256"])
                    || !Exact(doc.RootElement.GetProperty("proposal"), ["userId", "roleId", "validFromUtc", "validUntilUtc", "reason"])) return Results.Problem(statusCode: 400);
                return Response(await service.PreviewAsync(doc.RootElement.Deserialize<AiCriticalRoleRequestPreviewV1>(Json), token));
            }
            catch (JsonException) { return Results.Problem(statusCode: 400); }
        }).WithName("PreviewCriticalRoleRequestHumanFormV1").Accepts<AiCriticalRoleRequestPreviewV1>("application/json")
            .Produces<AiCriticalRoleRequestHandoffV1>().ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpUnprocessableEntity("ai_critical_request_untrusted_output").ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
        return endpoints;
    }
    private static bool Exact(JsonElement root, string[] fields) => root.ValueKind == JsonValueKind.Object
        && root.EnumerateObject().Count() == fields.Length && root.EnumerateObject().All(x => fields.Contains(x.Name, StringComparer.Ordinal))
        && root.EnumerateObject().Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() == fields.Length;
    private static IResult Response(AiCriticalRoleRequestAnswerV1 result) => result.StatusCode == 200 && result.Handoff is not null
        ? Results.Ok(result.Handoff) : Results.Problem(statusCode: result.StatusCode,
            extensions: result.StatusCode == 422 ? new Dictionary<string, object?> { ["code"] = "ai_critical_request_untrusted_output" } : null);
}
