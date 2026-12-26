namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// FNS-D249: a claim payment's posted voucher and the receivable that closes it when the payment is rejected must not both undo one expense.
/// The reversal asks here before it is proposed and before it is approved.
/// </summary>
public interface IAccountingRejectedExpenseReceivableGuardV1
{
    /// <summary>
    /// Whether <paramref name="journalId"/> is a claim payment's journal that an open or posted receivable voucher closes; a receivable that
    /// was itself reversed closes nothing. The answer holds until the caller's transaction ends, so the caller must already have one open on
    /// the accounting context and must write in it: the receivable takes the same lock before it is drafted or approved.
    /// </summary>
    Task<bool> IsClosedByReceivableAsync(Guid companyId, Guid journalId, CancellationToken cancellationToken = default);
}
