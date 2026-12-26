namespace GoymenERP.Modules.Inventory.Application;

/// <summary><c>InHand</c>: in our own places. <c>InTransit</c>: sent and not yet accepted. <c>WithOthers</c>: ours, held by somebody else.</summary>
public enum InventoryDayValuePlaceV1 { InHand = 1, InTransit = 2, WithOthers = 3 }

/// <summary>
/// <c>Known</c>: all of it has a cost. <c>Partly</c>: <c>Tl</c> is the value of the part that has one. <c>Waiting</c>: none of it has.
/// <c>NotOurs</c>: somebody else's goods, never an amount. <c>Unreadable</c>: the stored costs do not add up to today's average, so no figure is given.
/// </summary>
public enum InventoryDayValueStatusV1 { Known = 1, Partly = 2, Waiting = 3, NotOurs = 4, Unreadable = 5 }

/// <param name="LocationId">For goods in transit, the place they left.</param>
/// <param name="AccountClass">As it is known today (<c>InventoryAccountClassV1</c>); null when goods of several classes share a pool of which a part has no cost.</param>
/// <param name="UnknownCostKg">Kilograms without a cost; they are in <paramref name="Kg"/> and not in <paramref name="Tl"/>.</param>
public sealed record InventoryDayValueV1(Guid ProductId, Guid LocationId, string OwnerKind, Guid OwnerId, InventoryDayValuePlaceV1 Place,
    string? AccountClass, decimal Kg, decimal? Tl, decimal UnknownCostKg, InventoryDayValueStatusV1 Status);

/// <param name="LabelsInOtherUnits">Labels held today in a unit other than kilograms; their value is not in this answer.</param>
public sealed record InventoryDayValueAnswerV1(InventoryDayReadOutcomeV1 Outcome, DateOnly Day, IReadOnlyList<InventoryDayValueV1>? Values,
    int LabelsInOtherUnits);

/// <summary>
/// For Accounting's period end: kilograms and lira of the stock at the end of a day in Istanbul, by what had been recorded until then. What was
/// recorded later never changes a past day. Carries no authority; a day that cannot be read, or has not begun, is <c>Unreadable</c>.
/// </summary>
public interface IInventoryDayValueReadPortV1
{
    Task<InventoryDayValueAnswerV1> ReadAsync(Guid companyId, DateOnly day, CancellationToken cancellationToken = default);
}
