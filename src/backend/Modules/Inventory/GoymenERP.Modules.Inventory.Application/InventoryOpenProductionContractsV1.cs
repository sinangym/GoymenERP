namespace GoymenERP.Modules.Inventory.Application;

public enum InventoryDayReadOutcomeV1 { Available = 1, Unreadable = 2 }

/// <summary>
/// The material of one product, taken from one location for one owner, in one order. Everything the order gave back is counted where it was taken.
/// </summary>
/// <param name="IssuedTl">Null while a part of it has no cost yet, and always for goods that are not ours.</param>
/// <param name="ReturnedTl">Null like <paramref name="IssuedTl"/>.</param>
/// <param name="RemainingTl">What is still in production (152); null while a part of it has no cost yet, never zero instead.</param>
/// <param name="KnownRemainingTl">The part of it whose cost is known: what the sent events add up to. Null for goods that are not ours.</param>
/// <param name="WaitingKg">Kilograms still in production without a cost.</param>
public sealed record InventoryOpenProductionMaterialV1(Guid ProductId, Guid LocationId, string OwnerKind, Guid OwnerId, decimal IssuedKg,
    decimal? IssuedTl, decimal ReturnedKg, decimal? ReturnedTl, decimal RemainingKg, decimal? RemainingTl, decimal? KnownRemainingTl, decimal WaitingKg);

/// <summary>Output as it was declared when it was made; its cost comes with the closing.</summary>
public sealed record InventoryOpenProductionOutputV1(Guid ProductId, Guid LocationId, string OwnerKind, Guid OwnerId, decimal DeclaredKg);

/// <param name="OrderNumber">Null: a production order has no document number yet, only its id.</param>
public sealed record InventoryOpenProductionOrderV1(Guid OrderId, string? OrderNumber, IReadOnlyList<InventoryOpenProductionMaterialV1> Materials,
    IReadOnlyList<InventoryOpenProductionOutputV1> Outputs);

public sealed record InventoryOpenProductionAnswerV1(InventoryDayReadOutcomeV1 Outcome, DateOnly Day, IReadOnlyList<InventoryOpenProductionOrderV1>? Orders);

/// <summary>
/// For Accounting's period end: the orders whose material was still in production (152) at the end of a day in Istanbul, by what had been
/// recorded until then. An order belongs here until its closing has a cost, also when production has already closed it. The lira are those
/// of the events Accounting got. Carries no authority; a day that cannot be read, or has not begun, is <c>Unreadable</c>, never an empty list.
/// </summary>
public interface IInventoryOpenProductionReadPortV1
{
    Task<InventoryOpenProductionAnswerV1> ReadAsync(Guid companyId, DateOnly day, CancellationToken cancellationToken = default);
}
