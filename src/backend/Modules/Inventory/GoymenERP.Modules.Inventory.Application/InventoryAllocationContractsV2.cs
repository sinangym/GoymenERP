using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>Base-unit quantities only. The runtime resolves all Sales and frozen label facts through their actual owners.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreatePhysicalSalesAllocationV2(
    [property: JsonRequired] Guid AllocationId,
    [property: JsonRequired] Guid SalesOrderId,
    [property: JsonRequired] Guid SalesOrderLineId,
    [property: JsonRequired] Guid ProductId,
    [property: JsonRequired] string ProductVersion,
    [property: JsonRequired] Guid LabelId,
    [property: JsonRequired] string ExpectedLabelVersion,
    [property: JsonRequired] string Quantity,
    [property: JsonRequired] string Reason,
    DateTimeOffset? ReservedUntilUtc);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChangePhysicalSalesAllocationV2(
    [property: JsonRequired] string ExpectedAllocationVersion,
    [property: JsonRequired] Guid SalesOrderId,
    [property: JsonRequired] Guid SalesOrderLineId,
    [property: JsonRequired] Guid ProductId,
    [property: JsonRequired] string ProductVersion,
    [property: JsonRequired] Guid TargetLabelId,
    [property: JsonRequired] string ExpectedTargetLabelVersion,
    [property: JsonRequired] string Quantity,
    [property: JsonRequired] string Reason,
    Guid? NewAllocationId);

public sealed record InventoryPhysicalAllocationViewV2(
    Guid AllocationId, Guid CompanyId, string Version, string Status,
    Guid LabelId, Guid ProductId, string DemandKind, Guid DemandId, Guid DemandLineId, string DemandProductVersion,
    Guid UnitId, Guid UnitProfileId, string UnitProfileVersion, int QuantityScale,
    string AllocatedQuantity, string RemainingQuantity,
    string Reason, DateTimeOffset? ReservedUntilUtc, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);

public sealed record InventoryPhysicalAllocationResultV2(
    InventoryPhysicalAllocationViewV2 Allocation, bool IsReplay, string OriginalCorrelationId);
public sealed record InventoryPhysicalAllocationChangeViewV2(
    string Kind, InventoryPhysicalAllocationViewV2 Allocation, InventoryPhysicalAllocationViewV2? Replaced);
public sealed record InventoryPhysicalAllocationChangeResultV2(
    InventoryPhysicalAllocationChangeViewV2 Change, bool IsReplay, string OriginalCorrelationId);
