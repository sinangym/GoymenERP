namespace GoymenERP.Modules.Inventory.Application;

public sealed record InventoryLabelPhysicalAllocationsV2(Guid LabelId, string LabelVersion,
    IReadOnlyList<InventoryLabelPhysicalAllocationV2> Items, bool WindowFull);
public sealed record InventoryLabelPhysicalAllocationV2(InventoryPhysicalAllocationViewV2 Allocation,
    DateTimeOffset? ReleasedAtUtc, string? ReleaseReason, IReadOnlyList<InventoryPhysicalAllocationChangeEntryV2> Changes);
public sealed record InventoryPhysicalAllocationChangeEntryV2(Guid ChangeId, string Kind, Guid SourceAllocationId, string SourceVersion,
    Guid SourceLabelId, string SourceRemainingQuantity, Guid TargetAllocationId, Guid TargetLabelId, string TargetRemainingQuantity,
    Guid UnitId, Guid UnitProfileId, string UnitProfileVersion, int QuantityScale, string Reason, DateTimeOffset ChangedAtUtc);
public sealed record InventoryPhysicalAllocationReadItemV2(InventoryPhysicalAllocationViewV2 Allocation, string LabelVersion);
public sealed record InventoryPhysicalAllocationReadsV2(IReadOnlyList<InventoryPhysicalAllocationReadItemV2> Items, bool SearchWindowFull);
