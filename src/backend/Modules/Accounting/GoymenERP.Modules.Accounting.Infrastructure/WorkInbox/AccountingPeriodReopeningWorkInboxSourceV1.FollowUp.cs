using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Domain.Periods;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the period reopening proposals as Work's follow-up cycle reads them,
/// under the server-resolved company only (no user): the screen list's own read and item builder, then the notification-safe
/// shaping of <see cref="WorkInboxFollowUpKitV1"/>.
/// <para>
/// The decision (D10), from the proposal, its close and its period only: an approved proposal was approved at its recorded
/// <c>ApprovedAtUtc</c>; an unapproved proposal whose close is still the closed period's current close waits; an unapproved
/// proposal whose close was reopened otherwise (or whose period changed) left approval without a decision it records.
/// </para>
/// </summary>
internal sealed partial class AccountingPeriodReopeningWorkInboxSourceV1
{
    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, fence.SameCompany,
            token => ReadPendingAsync(companyId, maxCount, token),
            snapshot => BuildPendingPage(snapshot, maxCount), cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.PeriodReopenings.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            if (rows.Count != 1) return null;
            var proposal = rows[0];
            if (proposal.ApprovedBy is not null || proposal.ApprovedAtUtc is not null) return DecisionFact(proposal, null, null);
            await fence.FollowUpFence(companyId)(token);
            var closes = await dbContext.PeriodClosures.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == proposal.ClosureId).Take(2).ToListAsync(token);
            var periods = await dbContext.Periods.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == proposal.PeriodId).Take(2).ToListAsync(token);
            return closes.Count == 1 && periods.Count == 1 ? DecisionFact(proposal, closes[0], periods[0]) : null;
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(AccountingPeriodReopeningRow proposal, AccountingPeriodClosureRow? close,
        PeriodRow? period)
    {
        if (proposal.Id == Guid.Empty || proposal.CompanyId == Guid.Empty || proposal.ProposedBy == Guid.Empty) return null;
        var since = proposal.ProposedAtUtc.ToUniversalTime();
        if (proposal.ApprovedBy is { } by && proposal.ApprovedAtUtc is { } at)
        {
            return by == Guid.Empty ? null : WorkInboxDecisionFactV1.Decided(proposal.CompanyId, proposal.Id, since, at,
                WorkInboxDecisionsV1.Approved);
        }

        if (proposal.ApprovedBy is not null || proposal.ApprovedAtUtc is not null || close is null || period is null
            || close.CompanyId != proposal.CompanyId || period.CompanyId != proposal.CompanyId)
        {
            return null;
        }

        var stillAccepted = close.PeriodId == period.Id && close.ReopeningId == null
            && period.Status == (int)AccountingPeriodStatus.Closed && close.ClosedPeriodVersion == period.Version;
        return stillAccepted
            ? WorkInboxDecisionFactV1.Pending(proposal.CompanyId, proposal.Id, since)
            : WorkInboxDecisionFactV1.Ended(proposal.CompanyId, proposal.Id, since);
    }
}
