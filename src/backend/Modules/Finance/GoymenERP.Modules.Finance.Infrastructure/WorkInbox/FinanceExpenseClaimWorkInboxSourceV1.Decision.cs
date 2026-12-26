using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

internal sealed partial class FinanceExpenseClaimWorkInboxSourceV1
{
    // Purpose read only. A decided or withdrawn claim is retained so the owner's command can replay its original answer;
    // only a Submitted or FirstApproved claim is offered for a new decision. A draft is not this kind's item (not found).
    public async Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(
        WorkInboxSourceContextV1 context, Guid itemId, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (itemId == Guid.Empty || await fence.CheckAsync(context, ApproverPermission, token) is not null) return null;
        var row = await dbContext.ExpenseClaims.AsNoTracking()
            .SingleOrDefaultAsync(r => r.CompanyId == context.CompanyId && r.Id == itemId, token);
        if (await fence.CheckAsync(context, ApproverPermission, token) is not null || row is null
            || row.Status == FinanceExpenseClaimStatuses.Draft || row.SubmittedAtUtc is null)
            return null;
        if (row.Status == FinanceExpenseClaimStatuses.FirstApproved)
        {
            var offered = await SecondStepOfferedAsync(context.CompanyId, row, token)
                ?? throw new InvalidOperationException("Expense claim approval source is unavailable.");
            if (!offered) return null;
        }

        var employee = await CurrentEmployeeUserAsync(context.CompanyId, row, token)
            ?? throw new InvalidOperationException("Expense claim approval source is unavailable.");
        var excluded = await FinanceExpenseClaimServiceV1.ExcludedDecidersAsync(dbContext, row, employee.UserId, token);
        if (await fence.CheckAsync(context, ApproverPermission, token) is not null) return null;
        if (row.Version < 1 || row.Version == long.MaxValue
            || Item(row, new Dictionary<Guid, IReadOnlyList<string>> { [row.Id] = excluded }) is not { } item)
            throw new InvalidOperationException("Expense claim approval source is unavailable.");
        return new(context.CompanyId, item, row.Version.ToString(CultureInfo.InvariantCulture),
            row.Status is FinanceExpenseClaimStatuses.Submitted or FinanceExpenseClaimStatuses.FirstApproved);
    }
}
