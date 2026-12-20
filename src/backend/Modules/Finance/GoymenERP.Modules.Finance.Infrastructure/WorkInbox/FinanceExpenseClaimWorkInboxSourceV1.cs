using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

/// <summary>
/// İP-15 3a-2 (Sinan #1189 7874130749): the expense claims waiting for a decision, as Finance lists them for the Work inbox.
/// A claim waits while it is Submitted (first step) or FirstApproved (the Settings matrix asked for a second step). It is
/// decided in Onaylarım by a holder of <c>finance.expense-claims.approve</c>; the enterer is the item's maker and the
/// employee's linked user, the revisers, the submitter and the first approver are its excluded deciders (the owner's
/// command refuses them too). The owner's permission port answers only a company-wide grant. The matrix roles of a step are
/// checked by the owner's command, not here.
/// <para>
/// The one rule carries the claim total; its code names the step. The claim's own screen is linked from the
/// <c>expense-claim</c> reference.
/// </para>
/// </summary>
internal sealed partial class FinanceExpenseClaimWorkInboxSourceV1(
    FinanceDbContext dbContext,
    FinanceWorkInboxFence fence) : IWorkApprovalDecisionSourceV1
{
    public const string ModuleName = "finance";
    public const string KindName = "finance.expense-claim.v1";
    public const string ScreenPath = "/onaylarim/finance.expense-claim.v1";
    public const string ClaimScreenPath = "/finans/masraf-beyanlari";
    public const string FirstStepRule = "finance.expense-claim-approval-required";
    public const string SecondStepRule = "finance.expense-claim-second-approval-required";

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => FinanceExpenseClaimPermissionsV1.Approve;

    public Task<WorkInboxSourceResultV1> ListPendingAsync(
        WorkInboxSourceContextV1 context,
        int maxCount,
        CancellationToken cancellationToken) =>
        FinanceWorkInboxRead.ListAsync(fence, context, ApproverPermission, maxCount, ReadAsync, Item, cancellationToken);

    private async Task<(List<FinanceExpenseClaimRow> Rows, IReadOnlyDictionary<Guid, IReadOnlyList<string>> Excluded)> ReadAsync(
        Guid companyId, int maxCount, CancellationToken cancellationToken)
    {
        var rows = await dbContext.ExpenseClaims.AsNoTracking()
            .Where(row => row.CompanyId == companyId
                && (row.Status == FinanceExpenseClaimStatuses.Submitted || row.Status == FinanceExpenseClaimStatuses.FirstApproved))
            .OrderBy(row => row.SubmittedAtUtc).ThenBy(row => row.Id)
            .Take(maxCount + 1)
            .ToListAsync(cancellationToken);
        var excluded = new Dictionary<Guid, IReadOnlyList<string>>();
        foreach (var row in rows.Take(maxCount))
            excluded[row.Id] = await FinanceExpenseClaimServiceV1.ExcludedDecidersAsync(dbContext, row, cancellationToken);
        return (rows, excluded);
    }

    internal static WorkInboxItemV1? Item(FinanceExpenseClaimRow row, IReadOnlyDictionary<Guid, IReadOnlyList<string>> excluded)
    {
        var second = row.Status == FinanceExpenseClaimStatuses.FirstApproved;
        var waiting = second ? row.FirstApprovedAtUtc : row.SubmittedAtUtc;
        if (row.Id == Guid.Empty || row.EmployeeId == Guid.Empty || row.CurrencyId == Guid.Empty
            || string.IsNullOrWhiteSpace(row.PreparedBy) || waiting is not { } since || since == default
            || row.Status is not (FinanceExpenseClaimStatuses.Submitted or FinanceExpenseClaimStatuses.FirstApproved
                or FinanceExpenseClaimStatuses.Approved or FinanceExpenseClaimStatuses.Rejected or FinanceExpenseClaimStatuses.Withdrawn)
            || FinanceWorkInboxRead.Amount(row.TotalText) is not { } total
            || !excluded.TryGetValue(row.Id, out var all))
        {
            return null;
        }

        var others = all.Where(actor => !WorkInboxRulesV1.SameUser(actor, row.PreparedBy)).ToArray();
        if (others.Length > WorkInboxRulesV1.MaxExcludedDecidersPerItem) return null;
        var label = FinanceWorkInboxRead.Label(null, row.Id);
        return new WorkInboxItemV1(ModuleName, KindName, row.Id, label, since.ToUniversalTime(),
            FinanceWorkInboxFence.Link(ScreenPath, row.Id), row.PreparedBy,
            [new WorkApprovalRuleResultV1(second ? SecondStepRule : FirstStepRule, null, total, null, null)],
            [
                FinanceWorkInboxRead.Reference("expense-claim", row.Id, label, ClaimScreenPath),
                FinanceWorkInboxRead.Reference("employee", row.EmployeeId),
                FinanceWorkInboxRead.Reference("currency", row.CurrencyId),
            ],
            others.Length == 0 ? null : others);
    }
}
