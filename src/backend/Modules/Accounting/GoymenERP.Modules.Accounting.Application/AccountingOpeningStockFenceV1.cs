using System.Globalization;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>What the opening approval's stock fence holds: whether it is held, and what Inventory read under it.</summary>
public static class AccountingOpeningStockFenceStatusesV1
{
    /// <summary>
    /// Inventory read the non-opening movements and the stock value under its fence; no stock write of the company commits
    /// until the handle is disposed.
    /// </summary>
    public const string Held = "Held";

    /// <summary>The fence could not be held or Inventory could not be read under it (denied, unreadable, deadlock victim).</summary>
    public const string Unavailable = "Unavailable";
}

/// <summary>
/// Q-19 v2.4: Inventory's answer read under the fence. <see cref="StockValue"/> is the company-base-currency value exactly as
/// the stock sub-ledger row reads it (rounded once to the journal-amount scale); <see cref="NonOpeningMovementCount"/> is the
/// number of the company's movements that are not an opening count.
/// </summary>
public sealed record AccountingOpeningStockFenceAnswerV1(
    string Status, int NonOpeningMovementCount, IReadOnlyList<AccountingSubledgerBalanceV1> StockValue)
{
    public static AccountingOpeningStockFenceAnswerV1 Unavailable() => new(AccountingOpeningStockFenceStatusesV1.Unavailable, 0, []);
}

/// <summary>
/// A held fence. Disposing it releases Inventory's locks; the approval disposes it only AFTER its own transaction committed
/// or rolled back, so no stock write of the company commits between the re-read and the approval's commit.
/// </summary>
public interface IAccountingOpeningStockFenceV1 : IAsyncDisposable
{
    AccountingOpeningStockFenceAnswerV1 Answer { get; }
}

/// <summary>
/// Q-19 v2.4: consumer-declared (Accounting) port answered by the host over Inventory's owner contract: hold the company's
/// stock writes for the opening approval's save and re-read, under that hold, the non-opening movements and the stock value
/// the gate compared. Accounting reads no Inventory table; it carries no authority of its own (Inventory measures its
/// cost-disclosure permission, the approval fences before and after).
/// </summary>
public interface IAccountingOpeningStockFencePortV1
{
    Task<IAccountingOpeningStockFenceV1> EnterAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Q-19 v2.4: the one rule that compares the fence's re-read with what the gate approved. Any new non-opening movement stops
/// the approval (<see cref="AccountingOpeningJournalCodesV1.StockMovementExists"/>); a stock value in the draft currency that
/// differs from the gate's compared figure by any amount (0,01 TL included) stops it
/// (<see cref="AccountingOpeningJournalCodesV1.SubledgerDifference"/>); a fence that is not held answers
/// <see cref="AccountingOpeningJournalCodesV1.StockMovementUnavailable"/> (503).
/// </summary>
public static class AccountingOpeningStockFenceRuleV1
{
    /// <summary>The gate's check refused for the fence's reason (its stock row updated to the re-read), or null when clear.</summary>
    public static AccountingOpeningJournalCheckV1? Refusal(AccountingOpeningJournalCheckV1 check, AccountingOpeningStockFenceAnswerV1 fence)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(fence);
        if (fence.Status != AccountingOpeningStockFenceStatusesV1.Held || fence.NonOpeningMovementCount < 0)
        {
            return Refused(check, AccountingOpeningJournalCodesV1.StockMovementUnavailable, check.Lines);
        }

        if (fence.NonOpeningMovementCount != 0)
        {
            return Refused(check, AccountingOpeningJournalCodesV1.StockMovementExists, check.Lines) with
            {
                StockMovement = new AccountingOpeningStockMovementAnswerV1(AccountingOpeningStockMovementStatusesV1.Exists,
                    fence.NonOpeningMovementCount, null, null),
            };
        }

        var now = fence.StockValue.Where(balance => balance.CurrencyId == check.CurrencyId).Select(balance => (decimal?)balance.Amount)
            .SingleOrDefault();
        var compared = check.Lines.FirstOrDefault(line => line.SubledgerKind == AccountingSubledgerKindsV1.Stock
            && line.CurrencyId == check.CurrencyId);
        if (compared is null)
        {
            // No stock row was compared: the gate let the approval pass only while the value in this currency was zero
            // (a non-zero one without a stock control account stops it), so any value now is a change.
            return now is null or 0m ? null : Refused(check, AccountingOpeningJournalCodesV1.SubledgerDifference, check.Lines);
        }

        var before = decimal.Parse(compared.Subledger!, NumberStyles.Number, CultureInfo.InvariantCulture);
        if (now == before)
        {
            return null;
        }

        var trialBalance = decimal.Parse(compared.TrialBalance!, NumberStyles.Number, CultureInfo.InvariantCulture);
        var changed = compared with
        {
            Subledger = now is { } amount ? AccountingSubledgerReconciliationServiceV1.AmountText(amount) : null,
            Difference = now is { } value ? AccountingSubledgerReconciliationServiceV1.AmountText(trialBalance - value) : null,
            Status = now is null ? AccountingSubledgerReconciliationStatusesV1.Unavailable : AccountingSubledgerReconciliationStatusesV1.Difference,
        };
        return Refused(check, AccountingOpeningJournalCodesV1.SubledgerDifference,
            [.. check.Lines.Select(line => ReferenceEquals(line, compared) ? changed : line)]);
    }

    /// <summary>
    /// The whole gate read again under the fence, right before the save: the stock per Mikro code and per stock account, and Finance's party,
    /// cash, bank and cheque balances. Its own refusal stops the approval. So does another value, quantity or account of any Mikro code while every
    /// total stayed the same; then only <see cref="AccountingOpeningJournalCodesV1.SubledgerDifference"/> is new.
    /// </summary>
    public static AccountingOpeningJournalCheckV1? Changed(AccountingOpeningJournalCheckV1 approved, AccountingOpeningJournalCheckV1 now)
    {
        ArgumentNullException.ThrowIfNull(approved);
        ArgumentNullException.ThrowIfNull(now);
        if (!now.CanApprove) return now;
        return Split(approved).SequenceEqual(Split(now)) ? null : Refused(now, AccountingOpeningJournalCodesV1.SubledgerDifference, now.Lines);

        static IEnumerable<(string, string, string?, int, Guid?)> Split(AccountingOpeningJournalCheckV1 check) => check.StockCodes
            .Select(code => (code.MikroCode, code.Amount, code.QuantityKg, code.OtherUnitPositions, code.AccountId))
            .OrderBy(code => code.MikroCode, StringComparer.Ordinal);
    }

    private static AccountingOpeningJournalCheckV1 Refused(AccountingOpeningJournalCheckV1 check, string code,
        IReadOnlyList<AccountingSubledgerReconciliationLineV1> lines) =>
        check with { CanApprove = false, Refusals = [code], Lines = lines };
}
