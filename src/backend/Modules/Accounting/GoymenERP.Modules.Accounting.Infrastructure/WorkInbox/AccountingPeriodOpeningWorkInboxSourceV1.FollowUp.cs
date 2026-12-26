using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Domain.Periods;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the proposed periods as Work's follow-up cycle reads them, under the
/// server-resolved company only (no user): the screen list's own read and item builder, then the notification-safe shaping of
/// <see cref="WorkInboxFollowUpKitV1"/>. The decision (D10), from the period only: Proposed waits; an Open or Closed period
/// was approved at its recorded <c>ApprovedAtUtc</c>. The owner has no rejection of a proposal; anything else is unavailable.
/// </summary>
internal sealed partial class AccountingPeriodOpeningWorkInboxSourceV1
{
    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, fence.SameCompany,
            token => ReadPendingAsync(companyId, maxCount, token),
            rows => AccountingWorkInboxFence.Page(rows, maxCount, Item), cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.Periods.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            return rows.Count == 1 ? DecisionFact(rows[0]) : null;
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(PeriodRow row)
    {
        if (row.Id == Guid.Empty || row.CompanyId == Guid.Empty || row.PreparedByUserId == Guid.Empty) return null;
        var since = row.PreparedAtUtc.ToUniversalTime();
        return (AccountingPeriodStatus)row.Status switch
        {
            AccountingPeriodStatus.Proposed when row.ApprovedByUserId is null && row.ApprovedAtUtc is null =>
                WorkInboxDecisionFactV1.Pending(row.CompanyId, row.Id, since),
            AccountingPeriodStatus.Open or AccountingPeriodStatus.Closed
                when row.ApprovedByUserId is { } by && by != Guid.Empty && row.ApprovedAtUtc is { } at =>
                WorkInboxDecisionFactV1.Decided(row.CompanyId, row.Id, since, at, WorkInboxDecisionsV1.Approved),
            _ => null,
        };
    }
}
