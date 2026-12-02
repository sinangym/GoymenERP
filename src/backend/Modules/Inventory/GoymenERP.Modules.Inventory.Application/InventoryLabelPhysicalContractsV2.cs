namespace GoymenERP.Modules.Inventory.Application;

public static class InventoryLabelPhysicalApiV2
{
    public const string Path = "/api/v2/inventory/labels/{labelId:guid}/physical";
    public const string OperationId = "GetInventoryLabelPhysicalV2";
}

/// <summary>Owner physical observation only. Free physical quantity is not available-after-allocation or a promise.
/// Legacy profile provenance stays null; no current Settings profile is inferred. Legacy kilograms retain NotProjected; optional base-unit costs require separate current cost authority.</summary>
public sealed record InventoryLabelPhysicalViewV2(Guid CompanyId, Guid LabelId, string LabelVersion, string LabelCode,
    Guid ProductId, string? ProductVersion, Guid LotId, string QuantityKind, Guid UnitId, Guid? UnitProfileId,
    long? UnitProfileVersion, int? QuantityScale, string PhysicalQuantity, string FreePhysicalQuantity,
    string BlockedPhysicalQuantity, string? QuantityKg, string CostStatus, IReadOnlyList<InventoryLabelPhysicalBalanceV2> Balances)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<InventoryLabelBaseUnitCostV2>? BaseUnitCosts { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<InventoryLabelBaseUnitInvoiceShareV2>? BaseUnitInvoiceShares { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InventoryLabelGenealogyV1? BaseUnitGenealogy { get; init; }
}
/// <summary>Stored location/product pool average, not a label total. Quantities and averages are never converted or rounded by this read.</summary>
public sealed record InventoryLabelBaseUnitCostV2(Guid LocationId, Guid CurrencyId, string PoolVersion, Guid UnitId,
    Guid UnitProfileId, string UnitProfileVersion, int QuantityScale, string PoolQuantity, string AverageCostPerBaseUnit);

public sealed record InventoryLabelPhysicalBalanceV2(string OwnerKind, Guid OwnerId, string CustodianKind, Guid CustodianId,
    Guid LocationId, string Block, string Quantity, string? QuantityKg, int? PieceCount);

public interface IInventoryLabelPhysicalV2
{
    Task<InventoryLabelPhysicalViewV2> GetPhysicalAsync(Guid labelId, CancellationToken cancellationToken = default);
}

/// <summary>Retained invoiced receipt fraction only. It is not the current pool average or a valuation of the remaining stock.</summary>
public sealed record InventoryLabelBaseUnitInvoiceShareV2(Guid InvoiceId, Guid InvoiceLineId, int InvoiceLineNo,
    Guid SourceEventId, Guid ReceiptId, Guid LocationId, Guid UnitId, Guid UnitProfileId, string UnitProfileVersion,
    int QuantityScale, string AcceptedQuantity, string MatchedQuantity, Guid CurrencyId,
    InventoryExactCostRatioV1 InvoiceValue, string? ExactInvoiceValue);
