using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>URT-D128: why goods go to the average of another accounting class. They do not move.</summary>
public static class InventoryStockCostClassChangeKindV1
{
    /// <summary>The goods were what they were and are used for something else from now on: 153 and 150, at the average of this moment.</summary>
    public const string PurposeChange = "PurposeChange";

    /// <summary>
    /// The class was wrong since the goods came in: everything left of that entry goes at its own cost, and what was sold in the meantime is
    /// corrected.
    /// </summary>
    public const string Correction = "Correction";

    /// <summary>
    /// Nobody had chosen a class. Worked out like a correction; when production has used goods of that average since, the goods go at the
    /// average instead, so that no lira is lost and nothing that was finished is opened again (ASSUMPTION-URTD128-2).
    /// </summary>
    public const string FirstClass = "FirstClass";
}

/// <param name="Kind">PurposeChange or Correction.</param>
/// <param name="FromCostClass">The class the caller saw. Another class by now is a conflict.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChangeInventoryStockCostClassV1(
    [property: JsonRequired] string Kind,
    [property: JsonRequired] string FromCostClass,
    [property: JsonRequired] string ToCostClass,
    [property: JsonRequired] string Reason);

/// <summary>Gives goods the class nobody chose when they came in.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record GiveInventoryStockCostClassV1(
    [property: JsonRequired] string CostClass,
    [property: JsonRequired] string Reason);

/// <summary>Both requests, as the store takes them.</summary>
/// <param name="FromCostClass">Null when nobody had chosen a class.</param>
public sealed record InventoryStockCostClassMoveV1(string Kind, string? FromCostClass, string ToCostClass, string Reason);

/// <param name="LabelIds">Every label whose class changed: the named one, or for a correction all that came of the same entry.</param>
/// <param name="TlValue">What the goods took with them, rounded to the kurus; null when they have no cost yet, or only a part of one.</param>
public sealed record InventoryStockCostClassChangedAnswerV1(Guid ChangeId, string Kind, Guid ProductId, Guid LocationId, string? FromCostClass,
    string ToCostClass, string QuantityKg, decimal? TlValue, IReadOnlyList<Guid> LabelIds, int CorrectedShipments, string Reason, string ChangedBy,
    DateTimeOffset ChangedAtUtc);

/// <summary>The class of a label's goods, and what the caller may do about it. Every command measures it again.</summary>
/// <param name="CostClass">Null when nobody chose it.</param>
/// <param name="Command">What applies now: Give, GiveOutput (an output of production has its own command) or Change; null when goods like these have no class.</param>
/// <param name="Allowed">The caller has the permission of that command.</param>
/// <param name="CostStatus">One of <see cref="InventoryCostStatusV1"/>; null for goods without a cost of ours, or when it is not known.</param>
public sealed record InventoryStockCostClassViewV1(Guid LabelId, string? CostClass, string? Command, bool Allowed,
    IReadOnlyList<InventoryStockCostClassChoiceV1> Choices, string? CostStatus = null,
    DateTimeOffset? CostWaitingSinceUtc = null);

/// <param name="Kinds">For Change: the kinds that lead to this class, the likelier first. Otherwise empty.</param>
public sealed record InventoryStockCostClassChoiceV1(string CostClass, IReadOnlyList<string> Kinds);

public static class InventoryStockCostClassCommandV1
{
    public const string Give = "Give";
    public const string GiveOutput = "GiveOutput";
    public const string Change = "Change";
}

public sealed record InventoryStockCostClassChangeResultV1(InventoryStockCostClassChangedAnswerV1 Change, bool IsReplay, string OriginalCorrelationId);

public interface IInventoryStockCostClassChangeStoreV1
{
    Task<InventoryStockCostClassChangeResultV1> ChangeStockCostClassAsync(Guid labelId, InventoryStockCostClassMoveV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default);

