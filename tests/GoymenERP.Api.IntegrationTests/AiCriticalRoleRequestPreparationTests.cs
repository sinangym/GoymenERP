using GoymenERP.Api.Shell;
using GoymenERP.Modules.Counterparty.Infrastructure.Shell;
using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.Api.Ai.Preparation;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Security.Events;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AiCriticalRoleRequestPreparationTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111"), Target = Guid.Parse("22222222-2222-4222-8222-222222222222"),
        Role = Guid.Parse("33333333-3333-4333-8333-333333333333"), Assignment = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly DateTimeOffset Since = DateTimeOffset.Parse("2026-11-20T00:00:00Z");
    private static AiCriticalRoleRequestNaturalV1 Request => new(Target, Role, "SENTETIK gerekçesiyle seçilen kritik rolü talep etmek istiyorum.");
    private static string ModelJson => JsonSerializer.Serialize(new { validFromUtc = (string?)null, validUntilUtc = (string?)null, reason = "SENTETIK gerekçe" });

    [Fact]
    public async Task Actual_critical_context_and_assignment_versions_prepare_only_a_pending_request_human_form()
    {
        var rig = new Rig(); var answer = await rig.Service.FromTextAsync(Request);
        Assert.Equal(200, answer.StatusCode); var handoff = Assert.IsType<AiCriticalRoleRequestHandoffV1>(answer.Handoff);
        Assert.Equal(Target, handoff.Proposal.UserId); Assert.Equal(Role, handoff.Proposal.RoleId); Assert.Null(handoff.Proposal.ValidFromUtc);
        Assert.Equal("9007199254740993", Assert.Single(handoff.Source.TargetAssignments).Version);
        Assert.Null(handoff.Source.Impact.HasSegregationOfDutiesConflict); Assert.True(handoff.Source.Impact.RoleHasCriticalPermissions);
        Assert.Equal(1, handoff.Source.OtherEffectiveRoleHolderCount); Assert.Equal(1, rig.Composer.Calls);
        Assert.Equal(AiFeatureV1.Write, Assert.Single(rig.Store.Reservations).Feature); Assert.Equal(3, Assert.Single(rig.Store.Entries.Values).Used);
        Assert.DoesNotContain(typeof(AiCriticalRoleRequestPreparationServiceV1).GetConstructors().SelectMany(x => x.GetParameters()), x => x.ParameterType == typeof(IIdentityAccessAssignmentService));
        Assert.DoesNotContain("SENTETIK other person", JsonSerializer.Serialize(handoff.Source), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ordinary_role_never_reaches_the_model_or_becomes_an_assignment_request()
    {
        var rig = new Rig(); rig.Reads.Critical = false;
        Assert.NotEqual(200, (await rig.Service.FromTextAsync(Request)).StatusCode); Assert.Equal(0, rig.Composer.Calls); Assert.Empty(rig.Store.Reservations);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("authority")]
    [InlineData("actor")]
    [InlineData("foreign-scope")]
    public async Task Late_native_proof_or_authority_changes_never_release_a_handoff(string change)
    {
        var rig = new Rig(); rig.Composer.AfterCall = () => {
            if (change == "version") rig.Reads.Version = "9007199254740994";
            if (change == "authority") rig.Authority.Allowed = false;
            if (change == "actor") rig.User.Actor = "OtherActor";
            if (change == "foreign-scope") rig.Reads.ScopeCompany = Guid.NewGuid();
        };
        var result = await rig.Service.FromTextAsync(Request); Assert.NotEqual(200, result.StatusCode); Assert.Null(result.Handoff);
    }

    [Theory]
    [InlineData("grant")]
    [InlineData("target")]
    [InlineData("duplicate")]
    [InlineData("relative-date")]
    public async Task Model_output_cannot_add_grants_change_targets_duplicate_fields_or_calculate_dates(string change)
    {
        var rig = new Rig(); rig.Composer.Text = change switch {
            "grant" => ModelJson[..^1] + ",\"grant\":true}",
            "target" => ModelJson[..^1] + ",\"userId\":\"" + Target + "\"}",
            "duplicate" => ModelJson[..^1] + ",\"reason\":\"Other reason\"}",
            _ => "{\"validFromUtc\":\"2026-11-29T00:00:00Z\",\"validUntilUtc\":null,\"reason\":\"SENTETIK\"}" };
        Assert.NotEqual(200, (await rig.Service.FromTextAsync(Request)).StatusCode);
    }

    [Theory]
    [InlineData("2026-11-29")]
    [InlineData("2026-11-29T12:00:00")]
    public async Task A_literal_without_an_explicit_timezone_cannot_invent_a_validity_instant(string literal)
    {
        var rig = new Rig();
        rig.Composer.Text = JsonSerializer.Serialize(new { validFromUtc = literal, validUntilUtc = (string?)null, reason = "SENTETIK" });
        var result = await rig.Service.FromTextAsync(Request with { Question = "SENTETIK " + literal });
        Assert.Equal(422, result.StatusCode);
        Assert.Null(result.Handoff);
    }

    [Fact]
    public async Task Human_preview_requires_the_same_actual_source_and_does_not_treat_empty_holders_as_safe_SoD()
    {
        var rig = new Rig(); var first = await rig.Service.FromTextAsync(Request); Assert.Equal(200, first.StatusCode);
        var preview = new AiCriticalRoleRequestPreviewV1(first.Handoff!.Proposal, first.Handoff.Source.SourceSha256);
        Assert.Equal(200, (await rig.Service.PreviewAsync(preview)).StatusCode);
        rig.Reads.EmptyHolders = true;
        Assert.NotEqual(200, (await rig.Service.PreviewAsync(preview)).StatusCode);
        var fresh = await rig.Service.FromTextAsync(Request); Assert.Equal(200, fresh.StatusCode);
        Assert.Equal(0, fresh.Handoff!.Source.OtherEffectiveRoleHolderCount); Assert.Null(fresh.Handoff.Source.Impact.HasSegregationOfDutiesConflict);
    }

    [Fact]
    public async Task Ordinary_mode_prepares_only_a_human_form_and_Critical_mode_stays_request_only()
    {
        var rig = new Rig(); rig.Reads.Critical = false;
        var service = new AiRoleAssignmentFormPreparationServiceV1(rig.Service);
        var result = await service.FromTextAsync(Request);
        Assert.Equal(200, result.StatusCode);
        Assert.False(result.Handoff!.Source.Impact.RoleHasCriticalPermissions);
        Assert.Null(result.Handoff.Source.Impact.HasSegregationOfDutiesConflict);
        Assert.Equal("9007199254740993", Assert.Single(result.Handoff.Source.TargetAssignments).Version);
        Assert.Equal(200, (await service.PreviewAsync(new(result.Handoff.Proposal, result.Handoff.Source.SourceSha256))).StatusCode);
        Assert.DoesNotContain(typeof(AiRoleAssignmentFormPreparationServiceV1).GetConstructors().SelectMany(x => x.GetParameters()), x => x.ParameterType == typeof(IIdentityAccessAssignmentService));
        rig.Reads.Critical = true;
        Assert.NotEqual(200, (await service.PreviewAsync(new(result.Handoff.Proposal, result.Handoff.Source.SourceSha256))).StatusCode);
        Assert.NotEqual(200, (await service.FromTextAsync(Request)).StatusCode);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("authority")]
    [InlineData("classification")]
    public async Task Ordinary_form_handoff_refuses_late_owner_or_grant_changes(string change)
    {
        var rig = new Rig(); rig.Reads.Critical = false;
        rig.Composer.AfterCall = () => { if (change == "version") rig.Reads.Version = "9007199254740994";
            if (change == "authority") rig.Authority.Allowed = false;
            if (change == "classification") rig.Reads.Critical = true; };
        Assert.NotEqual(200, (await new AiRoleAssignmentFormPreparationServiceV1(rig.Service).FromTextAsync(Request)).StatusCode);
    }

    [Fact]
    public async Task Prerequisite_projection_reuses_current_owner_preview_and_does_not_change_the_native_source_hash()
    {
        var rig = new Rig(); var prepared = await rig.Service.FromTextAsync(Request);
        var source = prepared.Handoff!.Source;
        var registry = new ShellCapabilityRegistry([]);
        var reader = new AiRolePreparationCapabilityImpactServiceV1(rig.Service, registry);
        var query = new AiCriticalRoleRequestPreviewV1(prepared.Handoff.Proposal, source.SourceSha256);
        var result = await reader.ReadAsync(query, true);
        Assert.Equal(200, result.StatusCode); Assert.Equal(source.SourceSha256, result.Projection!.RoleSourceSha256);
        Assert.Equal(registry.Revision, result.Projection.RegistryRevision); Assert.Empty(result.Projection.Candidates);
        Assert.Null(source.Impact.HasSegregationOfDutiesConflict);
        rig.Reads.Version = "9007199254740994";
        Assert.NotEqual(200, (await reader.ReadAsync(query, true)).StatusCode);
        rig.Authority.Allowed = false;
        Assert.NotEqual(200, (await reader.ReadAsync(query, true)).StatusCode);
    }

    [Fact]
    public void Canonical_declarations_produce_only_code_prerequisite_candidates_not_effective_grants()
    {
        GoymenERP.BuildingBlocks.Shell.IShellCapabilityProvider[] providers = [new CounterpartyShellCapabilityProvider()];
        var registry = new ShellCapabilityRegistry(providers,
            new ShellCapabilityAuthorityCatalog([ShellCapabilityRegistry.ComputeCandidateRevision(providers)]));
        var permission = registry.Registrations.SelectMany(x => x.Declaration.RequiredPermissions).First();
        var source = new AiCriticalRoleRequestSourceV1(Company, "SyntheticActor", new string('a', 64), [], 0,
            new(Company, Target, Role, [], [new(permission, ErpPermissions.IsCritical(permission))], [permission], [],
                ErpPermissions.IsCritical(permission), null, null));
        var result = AiRolePreparationCapabilityImpactServiceV1.Project(source, registry);
        Assert.NotEmpty(result.Candidates);
        foreach (var row in result.Candidates)
        {
            var actual = Assert.Single(registry.Registrations, x => x.Declaration.CapabilityId == row.CapabilityId).Declaration;
            Assert.Contains(permission, actual.RequiredPermissions);
            Assert.Equal(actual.RequiredPermissions.Order(StringComparer.Ordinal), row.RequiredPermissionCodes);
            Assert.Equal(actual.RequiredPermissions.Where(code => code != permission).Order(StringComparer.Ordinal), row.MissingAfterCodeUnion);
            Assert.Equal(actual.ImplementationAvailable, row.ImplementationAvailable);
            Assert.Equal(actual.ScopeRequirement.ToString(), row.ScopeRequirement);
        }
        Assert.Null(source.Impact.HasSegregationOfDutiesConflict); Assert.Null(source.Impact.ExpandsScope);
        var otherRevision = AiRolePreparationCapabilityImpactServiceV1.Project(source, new ShellCapabilityRegistry([]));
        Assert.NotEqual(result.ProjectionSha256, otherRevision.ProjectionSha256);
        Assert.Equal(source.SourceSha256, otherRevision.RoleSourceSha256);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Target_without_native_assignment_versions_is_unavailable_before_model_or_form_handoff(bool critical)
    {
        var rig = new Rig(); rig.Reads.Critical = critical; rig.Reads.NoAssignments = true;
        var answer = critical ? await rig.Service.FromTextAsync(Request)
            : await new AiRoleAssignmentFormPreparationServiceV1(rig.Service).FromTextAsync(Request);
        Assert.Equal(503, answer.StatusCode); Assert.Null(answer.Handoff);
        Assert.Equal(0, rig.Composer.Calls); Assert.Empty(rig.Store.Reservations);
    }

    private sealed class Rig
    {
        public Reads Reads { get; } = new(); public ActorContext User { get; } = new(); public Authority Authority { get; } = new(); public Composer Composer { get; } = new();
        public InMemoryAiGatewayStore Store { get; } = new(Company);
        public AiCriticalRoleRequestPreparationServiceV1 Service
        {
            get
            {
                Store.Policy = Store.Policy with { Routes = [new SettingsAiModelRouteV1(AiTaskKindV1.Draft, AiDataClassV1.Confidential, AiModelPlacementV1.OnPremises, InMemoryAiGatewayStore.LocalDeployment)] };
                var runtime = AiGatewayTests.ReadyOptions(); runtime.MaxQuestionLength = 2000; runtime.MaxArgumentBytes = 16384;
                var correlation = new CorrelationContext(); correlation.Set("SENTETIK-C3-ROLE", null, SourceChannels.AiAssisted, null, null);
                return new(Reads, new Impacts(Reads), AiGatewayTestDoubles.Gateway(runtime, Store, [Composer]), new Context(), User, Authority,
                    correlation, new Security(), Options.Create(runtime), TimeProvider.System);
            }
        }
    }
    private sealed class Reads : IIdentityAccessReadService
    {
        public bool Critical { get; set; } = true; public bool NoAssignments { get; set; } public bool EmptyHolders { get; set; } public string Version { get; set; } = "9007199254740993"; public Guid ScopeCompany { get; set; } = Company;
        public Task<IdentityAccessUserDetail?> GetUserAsync(Guid userId, CancellationToken token = default) => Task.FromResult<IdentityAccessUserDetail?>(new(Target, "SENTETIK target", true,
            NoAssignments ? [] : [new IdentityAccessAssignment(Assignment, Guid.Parse("55555555-5555-4555-8555-555555555555"), "SYN-OLD", "SENTETIK old", true, "Active", IdentityAccessValidity.Effective,
                Since, null, Since, null, [new("Company", ScopeCompany)]) { Version = Version }], [new(ErpPermissions.SalesDraftsRead, false, ["SYN-OLD"])]));
        public Task<IdentityAccessRoleDetail?> GetRoleAsync(Guid roleId, CancellationToken token = default) => Task.FromResult<IdentityAccessRoleDetail?>(new(Role, "SYN-REQUEST", "SENTETIK critical", false, true,
            Critical ? [new(IdentityPermissionManifestV1.AssignmentsRead, true)] : [new(ErpPermissions.SalesDraftsRead, false)], EmptyHolders ? [] :
            [new(Guid.Parse("66666666-6666-4666-8666-666666666666"), Guid.Parse("77777777-7777-4777-8777-777777777777"), "SENTETIK other person", true, "Active", IdentityAccessValidity.Effective, Since, null, null, [new("Company", ScopeCompany)])]));
        public Task<IReadOnlyList<IdentityAccessUserSummary>> GetUsersAsync(CancellationToken token = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<IdentityAccessRoleSummary>> GetRolesAsync(CancellationToken token = default) => throw new NotSupportedException();
    }
    private sealed class Impacts(Reads reads) : IIdentityAccessRequestImpactReadV1
    {
        public Task<IdentityAccessRequestImpactAnswerV1> ReadAsync(IdentityRoleRequestImpactQueryV1 query, CancellationToken token = default) => Task.FromResult(new IdentityAccessRequestImpactAnswerV1(IdentityAccessRequestImpactOutcomeV1.Available,
            new(Company, Target, Role, [new(ErpPermissions.SalesDraftsRead, false)], reads.Critical ? [new(IdentityPermissionManifestV1.AssignmentsRead, true)] : [new(ErpPermissions.SalesDraftsRead, false)],
                reads.Critical ? [IdentityPermissionManifestV1.AssignmentsRead] : [], reads.Critical ? [] : [ErpPermissions.SalesDraftsRead], reads.Critical, null, true)));
    }
    private sealed class ActorContext : ICurrentUser
    { public string Actor { get; set; } = "SyntheticActor"; public bool IsAuthenticated => true; public string UserId => Actor; public IReadOnlySet<Guid> AllowedCompanyIds => new HashSet<Guid>([Company]); public bool CanAccessCompany(Guid companyId) => companyId == Company; }
    private sealed class Context : ICompanyContext { public bool IsResolved => CompanyId != Guid.Empty; public Guid CompanyId { get; private set; } = Company; public void Set(Guid id) => CompanyId = id; }
    private sealed class Authority : IErpAuthorityRevalidationService
    { public bool Allowed { get; set; } = true; public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default) => Task.FromResult(Allowed && companyId == Company ? new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied); }
    private sealed class Composer : IAiAnswerComposerV1
    {
        public string Text { get; set; } = ModelJson; public int Calls { get; private set; } public Action? AfterCall { get; set; }
        public string ProviderKind => AiProviderKindsV1.Fake; public AiModelPlacementV1 Placement => AiModelPlacementV1.OnPremises;
        public Task<AiComposedTextV1> ComposeAsync(AiComposeRequestV1 request, CancellationToken token = default) { Calls++; AfterCall?.Invoke(); return Task.FromResult(new AiComposedTextV1(Text, [1], 3)); }
    }
    private sealed class Security : ISecurityEventWriterV1
    { public Task<SecurityEventWriteResultV1> WriteAsync(SecurityEventV1 securityEvent, CancellationToken token = default) => Task.FromResult(SecurityEventWriteResultV1.Written(SecurityEventWriteFailureModesV1.Resolve(securityEvent.EventType, securityEvent.Phase))); }
}
