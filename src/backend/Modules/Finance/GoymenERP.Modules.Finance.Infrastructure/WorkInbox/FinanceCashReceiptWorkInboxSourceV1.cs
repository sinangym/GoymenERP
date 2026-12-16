using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

/// <summary>
/// E-35 (FNS-D207, FNS-D210, FNS-D211, FNS-D214): the recorded cash receipts waiting for the second person, as Finance lists
/// them for the Work inbox. The money is already in the cash book; a receipt waits while it is Recorded, Cash and its
/// approval is Pending (the approve and reject commands accept only that). It is decided in Onaylarım by a holder of
/// <c>finance.manual-receipt.approve</c> who did not record it (the owner refuses the recorder; the recorder is the item's
/// maker, so Work also hides it from them). The owner's permission port answers only a company-wide grant, so scoped
/// approvers are not accepted. Every pending receipt of the company is returned, the caller's own included.
/// <para>
/// The one rule carries the stored amount; no threshold exists. The cash account's name is the treasury reference's label
/// (role <c>cash-account</c>); the receipt's own screen is linked from the <c>manual-receipt</c> reference. A rejection from
/// Onaylarım writes its reversal on the rejection day (FNS-D214); the inbox decides nothing.
/// </para>
/// </summary>
internal sealed partial class FinanceCashReceiptWorkInboxSourceV1(
    FinanceDbContext dbContext,
    FinanceWorkInboxFence fence) : IWorkApprovalDecisionSourceV1
{
    public const string ModuleName = "finance";
    public const string KindName = "finance.cash-receipt.v1";
    public const string ScreenPath = "/onaylarim/finance.cash-receipt.v1";

    /// <summary>The receipt's own screen (<c>/finans/tahsilatlar/{sourceId}</c>), linked from the receipt reference.</summary>
    public const string ReceiptScreenPath = "/finans/tahsilatlar";

    /// <summary>Every recorded cash receipt needs one approval by someone other than its recorder (FNS-D207).</summary>
    public const string ApprovalRequiredRule = "finance.cash-receipt-approval-required";

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => FinancePermissionNames.ReceiptApprove;

    public Task<WorkInboxSourceResultV1> ListPendingAsync(
        WorkInboxSourceContextV1 context,
        int maxCount,
        CancellationToken cancellationToken) =>
        FinanceWorkInboxRead.ListAsync(fence, context, ApproverPermission, maxCount, ReadAsync, Item, cancellationToken);

    private async Task<(List<ReceiptDraftRow> Rows, IReadOnlyDictionary<Guid, string> CashNames)> ReadAsync(
        Guid companyId, int maxCount, CancellationToken cancellationToken)
    {
        var rows = await dbContext.ReceiptDrafts.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.TreasuryKind == TreasuryKinds.Cash
                && row.Stage == ReceiptStages.Recorded && row.ApprovalStatus == ReceiptApprovalStatuses.Pending)
            .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.Id)
            .Take(maxCount + 1)
            .ToListAsync(cancellationToken);
        var cashIds = rows.Take(maxCount).Select(row => row.TreasuryAccountId).Distinct().ToArray();
        return (rows, await CashNamesAsync(companyId, cashIds, cancellationToken));
    }

    private async Task<IReadOnlyDictionary<Guid, string>> CashNamesAsync(Guid companyId, Guid[] cashIds,
        CancellationToken cancellationToken) =>
        await dbContext.CashAccounts.AsNoTracking()
            .Where(row => row.CompanyId == companyId && cashIds.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.DisplayName, cancellationToken);

    private static WorkInboxItemV1? Item(ReceiptDraftRow row, IReadOnlyDictionary<Guid, string> cashNames)
    {
        if (row.Id == Guid.Empty || row.TreasuryKind != TreasuryKinds.Cash || row.Stage != ReceiptStages.Recorded
            || row.PartyId == Guid.Empty || row.CompanyAccountId == Guid.Empty || row.TreasuryAccountId == Guid.Empty
            || row.CurrencyId == Guid.Empty || string.IsNullOrWhiteSpace(row.RecordedBy)
            || row.RecordedAtUtc is not { } recordedAt || recordedAt == default
            || FinanceWorkInboxRead.Amount(row.AmountText) is not { } amount)
        {
            return null;
        }

        var label = FinanceWorkInboxRead.Label(row.DocumentNumber, row.Id);
        return new WorkInboxItemV1(ModuleName, KindName, row.Id, label, recordedAt.ToUniversalTime(),
            FinanceWorkInboxFence.Link(ScreenPath, row.Id), row.RecordedBy,
            [new WorkApprovalRuleResultV1(ApprovalRequiredRule, null, amount, null, null)],
            [
                FinanceWorkInboxRead.Reference("manual-receipt", row.Id, label,
                    FinanceWorkInboxFence.Link(ReceiptScreenPath, row.Id)),
                FinanceWorkInboxRead.Reference("party", row.PartyId),
                FinanceWorkInboxRead.Reference("company-account", row.CompanyAccountId),
                FinanceWorkInboxRead.Reference("cash-account", row.TreasuryAccountId,
                    FinanceWorkInboxRead.Name(cashNames.GetValueOrDefault(row.TreasuryAccountId), row.TreasuryAccountId)),
                FinanceWorkInboxRead.Reference("currency", row.CurrencyId),
            ]);
    }
}
