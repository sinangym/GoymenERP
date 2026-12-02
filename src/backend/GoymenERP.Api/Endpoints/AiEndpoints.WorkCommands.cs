using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Api.Ai.Commands;
using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.Endpoints;

public sealed record WorkAiCommandProposalApiV1(string Question, string ToolId, string ArgumentsJson);
public sealed record WorkAiCommandApprovalApiV1(string PreviewHash);
public sealed record WorkAiCommandExecutionApiV1(string PreviewHash, Guid ApprovalId);
public sealed record WorkAiCommandSecondApprovalApiV1(string PreviewHash, Guid ApprovalId, string Password);
public sealed record WorkAiCommandApiResultV1(Guid CompanyId, string Status, string? ReasonCode,
    AiCommandPreviewViewV1? Preview, Guid? ApprovalId, string? ResultVersion, bool IsReplay);

public static partial class AiEndpoints
{
    private static readonly JsonSerializerOptions WorkCommandJson = new(JsonSerializerDefaults.Web)
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true };

    public static IEndpointRouteBuilder MapAiWorkCommandEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/ai/work-commands").WithTags("Ai")
            .RequireAuthorization(ErpPermissions.AiPanelUse).RequireCompanyContext()
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata());
        group.MapPost("/preview", async (HttpContext http, AiCommandPipeline pipeline, ICompanyContext company,
            ICurrentUser user, IErpAuthorityRevalidationService authority, CancellationToken token) =>
        {
            NoStore(http);
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            try
            {
                var request = await WorkCommandBody<WorkAiCommandProposalApiV1>(http, token);
                if (request is null || !WorkAiCommandToolV1.TryFamily(request.ToolId, out var family)
                    || !WorkAiCommandToolV1.TryInput(family, request.ArgumentsJson, out _)) return Results.Problem(statusCode: 400);
                var bound = await WorkCommandScope(company, user, authority, token);
                if (bound is null) return Results.Problem(statusCode: 403);
                var result = await pipeline.ProposeAsync(new(request.Question, request.ToolId, "1", request.ArgumentsJson), token);
                if (bound != await WorkCommandScope(company, user, authority, token)) return Results.Problem(statusCode: 403);
                // A provider cannot redirect this endpoint to another command family, including email or a closed operation.
                if (result.Preview is { } preview && (preview.ToolId != request.ToolId || preview.ToolVersion != "1"
                    || preview.CanonicalCommandJson != AiCanonicalJson.Canonicalize(request.ArgumentsJson))) return Results.Problem(statusCode: 503);
                return WorkCommandResult(bound.Value.Company, result);
            }
            catch (JsonException) { return Results.Problem(statusCode: 400); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception) { return Results.Problem(statusCode: 503); }
        }).WithName("PreviewOwnAiWorkCommandV1").Accepts<WorkAiCommandProposalApiV1>("application/json")
            .Produces<WorkAiCommandApiResultV1>().ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody().AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();

        group.MapGet("/{previewId:guid}", async (Guid previewId, HttpContext http, AiCommandPipeline pipeline,
            IAiCommandLedgerV1 ledger, ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority, CancellationToken token)
            => await WorkCommandAction("review", previewId, http, pipeline, ledger, company, user, authority, token))
            .WithName("ReviewOwnAiWorkCommandV1").Produces<WorkAiCommandApiResultV1>().ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody()
            .ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable();
        group.MapGet("/{previewId:guid}/second-review", async (Guid previewId, HttpContext http, AiCommandPipeline pipeline,
            IAiCommandLedgerV1 ledger, ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority, CancellationToken token)
            => await WorkCommandAction("second-review", previewId, http, pipeline, ledger, company, user, authority, token))
            .WithName("ReviewAiWorkCommandForSecondApprovalV1").Produces<WorkAiCommandApiResultV1>().ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody()
            .ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable();
        group.MapPost("/{previewId:guid}/second-approve", async (Guid previewId, HttpContext http, AiCommandPipeline pipeline,
            IAiCommandLedgerV1 ledger, ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority, CancellationToken token)
            => await WorkCommandAction("second-approve", previewId, http, pipeline, ledger, company, user, authority, token))
            .WithName("SecondApproveAiWorkCommandV1").Accepts<WorkAiCommandSecondApprovalApiV1>("application/json")
            .Produces<WorkAiCommandApiResultV1>().ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody().AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable();
        foreach (var action in new[] { "approve", "execute", "reject" })
        {
            var route = group.MapPost("/{previewId:guid}/" + action, async (Guid previewId, HttpContext http, AiCommandPipeline pipeline,
                IAiCommandLedgerV1 ledger, ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority, CancellationToken token)
                => await WorkCommandAction(action, previewId, http, pipeline, ledger, company, user, authority, token))
                .WithName(action switch { "approve" => "ApproveOwnAiWorkCommandPreviewV1", "execute" => "ExecuteOwnApprovedAiWorkCommandV1", _ => "RejectOwnAiWorkCommandPreviewV1" })
                .Produces<WorkAiCommandApiResultV1>().ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody().AllowsEmptyErpBadRequestBody()
                .ProducesErpUnsupportedMediaType().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable();
            if (action == "execute") route.Accepts<WorkAiCommandExecutionApiV1>("application/json");
            else route.Accepts<WorkAiCommandApprovalApiV1>("application/json");
        }
        return endpoints;
    }

    private static async Task<IResult> WorkCommandAction(string action, Guid previewId, HttpContext http, AiCommandPipeline pipeline,
        IAiCommandLedgerV1 ledger, ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority, CancellationToken token)
    {
        NoStore(http);
        if (previewId == Guid.Empty || http.Request.Query.Count != 0) return Results.Problem(statusCode: 400);
        if (action is not ("review" or "second-review") && !http.Request.HasJsonContentType()) return Results.StatusCode(415);
        try
        {
            var bound = await WorkCommandScope(company, user, authority, token);
            if (bound is null) return Results.Problem(statusCode: 403);
            if (!ledger.IsAvailable) return Results.Problem(statusCode: 503);
            var record = await ledger.GetAsync(bound.Value.Company, previewId, token);
            if (bound != await WorkCommandScope(company, user, authority, token)) return Results.Problem(statusCode: 403);
            if (record is null || record.Context.CompanyId != bound.Value.Company
                || action is not ("second-review" or "second-approve") && record.Context.ActorId != bound.Value.Actor
                || record.ToolVersion != "1" || !WorkAiCommandToolV1.TryFamily(record.ToolId, out _)) return Results.Problem(statusCode: 404);
            AiCommandPipelineResultV1 result;
            if (action == "review") result = await pipeline.ReadOwnAsync(previewId, token);
            else if (action == "second-review") result = await pipeline.ReviewAsync(previewId, token);
            else if (action == "second-approve")
            {
                var request = await WorkCommandBody<WorkAiCommandSecondApprovalApiV1>(http, token);
                if (request is null || request.ApprovalId == Guid.Empty || !WorkCommandDigest(request.PreviewHash)
                    || string.IsNullOrEmpty(request.Password)) return Results.Problem(statusCode: 400);
                result = await pipeline.SecondApproveAsync(previewId, request.PreviewHash, request.ApprovalId, request.Password, token);
            }
            else if (action == "execute")
            {
                var request = await WorkCommandBody<WorkAiCommandExecutionApiV1>(http, token);
                if (request is null || request.ApprovalId == Guid.Empty || !WorkCommandDigest(request.PreviewHash)) return Results.Problem(statusCode: 400);
                result = await pipeline.ExecuteAsync(previewId, request.PreviewHash, request.ApprovalId, token);
            }
            else
            {
                var request = await WorkCommandBody<WorkAiCommandApprovalApiV1>(http, token);
                if (request is null || !WorkCommandDigest(request.PreviewHash)) return Results.Problem(statusCode: 400);
                result = action == "approve" ? await pipeline.ApproveAsync(previewId, request.PreviewHash, token)
                    : await pipeline.RejectAsync(previewId, request.PreviewHash, token);
            }
            if (bound != await WorkCommandScope(company, user, authority, token)) return Results.Problem(statusCode: 403);
            if (result.Preview is { } preview && preview.ToolId != record.ToolId) return Results.Problem(statusCode: 503);
            return WorkCommandResult(bound.Value.Company, result);
        }
        catch (JsonException) { return Results.Problem(statusCode: 400); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception) { return Results.Problem(statusCode: 503); }
    }
    private static async Task<T?> WorkCommandBody<T>(HttpContext http, CancellationToken token)
    {
        if (http.Request.Query.Count != 0) return default;
        using var body = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: token);
        if (body.RootElement.ValueKind != JsonValueKind.Object || body.RootElement.EnumerateObject().GroupBy(value => value.Name, StringComparer.Ordinal).Any(group => group.Count() != 1)) return default;
        return body.RootElement.Deserialize<T>(WorkCommandJson);
    }
    private static bool WorkCommandDigest(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);
    private static IResult WorkCommandResult(Guid companyId, AiCommandPipelineResultV1 result) => Results.Ok(new WorkAiCommandApiResultV1(
        companyId, result.Status.ToString(), result.ReasonCode, result.Preview, result.ApprovalId, result.ResultVersion, result.IsReplay));
    private static async Task<(Guid Company, string Actor)?> WorkCommandScope(ICompanyContext company, ICurrentUser user,
        IErpAuthorityRevalidationService authority, CancellationToken token)
    {
        if (!company.IsResolved || !user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId) || !user.CanAccessCompany(company.CompanyId)) return null;
        var bound = (Company: company.CompanyId, Actor: user.UserId!);
        var granted = await authority.RevalidatePermissionScopeAsync(ErpPermissions.AiPanelUse, bound.Company, token);
        return granted is { IsGranted: true, IsCompanyWide: true } && company.IsResolved && company.CompanyId == bound.Company
            && user.IsAuthenticated && user.UserId == bound.Actor && user.CanAccessCompany(bound.Company) ? bound : null;
    }
}
