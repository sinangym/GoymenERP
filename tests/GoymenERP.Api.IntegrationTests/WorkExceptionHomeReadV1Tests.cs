using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Work.Domain;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed class WorkExceptionHomeReadV1Tests
{
    private static readonly Guid Company = Guid.Parse("d1000000-0000-4000-8000-000000000001");
    private static readonly Guid Actor = Guid.Parse("d1000000-0000-4000-8000-000000000002");
    private static readonly Guid Id = Guid.Parse("d1000000-0000-4000-8000-000000000003");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-29T09:00:00Z");
    private const string Permission = "sales.orders.approve";
    private static readonly PermissionScope Granted = new(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());

    [Fact]
    public async Task Default_flag_is_closed_and_reads_no_native_source_or_member()
    {
        var f = new Fixture(false);
        var result = await f.Reader.ReadAsync(default);
        Assert.Equal("Disabled", result.State);
        Assert.Null(result.OverdueApprovals.KnownCount);
        Assert.Null(result.OrphanedApprovals.KnownCount);
        Assert.Null(result.OverdueTasks.KnownCount);
        Assert.Equal(0, f.Sources.Calls);
        Assert.Equal(0, f.People.Calls);
    }
    [Fact]
    public async Task Uses_native_sla_and_actual_due_dates_without_creating_other_effects()
    {
        var f = new Fixture();
        f.Sources.Approvals = ApprovalPage([Approval()]);
        f.Sources.Orphans = new("Ready", new(Company, "orphaned", [new("sales.order-draft.v1", Id, "SENTETIK onay", "/onaylarim/sales.order-draft.v1/" + Id,
            Now.AddDays(-3), "orphaned", Permission, null, "7", null, Now.AddDays(-1), 0)], false, []));
        f.Sources.Tasks = new("Ready", new(Company, [TaskItem(Now.AddMinutes(-1)), TaskItem(Now) with { Id = Guid.NewGuid() }], false));
        var result = await f.Reader.ReadAsync(default);
        Assert.Equal(1, result.OverdueApprovals.KnownCount);
        Assert.Equal(1, result.OrphanedApprovals.KnownCount);
        Assert.Null(Assert.Single(result.OrphanedApprovals.Items).DueAtUtc);
        Assert.Equal("9007199254740993", Assert.Single(result.OverdueTasks.Items).SourceVersion);
        Assert.Equal(1, result.OverdueTasks.KnownCount);
        Assert.Equal(Now, result.GeneratedAtUtc);
        Assert.Equal(6, f.Sources.Calls); // same native reads, twice; no command interface exists here
    }
    [Fact]
    public async Task Orphans_the_reader_may_not_see_are_said_to_be_more_without_an_item()
    {
        var f = new Fixture();
        f.Sources.Orphans = new("Ready", new(Company, "orphaned", [], false, [new("sales.order-draft.v1", 2)]));
        var section = (await f.Reader.ReadAsync(default)).OrphanedApprovals;
        Assert.Equal(("Partial", 0, true, 0), (section.State, section.KnownCount, section.HasMore, section.Items.Count));
    }
    [Theory]
    [InlineData("Undefined")]
    [InlineData("Unavailable")]
    public async Task Missing_holiday_proof_is_timing_unknown_even_when_legacy_display_says_overdue(string calendar)
    {
        var f = new Fixture();
        f.Sources.Approvals = ApprovalPage([Approval() with { Duration = new("BusinessDays", "Defined", 2, Now.AddHours(-1), true, "1", calendar) }]);
        var result = await f.Reader.ReadAsync(default);
        Assert.Equal("Partial", result.OverdueApprovals.State);
        Assert.Equal(0, result.OverdueApprovals.KnownCount);
        Assert.Equal(1, result.OverdueApprovals.TimingUnknownCount);
        Assert.Empty(result.OverdueApprovals.Items);
    }
    [Fact]
    public async Task Bounded_native_windows_are_not_reported_as_exact_totals()
    {
        var f = new Fixture();
        f.Sources.Approvals = ApprovalPage([Approval()], true);
        f.Sources.Tasks = new("Ready", new(Company, [TaskItem(Now.AddDays(-1))], true));
        var result = await f.Reader.ReadAsync(default);
        Assert.Equal("Partial", result.OverdueApprovals.State);
        Assert.True(result.OverdueApprovals.HasMore);
        Assert.Equal("Partial", result.OverdueTasks.State);
        Assert.Equal(1, result.OverdueTasks.KnownCount);
    }
    [Fact]
    public async Task No_orphan_grant_and_unavailable_owner_never_become_zero_or_disclose_rows()
    {
        var f = new Fixture();
        f.Sources.Orphans = new("Forbidden", null);
        f.Sources.Approvals = new("Unavailable", null);
        var result = await f.Reader.ReadAsync(default);
        Assert.Equal("Forbidden", result.OrphanedApprovals.State);
        Assert.Null(result.OrphanedApprovals.KnownCount);
        Assert.Equal("Unavailable", result.OverdueApprovals.State);
        Assert.Null(result.OverdueApprovals.KnownCount);
        Assert.Equal("Ready", result.OverdueTasks.State);
    }
    [Fact]
    public async Task Owner_fact_changed_at_release_is_unavailable_not_a_cached_count()
    {
        var f = new Fixture(); f.Sources.Approvals = ApprovalPage([Approval()]);
        f.Sources.BeforeSecondApprovals = () => f.Sources.Approvals = ApprovalPage([]);
        var result = await f.Reader.ReadAsync(default);
        Assert.Equal("Unavailable", result.OverdueApprovals.State);
        Assert.Null(result.OverdueApprovals.KnownCount);
    }
    [Fact]
    public async Task Foreign_company_or_other_assignee_facts_are_refused()
    {
        var f = new Fixture(); f.Sources.Tasks = new("Ready", new(Company, [TaskItem(Now.AddDays(-1)) with { AssigneeUserId = Guid.NewGuid() }], false));
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkExceptionHomeExceptionV1>(() => f.Reader.ReadAsync(default))).Status);
        f = new Fixture(); f.Sources.Approvals = new("Ready", ApprovalPage([]).Value! with { CompanyId = Guid.NewGuid() });
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkExceptionHomeExceptionV1>(() => f.Reader.ReadAsync(default))).Status);
    }
    [Fact]
    public async Task Late_actor_membership_or_permission_loss_refuses_release()
    {
        var f = new Fixture(); f.Sources.BeforeSecondApprovals = () => f.User.Actor = Guid.NewGuid().ToString("D");
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkExceptionHomeExceptionV1>(() => f.Reader.ReadAsync(default))).Status);
        f = new Fixture(); f.People.Result = calls => calls == 1 ? WorkPersonOutcomeV1.Found : WorkPersonOutcomeV1.Denied;
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkExceptionHomeExceptionV1>(() => f.Reader.ReadAsync(default))).Status);
        f = new Fixture(); f.Sources.Approvals = ApprovalPage([Approval()]);
        f.Authority.Result = calls => calls > 2 ? PermissionScope.Denied : Granted;
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkExceptionHomeExceptionV1>(() => f.Reader.ReadAsync(default))).Status);
    }
    [Fact]
    public async Task Cancellation_prevents_all_reads()
    {
        var f = new Fixture(); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Reader.ReadAsync(cancellation.Token));
        Assert.Equal(0, f.Sources.Calls);
    }
    private static WorkInboxPageItemV1 Approval() => new("Sales", "sales.order-draft.v1", Id, "SENTETIK onay", "/onaylarim/sales.order-draft.v1/" + Id,
        Now.AddDays(-3), Permission, new("Hours", "Defined", 4, Now.AddHours(-1), true, "1", null), "7", new([], []));
    private static WorkExceptionHomeSourceV1<WorkInboxPageV1> ApprovalPage(IReadOnlyList<WorkInboxPageItemV1> items, bool more = false) => new("Ready",
        new(Company, "awaiting-my-decision", Now, items, [new("Sales", "sales.order-draft.v1", Permission, items.FirstOrDefault()?.Duration.Class ?? "Hours", "7", "Ready", more)]));
    private static WorkTaskViewV1 TaskItem(DateTimeOffset due) => new(Id, Company, null, null, "SENTETIK görev", null,
        Guid.NewGuid(), "SENTETIK", Actor, "SENTETIK", due, "open", "9007199254740993", Now.AddDays(-1), null, null, null);
    private sealed class Fixture
    {
        public Sources Sources { get; } = new(); public CurrentUser User { get; } = new(); public People People { get; } = new(); public Authority Authority { get; } = new();
        public WorkExceptionHomeReadV1 Reader { get; }
        public Fixture(bool enabled = true)
        {
            var company = new CompanyContext(); company.Set(Company);
            Reader = new(Sources, company, User, People, Authority, Options.Create(new WorkExceptionHomeOptionsV1 { Enabled = enabled }), new Clock());
        }
    }
    private sealed class Sources : IWorkExceptionHomeSourcesV1
    {
        public int Calls { get; private set; } private int approvalCalls;
        public Action? BeforeSecondApprovals { get; set; }
        public WorkExceptionHomeSourceV1<WorkInboxPageV1> Approvals { get; set; } = ApprovalPage([]);
        public WorkExceptionHomeSourceV1<WorkApprovalFollowUpPageV1> Orphans { get; set; } = new("Forbidden", null);
        public WorkExceptionHomeSourceV1<WorkTaskPageV1> Tasks { get; set; } = new("Ready", new(Company, [], false));
        public Task<WorkExceptionHomeSourceV1<WorkInboxPageV1>> ApprovalsAsync(CancellationToken token)
        { Calls++; if (++approvalCalls == 2) BeforeSecondApprovals?.Invoke(); return Task.FromResult(Approvals); }
        public Task<WorkExceptionHomeSourceV1<WorkApprovalFollowUpPageV1>> OrphansAsync(CancellationToken token) { Calls++; return Task.FromResult(Orphans); }
        public Task<WorkExceptionHomeSourceV1<WorkTaskPageV1>> TasksAsync(CancellationToken token) { Calls++; return Task.FromResult(Tasks); }
    }
    private sealed class CurrentUser : ICurrentUser
    {
        public string Actor { get; set; } = WorkExceptionHomeReadV1Tests.Actor.ToString("D"); public bool IsAuthenticated => true; public string? UserId => Actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company }; public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
    private sealed class People : IWorkPersonDirectoryV1
    {
        public int Calls { get; private set; } public Func<int, WorkPersonOutcomeV1> Result { get; set; } = _ => WorkPersonOutcomeV1.Found;
        public Task<WorkPersonOutcomeV1> IsActiveMemberAsync(Guid companyId, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(Result(++Calls));
        public Task<WorkPeopleAnswerV1> ResolveAsync(Guid companyId, IReadOnlyList<Guid> userIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<WorkPeopleAnswerV1> SearchAsync(Guid companyId, string? query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
    private sealed class Authority : IErpAuthorityRevalidationService
    {
        private int calls; public Func<int, PermissionScope> Result { get; set; } = _ => Granted;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) => Task.FromResult(Result(++calls));
    }
    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
}
