using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the prepared manufacturing cost differences as Work's follow-up cycle
/// reads them, under the server-resolved company only (no user): the screen list's own read and item builder, then the
/// notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/>.
/// <para>
/// The decision (D10), from the row's own columns only: Prepared (2) waits since <c>PreparedAtUtc</c>; Posted (3) was
/// approved at the stored <c>ApprovedAtUtc</c>. The owner records no rejection or withdrawal; any other row is unavailable.
/// </para>
/// </summary>
internal sealed partial class AccountingManufacturingCostDifferenceWorkInboxSourceV1 : IWorkInboxFollowUpSourceV1
{
    internal const int PostedStatus = 3;

    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, fence.SameCompany,
            token => ReadPendingAsync(companyId, maxCount, token),
            rows => AccountingWorkInboxFence.Page(rows, maxCount, Item), cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.ManufacturingCostDifferences.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            return rows.Count == 1 ? DecisionFact(rows[0]) : null;
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(ManufacturingCostDifferenceRow row)
    {
        if (row.Id == Guid.Empty || row.CompanyId == Guid.Empty
            || row.PreparedBy is not { } preparedBy || preparedBy == Guid.Empty || row.PreparedAtUtc is not { } preparedAt)
            return null;
        var since = preparedAt.ToUniversalTime();
        return row.Status switch
        {
            PreparedStatus when row.ApprovedBy is null && row.ApprovedAtUtc is null && row.JournalId is null =>
                WorkInboxDecisionFactV1.Pending(row.CompanyId, row.Id, since),
            PostedStatus when row.ApprovedBy is { } by && by != Guid.Empty && by != preparedBy
                && row.ApprovedAtUtc is { } approvedAt && row.JournalId is not null =>
                WorkInboxDecisionFactV1.Decided(row.CompanyId, row.Id, since, approvedAt.ToUniversalTime(), WorkInboxDecisionsV1.Approved),
            _ => null,
        };
    }
}
