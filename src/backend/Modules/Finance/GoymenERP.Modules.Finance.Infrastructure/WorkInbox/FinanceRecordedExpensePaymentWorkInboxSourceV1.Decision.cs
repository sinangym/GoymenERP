using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

internal sealed partial class FinanceRecordedExpensePaymentWorkInboxSourceV1
{
    // Purpose read only. A decided payment (Approved / Rejected) is retained so the native command can replay its original
    // answer; only a Pending payment is offered for a new decision. A draft, a payment approved before its record (no
    // after-record marker) or a payment still waiting for its record is not this kind's item (not found).
    public async Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(
        WorkInboxSourceContextV1 context, Guid itemId, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (itemId == Guid.Empty || await fence.CheckAsync(context, ApproverPermission, token) is not null) return null;
        var row = await dbContext.ExpensePayments.AsNoTracking()
            .SingleOrDefaultAsync(r => r.CompanyId == context.CompanyId && r.Id == itemId, token);
        if (await fence.CheckAsync(context, ApproverPermission, token) is not null || row is null
            || row.Status != ExpensePaymentStatuses.Recorded
            || row.RecordApproval is not (ExpensePaymentRecordApprovals.Pending or ExpensePaymentRecordApprovals.Approved
                or ExpensePaymentRecordApprovals.Rejected))
            return null;
        var lookup = await LookupAsync(context.CompanyId, [row], token);
        if (await fence.CheckAsync(context, ApproverPermission, token) is not null) return null;
        if (row.Version < 1 || row.Version == long.MaxValue || Item(row, lookup) is not { } item)
            throw new InvalidOperationException("Recorded expense payment approval source is unavailable.");
        return new(context.CompanyId, item, row.Version.ToString(CultureInfo.InvariantCulture),
            row.RecordApproval == ExpensePaymentRecordApprovals.Pending);
    }
}
