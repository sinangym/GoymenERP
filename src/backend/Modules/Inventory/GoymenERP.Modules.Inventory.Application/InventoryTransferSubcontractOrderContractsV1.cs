using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>The subcontract order Purchasing holds: whom it is with, whether goods may still go out on it, and which labels at how many kilograms.</summary>
public sealed record InventorySubcontractOrderV1(
    Guid OrderId,
    Guid SubcontractorPartyId,
    bool IsApproved,
    bool IsOpen,
    IReadOnlyCollection<InventorySubcontractOrderMaterialV1> Materials)
{
    public IEnumerable<Guid> MaterialLabelIds => Materials.Select(material => material.LabelId);
}

/// <summary>One label the order names, with the kilograms ordered on it.</summary>
public sealed record InventorySubcontractOrderMaterialV1(Guid LabelId, Guid ProductId, decimal QuantityKg);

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
public sealed record InventoryTransferOutsideDispatchV1(InventoryTransferDestinationPurposeV1 Purpose,
    IReadOnlyCollection<InventorySubcontractOrderMaterialV1>? OrderMaterials = null);

/// <summary>
/// K04-3: the two statements of the user who sends more kilograms than the order names, and the excess that was shown. Without
/// both statements nothing leaves; an excess that is no longer the one shown is refused.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InventoryWholeCoilExcessV1(
    [property: JsonRequired] string ExcessKg,
    [property: JsonRequired] bool UnavoidableCoilDifference,
    [property: JsonRequired] bool ExcessCanBeKeptApart,
    [property: JsonRequired] string Reason)
{
    public const int MaximumReasonLength = 500;
}

/// <summary>What one dispatch would do to its subcontract order, before anything leaves. Kilograms are canonical text.</summary>
public sealed record InventorySubcontractShipmentV1(Guid TransferId, string TransferVersion, Guid SubcontractOrderId, string Outcome, string ExcessKg,
    IReadOnlyList<InventorySubcontractShipmentProductV1> Products, IReadOnlyList<InventorySubcontractShipmentLabelV1> Labels);

public sealed record InventorySubcontractShipmentProductV1(Guid ProductId, string OrderedKg, string PreviouslySentKg, string RemainingKg,
    string SendingKg, string ExcessKg);

public sealed record InventorySubcontractShipmentLabelV1(Guid LabelId, Guid ProductId, string Kilograms, string? CoilNumber, bool IsWholeCoil);

public static class InventorySubcontractShipmentOutcomesV1
{
    public const string WithinOrder = "WithinOrder";

    /// <summary>Only the real weight of whole coils exceeds the order; the user's two statements and a reason are needed.</summary>
    public const string UnavoidableCoilDifference = "UnavoidableCoilDifference";

    /// <summary>Divisible goods or an extra coil: the order has to be revised and approved first.</summary>
    public const string OrderRevisionRequired = "OrderRevisionRequired";
}

public interface IInventorySubcontractShipmentQueryV1
{
    Task<InventorySubcontractShipmentV1> PreviewAsync(Guid transferId, Guid subcontractOrderId, CancellationToken cancellationToken = default);
}

/// <summary>Compares the stock on the transfer's labels now with the order and with everything sent on it. Null: no such transfer.</summary>
public interface IInventorySubcontractShipmentReadPortV1
{
    Task<InventorySubcontractShipmentV1?> ReadSubcontractShipmentAsync(Guid transferId, Guid subcontractOrderId,
        IReadOnlyCollection<InventorySubcontractOrderMaterialV1> materials, CancellationToken cancellationToken = default);
}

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

    /// <summary>422: the order is exceeded by the weight of whole coils and the two statements or the reason are missing.</summary>
    public const string ExcessStatementRequired = "inventory_transfer_subcontract_excess_statement_required";

    /// <summary>422: divisible goods or an extra coil exceed the order; it has to be revised and approved first.</summary>
    public const string ExcessNotAllowed = "inventory_transfer_subcontract_excess_not_allowed";

    /// <summary>409: the excess is not the one the user was shown; nothing leaves until it is read again.</summary>
    public const string ExcessChanged = "inventory_transfer_subcontract_excess_changed";

    public const string OrderRequired = "inventory_transfer_subcontract_order_required";
    public const string OrderNotFound = "inventory_transfer_subcontract_order_not_found";
    public const string OrderNotOpen = "inventory_transfer_subcontract_order_not_open";
    public const string OrderMismatch = "inventory_transfer_subcontract_order_mismatch";
}
