using System.Text.Json.Serialization;
namespace GoymenERP.Modules.Inventory.Application;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InventoryTransferReceiptDocumentLineInputV2([property: JsonRequired] Guid DocumentLineId,
    [property: JsonRequired] Guid TransferLineId, [property: JsonRequired] string ReceivedQuantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<InventoryTransferBaseBucketInputV2>? Buckets = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateInventoryTransferReceiptDocumentV2([property: JsonRequired] Guid DocumentId, [property: JsonRequired] Guid TransferId,
    [property: JsonRequired] string ExpectedTransferVersion, [property: JsonRequired] DateTimeOffset ReceivedAtUtc,
    [property: JsonRequired] IReadOnlyList<InventoryTransferReceiptDocumentLineInputV2> Lines);
public sealed record InventoryTransferReceiptDocumentLineV2(Guid DocumentLineId, Guid TransferLineId, Guid LabelId,
    Guid UnitId, Guid UnitProfileId, string UnitProfileVersion, int QuantityScale, string DispatchedQuantity, string ReceivedQuantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<InventoryTransferBaseBucketInputV2>? Buckets = null);
public sealed record InventoryTransferReceiptDocumentViewV2(Guid CompanyId, Guid DocumentId, Guid TransferId,
    string Version, string Status, string SourceTransferVersion, DateTimeOffset ReceivedAtUtc,
    IReadOnlyList<InventoryTransferReceiptDocumentLineV2> Lines, string CreatedBy, DateTimeOffset CreatedAtUtc,
    string? FinalizedBy, DateTimeOffset? FinalizedAtUtc, string? FinalizationReason, string SourceVersion);
public sealed record InventoryTransferReceiptDocumentResultV2(InventoryTransferReceiptDocumentViewV2 Document, bool IsReplay, string OriginalCorrelationId);
public sealed record InventoryTransferReceiptDocumentsV2(Guid CompanyId, Guid TransferId,
    IReadOnlyList<InventoryTransferReceiptDocumentViewV2> Items, bool SearchWindowFull, string? NextCursor = null);
public interface IInventoryTransferReceiptDocumentsV2
{
    Task<InventoryTransferReceiptDocumentViewV2?> ReadBaseAsync(Guid documentId, CancellationToken token = default);
    Task<InventoryTransferReceiptDocumentsV2> ListBaseAsync(Guid transferId, string? cursor = null, CancellationToken token = default);
    Task<InventoryTransferReceiptDocumentResultV2> CreateBaseAsync(CreateInventoryTransferReceiptDocumentV2 request, InventoryCommandMetadata metadata, CancellationToken token = default);
    Task<InventoryTransferReceiptDocumentResultV2> FinalizeBaseAsync(Guid id, FinalizeInventoryTransferReceiptDocumentV1 request, InventoryCommandMetadata metadata, CancellationToken token = default);
}
