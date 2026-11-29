using System.Text.Json;
using GoymenERP.Api.Ai.Preparation;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.Endpoints;

public static class AiRolePreparationCapabilityImpactEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static IEndpointRouteBuilder MapAiRolePreparationCapabilityImpactEndpoints(this IEndpointRouteBuilder endpoints)
    {
        foreach (var critical in new[] { true, false })
        {
            var family = critical ? "critical-role-requests" : "role-assignment-forms";
            endpoints.MapPost($"/api/v1/ai/preparations/{family}/capability-prerequisites", async
                (HttpContext http, AiRolePreparationCapabilityImpactServiceV1 service, CancellationToken token) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
                if (http.Request.Query.Count != 0) return Results.Problem(statusCode: 400);
                try
                {
                    using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: token);
                    if (!Exact(doc.RootElement, ["proposal", "sourceSha256"])
                        || !doc.RootElement.TryGetProperty("proposal", out var proposal)
                        || !Exact(proposal, ["userId", "roleId", "validFromUtc", "validUntilUtc", "reason"])) return Results.Problem(statusCode: 400);
                    var answer = await service.ReadAsync(doc.RootElement.Deserialize<AiCriticalRoleRequestPreviewV1>(Json), critical, token);
                    return answer.StatusCode == 200 && answer.Projection is not null ? Results.Ok(answer.Projection) : Results.Problem(statusCode: answer.StatusCode);
                }
                catch (JsonException) { return Results.Problem(statusCode: 400); }
            }).RequireAuthorization(ErpPermissions.AiPanelUse).RequireCompanyContext().WithTags("Ai")
                .WithName(critical ? "ReadCriticalRequestCapabilityPrerequisitesV1" : "ReadRoleFormCapabilityPrerequisitesV1")
                .Accepts<AiCriticalRoleRequestPreviewV1>("application/json").Produces<AiRoleCapabilityImpactV1>()
                .ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody().ProducesErpUnsupportedMediaType()
                .ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
        }
        return endpoints;
    }
    private static bool Exact(JsonElement root, string[] fields) => root.ValueKind == JsonValueKind.Object
        && root.EnumerateObject().Count() == fields.Length && root.EnumerateObject().All(x => fields.Contains(x.Name, StringComparer.Ordinal))
        && root.EnumerateObject().Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() == fields.Length;
}
