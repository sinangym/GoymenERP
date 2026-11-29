using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Api.Ai.Email;
using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Documents.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class AiEndpoints
{
    private static readonly JsonSerializerOptions EmailJson = new(JsonSerializerDefaults.Web)
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true };

    // Coordinator composes this in the native route registration. No provider/account activation occurs here.
    public static IEndpointRouteBuilder MapAiRecordEmailEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/ai/record-emails").WithTags("Ai")
            .RequireAuthorization(ErpPermissions.AiEmailSend).RequireCompanyContext()
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata());
        group.MapGet("/recipient", async (HttpContext http, [FromServices] AiEmailNativeAuthorityV1 identity,
            [FromServices] AiEmailRecipientResolverV1 recipients, CancellationToken token) =>
        {
            NoStore(http);
            if (http.Request.Query.Count != 1 || !http.Request.Query.TryGetValue("partyId", out var ids) || ids.Count != 1
                || !Guid.TryParse(ids[0], out var partyId) || partyId == Guid.Empty) return EmailProblem(400, "email_invalid");
            var context = await identity.CaptureAsync(token);
            if (context is null) return EmailProblem(403, "forbidden");
            var actual = await recipients.ReadPartyAsync(new(context.CompanyId, Guid.Parse(context.ActorId), context.SessionId), partyId, token);
            return actual is null ? EmailProblem(404, "not_found")
                : Results.Json(new AiRecordEmailRecipientApiV1(context.CompanyId, ErpPermissions.AiEmailSend, actual));
        }).WithName("GetOwnAiRecordEmailRecipientV1").Produces<AiRecordEmailRecipientApiV1>()
            .ProducesErpBadRequest("email_invalid").AllowsEmptyErpBadRequestBody().ProducesErpAuthenticatedProblems()
            .ProducesErpNotFound("not_found").ProducesErpServiceUnavailable();

        group.MapPost("/classify-reply", async (HttpContext http, [FromServices] AiEmailNativeAuthorityV1 identity,
            [FromServices] AiIncomingEmailArchiveV1 incoming, CancellationToken token) =>
        {
            NoStore(http);
            if (http.Request.Query.Count != 0) return EmailProblem(400, "email_invalid");
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            try
            {
                var request = await EmailBody<AiRecordEmailClassificationRequestV1>(http, token);
                if (request is null) return EmailProblem(400, "email_invalid");
                var context = await identity.CaptureAsync(token);
                if (context is null) return EmailProblem(403, "forbidden");
                var result = await incoming.ClassifyAsync(new(context.CompanyId, Guid.Parse(context.ActorId), context.SessionId),
                    new(context.CompanyId, request.OwnerKind, request.OwnerId, request.DocumentId, request.VersionNo, request.Sha256), token);
                return Results.Json(result);
            }
            catch (JsonException) { return EmailProblem(400, "email_invalid"); }
            catch (AiEmailNativeException error) { return EmailProblem(error.StatusCode, error.Code); }
            catch (DocumentServiceException error) { return EmailProblem(error.Status, error.Code); }
        }).WithName("ClassifyOwnArchivedEmailReplyV1").Accepts<AiRecordEmailClassificationRequestV1>("application/json")
            .Produces<AiArchivedEmailClassificationV1>().ProducesErpBadRequest("email_invalid").AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpAuthenticatedProblems().ProducesErpConflict("email_not_incoming", "email_source_changed")
            .ProducesErpNotFound("not_found").ProducesErpServiceUnavailable();

        group.MapPost("/preview", async (HttpContext http, [FromServices] AiEmailNativeAuthorityV1 identity,
            [FromServices] AiDurableEmailOwnerV1 owner, CancellationToken token) =>
        {
            NoStore(http);
            if (http.Request.Query.Count != 0 || !EmailKey(http, out var key)) return EmailProblem(400, "email_invalid");
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            try
            {
                var request = await EmailBody<AiEmailNativePrepareV1>(http, token);
                if (request is null) return EmailProblem(400, "email_invalid");
                var context = await identity.CaptureAsync(token);
                if (context is null) return EmailProblem(403, "forbidden");
                var result = await owner.PrepareAsync(context, request,
                    new(key!, context.CorrelationId, context.CausationId), token);
                return Results.Json(EmailView(result, context));
            }
            catch (JsonException) { return EmailProblem(400, "email_invalid"); }
            catch (AiEmailNativeException error) { return EmailProblem(error.StatusCode, error.Code); }
            catch (DocumentServiceException error) { return EmailProblem(error.Status, error.Code); }
        }).WithName("PreviewAiRecordEmailV1").Accepts<AiEmailNativePrepareV1>("application/json")
            .Produces<AiRecordEmailPreviewApiV1>().ProducesErpBadRequest("email_invalid").AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpAuthenticatedProblems().ProducesErpConflict("email_content_changed", "email_recipient_changed")
            .ProducesErpNotFound("not_found").ProducesErpServiceUnavailable();

        group.MapGet("/{operationId:guid}", async (Guid operationId, HttpContext http,
            [FromServices] AiEmailNativeAuthorityV1 identity, [FromServices] AiDurableEmailOwnerV1 owner, CancellationToken token) =>
        {
            NoStore(http);
            if (operationId == Guid.Empty || http.Request.Query.Count != 0) return EmailProblem(400, "email_invalid");
            try
            {
                var context = await identity.CaptureAsync(token);
                if (context is null) return EmailProblem(403, "forbidden");
                return Results.Json(EmailView(await owner.ReadAsync(new(context.CompanyId, Guid.Parse(context.ActorId), context.SessionId), operationId, token), context));
            }
            catch (AiEmailNativeException error) { return EmailProblem(error.StatusCode, error.Code); }
            catch (DocumentServiceException error) { return EmailProblem(error.Status, error.Code); }
        }).WithName("GetOwnAiRecordEmailV1").Produces<AiRecordEmailPreviewApiV1>()
            .ProducesErpBadRequest("email_invalid").AllowsEmptyErpBadRequestBody().ProducesErpAuthenticatedProblems()
            .ProducesErpNotFound("not_found").ProducesErpServiceUnavailable();

        group.MapPost("/{operationId:guid}/approve", async (Guid operationId, HttpContext http,
            [FromServices] AiEmailNativeAuthorityV1 identity, [FromServices] AiDurableEmailOwnerV1 owner,
            [FromServices] AiApprovedEmailServiceV1 service, CancellationToken token) =>
        {
            NoStore(http);
            if (operationId == Guid.Empty || http.Request.Query.Count != 0) return EmailProblem(400, "email_invalid");
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            try
            {
                var request = await EmailBody<AiEmailNativeApprovalRequestV1>(http, token);
                if (request is null || !long.TryParse(request.ExpectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                    || version <= 0 || request.ExpectedVersion != version.ToString(CultureInfo.InvariantCulture)
                    || request.PreviewHash is null || request.PreviewHash.Length != 64 || !request.PreviewHash.All(Uri.IsHexDigit))
                    return EmailProblem(400, "email_invalid");
                var context = await identity.CaptureAsync(token);
                if (context is null) return EmailProblem(403, "forbidden");
                var scope = new AiEmailScopeV1(context.CompanyId, Guid.Parse(context.ActorId), context.SessionId);
                _ = await owner.ApproveAsync(scope, operationId, version, request.PreviewHash, token);
                // Consume the existing orchestration: it finds the exact durable approval, never sends or re-enqueues it.
                var result = await service.ExecuteApprovedAsync(await owner.ReadApprovedAsync(scope, operationId, token), token);
                return result.State == AiEmailStateV1.Queued ? Results.Json(result)
                    : EmailProblem(result.State == AiEmailStateV1.Unknown ? 503 : 403, "email_outcome_unavailable");
            }
            catch (JsonException) { return EmailProblem(400, "email_invalid"); }
            catch (AiEmailNativeException error) { return EmailProblem(error.StatusCode, error.Code); }
            catch (DocumentServiceException error) { return EmailProblem(error.Status, error.Code); }
        }).WithName("ApproveOwnAiRecordEmailV1").Accepts<AiEmailNativeApprovalRequestV1>("application/json")
            .Produces<AiEmailReceiptV1>().ProducesErpBadRequest("email_invalid").AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpAuthenticatedProblems().ProducesErpConflict("email_preview_changed", "email_preview_stale", "email_concurrent_change")
            .ProducesErpNotFound("not_found").ProducesErpServiceUnavailable();
        return endpoints;
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record AiRecordEmailClassificationRequestV1(string OwnerKind, Guid OwnerId,
        Guid DocumentId, int VersionNo, string Sha256);

    public sealed record AiRecordEmailRecipientApiV1(Guid CompanyId, string Capability, AiEmailRecipientV1 Recipient);

    private static AiRecordEmailPreviewApiV1 EmailView(AiEmailNativePreviewV1 view, AiServerContextV1 context)
    {
        var content = view.Document.Content;
        var vault = new AiEmailVaultReferenceV1(view.Document.DocumentId, view.Document.VersionNo, view.Document.Sha256);
        return new(context.CompanyId, content.OwnerKind, content.OwnerId, view.OperationId, view.Version, view.PreviewHash,
            AiApprovedEmailServiceV1.Digest(new(context.CompanyId, Guid.Parse(context.ActorId), context.SessionId), view.Recipients,
                new(content.Subject, content.Body), vault), view.ExpiresAtUtc, vault, content.Subject, content.Body,
            view.Recipients, content.Attachments, view.Queued);
    }
    public sealed record AiRecordEmailPreviewApiV1(Guid CompanyId, string OwnerKind, Guid OwnerId, Guid OperationId,
        string Version, string PreviewHash, string ContentDigest, DateTimeOffset ExpiresAtUtc, AiEmailVaultReferenceV1 Vault,
        string Subject, string Body, IReadOnlyList<AiEmailRecipientV1> Recipients,
        IReadOnlyList<GoymenERP.Modules.Documents.Domain.DocumentRecordEmailAttachmentV1> Attachments, bool Queued);

    private static async Task<T?> EmailBody<T>(HttpContext http, CancellationToken token)
    {
        using var document = await JsonDocument.ParseAsync(http.Request.Body, new JsonDocumentOptions { MaxDepth = 16 }, token);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
        // Canonical parser rejects duplicate members at every level; typed DTOs reject unknown/missing members.
        _ = AiCanonicalJson.Canonicalize(document.RootElement.GetRawText());
        return document.RootElement.Deserialize<T>(EmailJson);
    }
    private static bool EmailKey(HttpContext http, out string? key)
    {
        key = null;
        if (!http.Request.Headers.TryGetValue("Idempotency-Key", out var keys) || keys.Count != 1) return false;
        key = keys[0];
        return !string.IsNullOrWhiteSpace(key) && key == key.Trim() && key.Length <= 128
            && !key.Any(char.IsControl) && !key.Contains(',');
    }
    private static IResult EmailProblem(int status, string code) => Results.Problem(statusCode: status,
        extensions: new Dictionary<string, object?> { ["code"] = code });

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record AiEmailNativeApprovalRequestV1(string ExpectedVersion, string PreviewHash);
}
