using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed partial class FinanceOpeningBalanceService
{
    /// <summary>Q-04 B: a cash/bank opening proposal names a target that a pending line of a live opening batch holds.</summary>
    internal const string OpeningBalanceInBatch = "opening_balance_in_batch";

    /// <summary>
    /// Q-04 B (FNS-D23): a cash or bank account's opening in one currency is recorded once, from the single-amount path or
    /// from a cash/bank opening batch, never both. The batch refuses a line while a proposed or approved opening exists for
    /// the account and currency; this is the reverse: a new single-amount proposal is refused while a pending (not released,
    /// not yet recorded) line of a batch holds that account and currency. A recorded line's opening is itself a live opening
    /// (<c>opening_balance_exists</c>).
    /// <para>
    /// No lock is needed between the two paths: each side's claim is durable before the other side's final write. A batch
    /// line exists from the submit until it is released or recorded; a single proposal is committed before it can be
    /// approved. A proposal that raced a submit leaves its row live, and <c>UX_OpeningBalances_Live</c> then refuses the
    /// batch line's insert (the batch re-checks live openings in each line's SERIALIZABLE transaction and stops the line), so
    /// at most one opening and one opening movement are ever written.
    /// </para>
    /// </summary>
    private async Task<bool> TreasuryOpeningBatchHoldsAsync(int targetKind, Guid accountId, Guid currencyId,
        CancellationToken cancellationToken) =>
        await dbContext.TreasuryOpeningBatchLines.AsNoTracking()
            .AnyAsync(line => !line.Released && line.TargetKind == targetKind && line.AccountId == accountId
                && line.CurrencyId == currencyId
                && !dbContext.OpeningBalances.Any(opening => opening.Id == line.OpeningBalanceId), cancellationToken);
}
