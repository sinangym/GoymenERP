using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the proposed opening balances as Work's follow-up cycle reads them, under the
/// server-resolved company only (no user). The list is the screen list's own read and item builder; only the
/// notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/> is added. The decision comes from the record's own
/// status and its stored decider and decision time (DecidedBy, DecidedAtUtc); the cycle began at ProposedAtUtc. A reversed opening was approved first: its reversal keeps the approval's
/// decider and time on the opening.
/// </summary>
internal sealed partial class FinanceOpeningBalanceWorkInboxSourceV1 : IWorkInboxFollowUpSourceV1
{
    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        FinanceWorkInboxRead.FollowUpListAsync(fence, companyId, maxCount, ReadAsync, Item, row => row.CompanyId,
            cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.OpeningBalances.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            return rows.Count == 1 ? DecisionFact(rows[0]) : null;
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(OpeningBalanceRow row) =>
        FinanceWorkInboxRead.StatusFact(row.CompanyId, row.Id, row.ProposedAtUtc, row.Status == FinanceOpeningBalanceService.Proposed,
            row.Status is FinanceOpeningBalanceService.Approved or FinanceOpeningBalanceService.Reversed
                ? WorkInboxDecisionsV1.Approved
                : row.Status == FinanceOpeningBalanceService.Rejected ? WorkInboxDecisionsV1.Rejected : null,
            row.DecidedBy, row.DecidedAtUtc);
}
