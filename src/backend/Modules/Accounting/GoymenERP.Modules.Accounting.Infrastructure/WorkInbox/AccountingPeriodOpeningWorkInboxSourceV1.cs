using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Periods;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// W1-A (AI-D31, AI-D32): the accounting periods proposed for opening (Ö4), as Accounting lists them for the Work inbox. A
/// period waits while its status is Proposed (<c>AccountingPeriod.Approve</c> accepts only a proposal) since it was prepared;
/// it is approved through the native command from the Work purpose view by a company-wide holder of <c>accounting.periods.approve</c> other than its
/// preparer (<c>accounting_period_self_approval</c>). The approve command names no other excluded user.
/// <para>
/// Closing an open period is a single authorised act (Ö5, <c>accounting.periods.close</c>) with no pending approval, so it
/// is not a Work inbox kind. The approve command accepts only a company-wide grant (D11: no scoped approver).
/// </para>
/// </summary>
internal sealed partial class AccountingPeriodOpeningWorkInboxSourceV1(
    AccountingDbContext dbContext,
    AccountingWorkInboxFence fence,
    IAccountingPeriodDecisionReadV1? owner = null) : IWorkInboxFollowUpSourceV1
{
    public const string ModuleName = "accounting";
    public const string KindName = "accounting.period-opening.v1";
    public const string ScreenPath = "/onaylarim/accounting.period-opening.v1";
    public const string NativeScreenPath = "/muhasebe/donemler";

    /// <summary>A proposed period opens for posting only with one approval by someone other than its preparer (Ö4).</summary>
    public const string OpeningApprovalRequiredRule = "accounting.period-opening-approval-required";

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => AccountingPermissionManifestV1.PeriodsApprove;

    public Task<WorkInboxSourceResultV1> ListPendingAsync(
        WorkInboxSourceContextV1 context,
        int maxCount,
        CancellationToken cancellationToken) =>
        fence.ListAsync(context, ApproverPermission, maxCount,
            token => ReadPendingAsync(context.CompanyId, maxCount, token),
            rows => AccountingWorkInboxFence.Page(rows, maxCount, Item),
            cancellationToken);

    /// <summary>The one pending read of the screen list and the follow-up list: Proposed periods, oldest first, at most max + 1.</summary>
    private Task<List<PeriodRow>> ReadPendingAsync(Guid company, int maxCount, CancellationToken token) =>
        dbContext.Periods.AsNoTracking()
            .Where(row => row.CompanyId == company && row.Status == (int)AccountingPeriodStatus.Proposed)
            .OrderBy(row => row.PreparedAtUtc).ThenBy(row => row.Id)
            .Take(maxCount + 1)
            .ToListAsync(token);

    private static WorkInboxItemV1? Item(PeriodRow row)
    {
        if (row.Id == Guid.Empty || row.PreparedByUserId == Guid.Empty || row.EndsOn < row.StartsOn
            || row.ApprovedByUserId is not null || row.ClosedByUserId is not null)
        {
            return null;
        }

        return IdentityItem(row.Id, row.StartsOn, row.EndsOn, row.PreparedByUserId, row.PreparedAtUtc);
    }

    private static WorkInboxItemV1? IdentityItem(Guid id, DateOnly startsOn, DateOnly endsOn, Guid preparedBy, DateTimeOffset preparedAt)
    {
        if (id == Guid.Empty || preparedBy == Guid.Empty || endsOn < startsOn) return null;
        var label = AccountingWorkInboxFence.PeriodLabel(startsOn, endsOn);
        return new WorkInboxItemV1(ModuleName, KindName, id, label, preparedAt.ToUniversalTime(), AccountingWorkInboxFence.Link(ScreenPath, id),
            AccountingWorkInboxFence.Actor(preparedBy),
            [new WorkApprovalRuleResultV1(OpeningApprovalRequiredRule, null, null, null, null)],
            [new WorkApprovalReferenceV1("period", label, id, NativeScreenPath)]);
    }
}
