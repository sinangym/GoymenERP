using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

/// <summary>
/// FNS-D208, FNS-D210, FNS-D213, FNS-D215: the record-first expense payments waiting for the second person, as Finance lists
/// them for the Work inbox. The money already left the bank or cash book at the record; a payment waits while it is Recorded
/// and its after-record approval is Pending (the approve and reject commands accept only that). It is decided in Onaylarım by
/// a holder of the existing <c>finance.expense-payment.approve</c> (FNS-D210) who did not record it (the recorder is the
/// item's maker, so Work hides it from them) and who neither prepared nor revised its draft (the other revisers are its
/// excluded deciders; the owner refuses them too). The owner's permission port answers only a company-wide grant, so scoped
/// approvers are not accepted. Every pending payment of the company is returned, the caller's own included.
/// <para>
/// The one rule carries the stored amount; no threshold exists. A rejection from Onaylarım writes its reversal on the
/// rejection day, which the server sets (FNS-D215); the inbox decides nothing. Drafts prepared before the record-first order
/// (no after-record marker) stay in <see cref="FinanceExpensePaymentWorkInboxSourceV1"/>.
/// </para>
/// </summary>
internal sealed partial class FinanceRecordedExpensePaymentWorkInboxSourceV1(
    FinanceDbContext dbContext,
    FinanceWorkInboxFence fence) : IWorkApprovalDecisionSourceV1
{
    public const string ModuleName = "finance";
    public const string KindName = "finance.recorded-expense-payment.v1";
    public const string ScreenPath = "/onaylarim/finance.recorded-expense-payment.v1";

    /// <summary>The payment's own screen (<c>/finans/masraf-odemeleri/{sourceId}</c>), linked from the payment reference.</summary>
    public const string PaymentScreenPath = "/finans/masraf-odemeleri";

    /// <summary>Every recorded expense payment needs one approval by someone other than its recorder (FNS-D208).</summary>
    public const string ApprovalRequiredRule = "finance.recorded-expense-payment-approval-required";

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => FinancePermissionNames.ExpensePaymentApprove;

    public Task<WorkInboxSourceResultV1> ListPendingAsync(
        WorkInboxSourceContextV1 context,
        int maxCount,
        CancellationToken cancellationToken) =>
        FinanceWorkInboxRead.ListAsync(fence, context, ApproverPermission, maxCount, ReadAsync, Item, cancellationToken);

    private async Task<(List<ExpensePaymentRow> Rows, Lookup Lookup)> ReadAsync(
        Guid companyId, int maxCount, CancellationToken cancellationToken)
    {
        var rows = await dbContext.ExpensePayments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.Status == ExpensePaymentStatuses.Recorded
                && row.RecordApproval == ExpensePaymentRecordApprovals.Pending)
            .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.Id)
            .Take(maxCount + 1)
            .ToListAsync(cancellationToken);
        return (rows, await LookupAsync(companyId, rows.Take(maxCount).ToArray(), cancellationToken));
    }

    private async Task<Lookup> LookupAsync(Guid companyId, ExpensePaymentRow[] rows, CancellationToken cancellationToken)
    {
        var bankIds = rows.Where(row => row.SourceKind == ExpensePaymentSourceKinds.Bank)
            .Select(row => row.TreasuryAccountId).Distinct().ToArray();
        var cashIds = rows.Where(row => row.SourceKind == ExpensePaymentSourceKinds.Cash)
            .Select(row => row.TreasuryAccountId).Distinct().ToArray();
        var banks = await dbContext.BankAccounts.AsNoTracking()
            .Where(row => row.CompanyId == companyId && bankIds.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.DisplayName, cancellationToken);
        var cash = await dbContext.CashAccounts.AsNoTracking()
            .Where(row => row.CompanyId == companyId && cashIds.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.DisplayName, cancellationToken);
        var revisers = await FinanceDraftRevisers.ExpensePaymentsAsync(dbContext, companyId,
            rows.Select(row => row.Id).ToArray(), cancellationToken);
        return new Lookup(banks, cash, revisers);
    }

    private static WorkInboxItemV1? Item(ExpensePaymentRow row, Lookup lookup)
    {
        if (row.Id == Guid.Empty || row.Status != ExpensePaymentStatuses.Recorded || row.RecordApproval is null
            || row.TreasuryAccountId == Guid.Empty || row.ExpenseItemId == Guid.Empty || row.CurrencyId == Guid.Empty
            || string.IsNullOrWhiteSpace(row.PreparedBy) || string.IsNullOrWhiteSpace(row.RecordedBy)
            || row.RecordedAtUtc is not { } recordedAt || recordedAt == default
            || FinanceWorkInboxRead.Amount(row.AmountText) is not { } amount
            || lookup.Revisers is null
            || Excluded(lookup.Revisers, row) is not { } excluded)
        {
            return null;
        }

        WorkApprovalReferenceV1 treasury;
        switch (row.SourceKind)
        {
            case ExpensePaymentSourceKinds.Bank:
                treasury = FinanceWorkInboxRead.Reference("bank-account", row.TreasuryAccountId,
                    FinanceWorkInboxRead.Name(lookup.Banks.GetValueOrDefault(row.TreasuryAccountId), row.TreasuryAccountId));
                break;
            case ExpensePaymentSourceKinds.Cash:
                treasury = FinanceWorkInboxRead.Reference("cash-account", row.TreasuryAccountId,
                    FinanceWorkInboxRead.Name(lookup.Cash.GetValueOrDefault(row.TreasuryAccountId), row.TreasuryAccountId));
                break;
            default:
                return null;
        }

        var label = FinanceWorkInboxRead.Label(row.DocumentNumber, row.Id);
        return new WorkInboxItemV1(ModuleName, KindName, row.Id, label, recordedAt.ToUniversalTime(),
            FinanceWorkInboxFence.Link(ScreenPath, row.Id), row.RecordedBy,
            [new WorkApprovalRuleResultV1(ApprovalRequiredRule, null, amount, null, null)],
            [
                FinanceWorkInboxRead.Reference("expense-payment", row.Id, label,
                    FinanceWorkInboxFence.Link(PaymentScreenPath, row.Id)),
                treasury,
                FinanceWorkInboxRead.Reference("expense-item", row.ExpenseItemId),
                FinanceWorkInboxRead.Reference("currency", row.CurrencyId),
            ],
            excluded.Count == 0 ? null : excluded);
    }

    // The preparer and every reviser of the draft besides the recorder (the maker) may not decide (FNS-D118, FNS-D208).
    private static IReadOnlyList<string>? Excluded(
        IReadOnlyDictionary<Guid, IReadOnlyList<string>> revisers, ExpensePaymentRow row)
    {
        var others = FinanceDraftRevisers.ExcludedBesides(revisers, row.Id, row.RecordedBy!);
        if (others is null) return null;
        if (WorkInboxRulesV1.SameUser(row.PreparedBy, row.RecordedBy!)
            || others.Any(actor => WorkInboxRulesV1.SameUser(actor, row.PreparedBy)))
            return others;
        var all = others.Prepend(row.PreparedBy).ToArray();
        return all.Length > WorkInboxRulesV1.MaxExcludedDecidersPerItem ? null : all;
    }

    private sealed record Lookup(
        IReadOnlyDictionary<Guid, string> Banks,
        IReadOnlyDictionary<Guid, string> Cash,
        IReadOnlyDictionary<Guid, IReadOnlyList<string>>? Revisers);
}
