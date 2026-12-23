namespace GoymenERP.Modules.Inventory.Application;

/// <summary>The subcontract order Purchasing holds: whom it is with, whether goods may still go out on it, and which labels.</summary>
public sealed record InventorySubcontractOrderV1(
    Guid OrderId,
    Guid SubcontractorPartyId,
    bool IsApproved,
    bool IsOpen,
    IReadOnlyCollection<Guid> MaterialLabelIds);

/// <summary>
/// URT-D15/D17, ALS-D158: goods leave for an outside party only on its approved and open subcontract order. The host reads
/// Purchasing. Null means that the company has no such subcontract order; an order that cannot be read throws.
/// </summary>
public interface IInventorySubcontractOrderReadPortV1
{
    Task<InventorySubcontractOrderV1?> ReadAsync(Guid companyId, Guid orderId, CancellationToken cancellationToken = default);
}

/// <summary>What the destination warehouse is for, as its card says now (K04-2).</summary>
public enum InventoryTransferDestinationPurposeV1
{
    /// <summary>An own warehouse.</summary>
    Internal = 1,

    /// <summary>An external warehouse whose kind nobody chose yet: goods wait; it is not read as storage.</summary>
    Undecided = 2,

    /// <summary>A subcontractor's warehouse: only on its approved and open subcontract order.</summary>
    Subcontractor = 3,

    /// <summary>Another external warehouse that only stores our own goods: an ordinary transfer.</summary>
    Storage = 4,
}

/// <summary>The host reads the location card. Null means that the company has no such location; an unreadable card throws.</summary>
public interface IInventoryTransferDestinationPurposePortV1
{
    Task<InventoryTransferDestinationPurposeV1?> ReadPurposeAsync(Guid companyId, Guid locationId, CancellationToken cancellationToken = default);
}

/// <summary>What the service read right before the write for goods that go to an outside party; the store refuses them without it.</summary>
public sealed record InventoryTransferOutsideDispatchV1(InventoryTransferDestinationPurposeV1 Purpose);

/// <summary>Whether every named label holds only the company's own goods.</summary>
public interface IInventoryTransferOwnGoodsReadPortV1
{
    Task<bool> HoldOnlyOwnGoodsAsync(IReadOnlyCollection<Guid> labelIds, CancellationToken cancellationToken = default);
}

/// <summary>None of these is recorded under the key: the order can be approved or corrected and the same key tried again.</summary>
public static class InventoryTransferSubcontractCodesV1
{
    /// <summary>409: the external warehouse has no chosen kind; the same key works once it is chosen.</summary>
    public const string DestinationPurposeUndecided = "inventory_transfer_destination_kind_undecided";

    /// <summary>422: goods of another owner do not go to a warehouse that only stores.</summary>
    public const string StorageOwnGoodsOnly = "inventory_transfer_storage_own_goods_only";

    public const string OrderRequired = "inventory_transfer_subcontract_order_required";
    public const string OrderNotFound = "inventory_transfer_subcontract_order_not_found";
    public const string OrderNotOpen = "inventory_transfer_subcontract_order_not_open";
    public const string OrderMismatch = "inventory_transfer_subcontract_order_mismatch";
}
