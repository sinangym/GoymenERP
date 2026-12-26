using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the expense payment drafts waiting for approval as Work's follow-up
/// cycle reads them, under the server-resolved company only (no user). The list is the screen list's own read and item
/// builder; only the notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/> is added. A draft waits since it was
/// prepared; approval is stored with its approver and time (<c>ApprovedBy</c>, <c>ApprovedAtUtc</c>), and a recorded payment
/// keeps them. A draft has no rejection status, so no other decision exists.
/// </summary>
internal sealed partial class FinanceExpensePaymentWorkInboxSourceV1 : IWorkInboxFollowUpSourceV1
{
    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        FinanceWorkInboxRead.FollowUpListAsync(fence, companyId, maxCount, ReadAsync, Item, row => row.CompanyId,
            cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.ExpensePayments.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            return rows.Count == 1 ? DecisionFact(rows[0]) : null;
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(ExpensePaymentRow row) =>
        FinanceWorkInboxRead.StatusFact(row.CompanyId, row.Id, row.PreparedAtUtc, row.Status == ExpensePaymentStatuses.Draft,
            row.Status is ExpensePaymentStatuses.Approved or ExpensePaymentStatuses.Recorded ? WorkInboxDecisionsV1.Approved : null,
            row.ApprovedBy, row.ApprovedAtUtc);
}
