using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Identity.Application.Contracts;
using Microsoft.Extensions.Options;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

// Controlled adapter contracts only; no task execution, grant, actual SQL or background scheduler acceptance.
public sealed class AiScheduledTaskAuthorityAdapterV1Tests
{
    [Theory]
    [InlineData(AiScheduledTaskActionV1.ManageOwn)]
    [InlineData(AiScheduledTaskActionV1.ReadOwn)]
    [InlineData(AiScheduledTaskActionV1.ExecuteCurrent)]
    public async Task Self_actions_use_actual_companywide_permission_and_exact_identity_membership(AiScheduledTaskActionV1 action)
    {
        var f = new Fixture();
        var result = await f.Check(action);
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Allowed, result.Outcome);
        Assert.Equal(ErpPermissions.AiPanelUse, result.PermissionCode);
        Assert.Equal(3, f.Ports.ScopeCalls);
        Assert.Equal(2, f.Ports.MemberCalls);
        Assert.All(f.Ports.Requests, request =>
        {
            Assert.Equal(f.Company.CompanyId, request.ContextCompanyId);
            Assert.Equal(f.Actor, request.ActorId);
            Assert.Equal(Guid.Parse(f.Actor), request.UserId);
            Assert.Equal(f.Company.CompanyId, Assert.Single(request.CompanyIds));
        });
    }

    [Theory]
    [InlineData((AiScheduledTaskActionV1)99)]
    public async Task Unknown_actions_are_unconfigured_without_owner_IO(AiScheduledTaskActionV1 action)
    {
        var f = new Fixture();
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Unavailable, (await f.Check(action)).Outcome);
        Assert.Equal(0, f.Ports.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Oversight_uses_current_manager_permission_not_target_owner_or_panel_permission(bool allowed)
    {
        var f = new Fixture();
        f.Ports.Granted = false;
        f.Ports.ManagerGranted = allowed;
        var targetOwner = Guid.NewGuid().ToString();
        var result = await f.Adapter.CheckAsync(TestCompanyIds.CompanyA, f.Actor, targetOwner, AiScheduledTaskActionV1.Oversee);
        Assert.Equal(allowed ? AiScheduledTaskAuthorityOutcomeV1.Allowed : AiScheduledTaskAuthorityOutcomeV1.Denied, result.Outcome);
        if (allowed)
        {
            Assert.Equal(SettingsAiGatewayPermissionsV1.Manage, result.PermissionCode);
            Assert.Equal(3, f.Ports.ScopeCalls);
            Assert.Equal(2, f.Ports.MemberCalls);
            Assert.All(f.Ports.Requests, request => Assert.Equal(f.Actor, request.ActorId));
        }
        else Assert.Equal(0, f.Ports.MemberCalls);
    }

    [Fact]
    public async Task Oversight_late_manager_grant_loss_denies_metadata_release()
    {
        var f = new Fixture();
        f.Ports.ManagerGranted = true;
        f.Ports.After = step => { if (step == 4) f.Ports.ManagerGranted = false; };
        var result = await f.Adapter.CheckAsync(TestCompanyIds.CompanyA, f.Actor, Guid.NewGuid().ToString(), AiScheduledTaskActionV1.Oversee);
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Denied, result.Outcome);
        Assert.Equal(5, f.Ports.Calls);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("company")]
    [InlineData("actor")]
    [InlineData("anonymous")]
    [InlineData("claims")]
    [InlineData("unresolved")]
    [InlineData("invalid-actor")]
    public async Task No_impersonation_or_foreign_scope_is_admitted(string fault)
    {
        var f = new Fixture();
        var owner = f.Actor;
        switch (fault)
        {
            case "owner": owner = Guid.NewGuid().ToString(); break;
            case "company": f.Company.Set(TestCompanyIds.CompanyB); break;
            case "actor": f.User.UserId = Guid.NewGuid().ToString(); break;
            case "anonymous": f.User.IsAuthenticated = false; break;
            case "claims": f.User.Access = false; break;
            case "unresolved": f.Company.Set(Guid.Empty); break;
            case "invalid-actor": f.Actor = f.User.UserId = owner = "not-an-identity-user"; break;
        }
        var result = await f.Adapter.CheckAsync(TestCompanyIds.CompanyA, f.Actor, owner, AiScheduledTaskActionV1.ReadOwn);
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Denied, result.Outcome);
        Assert.Equal(0, f.Ports.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disabled_or_unreadable_AI_configuration_is_unavailable(bool unreadable)
    {
        var f = new Fixture();
        f.Options.Runtime.Enabled = false;
        f.Options.Unreadable = unreadable;
        var result = await f.Check();
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.PermissionCode);
        Assert.Equal(0, f.Ports.Calls);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task Independent_C5_flag_is_rechecked_after_every_normal_completing_owner_callback(int boundary)
    {
        var f = new Fixture();
        f.Ports.After = step => { if (step == boundary) f.Feature.Feature.Enabled = false; };
        var answer = await f.Check();
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Unavailable, answer.Outcome);
        Assert.Null(answer.PermissionCode);
        Assert.Equal(boundary, f.Ports.Calls);
    }

    [Theory]
    [InlineData("missing")] [InlineData("disabled")] [InlineData("unreadable")]
    public async Task Global_AI_alone_never_enables_C5(string fault)
    {
        var f = new Fixture();
        f.Feature.Feature.Enabled = fault != "disabled";
        f.Feature.Unreadable = fault == "unreadable";
        var adapter = new AiScheduledTaskAuthorityAdapterV1(f.Company, f.User, f.Options, f.Ports, f.Ports,
            fault == "missing" ? null : f.Feature);
        var answer = await adapter.CheckAsync(TestCompanyIds.CompanyA, f.Actor, f.Actor, AiScheduledTaskActionV1.ManageOwn);
        Assert.True(f.Options.Runtime.Enabled);
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Unavailable, answer.Outcome);
        Assert.Null(answer.PermissionCode);
        Assert.Equal(0, f.Ports.Calls);
    }

    [Fact]
    public void C5_options_are_off_by_default() => Assert.False(new AiScheduledTaskApiOptions().Enabled);

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task Every_normal_completing_owner_callback_honors_cancellation(int boundary)
    {
        var f = new Fixture();
        using var cancellation = new CancellationTokenSource();
        f.Ports.After = step => { if (step == boundary) cancellation.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Check(token: cancellation.Token));
        Assert.Equal(boundary, f.Ports.Calls);
    }

    [Fact]
    public async Task Already_cancelled_token_precedes_unavailable_or_denied_inputs()
    {
        var f = new Fixture();
        f.Options.Runtime.Enabled = false;
        f.User.IsAuthenticated = false;
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Check(token: cancellation.Token));
        Assert.Equal(0, f.Ports.Calls);
    }

    [Theory]
    [InlineData(1, "actor")] [InlineData(2, "actor")] [InlineData(3, "actor")] [InlineData(4, "actor")] [InlineData(5, "actor")]
    [InlineData(1, "company")] [InlineData(2, "company")] [InlineData(3, "company")] [InlineData(4, "company")] [InlineData(5, "company")]
    [InlineData(4, "logout")] [InlineData(5, "claims")]
    public async Task Captured_identity_drift_after_each_owner_await_is_denied(int boundary, string change)
    {
        var f = new Fixture();
        f.Ports.After = step =>
        {
            if (step != boundary) return;
            if (change == "actor") f.User.UserId = Guid.NewGuid().ToString();
            if (change == "company") f.Company.Set(TestCompanyIds.CompanyB);
            if (change == "logout") f.User.IsAuthenticated = false;
            if (change == "claims") f.User.Access = false;
        };
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Denied, (await f.Check()).Outcome);
        Assert.Equal(boundary, f.Ports.Calls);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task Runtime_disable_during_owner_callback_is_unavailable(int boundary)
    {
        var f = new Fixture();
        f.Ports.After = step => { if (step == boundary) f.Options.Runtime.Enabled = false; };
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Unavailable, (await f.Check()).Outcome);
        Assert.Equal(boundary, f.Ports.Calls);
    }

    [Fact]
    public async Task Final_membership_callback_permission_revocation_is_reread_before_release()
    {
        var f = new Fixture();
        f.Ports.After = step => { if (step == 4) f.Ports.Granted = false; };
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Denied, (await f.Check()).Outcome);
        Assert.Equal(5, f.Ports.Calls);
        Assert.Equal(3, f.Ports.ScopeCalls);
    }

    [Fact]
    public async Task Final_membership_owner_revocation_denies_and_unreadable_runtime_stays_unavailable()
    {
        var f = new Fixture();
        f.Ports.After = step => { if (step == 3) f.Ports.MemberFault = "denied"; };
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Denied, (await f.Check()).Outcome);
        Assert.Equal(4, f.Ports.Calls);
        f = new Fixture();
        f.Ports.After = step => { if (step == 4) f.Options.Unreadable = true; };
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Unavailable, (await f.Check()).Outcome);
        Assert.Equal(4, f.Ports.Calls);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Missing_or_noncompanywide_permission_denies(bool scoped)
    {
        var f = new Fixture(); f.Ports.Granted = scoped; f.Ports.CompanyWide = false;
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Denied, (await f.Check()).Outcome);
        Assert.Equal(0, f.Ports.MemberCalls);
    }

    [Theory]
    [InlineData("denied", AiScheduledTaskAuthorityOutcomeV1.Denied)]
    [InlineData("empty", AiScheduledTaskAuthorityOutcomeV1.Denied)]
    [InlineData("unavailable", AiScheduledTaskAuthorityOutcomeV1.Unavailable)]
    [InlineData("foreign", AiScheduledTaskAuthorityOutcomeV1.Unavailable)]
    [InlineData("duplicate", AiScheduledTaskAuthorityOutcomeV1.Unavailable)]
    [InlineData("null", AiScheduledTaskAuthorityOutcomeV1.Unavailable)]
    public async Task Membership_requires_one_exact_company_and_distinguishes_owner_failure(string fault, AiScheduledTaskAuthorityOutcomeV1 expected)
    {
        var f = new Fixture(); f.Ports.MemberFault = fault;
        Assert.Equal(expected, (await f.Check()).Outcome);
        Assert.Equal(2, f.Ports.Calls);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task Owner_failure_is_unavailable_without_more_reads(int boundary)
    {
        var f = new Fixture(); f.Ports.After = step => { if (step == boundary) throw new InvalidOperationException("controlled owner failure"); };
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Unavailable, (await f.Check()).Outcome);
        Assert.Equal(boundary, f.Ports.Calls);
    }

    [Fact]
    public async Task Callback_failure_cannot_mask_cancellation_or_observed_scope_loss()
    {
        var f = new Fixture();
        f.Ports.After = _ => { f.Company.Set(TestCompanyIds.CompanyB); throw new InvalidOperationException("controlled"); };
        Assert.Equal(AiScheduledTaskAuthorityOutcomeV1.Denied, (await f.Check()).Outcome);
        f = new Fixture(); using var cancellation = new CancellationTokenSource();
        f.Ports.After = _ => { cancellation.Cancel(); throw new InvalidOperationException("controlled"); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Check(token: cancellation.Token));
    }

    private sealed class Fixture
    {
        public string Actor = Guid.NewGuid().ToString();
        public readonly Company Company = new();
        public readonly User User = new();
        public readonly RuntimeOptions Options = new();
        public readonly FeatureOptions Feature = new();
        public readonly Ports Ports = new();
        public AiScheduledTaskAuthorityAdapterV1 Adapter { get; }
        public Fixture()
        {
            User.UserId = Actor;
            Adapter = new(Company, User, Options, Ports, Ports, Feature);
        }
        public Task<AiScheduledTaskAuthorityV1> Check(AiScheduledTaskActionV1 action = AiScheduledTaskActionV1.ReadOwn,
            CancellationToken token = default) => Adapter.CheckAsync(TestCompanyIds.CompanyA, Actor, Actor, action, token);
    }
    private sealed class Company : ICompanyContext
    {
        public bool IsResolved => CompanyId != Guid.Empty;
        public Guid CompanyId { get; private set; } = TestCompanyIds.CompanyA;
        public void Set(Guid companyId) => CompanyId = companyId;
    }
    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated { get; set; } = true;
        public string? UserId { get; set; }
        public bool Access { get; set; } = true;
        public IReadOnlySet<Guid> AllowedCompanyIds => new HashSet<Guid> { TestCompanyIds.CompanyA };
        public bool CanAccessCompany(Guid companyId) => Access && AllowedCompanyIds.Contains(companyId);
    }
    private sealed class RuntimeOptions : IOptions<AiRuntimeOptions>
    {
        public AiRuntimeOptions Runtime { get; } = new() { Enabled = true };
        public bool Unreadable { get; set; }
        public AiRuntimeOptions Value => Unreadable ? throw new InvalidOperationException("controlled configuration failure") : Runtime;
    }
    private sealed class FeatureOptions : IOptions<AiScheduledTaskApiOptions>
    {
        public AiScheduledTaskApiOptions Feature { get; } = new() { Enabled = true };
        public bool Unreadable { get; set; }
        public AiScheduledTaskApiOptions Value => Unreadable ? throw new InvalidOperationException("controlled feature failure") : Feature;
    }
    private sealed class Ports : IErpAuthorityRevalidationService, IUserCompanyMembershipReadPortV1
    {
        public int Calls, ScopeCalls, MemberCalls;
        public bool Granted = true, CompanyWide = true, ManagerGranted;
        public string? MemberFault;
        public Action<int>? After;
        public List<UserCompanyMembershipRequestV1> Requests { get; } = [];
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Contains(permission, new[] { ErpPermissions.AiPanelUse, SettingsAiGatewayPermissionsV1.Manage });
            Assert.Equal(TestCompanyIds.CompanyA, companyId);
            ScopeCalls++;
            var answer = new PermissionScope(permission == SettingsAiGatewayPermissionsV1.Manage ? ManagerGranted : Granted, CompanyWide, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
            Calls++; After?.Invoke(Calls);
            return Task.FromResult(answer); // Intentionally ignores cancellation, as an owner may do.
        }
        public Task<UserCompanyMembershipAnswerV1> GetActiveCompaniesAsync(UserCompanyMembershipRequestV1 request, CancellationToken cancellationToken = default)
        {
            MemberCalls++; Requests.Add(request);
            UserCompanyMembershipAnswerV1 answer = MemberFault switch
            {
                "denied" => new(UserDirectoryOutcomeV1.Denied, []),
                "empty" => new(UserDirectoryOutcomeV1.Found, []),
                "unavailable" => new(UserDirectoryOutcomeV1.Unavailable, []),
                "foreign" => new(UserDirectoryOutcomeV1.Found, [TestCompanyIds.CompanyB]),
                "duplicate" => new(UserDirectoryOutcomeV1.Found, [request.ContextCompanyId, request.ContextCompanyId]),
                "null" => null!,
                _ => new UserCompanyMembershipAnswerV1(UserDirectoryOutcomeV1.Found, [request.ContextCompanyId])
            };
            Calls++; After?.Invoke(Calls);
            return Task.FromResult(answer);
        }
    }
}
