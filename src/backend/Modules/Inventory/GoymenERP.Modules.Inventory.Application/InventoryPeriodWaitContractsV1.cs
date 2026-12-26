namespace GoymenERP.Modules.Inventory.Application;

/// <param name="InvoicesAwaitingDifference">Purchase invoices dated in the period whose price difference waits for goods on the way or outside, one each.</param>
/// <param name="ReceiptsWithoutClass">Receipts of our own goods accepted in the period, and still ours, whose cost class nobody chose, one each.</param>
public sealed record InventoryPeriodWaitsV1(Guid CompanyId, DateOnly From, DateOnly To, int InvoicesAwaitingDifference, int ReceiptsWithoutClass);

/// <summary>
/// For Accounting's period end, as information: what of a period (both days included, Istanbul) is still open in the stock now. Carries no
/// authority. Null when any of it cannot be read; never a zero in its place.
/// </summary>
public interface IInventoryPeriodWaitReadPortV1
{
    Task<InventoryPeriodWaitsV1?> ReadAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
}
