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

/// <summary>None of these is recorded under the key: the order can be approved or corrected and the same key tried again.</summary>
public static class InventoryTransferSubcontractCodesV1
{
    public const string OrderRequired = "inventory_transfer_subcontract_order_required";
    public const string OrderNotFound = "inventory_transfer_subcontract_order_not_found";
    public const string OrderNotOpen = "inventory_transfer_subcontract_order_not_open";
    public const string OrderMismatch = "inventory_transfer_subcontract_order_mismatch";
}
