using GoymenERP.Modules.Documents.Domain;

namespace GoymenERP.Modules.Documents.Application.Contracts;

/// <summary>Actual approved policy of the linked record. Missing/unreadable/unapproved means null; never choose a duration.</summary>
public interface IDocumentRecordEmailRetentionReadV1
{
    Task<DocumentRecordEmailRetentionV1?> ReadApprovedAsync(Guid companyId, string ownerKind, Guid ownerId, CancellationToken token);
}
public sealed record DocumentRecordEmailArchiveRequestV1(Guid CompanyId, string OwnerKind, Guid OwnerId, Guid OperationId,
    string Direction, string Subject, string Body, IReadOnlyList<string> Addresses,
    IReadOnlyList<DocumentRecordEmailAttachmentV1> Attachments);
public sealed record DocumentRecordEmailArchiveReadV1(Guid CompanyId, string OwnerKind, Guid OwnerId,
    Guid DocumentId, int VersionNo, string Sha256);
public sealed record DocumentRecordEmailArchiveResultV1(Guid DocumentId, int VersionNo, string Sha256,
    DocumentRecordEmailEnvelopeV1 Content, bool IsReplay, string OriginalCorrelationId);

/// <summary>Same vault, immutable versions, actual owner and current retention proof. No parallel email storage.</summary>
public interface IDocumentRecordEmailArchiveV1
{
    Task<DocumentRecordEmailArchiveResultV1> StoreAsync(DocumentRecordEmailArchiveRequestV1 request,
        DocumentCommandMetadata metadata, CancellationToken token = default);
    Task<DocumentRecordEmailArchiveResultV1> ReadAsync(DocumentRecordEmailArchiveReadV1 request, CancellationToken token = default);
}
