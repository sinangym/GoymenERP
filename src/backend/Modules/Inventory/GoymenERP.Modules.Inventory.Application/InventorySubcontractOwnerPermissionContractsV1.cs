using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// Q06: goods that belong to a customer go to a subcontractor only with that customer's permission for this job. Whoever prepares the
/// dispatch records it for one subcontract order, one owner and a number of kilograms; another person, who approves subcontract orders,
/// sees it and decides. The goods keep their owner. Example: 5.000 kg permitted and 3.000 sent leaves 2.000 kg; 2.001 kg do not leave.
/// </summary>
/// <param name="PermissionId">Chosen by the client.</param>
/// <param name="Document">Number or name of the customer's document, when there is one.</param>
/// <param name="Reason">How the customer gave the permission, or why there is no document.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordInventorySubcontractOwnerPermissionV1(
    [property: JsonRequired] Guid PermissionId,
    [property: JsonRequired] Guid SubcontractOrderId,
    [property: JsonRequired] Guid OwnerPartyId,
    [property: JsonRequired] string QuantityKg,
    [property: JsonRequired] string? Document,
    [property: JsonRequired] string Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideInventorySubcontractOwnerPermissionV1(
    [property: JsonRequired] bool Approve,
    [property: JsonRequired] string Reason);

/// <param name="IsOwnRecord">The reader recorded it and therefore cannot decide it.</param>
public sealed record InventorySubcontractOwnerPermissionV1(Guid PermissionId, Guid SubcontractOrderId, Guid OwnerPartyId, string QuantityKg,
    string? Document, string Reason, string Status, bool IsOwnRecord, DateTimeOffset RecordedAtUtc, string? DecisionReason);

/// <summary>The permissions of one order, or those that wait; <c>WindowFull</c> says more are stored than are shown.</summary>
public sealed record InventorySubcontractOwnerPermissionsV1(IReadOnlyList<InventorySubcontractOwnerPermissionV1> Items, bool WindowFull);

public sealed record InventorySubcontractOwnerPermissionResultV1(InventorySubcontractOwnerPermissionV1 Permission, bool IsReplay,
    string OriginalCorrelationId);

/// <summary>One customer whose goods are on a shipment: what was permitted on the order, what already left and what is still missing.</summary>
/// <param name="PreviouslySentKg">Without the goods that came back unprocessed and were confirmed.</param>
public sealed record InventorySubcontractShipmentOwnerV1(Guid OwnerPartyId, string PermittedKg, string WaitingKg, string PreviouslySentKg,
    string SendingKg, string MissingKg);

public static class InventorySubcontractOwnerPermissionStatusesV1
{
    public const string PendingApproval = "PendingApproval";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

public static class InventorySubcontractOwnerPermissionCodesV1
{
    /// <summary>409: a customer's goods are on the dispatch and the approved kilograms do not cover them; nothing leaves.</summary>
    public const string Required = "inventory_transfer_subcontract_owner_permission_required";

    /// <summary>409: the order names no goods of this customer.</summary>
    public const string OwnerNotOnOrder = "inventory_subcontract_owner_permission_owner_not_on_order";

    public const string AlreadyRecorded = "inventory_subcontract_owner_permission_already_recorded";
    public const string AlreadyDecided = "inventory_subcontract_owner_permission_already_decided";
    public const string SelfApproval = "inventory_subcontract_owner_permission_self_approval";
}

public static class InventorySubcontractOwnerPermissionApiV1
{
    public const string Path = "/api/v1/inventory/subcontract-owner-permissions";
    public const string WaitingPath = Path + "/waiting";
    public const string DecisionPath = Path + "/{permissionId:guid}/decision";
    public const string RecordOperationId = "RecordInventorySubcontractOwnerPermissionV1";
    public const string DecideOperationId = "DecideInventorySubcontractOwnerPermissionV1";
    public const string ListOperationId = "ListInventorySubcontractOwnerPermissionsV1";
    public const string WaitingOperationId = "ListInventoryWaitingSubcontractOwnerPermissionsV1";
    public const int Window = 100;
    public const int MaximumDocumentLength = 128;
    public const int MaximumReasonLength = 1000;
}

public interface IInventorySubcontractOwnerPermissionStoreV1
{
    Task<InventorySubcontractOwnerPermissionResultV1> RecordSubcontractOwnerPermissionAsync(RecordInventorySubcontractOwnerPermissionV1 request,
        IReadOnlyCollection<Guid> orderLabelIds, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default);

    Task<InventorySubcontractOwnerPermissionResultV1> DecideSubcontractOwnerPermissionAsync(Guid permissionId,
        DecideInventorySubcontractOwnerPermissionV1 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default);

    /// <summary>The permissions of one order, newest first; without an order those that wait, oldest first.</summary>
    Task<InventorySubcontractOwnerPermissionsV1> ReadSubcontractOwnerPermissionsAsync(Guid? subcontractOrderId, string actorId,
        CancellationToken cancellationToken = default);
}

/// <summary>Identity, company and permission are measured here.</summary>
public interface IInventorySubcontractOwnerPermissionServiceV1
{
    Task<InventorySubcontractOwnerPermissionResultV1> RecordAsync(RecordInventorySubcontractOwnerPermissionV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default);

    Task<InventorySubcontractOwnerPermissionResultV1> DecideAsync(Guid permissionId, DecideInventorySubcontractOwnerPermissionV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default);

    Task<InventorySubcontractOwnerPermissionsV1> ReadAsync(Guid subcontractOrderId, CancellationToken cancellationToken = default);

    Task<InventorySubcontractOwnerPermissionsV1> ReadWaitingAsync(CancellationToken cancellationToken = default);
}
