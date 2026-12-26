using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the pending fiscal corrections as Work's follow-up cycle reads them,
/// under the server-resolved company only (no user): the screen list's own read and item builder, then the
/// notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/>.
/// <para>
/// The decision (D10), from the correction row only: Pending (1) waits since the frozen record's <c>PreparedAtUtc</c>;
/// Approved (2) and Rejected (3) were decided at the stored <c>DecidedAtUtc</c>. A row the owner cannot restore is unavailable.
/// </para>
/// </summary>
internal sealed partial class AccountingFiscalCorrectionWorkInboxSourceV1
{
    internal const int ApprovedStatus = 2;
    internal const int RejectedStatus = 3;

    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, fence.SameCompany,
            token => ReadPendingAsync(companyId, maxCount, token),
            rows => AccountingWorkInboxFence.Page(rows, maxCount, Item), cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await db.FiscalCorrections.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            return rows.Count == 1 ? DecisionFact(rows[0]) : null;
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(AccountingFiscalCorrectionRow row)
    {
        DateTimeOffset since;
        try { since = AccountingFiscalCorrectionStoreV1.Restore(row).PreparedAtUtc.ToUniversalTime(); }
        catch (AccountingStoreException) { return null; }
        return row.Status switch
        {
            PendingStatus when row.DecidedBy is null && row.DecidedAtUtc is null =>
                WorkInboxDecisionFactV1.Pending(row.CompanyId, row.Id, since),
            ApprovedStatus or RejectedStatus when row.DecidedBy is { } by && by != Guid.Empty && by != row.PreparedBy
                && row.DecidedAtUtc is { } decidedAt =>
                WorkInboxDecisionFactV1.Decided(row.CompanyId, row.Id, since, decidedAt.ToUniversalTime(),
                    row.Status == ApprovedStatus ? WorkInboxDecisionsV1.Approved : WorkInboxDecisionsV1.Rejected),
            _ => null,
        };
    }
}
