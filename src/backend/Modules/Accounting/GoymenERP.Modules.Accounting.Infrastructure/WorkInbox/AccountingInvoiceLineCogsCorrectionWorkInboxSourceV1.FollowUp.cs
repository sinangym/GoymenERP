using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the prepared invoice line COGS corrections as Work's follow-up cycle
/// reads them, under the server-resolved company only (no user): the screen list's own read and item builder, then the
/// notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/>.
/// <para>
/// The decision (D10), from Accounting's own rows only. A proposal waits since <c>PreparedAtUtc</c>; the approved revision
/// that names it was approved at its stored <c>ApprovedAtUtc</c>. Without such a revision, once the line's latest revision
/// is no longer the one it was prepared on (the approve command refuses it), it left approval without a decision. The owner
/// records no rejection or withdrawal.
/// </para>
/// </summary>
internal sealed partial class AccountingInvoiceLineCogsCorrectionWorkInboxSourceV1 : IWorkInboxFollowUpSourceV1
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
            var proposals = await dbContext.InvoiceLineCogsProposals.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            if (proposals.Count != 1) return null;
            var proposal = proposals[0];
            await fence.FollowUpFence(companyId)(token);
            var approvals = await dbContext.InvoiceLineCogsRevisions.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.ProposalId == itemId).Take(2).ToListAsync(token);
            var latestLineVersion = await dbContext.InvoiceLineCogsRevisions.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.InvoiceId == proposal.InvoiceId && row.InvoiceLineId == proposal.InvoiceLineId)
                .MaxAsync(row => (long?)row.Version, token) ?? 0;
            return DecisionFact(proposal, approvals, latestLineVersion);
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(InvoiceLineCogsProposalRow proposal,
        IReadOnlyList<InvoiceLineCogsRevisionRow> approvals, long latestLineVersion)
    {
        if (proposal.Id == Guid.Empty || proposal.CompanyId == Guid.Empty || proposal.PreparedBy == Guid.Empty
            || proposal.ExpectedLineVersion is < 0 or long.MaxValue || approvals.Count > 1)
            return null;
        var since = proposal.PreparedAtUtc.ToUniversalTime();
        if (approvals.Count == 1)
        {
            var approval = approvals[0];
            return approval.CompanyId == proposal.CompanyId && approval.ProposalId == proposal.Id
                && approval.InvoiceId == proposal.InvoiceId && approval.InvoiceLineId == proposal.InvoiceLineId
                && approval.Version == proposal.ExpectedLineVersion + 1
                && approval.PreparedBy == proposal.PreparedBy && approval.ApprovedBy != Guid.Empty
                && approval.ApprovedBy != proposal.PreparedBy
                ? WorkInboxDecisionFactV1.Decided(proposal.CompanyId, proposal.Id, since, approval.ApprovedAtUtc.ToUniversalTime(),
                    WorkInboxDecisionsV1.Approved)
                : null;
        }

        return latestLineVersion == proposal.ExpectedLineVersion
            ? WorkInboxDecisionFactV1.Pending(proposal.CompanyId, proposal.Id, since)
            : latestLineVersion > proposal.ExpectedLineVersion
                ? WorkInboxDecisionFactV1.Ended(proposal.CompanyId, proposal.Id, since)
                : null;
    }
}
