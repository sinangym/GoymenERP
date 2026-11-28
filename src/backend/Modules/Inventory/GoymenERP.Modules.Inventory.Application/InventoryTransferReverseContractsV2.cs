using System.Text.Json.Serialization;
namespace GoymenERP.Modules.Inventory.Application;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReverseInventoryTransferLineV2([property: JsonRequired] Guid LineId, [property: JsonRequired] Guid OriginalLineId,
    [property: JsonRequired] int OriginalAcceptanceSequence, [property: JsonRequired] string ExpectedLabelVersion,
    [property: JsonRequired] string PlannedQuantity);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReverseInventoryTransferV2([property: JsonRequired] Guid ReverseTransferId, [property: JsonRequired] string ExpectedOriginalVersion,
    [property: JsonRequired] DateTimeOffset PlannedAtUtc, [property: JsonRequired] string Reason,
    [property: JsonRequired] IReadOnlyList<ReverseInventoryTransferLineV2> Lines);
public sealed record InventoryTransferReversalLineViewV2(Guid LineId, Guid OriginalLineId, int OriginalAcceptanceSequence,
    string AcceptedQuantity, string PlannedQuantity, Guid ReceiptDocumentId, Guid ReceiptDocumentLineId);
public sealed record InventoryTransferReversalLinkViewV2(Guid ReverseTransferId, Guid OriginalTransferId, string Reason,
    IReadOnlyList<InventoryTransferReversalLineViewV2> Lines);
public sealed record InventoryTransferReverseResultV2(InventoryTransferViewV2 Transfer, InventoryTransferReversalLinkViewV2 Reversal,
    bool IsReplay, string OriginalCorrelationId);
public sealed record InventoryTransferAcceptanceViewV2(int Sequence, DateTimeOffset AcceptedAtUtc, string AcceptedQuantity,
    Guid ReceiptDocumentId, Guid ReceiptDocumentLineId, string LabelVersionAfterAcceptance);
