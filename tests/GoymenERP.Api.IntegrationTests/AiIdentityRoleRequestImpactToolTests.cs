using System.Text.Json;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

// Controlled read-port evidence only. Does not assign a role or prove native SQL/provider/activation acceptance.
public sealed class AiIdentityRoleRequestImpactToolTests
{
    [Fact]
    public async Task Complete_native_code_snapshot_is_canonical_and_null_assessments_remain_unassessed()
    {
        var f = new Fixture(); var result = await f.Read();
        Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome); Assert.Equal(1, f.Owner.Calls);
        Assert.Equal(new IdentityRoleRequestImpactQueryV1(f.Target, f.Role), f.Owner.Query);
        Assert.Equal(AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(f.Owner.Answer.Impact, Json)), result.ContentJson);
        Assert.Equal(AiSourceVersionV1.Of([result.ContentJson!]), result.Source!.SourceVersion);
        Assert.Equal((IdentityRoleRequestImpactAiToolV1.TargetKind, f.Target), (result.Source.TargetKind, result.Source.TargetId));
        Assert.Equal(AiDataClassV1.Confidential, f.Tool.Descriptor.DataClass);
        Assert.Equal([IdentityPermissionManifestV1.AssignmentsRead], f.Tool.Descriptor.RequiredPermissions);
        Assert.Contains("UNASSESSED", f.Tool.Descriptor.Description, StringComparison.Ordinal);
        using var content = JsonDocument.Parse(result.ContentJson!);
        Assert.Equal(new[] { "addedPermissionCodes", "alreadyHeldCodes", "companyId", "currentPermissionCodes", "expandsScope",
            "hasSegregationOfDutiesConflict", "requestedRolePermissionCodes", "roleHasCriticalPermissions", "roleId", "userId" },
            content.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(JsonValueKind.Null, content.RootElement.GetProperty("hasSegregationOfDutiesConflict").ValueKind);
        Assert.Equal(JsonValueKind.Null, content.RootElement.GetProperty("expandsScope").ValueKind);
        Assert.Equal(new[] { "code", "isCritical" }, content.RootElement.GetProperty("requestedRolePermissionCodes")[0].EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData("{}")] [InlineData("[]")]
    [InlineData("{\"roleId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"targetUserId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"targetUserId\":null,\"roleId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"targetUserId\":\"person-name\",\"roleId\":\"role-name\"}")]
    public async Task Missing_or_nonguid_selection_does_not_guess_person_or_role(string arguments)
    {
        var f = new Fixture();
        Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Read(arguments)).Outcome);
        Assert.Equal(0, f.Owner.Calls); Assert.Equal(0, f.Authority.Calls);
    }

    [Theory]
    [InlineData("companyId")] [InlineData("roleName")] [InlineData("userName")] [InlineData("grant")]
    [InlineData("duplicate")]
    public async Task Unknown_or_duplicate_arguments_do_not_read_native_owner(string fault)
    {
        var f = new Fixture(); var extra = fault == "duplicate" ? "\"roleId\":\"" + f.Role + "\"," : "\"" + fault + "\":\"not-authority\",";
        Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Read(f.Arguments.Insert(1, extra))).Outcome);
        Assert.Equal(0, f.Owner.Calls);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Missing_or_scoped_native_permission_denies_before_read(bool scoped)
    {
        var f = new Fixture(); f.Authority.Granted = scoped; f.Authority.CompanyWide = false;
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome); Assert.Equal(0, f.Owner.Calls);
    }

    [Theory]
    [InlineData(IdentityAccessRequestImpactOutcomeV1.Denied, AiToolOutcomeV1.Denied)]
    [InlineData(IdentityAccessRequestImpactOutcomeV1.NotFound, AiToolOutcomeV1.NotFound)]
    [InlineData(IdentityAccessRequestImpactOutcomeV1.Unavailable, AiToolOutcomeV1.Unavailable)]
    [InlineData((IdentityAccessRequestImpactOutcomeV1)99, AiToolOutcomeV1.Unavailable)]
    public async Task Native_outcomes_are_preserved_without_source_or_content(IdentityAccessRequestImpactOutcomeV1 native, AiToolOutcomeV1 expected)
    {
        var f = new Fixture(); f.Owner.Answer = new(native);
        var result = await f.Read(); Assert.Equal(expected, result.Outcome); Assert.Null(result.ContentJson); Assert.Null(result.Source);
    }

    [Theory]
    [InlineData("company")] [InlineData("user")] [InlineData("role")] [InlineData("missing")]
    [InlineData("permission")] [InlineData("duplicate")]
    [InlineData("added")] [InlineData("held")] [InlineData("critical")] [InlineData("role-critical")]
    [InlineData("null-codes")]
    public async Task Mismatched_or_malformed_owner_evidence_is_unavailable(string fault)
    {
        var f = new Fixture(); var p = f.Owner.Answer.Impact!;
        f.Owner.Answer = new(IdentityAccessRequestImpactOutcomeV1.Available, fault switch
        {
            "company" => p with { CompanyId = TestCompanyIds.CompanyB },
            "user" => p with { UserId = Guid.NewGuid() }, "role" => p with { RoleId = Guid.NewGuid() },
            "permission" => p with { CurrentPermissionCodes = [new("invented.permission", false)] },
            "duplicate" => p with { CurrentPermissionCodes = [p.CurrentPermissionCodes[0], p.CurrentPermissionCodes[0]] },
            "added" => p with { AddedPermissionCodes = [] }, "held" => p with { AlreadyHeldCodes = [] },
            "critical" => p with { RequestedRolePermissionCodes = p.RequestedRolePermissionCodes.Select(x => x with { IsCritical = !x.IsCritical }).ToArray() },
            "role-critical" => p with { RoleHasCriticalPermissions = !p.RoleHasCriticalPermissions },
            "null-codes" => p with { AddedPermissionCodes = null! }, _ => null
        });
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Unavailable, result.Outcome); Assert.Null(result.ContentJson); Assert.Null(result.Source);
    }

    [Theory]
    [InlineData("actor")] [InlineData("company")] [InlineData("logout")] [InlineData("membership")]
    public async Task Captured_context_drift_during_owner_read_releases_nothing(string fault)
    {
        var f = new Fixture(); f.Owner.After = () => f.Drift(fault);
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome); Assert.Equal(1, f.Owner.Calls);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task Every_permission_callback_cancellation_is_honored_even_if_the_port_ignores_token(int boundary)
    {
        var f = new Fixture(); using var cancellation = new CancellationTokenSource();
        f.Authority.After = count => { if (count == boundary) cancellation.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(token: cancellation.Token));
        Assert.Equal(boundary, f.Authority.Calls);
    }

    [Fact]
    public async Task Precancel_and_owner_callback_cancel_never_release_native_permission_data()
    {
        var f = new Fixture(); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(token: cancellation.Token)); Assert.Equal(0, f.Owner.Calls);
        using var during = new CancellationTokenSource(); f = new Fixture(); f.Owner.After = during.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(token: during.Token)); Assert.Equal(1, f.Owner.Calls);
    }

    [Theory]
    [InlineData("actor")] [InlineData("company")]
    public async Task Final_normal_completing_permission_callback_cannot_release_to_foreign_context(string fault)
    {
        var f = new Fixture(); f.Authority.After = count => { if (count == 3) f.Drift(fault); };
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Denied, result.Outcome); Assert.Null(result.Source);
        Assert.Equal(3, f.Authority.Calls);
    }

    [Fact]
    public async Task Native_permission_revoked_during_owner_read_is_denied()
    {
        var f = new Fixture(); f.Owner.After = () => f.Authority.Granted = false;
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome); Assert.Equal(1, f.Owner.Calls);
    }

    [Fact]
    public async Task Final_callback_cannot_mutate_the_detached_native_snapshot()
    {
        var f = new Fixture(); var original = f.Owner.Answer.Impact!;
        var requested = original.RequestedRolePermissionCodes.ToList();
        f.Owner.Answer = f.Owner.Answer with { Impact = original with { RequestedRolePermissionCodes = requested } };
        var expected = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(f.Owner.Answer.Impact, Json));
        f.Authority.After = count => { if (count == 2) requested.Clear(); };
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome); Assert.Equal(expected, result.ContentJson);
    }

    [Fact]
    public async Task Empty_native_code_sets_do_not_turn_null_scope_or_SoD_into_false()
    {
        var f = new Fixture(); f.Owner.Answer = new(IdentityAccessRequestImpactOutcomeV1.Available,
            new(TestCompanyIds.CompanyA, f.Target, f.Role, [], [], [], [], false, null, null));
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome);
        using var data = JsonDocument.Parse(result.ContentJson!);
        Assert.Equal(JsonValueKind.Null, data.RootElement.GetProperty("expandsScope").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.RootElement.GetProperty("hasSegregationOfDutiesConflict").ValueKind);
    }

    [Fact]
    public async Task Missing_owner_and_owner_failure_do_not_fabricate_an_empty_safe_preview()
    {
        var f = new Fixture(); var tool = new IdentityRoleRequestImpactAiToolV1(null, f.Company, f.User, f.Authority, TimeProvider.System);
        Assert.Equal(AiToolOutcomeV1.Unavailable, (await tool.ReadAsync(new(f.Arguments), f.Context)).Outcome);
        f.Owner.Failure = new InvalidOperationException("controlled owner failure");
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Unavailable, result.Outcome); Assert.Null(result.ContentJson);
    }

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static IdentityRoleRequestImpactV1 Impact(Guid company, Guid target, Guid role)
    {
        var current = new[] { Permission(ErpPermissions.AiPanelUse) };
        var requested = new[] { Permission(ErpPermissions.AiPanelUse), Permission(IdentityPermissionManifestV1.AssignmentsRead) }.OrderBy(p => p.Code, StringComparer.Ordinal).ToArray();
        return new(company, target, role, current, requested, [IdentityPermissionManifestV1.AssignmentsRead], [ErpPermissions.AiPanelUse], requested.Any(p => p.IsCritical), null, null);
    }
    private static IdentityAccessPermission Permission(string code) => new(code, ErpPermissions.IsCritical(code));
    internal sealed class Fixture
    {
        public Guid Target { get; } = Guid.NewGuid(); public Guid Role { get; } = Guid.NewGuid();
        public AiReportingOtifToolTests.TestCompany Company { get; } = new();
        public AiReportingOtifToolTests.TestUser User { get; } = new();
        public ImpactAuthority Authority { get; } = new(); public ImpactOwner Owner { get; } = new();
        public IdentityRoleRequestImpactAiToolV1 Tool { get; }
        public string Arguments => JsonSerializer.Serialize(new { targetUserId = Target, roleId = Role });
        private readonly string actor;
        public AiServerContextV1 Context => new(TestCompanyIds.CompanyA, actor, "synthetic-session", "scope", "authority", "correlation", null, null, null);
        public Fixture() { actor = User.Actor; Owner.Answer = new(IdentityAccessRequestImpactOutcomeV1.Available, Impact(TestCompanyIds.CompanyA, Target, Role)); Tool = new(Owner, Company, User, Authority, TimeProvider.System); }
        public Task<AiReadResultV1> Read(string? arguments = null, CancellationToken token = default) => Tool.ReadAsync(new(arguments ?? Arguments), Context, token);
        public void Drift(string fault)
        {
            if (fault == "actor") User.Actor = Guid.NewGuid().ToString();
            if (fault == "company") Company.Set(TestCompanyIds.CompanyB);
            if (fault == "logout") User.IsAuthenticated = false;
            if (fault == "membership") User.Access = false;
        }
    }
    internal sealed class ImpactOwner : IIdentityAccessRequestImpactReadV1
    {
        public IdentityAccessRequestImpactAnswerV1 Answer { get; set; } = null!;
        public IdentityRoleRequestImpactQueryV1? Query; public int Calls; public Action? After; public Exception? Failure;
        public Task<IdentityAccessRequestImpactAnswerV1> ReadAsync(IdentityRoleRequestImpactQueryV1 query, CancellationToken cancellationToken = default)
        { Calls++; Query = query; if (Failure is { } error) return Task.FromException<IdentityAccessRequestImpactAnswerV1>(error); After?.Invoke(); return Task.FromResult(Answer); }
    }
    internal sealed class ImpactAuthority : IErpAuthorityRevalidationService
    {
        public bool Granted = true, CompanyWide = true; public int Calls; public Action<int>? After;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Equal(IdentityPermissionManifestV1.AssignmentsRead, permission); Assert.Equal(TestCompanyIds.CompanyA, companyId);
            Calls++; var scope = new PermissionScope(Granted, CompanyWide, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
            After?.Invoke(Calls); return Task.FromResult(scope);
        }
    }
}
