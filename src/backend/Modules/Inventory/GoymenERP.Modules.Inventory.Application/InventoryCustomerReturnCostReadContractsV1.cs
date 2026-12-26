namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// What one approved customer return brought back into stock and the Turkish-lira cost it came back at: the cost its shipment left
/// with, captured in the transaction of the goods-in. No current average and no invoice price is used.
/// </summary>
/// <param name="ReceivedAtUtc">When the goods entered the warehouse; the day the cost belongs to.</param>
/// <param name="Tl">
/// <c>Known</c> with the exact unit cost, or <c>Unavailable</c> with its reason. <c>UnitCostPerKg</c> and <c>Amount</c> are null when
/// the exact ratio is no decimal; the consumer rounds with its own money profile.
/// </param>
public sealed record InventoryCustomerReturnCostV1(Guid SourceShipmentId, Guid LoadingInstructionLineId,
    Guid OriginalShipmentMovementId, Guid InventoryMovementId, Guid LabelId, Guid ProductId, Guid LocationId, decimal QuantityKg,
    DateTimeOffset ReceivedAtUtc, DateTimeOffset RecordedAtUtc, InventoryMovementCostStampV1 Tl);

/// <summary>
/// Available means the return was read, not that its cost is known: see <see cref="InventoryCustomerReturnCostV1.Tl"/>. A known cost
/// never changes afterwards, and neither does <c>SourceVersion</c>, so it can serve as the consumer's evidence.
/// </summary>
public sealed record InventoryCustomerReturnCostReadV1(InventoryShipmentCostReadOutcomeV1 Outcome, Guid CompanyId, Guid CustomerReturnId,
    InventoryCustomerReturnCostV1? Return, string SourceVersion, string? Reason = null);

/// <summary>
/// For Accounting: the cost of a customer return as of the goods-in. It posts nothing and gives no authority; the consumer proves its
/// own. Unknown and foreign returns are the same NotFound; inconsistent evidence is Unreadable.
/// </summary>
public interface IInventoryCustomerReturnCostReadPortV1
{
    Task<InventoryCustomerReturnCostReadV1> GetAsync(Guid companyId, Guid customerReturnId, CancellationToken cancellationToken = default);
}
