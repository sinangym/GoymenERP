using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the cash exchange book value proposals waiting for a decision as
/// Work's follow-up cycle reads them, under the server-resolved company only (no user). The list is the screen list's own
/// read and item builder; only the notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/> is added. A proposal
/// waits since it was prepared while it has no decision row and its transfer has no approved one. Its own decision row
/// carries the decider, the time and approved or rejected; a proposal whose transfer another proposal's approval already
/// settled ended without a decision of its own.
/// </summary>
internal sealed partial class FinanceCashExchangeBookValueWorkInboxSourceV1 : IWorkInboxFollowUpSourceV1
{
    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        FinanceWorkInboxRead.FollowUpListAsync(fence, companyId, maxCount, ReadAsync, Item, row => row.CompanyId,
            cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.CashExchangeBookValueProposals.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            if (rows.Count != 1) return null;
            var transferId = rows[0].TransferId;
            var decisions = await dbContext.CashExchangeBookValueDecisions.AsNoTracking()
                .Where(row => row.CompanyId == companyId && (row.ProposalId == itemId || row.TransferId == transferId && row.Approved))
                .Take(4).ToListAsync(token);
            if (!fence.SameCompany(companyId)) throw new UnauthorizedAccessException();
            return DecisionFact(rows[0], decisions);
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(CashExchangeBookValueProposalRow row,
        IReadOnlyList<CashExchangeBookValueDecisionRow> decisions)
    {
        if (row.Id == Guid.Empty || row.CompanyId == Guid.Empty || row.TransferId == Guid.Empty || row.PreparedAtUtc == default)
            return null;
        var own = decisions.Where(decision => decision.ProposalId == row.Id).ToList();
        if (own.Count > 1 || decisions.Any(decision => decision.CompanyId != row.CompanyId)) return null;
        if (own.Count == 1)
            return own[0].TransferId == row.TransferId
                ? FinanceWorkInboxRead.StatusFact(row.CompanyId, row.Id, row.PreparedAtUtc, false,
                    own[0].Approved ? WorkInboxDecisionsV1.Approved : WorkInboxDecisionsV1.Rejected, own[0].DecidedBy,
                    own[0].DecidedAtUtc)
                : null;
        return decisions.Any(decision => decision.TransferId == row.TransferId && decision.Approved)
            ? WorkInboxDecisionFactV1.Ended(row.CompanyId, row.Id, row.PreparedAtUtc.ToUniversalTime())
            : FinanceWorkInboxRead.StatusFact(row.CompanyId, row.Id, row.PreparedAtUtc, true, null, null, null);
    }
}
