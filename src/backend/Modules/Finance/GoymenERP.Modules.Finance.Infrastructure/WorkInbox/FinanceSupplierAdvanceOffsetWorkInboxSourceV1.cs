using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

/// <summary>
/// AG-043 (FNS-D144/D157): the supplier advance offsets waiting for accounting, as Finance lists them for Onaylarım. A
/// proposal waits while it is Pending since it was proposed (by the invoice admission). It is decided on the supplier
/// advances screen (<see cref="ScreenPath"/>) by a holder of <c>finance.supplier-advance-offsets.approve</c>; Onaylarım only
/// shows it and links there — there is no decision from the inbox. The admission's actor is the maker; the advance
/// payment's preparer is excluded too (the owner refuses both: <c>supplier_advance_offset_decider_is_preparer</c>). The one
/// rule carries the stored proposed amount; nothing is re-derived here (the owner measures again at the decision).
/// <para>
/// WRK-03: the follow-up list is this list under the server-resolved company only, made notification safe; the decision
/// comes from the proposal's own status and its stored decider and time (an unusable proposal the owner closed is Rejected
/// with its stated reason).
/// </para>
/// </summary>
internal sealed class FinanceSupplierAdvanceOffsetWorkInboxSourceV1(
    FinanceDbContext dbContext,
    FinanceWorkInboxFence fence) : IWorkInboxFollowUpSourceV1
{
    public const string ModuleName = "finance";
    public const string KindName = "finance.supplier-advance-offset.v1";
    public const string ScreenPath = "/finans/tedarikci-avanslari";

    /// <summary>Every proposed supplier advance offset needs one decision by someone who neither proposed nor paid it.</summary>
    public const string ApprovalRequiredRule = "finance.supplier-advance-offset-approval-required";

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => FinanceSupplierAdvancePermissionsV1.ApproveOffset;

    public Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 context, int maxCount,
        CancellationToken cancellationToken) =>
        FinanceWorkInboxRead.ListAsync(fence, context, ApproverPermission, maxCount, ReadAsync, Item, cancellationToken);

    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        FinanceWorkInboxRead.FollowUpListAsync(fence, companyId, maxCount, ReadAsync, Item, row => row.CompanyId,
            cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.SupplierAdvanceOffsetProposals.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            return rows.Count == 1 ? DecisionFact(rows[0]) : null;
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(SupplierAdvanceOffsetProposalRow row) =>
        FinanceWorkInboxRead.StatusFact(row.CompanyId, row.Id, row.ProposedAtUtc,
            row.Status == SupplierAdvanceOffsetProposalStatuses.Pending,
            row.Status == SupplierAdvanceOffsetProposalStatuses.Approved ? WorkInboxDecisionsV1.Approved
                : row.Status == SupplierAdvanceOffsetProposalStatuses.Rejected ? WorkInboxDecisionsV1.Rejected : null,
            row.DecidedBy, row.DecidedAtUtc);

    private async Task<(List<SupplierAdvanceOffsetProposalRow> Rows, IReadOnlyDictionary<Guid, string> Preparers)> ReadAsync(
        Guid companyId, int maxCount, CancellationToken cancellationToken)
    {
        var rows = await dbContext.SupplierAdvanceOffsetProposals.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.Status == SupplierAdvanceOffsetProposalStatuses.Pending)
            .OrderBy(row => row.ProposedAtUtc).ThenBy(row => row.Id)
            .Take(maxCount + 1)
            .ToListAsync(cancellationToken);
        var paymentIds = rows.Take(maxCount).Select(row => row.PaymentId).Distinct().ToArray();
        var preparers = await dbContext.ManualBankPayments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && paymentIds.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.PreparedBy, cancellationToken);
        return (rows, preparers);
    }

    private static WorkInboxItemV1? Item(SupplierAdvanceOffsetProposalRow row, IReadOnlyDictionary<Guid, string> preparers)
    {
        // The advance's preparer is an excluded decider the owner refuses: an advance Finance cannot read makes the item
        // unavailable, never an item without that exclusion.
        if (row.Id == Guid.Empty || row.PaymentId == Guid.Empty || row.OpenItemId == Guid.Empty || row.InvoiceId == Guid.Empty
            || row.CompanyAccountId == Guid.Empty || row.CurrencyId == Guid.Empty || string.IsNullOrWhiteSpace(row.ProposedBy)
            || !preparers.TryGetValue(row.PaymentId, out var advancePreparer) || string.IsNullOrWhiteSpace(advancePreparer)
            || FinanceWorkInboxRead.Amount(row.ProposedAmountText) is not { } amount)
        {
            return null;
        }

        return new WorkInboxItemV1(ModuleName, KindName, row.Id, FinanceWorkInboxFence.ShortReference(row.InvoiceId),
            row.ProposedAtUtc.ToUniversalTime(), ScreenPath, row.ProposedBy,
            [new WorkApprovalRuleResultV1(ApprovalRequiredRule, null, amount, null, null)],
            [
                FinanceWorkInboxRead.Reference("manual-bank-payment", row.PaymentId),
                FinanceWorkInboxRead.Reference("invoice", row.InvoiceId),
                FinanceWorkInboxRead.Reference("company-account", row.CompanyAccountId),
                FinanceWorkInboxRead.Reference("currency", row.CurrencyId),
            ],
            string.Equals(advancePreparer, row.ProposedBy, StringComparison.Ordinal) ? null : [advancePreparer]);
    }
}
