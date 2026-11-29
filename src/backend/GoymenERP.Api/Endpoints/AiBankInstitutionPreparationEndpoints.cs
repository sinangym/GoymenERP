using System.Text.Json;
using GoymenERP.Api.Ai.Preparation;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.Endpoints;

public static class AiBankInstitutionPreparationEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static IEndpointRouteBuilder MapAiBankInstitutionPreparationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/ai/preparations/bank-institutions", async (HttpContext http,
            AiBankInstitutionPreparationServiceV1 service, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            if (http.Request.Query.Count != 0) return Results.Problem(statusCode: 400);
            try
            {
                using var document = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: token);
                var root = document.RootElement;
                var fields = new[] { "expectedVersion", "bankInstitutionId", "name", "eftCode", "active", "validFrom", "validThrough", "reason" };
                if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != fields.Length
                    || root.EnumerateObject().Any(x => !fields.Contains(x.Name, StringComparer.Ordinal))
                    || root.EnumerateObject().Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != fields.Length)
                    return Results.Problem(statusCode: 400);
                var proposal = root.Deserialize<AiBankInstitutionProposalV1>(Json);
                var result = await service.PrepareAsync(proposal, token);
                return result.StatusCode == 200 && result.Preparation is { } preparation
                    ? Results.Ok(preparation) : Results.Problem(statusCode: result.StatusCode);
            }
            catch (JsonException) { return Results.Problem(statusCode: 400); }
        }).RequireAuthorization(ErpPermissions.AiPanelUse).RequireCompanyContext()
            .WithName("PrepareAiBankInstitutionFormV1").WithTags("Ai")
            .Accepts<AiBankInstitutionProposalV1>("application/json").Produces<AiBankInstitutionPreparationV1>()
            .ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessConflict().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
        return endpoints;
    }
}
