using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the Prepared approved-source catalog packages as Work's follow-up
/// cycle reads them, under the server-resolved company only (no user): the screen list's own read and item builder (the
/// preparer stays <c>PreparedBy</c>; the native activation permits the preparer, Work's own exception), then the
/// notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/>. The decision (D10), from the package row only: Prepared
/// waits; an Active or Superseded package was activated (approved) at its stored <c>ActivatedAtUtc</c>. The owner records no
/// rejection or withdrawal of a prepared package; anything inconsistent is unavailable.
/// </summary>
internal sealed partial class AccountingApprovedSourceCatalogWorkInboxSourceV1 : IWorkInboxFollowUpSourceV1
{
    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, fence.SameCompany,
            token => ReadPendingAsync(companyId, maxCount, token),
            rows => BuildPendingPage(rows, maxCount, companyId), cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.ApprovedSourceCatalogs.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            return rows.Count == 1 ? DecisionFact(rows[0]) : null;
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(ApprovedAccountingSourceCatalogRow row)
    {
        if (row.Id == Guid.Empty || row.CompanyId == Guid.Empty || row.PreparedByUserId == Guid.Empty || row.Version <= 0) return null;
        var since = row.PreparedAtUtc.ToUniversalTime();
        return (ApprovedAccountingSourceCatalogStatusV1)row.Status switch
        {
            ApprovedAccountingSourceCatalogStatusV1.Prepared when row.CatalogVersion is null && row.ActivatedByUserId is null
                && row.ActivatedAtUtc is null => WorkInboxDecisionFactV1.Pending(row.CompanyId, row.Id, since),
            ApprovedAccountingSourceCatalogStatusV1.Active or ApprovedAccountingSourceCatalogStatusV1.Superseded
                when row.CatalogVersion is >= 1 && row.ActivatedByUserId is { } by && by != Guid.Empty && row.ActivatedAtUtc is { } at =>
                WorkInboxDecisionFactV1.Decided(row.CompanyId, row.Id, since, at.ToUniversalTime(), WorkInboxDecisionsV1.Approved),
            _ => null,
        };
    }
}
