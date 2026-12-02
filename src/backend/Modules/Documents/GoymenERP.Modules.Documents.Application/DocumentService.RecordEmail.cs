using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Documents.Domain;

namespace GoymenERP.Modules.Documents.Application;

public sealed partial class DocumentService
{
    async Task<DocumentRecordEmailArchiveResultV1> IDocumentRecordEmailArchiveV1.StoreAsync(
        DocumentRecordEmailArchiveRequestV1 request, DocumentCommandMetadata metadata, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(metadata);
        if (request.Addresses is null || request.Attachments is null)
            throw new DocumentServiceException(400, DocumentProblemCodesV1.ValidationFailed);
        var scope = await RequireAsync(ErpPermissions.AiEmailSend, token);
        var owner = RequireOwnerLink(request.OwnerKind, request.OwnerId);
        if (request.CompanyId != scope.CompanyId) throw new DocumentServiceException(403, "forbidden");
        var policy = await RequireEmailPolicy(scope, owner, token);
        var content = new DocumentRecordEmailEnvelopeV1(DocumentRecordEmailContentV1.Format, scope.CompanyId, owner.Kind,
            owner.OwnerId, request.OperationId, request.Direction, request.Subject, request.Body,
            request.Addresses.ToArray(), request.Attachments.ToArray(), policy);
        byte[] bytes;
        try { bytes = DocumentRecordEmailContentV1.Serialize(content); }
        catch (ArgumentException) { throw new DocumentServiceException(400, DocumentProblemCodesV1.ValidationFailed); }
        async Task Fence(CancellationToken ct)
        {
            await RequireOwnerStillReadableAsync(scope, ErpPermissions.AiEmailSend, owner, ct);
            if (await RequireEmailPolicy(scope, owner, ct) != policy) throw new DocumentServiceException(409, "document_email_policy_changed");
            await RequireEmailAttachments(scope, owner, content.Attachments, ct);
        }
        await Fence(token);
        // Keep native FilesUpload, scan, object-store, idempotency, owner and same-save Audit guards intact.
        var result = await UploadCoreAsync(new(owner.Kind, owner.OwnerId, "E-posta.goymen-email",
            DocumentRecordEmailContentV1.ContentType, bytes), metadata, Fence, token);
        await Fence(token);
        return new(result.Document.Id, result.Document.VersionNo, result.Document.Sha256, content, result.IsReplay, result.OriginalCorrelationId);
    }

    async Task<DocumentRecordEmailArchiveResultV1> IDocumentRecordEmailArchiveV1.ReadAsync(DocumentRecordEmailArchiveReadV1 request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(ErpPermissions.AiEmailSend, token);
        if (request.CompanyId != scope.CompanyId || request.DocumentId == Guid.Empty || request.VersionNo < 1)
            throw new DocumentServiceException(404, "not_found");
        var owner = RequireOwnerLink(request.OwnerKind, request.OwnerId);
        var policy = await RequireEmailPolicy(scope, owner, token);
        var stored = await GuardedAsync(scope, ErpPermissions.AiEmailSend,
            () => store.FindDocumentVersionAsync(request.DocumentId, request.VersionNo, token), token);
        if (stored is null || stored.CompanyId != scope.CompanyId || stored.Kind != DocumentFileKind.RecordEmail
            || stored.Sha256 != request.Sha256 || !stored.OwnerLinks.Any(x => x.OwnerKind == owner.Kind && x.OwnerId == owner.OwnerId))
            throw new DocumentServiceException(404, "not_found");
        // Native immutable read enforces FilesRead, owner access, scan state and content hash.
        var source = await GetVersionContentAsync(request.DocumentId, request.VersionNo, token);
        if (!DocumentRecordEmailContentV1.IsValidBytes(source.Content) || source.Sha256 != request.Sha256)
            throw new DocumentServiceException(503, "service_unavailable");
        var content = JsonSerializer.Deserialize<DocumentRecordEmailEnvelopeV1>(source.Content, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        if (content.CompanyId != scope.CompanyId || content.OwnerKind != owner.Kind || content.OwnerId != owner.OwnerId
            || content.Retention != policy) throw new DocumentServiceException(409, "document_email_policy_changed");
        await RequireEmailAttachments(scope, owner, content.Attachments, token);
        if (await RequireEmailPolicy(scope, owner, token) != policy) throw new DocumentServiceException(409, "document_email_policy_changed");
        return new(stored.Id, stored.VersionNo, stored.Sha256, content, false, correlation.CorrelationId);
    }

    private async Task<DocumentRecordEmailRetentionV1> RequireEmailPolicy(Scope scope, DocumentOwnerLink owner, CancellationToken token)
    {
        await RequireOwnerStillReadableAsync(scope, ErpPermissions.AiEmailSend, owner, token);
        if (emailRetention is null) throw new DocumentServiceException(503, "document_email_retention_unavailable");
        var policy = await GuardedAsync(scope, ErpPermissions.AiEmailSend,
            () => emailRetention.ReadApprovedAsync(scope.CompanyId, owner.Kind, owner.OwnerId, token), token);
        if (!DocumentRecordEmailContentV1.ValidRetention(policy, scope.CompanyId, owner.Kind, owner.OwnerId))
            throw new DocumentServiceException(503, "document_email_retention_unavailable");
        return policy!;
    }

    private async Task RequireEmailAttachments(Scope scope, DocumentOwnerLink owner,
        IReadOnlyList<DocumentRecordEmailAttachmentV1> attachments, CancellationToken token)
    {
        foreach (var attachment in attachments)
        {
            var stored = await GuardedAsync(scope, ErpPermissions.AiEmailSend,
                () => store.FindDocumentVersionAsync(attachment.DocumentId, attachment.VersionNo, token), token);
            if (stored is null || stored.CompanyId != scope.CompanyId || stored.Kind == DocumentFileKind.RecordEmail
                || stored.Sha256 != attachment.Sha256 || !stored.OwnerLinks.Any(x => x.OwnerKind == owner.Kind && x.OwnerId == owner.OwnerId))
                throw new DocumentServiceException(404, "not_found");
            var source = await GetVersionContentAsync(attachment.DocumentId, attachment.VersionNo, token);
            await RequireOwnerStillReadableAsync(scope, ErpPermissions.AiEmailSend, owner, token);
            if (source.Sha256 != attachment.Sha256) throw new DocumentServiceException(409, "document_email_attachment_changed");
        }
    }
}
