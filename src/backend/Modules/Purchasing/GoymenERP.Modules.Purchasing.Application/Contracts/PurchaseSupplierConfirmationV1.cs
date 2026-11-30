using System.Text.Json.Serialization;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

public static class PurchaseSupplierConfirmationV1
{
    public const string Permission = "ai.document-drafts.supplier-confirmation"; // AI-D41; no role assignment.
    public const string Command = "purchasing.supplier-confirmation.record.v1";
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseSupplierConfirmationDocumentV1(Guid DocumentId, int VersionNo, string Sha256);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseSupplierConfirmationDraftV1(Guid AnswerId, string DraftJson);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordPurchaseSupplierConfirmationV1(Guid ConfirmationId, string ExpectedOrderVersion,
    PurchaseSupplierConfirmationDocumentV1 Document, PurchaseSupplierConfirmationDraftV1? Draft = null);
public sealed record PurchaseSupplierConfirmationProofV1(Guid CompanyId, Guid OrderId, Guid DocumentId, int VersionNo,
    string Sha256, Guid? AnswerId, string? AnswerSha256);
public sealed record PurchaseSupplierConfirmationWriteV1(PurchaseSupplierConfirmation Record, bool IsReplay, string OriginalCorrelationId);
public sealed record PurchaseSupplierConfirmationPageV1(IReadOnlyList<PurchaseSupplierConfirmation> Items, bool HasMore);
/// <summary>Trusted host composition over the actual Documents owner and, if present, the retained own AI receipt.</summary>
public interface IPurchaseSupplierConfirmationProofV1
{
    Task<PurchaseSupplierConfirmationProofV1?> ReadAsync(Guid companyId, string actorId, Guid orderId,
        PurchaseSupplierConfirmationDocumentV1 document, PurchaseSupplierConfirmationDraftV1? draft,
        Func<CancellationToken, Task> fence, CancellationToken token);
}
public interface IPurchaseSupplierConfirmationServiceV1
{
    Task<PurchaseSupplierConfirmationProofV1> PreviewAsync(Guid orderId, string expectedOrderVersion,
        PurchaseSupplierConfirmationDocumentV1 document, PurchaseSupplierConfirmationDraftV1? draft, CancellationToken token = default);
    Task<PurchaseSupplierConfirmationWriteV1> RecordAsync(Guid orderId, RecordPurchaseSupplierConfirmationV1 request,
        PurchasingCommandMetadata metadata, CancellationToken token = default);
    Task<PurchaseSupplierConfirmationPageV1> ReadAsync(Guid orderId, int page = 0, CancellationToken token = default);
}
