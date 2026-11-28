namespace GoymenERP.Modules.Inventory.Application;

public static class InventoryLabelPhysicalApiV2
{
    public const string Path = "/api/v2/inventory/labels/{labelId:guid}/physical";
    public const string OperationId = "GetInventoryLabelPhysicalV2";
}

/// <summary>Owner physical observation only. Free physical quantity is not available-after-allocation or a promise.
/// Legacy profile provenance stays null; no current Settings profile is inferred. Cost is deliberately NotProjected.</summary>
public sealed record InventoryLabelPhysicalViewV2(Guid CompanyId, Guid LabelId, string LabelVersion, string LabelCode,
    Guid ProductId, string? ProductVersion, Guid LotId, string QuantityKind, Guid UnitId, Guid? UnitProfileId,
    long? UnitProfileVersion, int? QuantityScale, string PhysicalQuantity, string FreePhysicalQuantity,
    string BlockedPhysicalQuantity, string? QuantityKg, string CostStatus, IReadOnlyList<InventoryLabelPhysicalBalanceV2> Balances);

public sealed record InventoryLabelPhysicalBalanceV2(string OwnerKind, Guid OwnerId, string CustodianKind, Guid CustodianId,
    Guid LocationId, string Block, string Quantity, string? QuantityKg, int? PieceCount);

public interface IInventoryLabelPhysicalV2
{
    Task<InventoryLabelPhysicalViewV2> GetPhysicalAsync(Guid labelId, CancellationToken cancellationToken = default);
}
