using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>The genuine frozen Purchasing occurrence. No purchase order identity or conversion is inferred.</summary>
public sealed record InventoryUnorderedAcceptanceReceiptSourceV2(Guid CompanyId, Guid AcceptanceId, Guid AcceptanceLineId,
    string ExpectedAcceptanceVersion, Guid ProductId, string ExpectedProductVersion, Guid UnitId, Guid UnitProfileId,
    long UnitProfileVersion, string AcceptedQuantity, DateTimeOffset OccurredAtUtc, DateOnly BusinessDate);

/// <param name="CostClass">URT-D128: <c>Trade</c> or <c>Production</c>, as the receiver confirmed it, for our own goods in kilograms. Absent: nobody chose it.</param>
public sealed record InventoryUnorderedGoodsReceiptRequestV2(Guid ReceiptId, InventoryUnorderedAcceptanceReceiptSourceV2 Source,
    Guid LotId, Guid LabelId, string LabelCode, string? HeatNumber, string? CoilNumber, IReadOnlyList<string> RequiredDocuments,
    StockPartyKind OwnerKind, Guid OwnerId, StockPartyKind CustodianKind, Guid CustodianId, Guid LocationId,
    BlockState InitialBlock, Guid MovementId, string? QuantityKg, int? PieceCount = null, decimal? BaseQuantity = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CostClass = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? OriginCountryCode = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? DeclaredQuality = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? TraceHold = null);

public sealed record InventoryUnorderedGoodsReceiptResultV2(Guid ReceiptId, InventoryUnorderedAcceptanceReceiptSourceV2 Source,
    Guid LotId, Guid LabelId, string LabelVersion, Guid MovementId, string? QuantityKg, int? PieceCount,
    decimal? BaseQuantity, bool IsReplay, string OriginalCorrelationId);

public sealed record InventoryUnorderedGoodsReceiptSourceV2(InventoryUnorderedGoodsReceiptRequestV2 OriginalRequest,
    InventoryUnorderedGoodsReceiptResultV2 OriginalResult);

public interface IInventoryUnorderedGoodsReceiptParticipantV2 : IAsyncDisposable
{
    Task<InventoryUnorderedGoodsReceiptSourceV2?> ReadUnorderedReplayAsync(Guid receiptId,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<InventoryUnorderedGoodsReceiptResultV2> StageAsync(InventoryUnorderedGoodsReceiptRequestV2 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken = default);
}

public static class InventoryUnorderedGoodsReceiptContractV2
{
    public const string SourceKind = "purchasing.unordered-goods-acceptance";
    public const string CommandName = "inventory.unordered-goods-receipt.stage.v2";
}
