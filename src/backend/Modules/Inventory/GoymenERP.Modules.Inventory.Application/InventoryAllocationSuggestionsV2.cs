namespace GoymenERP.Modules.Inventory.Application;

public sealed record InventoryBaseAllocationSuggestionQueryV2(Guid SalesOrderId, Guid SalesOrderLineId, Guid ProductId, string ProductVersion, Guid OrderUnitId);
public sealed record InventoryBaseAllocationSuggestionV2(Guid LabelId, string LabelVersion, string LabelCode, Guid UnitId,
    Guid UnitProfileId, string UnitProfileVersion, int QuantityScale, string UnreservedQuantity);
public sealed record InventoryBaseAllocationSuggestionsV2(Guid CompanyId, Guid SalesOrderId, Guid SalesOrderLineId, Guid ProductId,
    string ProductVersion, Guid OrderUnitId, IReadOnlyList<InventoryBaseAllocationSuggestionV2> Items, bool Truncated);
