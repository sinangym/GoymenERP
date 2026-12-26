using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Work.Domain;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.WorkRuntime;

public sealed class WorkExceptionHomeOptionsV1
{
    public const string SectionName = "Work:ExceptionHome";
    public bool Enabled { get; set; }
}

internal sealed record WorkExceptionHomeItemV1(string Kind, Guid ItemId, string Title, string Link,
    DateTimeOffset? DueAtUtc, string? RuleVersion, string? AwaitingPermission, string? SourceVersion);
internal sealed record WorkExceptionHomeSectionV1(string State, int? KnownCount, bool HasMore,
    int? TimingUnknownCount, IReadOnlyList<WorkExceptionHomeItemV1> Items);
internal sealed record WorkExceptionHomePageV1(Guid CompanyId, string State, DateTimeOffset GeneratedAtUtc,
    WorkExceptionHomeSectionV1 OverdueApprovals, WorkExceptionHomeSectionV1 OrphanedApprovals,
    WorkExceptionHomeSectionV1 OverdueTasks);
internal sealed record WorkExceptionHomeSourceV1<T>(string State, T? Value) where T : class;

internal interface IWorkExceptionHomeSourcesV1
{
    Task<WorkExceptionHomeSourceV1<WorkInboxPageV1>> ApprovalsAsync(CancellationToken token);
    Task<WorkExceptionHomeSourceV1<WorkApprovalFollowUpPageV1>> OrphansAsync(CancellationToken token);
    Task<WorkExceptionHomeSourceV1<WorkTaskPageV1>> TasksAsync(CancellationToken token);
}

/// <summary>Only native current-user reads. No owner table, scheduler, AI or new permission.</summary>
internal sealed class WorkExceptionHomeSourcesV1(WorkInboxReadQueryV1 inbox,
    IWorkApprovalFollowUpReadV1 followUps, IWorkCollaborationServiceV1 collaboration) : IWorkExceptionHomeSourcesV1
{
    public async Task<WorkExceptionHomeSourceV1<WorkInboxPageV1>> ApprovalsAsync(CancellationToken token)
    {
        var read = await inbox.ListAsync(null, null, WorkInboxReadCallerV1.AiAssistant, token);
        return new(read.Outcome == WorkInboxReadOutcomeV1.Found ? "Ready"
            : read.Outcome == WorkInboxReadOutcomeV1.Denied ? "Forbidden" : "Unavailable", read.Resource);
    }
    public async Task<WorkExceptionHomeSourceV1<WorkApprovalFollowUpPageV1>> OrphansAsync(CancellationToken token)
    {
        try { return new("Ready", await followUps.ListAsync(WorkApprovalFollowUpViewsV1.Orphaned, token)); }
        catch (WorkApprovalFollowUpException exception) when (exception.Status is 401 or 403 or 503)
        { return new(exception.Status == 503 ? "Unavailable" : "Forbidden", null); }
    }
    public async Task<WorkExceptionHomeSourceV1<WorkTaskPageV1>> TasksAsync(CancellationToken token)
    {
        try { return new("Ready", await collaboration.ListMyTasksAsync(false, token)); }
        catch (WorkCollaborationException exception) when (exception.Status is 401 or 403 or 503)
        { return new(exception.Status == 503 ? "Unavailable" : "Forbidden", null); }
    }
}

internal sealed class WorkExceptionHomeExceptionV1(int status) : Exception("Work exception home is unavailable.")
{
    public int Status { get; } = status;
}

