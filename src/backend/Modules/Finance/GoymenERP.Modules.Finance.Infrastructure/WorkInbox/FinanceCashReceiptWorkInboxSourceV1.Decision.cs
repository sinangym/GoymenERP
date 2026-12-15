using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

internal sealed partial class FinanceCashReceiptWorkInboxSourceV1
{
    // Purpose read only. A decided receipt (Approved / Rejected) is retained so the native command can replay its original
    // answer; only a Pending receipt is offered for a new decision. A bank receipt, a draft or a reversal source is not this
    // kind's item (not found).
    public async Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(
        WorkInboxSourceContextV1 context, Guid itemId, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (itemId == Guid.Empty || await fence.CheckAsync(context, ApproverPermission, token) is not null) return null;
        var row = await dbContext.ReceiptDrafts.AsNoTracking()
            .SingleOrDefaultAsync(r => r.CompanyId == context.CompanyId && r.Id == itemId, token);
        if (await fence.CheckAsync(context, ApproverPermission, token) is not null || row is null
            || row.TreasuryKind != TreasuryKinds.Cash || row.Stage != ReceiptStages.Recorded || row.ApprovalStatus is null)
            return null;
        var cashNames = await CashNamesAsync(context.CompanyId, [row.TreasuryAccountId], token);
        if (await fence.CheckAsync(context, ApproverPermission, token) is not null) return null;
        if (row.Version < 1 || row.Version == long.MaxValue
            || row.ApprovalStatus is not (ReceiptApprovalStatuses.Pending or ReceiptApprovalStatuses.Approved
                or ReceiptApprovalStatuses.Rejected)
            || Item(row, cashNames) is not { } item)
            throw new InvalidOperationException("Cash receipt approval source is unavailable.");
        return new(context.CompanyId, item, row.Version.ToString(CultureInfo.InvariantCulture),
            row.ApprovalStatus == ReceiptApprovalStatuses.Pending);
    }
}
