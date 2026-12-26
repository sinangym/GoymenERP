using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>The exact Prepared native packages. Separate activation authority deliberately permits the preparer.</summary>
internal sealed partial class AccountingApprovedSourceCatalogWorkInboxSourceV1(AccountingDbContext dbContext, AccountingWorkInboxFence fence,
    IApprovedAccountingSourceCatalogDecisionReadV1? owner = null) : IWorkInboxFollowUpSourceV1
{
    public const string ModuleName = AccountingApprovedSourceCatalogDecisionBindingV1.ModuleName;
    public const string KindName = AccountingApprovedSourceCatalogDecisionBindingV1.KindName;
    public const string ScreenPath = AccountingApprovedSourceCatalogDecisionBindingV1.PurposePath;
    public string Module => ModuleName;
    public string Kind => KindName;
    public string ApproverPermission => ApprovedAccountingSourceCatalogPermissionNamesV1.Activate;
    public async Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 context, int maxCount, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context); ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount); token.ThrowIfCancellationRequested();
        if (context.GrantScope is not null) return WorkInboxSourceResultV1.Denied();
        var answer = await fence.ListAsync(context, ApproverPermission, maxCount,
            ct => ReadPendingAsync(context.CompanyId, maxCount, ct), rows => BuildPendingPage(rows, maxCount, context.CompanyId), token);
        token.ThrowIfCancellationRequested(); return answer;
    }
    /// <summary>WRK-03: the one pending read of the screen list and the follow-up list (oldest first, at most max + 1).</summary>
    private Task<List<PendingCatalog>> ReadPendingAsync(Guid company, int maxCount, CancellationToken ct) =>
        dbContext.ApprovedSourceCatalogs.AsNoTracking()
            .Where(row => row.CompanyId == company && row.Status == (int)ApprovedAccountingSourceCatalogStatusV1.Prepared)
            .OrderBy(row => row.PreparedAtUtc).ThenBy(row => row.Id).Take(checked(maxCount + 1))
            .Select(row => new PendingCatalog(row.CompanyId, row.Id, row.Version, row.PreparedByUserId, row.PreparedAtUtc,
                row.CatalogVersion, row.ActivatedByUserId, row.ActivatedAtUtc)).ToListAsync(ct);
    /// <summary>WRK-03: the one item builder of the screen list and the follow-up list.</summary>
    private static (IReadOnlyList<WorkInboxItemV1>? Items, bool HasMore) BuildPendingPage(IReadOnlyList<PendingCatalog> rows, int maxCount,
        Guid company) =>
        AccountingWorkInboxFence.Page(rows, maxCount, row => row.CompanyId != company || row.Version <= 0
            || row.CatalogVersion is not null || row.ActivatedBy is not null || row.ActivatedAtUtc is not null ? null
            : AccountingApprovedSourceCatalogDecisionBindingV1.Item(row.PackageId, row.PreparedBy, row.PreparedAtUtc));
    private sealed record PendingCatalog(Guid CompanyId, Guid PackageId, long Version, Guid PreparedBy, DateTimeOffset PreparedAtUtc,
        long? CatalogVersion, Guid? ActivatedBy, DateTimeOffset? ActivatedAtUtc);
}
