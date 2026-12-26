using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// SAT-D532: kilograms a label kept after its last piece was shipped below the book weight. <see cref="SharePercent"/> is the residue
/// over what that shipment booked out (its weight and the residue), rounded for display only; <see cref="ApprovableTogether"/> is the
/// server's answer on the exact figures.
/// </summary>
public sealed record InventoryWeightResidueV1(Guid LabelId, string LabelCode, string LabelVersion, Guid ProductId, Guid LocationId,
    string QuantityKg, string LastShipmentBookedKg, string SharePercent, DateTimeOffset ShippedAtUtc, bool ApprovableTogether,
    bool ReaderMayApprove, bool WeigherKnown);

/// <summary>Oldest shipment first. Below <see cref="TogetherBelowPercent"/> residues are approved in one step, at or above it one by one.</summary>
public sealed record InventoryWeightResiduesV1(string TogetherBelowPercent, IReadOnlyList<InventoryWeightResidueV1> Items, bool WindowFull);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApproveInventoryWeightResidueV1(
    [property: JsonRequired] Guid LabelId,
    [property: JsonRequired] string ExpectedLabelVersion);

/// <summary>Takes the named residues to zero, all or none.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApproveInventoryWeightResiduesV1(
    [property: JsonRequired] IReadOnlyList<ApproveInventoryWeightResidueV1> Labels,
    [property: JsonRequired] string Reason);

public sealed record InventoryWeightResidueClosedV1(Guid LabelId, Guid CountId, Guid MovementId, string QuantityKg);

public sealed record InventoryWeightResiduesApprovedV1(IReadOnlyList<InventoryWeightResidueClosedV1> Labels, string Reason, string ApprovedBy,
    DateTimeOffset ApprovedAtUtc);

public sealed record InventoryWeightResiduesApprovedResultV1(InventoryWeightResiduesApprovedV1 Approved, bool IsReplay, string OriginalCorrelationId);

/// <summary>A residue as stored, with the shipment that left it. The instruction is null when the shipment's own record cannot be read.</summary>
public sealed record InventoryWeightResidueFactV1(Guid LabelId, string LabelCode, long LabelVersion, Guid ProductId, Guid LocationId,
    decimal QuantityKg, decimal BookedKg, Guid ShipmentMovementId, DateTimeOffset ShippedAtUtc, string ShippedBy, Guid? LoadingInstructionId,
    Guid? LoadingInstructionLineId)
{
    /// <summary>Exactly the percent is not below it. A zero percent sends every residue to its own approval.</summary>
    public bool IsBelow(decimal percent) => QuantityKg * 100m < percent * BookedKg;
}

/// <summary>What the approval is measured against: the percent in force and, per shipment movement, who entered its weight (null: unknown).</summary>
public sealed record InventoryWeightResidueRulesV1(decimal TogetherBelowPercent, IReadOnlyDictionary<Guid, IReadOnlyList<string>?> WeighersByShipmentMovement);

public interface IInventoryWeightResidueStoreV1
{
    /// <summary>At most <paramref name="limit"/> residues, oldest shipment first; <paramref name="labelIds"/> narrows them.</summary>
    Task<IReadOnlyList<InventoryWeightResidueFactV1>> ReadWeightResiduesAsync(int limit, IReadOnlyCollection<Guid>? labelIds = null,
        CancellationToken cancellationToken = default);

    Task<InventoryWeightResiduesApprovedResultV1> ApproveWeightResiduesAsync(ApproveInventoryWeightResiduesV1 request,
        InventoryWeightResidueRulesV1 rules, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default);
}

/// <summary>Who loaded, weighed or corrected the weight of a loading instruction line; Logistics owns the answer. Null is unknown.</summary>
public interface IInventoryShipmentWeigherReadPortV1
{
    Task<IReadOnlyList<string>?> ReadWeighersAsync(Guid companyId, Guid loadingInstructionId, Guid loadingInstructionLineId,
        CancellationToken cancellationToken = default);
}

/// <summary>Identity, company, permission, the percent and the weighers are measured here.</summary>
public interface IInventoryWeightResidueServiceV1
{
    Task<InventoryWeightResiduesV1> ReadOpenAsync(CancellationToken cancellationToken = default);

    Task<InventoryWeightResiduesApprovedResultV1> ApproveAsync(ApproveInventoryWeightResiduesV1 request, InventoryCommandMetadata transport,
        CancellationToken cancellationToken = default);
}

public static class InventoryWeightResidueApiV1
{
    public const string ListPath = "/api/v1/inventory/weight-residues";
    public const string ApprovePath = "/api/v1/inventory/weight-residues/approvals";
    public const string ListOperationId = "ListInventoryWeightResiduesV1";
    public const string ApproveOperationId = "ApproveInventoryWeightResiduesV1";

    /// <summary>The list window and the most labels of one approval.</summary>
    public const int Window = 100;
}

public static class InventoryWeightResidueCodesV1
{
    /// <summary>The label holds no kilograms without a piece (any more).</summary>
    public const string NotAResidue = "inventory_weight_residue_not_found";

    /// <summary>A residue at or above the percent, or one whose weigher is unknown, is approved alone.</summary>
    public const string OneByOne = "inventory_weight_residue_one_by_one";

    /// <summary>Whoever shipped the label, or entered or corrected its weight, cannot approve the rest.</summary>
    public const string SamePerson = "inventory_weight_residue_same_person";

    public static IReadOnlySet<string> Status409Codes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        NotAResidue, OneByOne, SamePerson,
        InventoryStockCountCodesV1.IdempotencyConflict, InventoryStockCountCodesV1.LabelVersionConflict,
        InventoryStockCountCodesV1.AllocationConflict, InventoryStockCountCodesV1.CostNotCalculated, InventoryStockCountCodesV1.ConcurrentChange,
    };
}