/// <summary>WP10: confirmed native SLA breaches, native orphan rows, and the actor's actual overdue tasks.
/// Counts describe the bounded native window only; unknown timing and source failures never become a zero total.</summary>
internal sealed class WorkExceptionHomeReadV1(IWorkExceptionHomeSourcesV1 sources, ICompanyContext company,
    ICurrentUser user, IWorkPersonDirectoryV1 people, IErpAuthorityRevalidationService authority,
    IOptions<WorkExceptionHomeOptionsV1> options, TimeProvider time)
{
    public async Task<WorkExceptionHomePageV1> ReadAsync(CancellationToken token)
    {
        var companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        var actor = user.UserId;
        Fence(companyId, actor, token);
        var now = time.GetUtcNow();
        if (!options.Value.Enabled) return new(companyId, "Disabled", now, Empty("Disabled"), Empty("Disabled"), Empty("Disabled"));
        await MemberAsync(companyId, actor, token);
        var approvals = await sources.ApprovalsAsync(token); Fence(companyId, actor, token);
        var orphaned = await sources.OrphansAsync(token); Fence(companyId, actor, token);
        var tasks = await sources.TasksAsync(token); Fence(companyId, actor, token);
        var permissions = (approvals.Value?.Sources.Select(source => source.AwaitingPermission) ?? [])
            .Append(WorkPermissionManifestV1.ApprovalsEscalate).Distinct(StringComparer.Ordinal).ToArray();
        var before = new Dictionary<string, PermissionScope>(StringComparer.Ordinal);
        foreach (var permission in permissions)
        {
            before[permission] = await FreshScopeAsync(permission, companyId, token);
            Fence(companyId, actor, token);
        }
        // A source must still return the same current owner facts at release, not a retained home cache.
        var currentApprovals = await sources.ApprovalsAsync(token); Fence(companyId, actor, token);
        var currentOrphans = await sources.OrphansAsync(token); Fence(companyId, actor, token);
        var currentTasks = await sources.TasksAsync(token); Fence(companyId, actor, token);
        await MemberAsync(companyId, actor, token);
        foreach (var permission in permissions)
        {
            var current = await FreshScopeAsync(permission, companyId, token);
            Fence(companyId, actor, token);
            if (!SameScope(before[permission], current)
                || (currentApprovals.Value?.Sources.Any(source => source.AwaitingPermission == permission) == true && !current.IsGranted)
                || (permission == WorkPermissionManifestV1.ApprovalsEscalate && currentOrphans.State == "Ready"
                    && (!current.IsGranted || !current.IsCompanyWide))) throw new WorkExceptionHomeExceptionV1(403);
        }
        var approvalSection = StableApprovals(approvals, currentApprovals, companyId);
        var orphanSection = Stable(orphaned, currentOrphans)
            ? Orphans(currentOrphans, companyId) : Empty("Unavailable");
        var taskSection = Stable(tasks, currentTasks)
            ? Tasks(currentTasks, companyId, Guid.Parse(actor!), now) : Empty("Unavailable");
        Fence(companyId, actor, token);
        return new(companyId, "Ready", now, approvalSection, orphanSection, taskSection);
    }

    private static WorkExceptionHomeSectionV1 StableApprovals(WorkExceptionHomeSourceV1<WorkInboxPageV1> first,
        WorkExceptionHomeSourceV1<WorkInboxPageV1> last, Guid companyId)
    {
        // GeneratedAt is an observation time, not an owner revision.
        if (first.Value is { } initial && last.Value is { } current)
            first = first with { Value = initial with { GeneratedAtUtc = current.GeneratedAtUtc } };
        if (!Stable(first, last)) return Empty("Unavailable");
        if (last.State != "Ready" || last.Value is not { } page) return Empty(last.State);
        if (page.CompanyId != companyId) throw new WorkExceptionHomeExceptionV1(403);
        var unknown = page.Items.Count(item => !TimingKnown(item.Duration));
        var items = page.Items.Where(item => TimingKnown(item.Duration) && item.Duration.IsOverdue == true)
            .Select(item => new WorkExceptionHomeItemV1(item.Kind, item.ItemId, item.DocumentLabel, item.Link,
                item.Duration.DueAtUtc, item.RuleVersion, item.AwaitingPermission, null)).ToArray();
        var more = page.Sources.Any(source => source.HasMore);
        var partial = more || unknown > 0 || page.Sources.Any(source => source.State != WorkInboxReadQueryV1.SourceReady);
        return new(partial ? "Partial" : "Ready", items.Length, more, unknown, items);
    }
    private static bool TimingKnown(WorkInboxDurationV1 duration) => duration.State == WorkInboxDurationStatesV1.Defined
        && duration.DueAtUtc is not null && duration.IsOverdue is not null
        && (duration.Class != "BusinessDays" || duration.HolidayCalendar == WorkInboxHolidayCalendarStatesV1.Defined);

    private static WorkExceptionHomeSectionV1 Orphans(WorkExceptionHomeSourceV1<WorkApprovalFollowUpPageV1> source, Guid companyId)
    {
        if (source.State != "Ready" || source.Value is not { } page) return Empty(source.State);
        if (page.CompanyId != companyId || page.View != WorkApprovalFollowUpViewsV1.Orphaned) throw new WorkExceptionHomeExceptionV1(403);
        var items = page.Items.Select(item => new WorkExceptionHomeItemV1(item.Kind, item.ItemId, item.DocumentLabel,
            item.Link, item.DueAtUtc, item.RuleVersion, item.ApproverPermission, null)).ToArray();
        // These are native unresolved follow-up observations. An empty window is not proof that every owner was scanned.
        // Records the caller may not see are more than the items here; the follow-up view counts them.
        return new("Partial", items.Length, page.HasMore || page.Hidden.Count > 0, null, items);
    }
    private static WorkExceptionHomeSectionV1 Tasks(WorkExceptionHomeSourceV1<WorkTaskPageV1> source, Guid companyId, Guid actor, DateTimeOffset now)
    {
        if (source.State != "Ready" || source.Value is not { } page) return Empty(source.State);
        if (page.CompanyId != companyId || page.Items.Any(item => item.CompanyId != companyId || item.AssigneeUserId != actor))
            throw new WorkExceptionHomeExceptionV1(403);
        var items = page.Items.Where(item => item.Status == "open" && item.DueAtUtc < now)
            .Select(item => new WorkExceptionHomeItemV1("work.task", item.Id, item.Title, "/gorevlerim", item.DueAtUtc, null, null, item.Version)).ToArray();
        return new(page.HasMore ? "Partial" : "Ready", items.Length, page.HasMore, null, items);
    }
    private static bool Stable<T>(WorkExceptionHomeSourceV1<T> first, WorkExceptionHomeSourceV1<T> last) where T : class =>
        JsonSerializer.Serialize(first) == JsonSerializer.Serialize(last);
    private static WorkExceptionHomeSectionV1 Empty(string state) => new(state, null, false, null, []);
    private static bool SameScope(PermissionScope first, PermissionScope last) => first.IsGranted == last.IsGranted
        && first.IsCompanyWide == last.IsCompanyWide && first.RoleCodes.SetEquals(last.RoleCodes)
        && first.SiteIds.SetEquals(last.SiteIds) && first.LocationIds.SetEquals(last.LocationIds) && first.WorkCenterIds.SetEquals(last.WorkCenterIds);
    private async Task<PermissionScope> FreshScopeAsync(string permission, Guid companyId, CancellationToken token)
    {
        try { return await authority.RevalidatePermissionScopeAsync(permission, companyId, token); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        { throw new WorkExceptionHomeExceptionV1(503); }
    }
    private async Task MemberAsync(Guid companyId, string? actor, CancellationToken token)
    {
        if (!Guid.TryParse(actor, out var actorId)) throw new WorkExceptionHomeExceptionV1(403);
        var result = await people.IsActiveMemberAsync(companyId, actorId, token);
        Fence(companyId, actor, token);
        if (result != WorkPersonOutcomeV1.Found) throw new WorkExceptionHomeExceptionV1(result == WorkPersonOutcomeV1.Denied ? 403 : 503);
    }
    private void Fence(Guid companyId, string? actor, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(actor)) throw new WorkExceptionHomeExceptionV1(401);
        if (companyId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId || user.UserId != actor || !user.CanAccessCompany(companyId))
            throw new WorkExceptionHomeExceptionV1(403);
    }
}
