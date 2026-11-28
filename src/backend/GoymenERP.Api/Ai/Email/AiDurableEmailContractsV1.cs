using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Documents.Domain;

namespace GoymenERP.Api.Ai.Email;

/// <summary>Server-side account owner proof. No configuration, credential or provider is activated by this port.</summary>
public interface IAiEmailAccountReadinessV1
{
    Task<bool> IsReadyAsync(AiEmailScopeV1 scope, CancellationToken token);
}

public sealed record AiEmailRecipientReferenceV1(Guid PartyId, Guid AccountId, string AccountVersion, int AddressIndex);

// No subject, body or addresses in the command ledger. Those belong to one immutable Documents version.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiEmailVaultBindingV1(DocumentRecordEmailArchiveReadV1 Document,
    IReadOnlyList<AiEmailRecipientReferenceV1> Recipients, string ContentDigest);

public sealed record AiEmailNativePreviewV1(Guid OperationId, string Version, string PreviewHash,
    DateTimeOffset ExpiresAtUtc, DocumentRecordEmailArchiveResultV1 Document,
    IReadOnlyList<AiEmailRecipientV1> Recipients, bool Queued);

public sealed class AiEmailNativeException(int statusCode, string code) : Exception(code)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiEmailRecipientSelectionV1(Guid PartyId, Guid AccountId, string AccountVersion);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiEmailNativePrepareV1(Guid OperationId, string OwnerKind, Guid OwnerId,
    string Subject, string Body, IReadOnlyList<AiEmailRecipientSelectionV1> Recipients,
    IReadOnlyList<DocumentRecordEmailAttachmentV1> Attachments);
