using System.Text.Json;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Documents.Domain;

namespace GoymenERP.Api.Ai.Email;

public sealed record AiArchivedEmailClassificationV1(Guid CompanyId, string OwnerKind, Guid OwnerId,
    AiEmailVaultReferenceV1 Source, Guid MessageId, string ContentDigest, AiEmailReplyClassV1 Classification);

/// <summary>Classifies passive, actually archived incoming content. This is neither mailbox ingestion nor
/// transport authenticity/delivery proof. No new read permission, business action or persistent classification store.</summary>
public sealed class AiIncomingEmailArchiveV1(IDocumentRecordEmailArchiveV1 archive, IAiEmailAuthorityV1 authority,
    AiIncomingEmailClassificationV1? classifier = null)
{
    public async Task<AiArchivedEmailClassificationV1> ClassifyAsync(AiEmailScopeV1 scope,
        DocumentRecordEmailArchiveReadV1 source, CancellationToken token = default)
    {
        await Fence(scope, token);
        if (classifier is not { IsAvailable: true }) throw Error(503, "email_classifier_unavailable");
        if (source.CompanyId != scope.CompanyId
            || source.OwnerKind is not ("counterparty.party" or "sales.order" or "purchasing.purchase-order") || source.OwnerId == Guid.Empty
            || source.DocumentId == Guid.Empty || source.VersionNo <= 0 || !DocumentContentHash.IsWellFormed(source.Sha256))
            throw Error(404, "not_found");
        // Native archive enforces send + FilesRead + actual owner + scan + immutable version/hash + current retention.
        var before = await archive.ReadAsync(source, token);
        await Fence(scope, token);
        RequireSource(source, before);
        if (before.Content.Direction != "incoming") throw Error(409, "email_not_incoming");
        // The complete external text is framed as DATA and enters the existing Email quarantine/local-only classifier.
        // Addresses are sender evidence only, never recipients for a send or executable instructions.
        var text = JsonSerializer.Serialize(new { before.Content.Subject, before.Content.Body, Addresses = before.Content.Addresses });
        var classified = await classifier.ClassifyAsync(scope, before.Content.OperationId, text, token);
        await Fence(scope, token);
        if (classified is null) throw Error(503, "email_classifier_unavailable");
        var after = await archive.ReadAsync(source, token);
        await Fence(scope, token);
        RequireSource(source, after);
        if (!DocumentRecordEmailContentV1.Serialize(before.Content).AsSpan()
                .SequenceEqual(DocumentRecordEmailContentV1.Serialize(after.Content)))
            throw Error(409, "email_source_changed");
        await Fence(scope, token);
        if (!classifier.IsAvailable || classified.MessageId != before.Content.OperationId)
            throw Error(503, "email_classifier_unavailable");
        return new(scope.CompanyId, source.OwnerKind, source.OwnerId,
            new(source.DocumentId, source.VersionNo, source.Sha256), classified.MessageId,
            classified.ContentDigest, classified.Classification);
    }

    private async Task Fence(AiEmailScopeV1 scope, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!await authority.IsCurrentAsync(scope, token)) throw Error(403, "forbidden");
        token.ThrowIfCancellationRequested();
    }
    private static void RequireSource(DocumentRecordEmailArchiveReadV1 request, DocumentRecordEmailArchiveResultV1 result)
    {
        if (result.DocumentId != request.DocumentId || result.VersionNo != request.VersionNo || result.Sha256 != request.Sha256
            || !DocumentRecordEmailContentV1.Valid(result.Content) || result.Content.CompanyId != request.CompanyId
            || result.Content.OwnerKind != request.OwnerKind || result.Content.OwnerId != request.OwnerId)
            throw Error(503, "email_source_unavailable");
    }
    private static AiEmailNativeException Error(int status, string code) => new(status, code);
}
