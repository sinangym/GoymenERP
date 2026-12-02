using System.Text.Json.Serialization;
namespace GoymenERP.Modules.Inventory.Application;
/// <summary>Only a genuine scrap/write-off. No issue, maintenance consumption, conversion or unapproved movement.</summary>
public static class InventoryStockScrapApiV2
{
    public const string Path = "/api/v2/inventory/stock-scraps";
    public const string LabelPath = "/api/v2/inventory/labels/{labelId:guid}/stock-scraps";
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordInventoryStockScrapV2([property: JsonRequired] Guid ScrapId, [property: JsonRequired] Guid LabelId,
    [property: JsonRequired] string ExpectedLabelVersion, [property: JsonRequired] string ScrapQuantity,
    [property: JsonRequired] DateTimeOffset ScrappedAtUtc, [property: JsonRequired] string Reason);
/// <summary>Native immutable whole physical identity. All quantities/versions remain exact strings; no kg carrier exists.</summary>
public sealed record InventoryStockScrapViewV2(Guid ScrapId, Guid CompanyId, Guid LabelId, string LabelVersion,
    string OwnerKind, Guid OwnerId, string CustodianKind, Guid CustodianId, Guid LocationId, Guid ProductId, string Block,
    Guid UnitId, Guid UnitProfileId, string UnitProfileVersion, int QuantityScale,
    string BookQuantity, string ScrapQuantity, string RemainingQuantity, DateTimeOffset ScrappedAtUtc, string Reason,
    DateTimeOffset RecordedAtUtc, string Status, InventoryStockScrapDecisionViewV1? Decision);
public sealed record InventoryStockScrapResultV2(InventoryStockScrapViewV2 Scrap, bool IsReplay, string OriginalCorrelationId,
    [property: JsonIgnore] bool CommandReceiptProven = false);
public sealed record InventoryLabelStockScrapsV2(Guid LabelId, IReadOnlyList<InventoryStockScrapViewV2> Items, bool WindowFull);
