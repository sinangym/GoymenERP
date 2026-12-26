using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the Prepared posting account mapping versions as Work's follow-up
/// cycle reads them, under the server-resolved company only (no user): the screen list's own read and item builder, then the
/// notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/>. The decision (D10), from the version row only: Prepared
/// waits; an Active or Superseded version was activated (approved) at its stored <c>ActivatedAtUtc</c>. The owner records no
/// rejection or withdrawal of a prepared version; anything inconsistent is unavailable.
/// </summary>
internal sealed partial class AccountingPostingAccountMappingWorkInboxSourceV1 : IWorkInboxFollowUpSourceV1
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
            if (!AccountingPostingAccountMappingDecisionBindingV1.TryMappingVersion(itemId, out var mappingVersion)) return null;
            var rows = await dbContext.PostingAccountMappingVersions.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.MappingVersion == mappingVersion).Take(2).ToListAsync(token);
            return rows.Count == 1 ? DecisionFact(rows[0]) : null;
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(AccountingPostingAccountMappingVersionRow row)
    {
        if (row.CompanyId == Guid.Empty || row.MappingVersion <= 0 || row.PreparedByUserId == Guid.Empty) return null;
        var itemId = AccountingPostingAccountMappingDecisionBindingV1.ToWorkItemId(row.MappingVersion);
        var since = row.PreparedAtUtc.ToUniversalTime();
        return (AccountingPostingAccountMappingStatusV1)row.Status switch
        {
            AccountingPostingAccountMappingStatusV1.Prepared when row.Version == 1 && row.ActivatedByUserId is null
                && row.ActivatedAtUtc is null => WorkInboxDecisionFactV1.Pending(row.CompanyId, itemId, since),
            AccountingPostingAccountMappingStatusV1.Active or AccountingPostingAccountMappingStatusV1.Superseded
                when row.ActivatedByUserId is { } by && by != Guid.Empty && by != row.PreparedByUserId && row.ActivatedAtUtc is { } at =>
                WorkInboxDecisionFactV1.Decided(row.CompanyId, itemId, since, at.ToUniversalTime(), WorkInboxDecisionsV1.Approved),
            _ => null,
        };
    }
}