    /// <summary>Null when the company has no such label. <c>Allowed</c> is left to the service.</summary>
    Task<InventoryStockCostClassViewV1?> ReadStockCostClassAsync(Guid labelId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Identity, company and permission are measured here. Whoever receives goods gives them their first class; to change one that was given
/// takes the approver of stock counts.
/// </summary>
public interface IInventoryStockCostClassChangeServiceV1
{
    Task<InventoryStockCostClassChangeResultV1> GiveAsync(Guid labelId, GiveInventoryStockCostClassV1 request, InventoryCommandMetadata transport,
        CancellationToken cancellationToken = default);

    Task<InventoryStockCostClassChangeResultV1> ChangeAsync(Guid labelId, ChangeInventoryStockCostClassV1 request, InventoryCommandMetadata transport,
        CancellationToken cancellationToken = default);

    /// <summary>For whoever may read labels and their balances.</summary>
    Task<InventoryStockCostClassViewV1> ReadAsync(Guid labelId, CancellationToken cancellationToken = default);
}

public static class InventoryStockCostClassChangeApiV1
{
    public const string ReadOperationId = "GetInventoryStockCostClassV1";
    public const string Path = "/api/v1/inventory/labels/{labelId:guid}/cost-class-changes";
    public const string OperationId = "ChangeInventoryStockCostClassV1";
    public const string FirstPath = "/api/v1/inventory/labels/{labelId:guid}/cost-class";
    public const string FirstOperationId = "GiveInventoryStockCostClassV1";
    public const int MaximumReasonLength = 1000;
}

public static class InventoryStockCostClassChangeCodesV1
{
    /// <summary>The goods are not of this class any more, or not all that came of the entry are.</summary>
    public const string Changed = "inventory_cost_class_changed";

    /// <summary>Not our own kilogram goods, or a class that goods of this origin cannot have.</summary>
    public const string NotApplicable = "inventory_cost_class_not_applicable";

    /// <summary>The goods are on the way, elsewhere, or gone.</summary>
    public const string NotInStock = "inventory_cost_class_not_in_stock";

    /// <summary>One of the two averages, or the goods' own cost, is not certain now.</summary>
    public const string CostNotReady = "inventory_cost_class_cost_not_ready";

    /// <summary>Something other than sales happened to the goods or their average since, so their own cost cannot be taken out again.</summary>
    public const string NotTraceable = "inventory_cost_class_not_traceable";

    /// <summary>Whoever gave the goods their class does not correct it.</summary>
    public const string SamePerson = "inventory_cost_class_same_person";
}

public static class InventoryStockCostClassChangedOutboxV1
{
    public const string EventType = "inventory.stock-cost-class.changed.v1";
    public const int SchemaVersion = 1;
    public const string AggregateType = "Inventory.StockCostClassChange";
    public const string SourceOperation = "inventory.stock-cost-class.change.v1";
}

/// <summary>
/// Stock value went from one accounting class to another. <c>ValueOut</c> left the first, <c>ValueIn</c> entered the second, both in lira;
/// they differ by the rounding of the averages and, for a correction, by the adjustments of <c>Shipments</c>. Both are null when the goods have no cost yet.
/// </summary>
public sealed record InventoryStockCostClassChangedV1(Guid EventId, Guid CompanyId, Guid ChangeId, string Kind, Guid ProductId, Guid LocationId,
    string FromAccountClass, string ToAccountClass, string QuantityKg, InventoryExactCostRatioV1? ValueOut, InventoryExactCostRatioV1? ValueIn,
    IReadOnlyList<Guid> LabelIds, IReadOnlyList<InventoryStockCostClassShipmentV1> Shipments, DateOnly ChangedOn, string ChangedBy,
    string CorrelationId);

/// <summary>
/// A sale since the wrong entry. The goods' own sales left the wrong class: both classes are named and they are listed even when their
/// cost stays. Other goods sold at the average the entry had changed keep their class.
/// </summary>
/// <param name="CostOfSalesAdjustment">Signed Turkish lira.</param>
public sealed record InventoryStockCostClassShipmentV1(Guid? CorrectionId, Guid ShipmentId, Guid MovementId, DateOnly SaleDate, string QuantityKg,
    decimal PreviousUnitCostPerKg, decimal UnitCostPerKg, InventoryExactCostRatioV1 CostOfSalesAdjustment, string FromAccountClass, string ToAccountClass);
