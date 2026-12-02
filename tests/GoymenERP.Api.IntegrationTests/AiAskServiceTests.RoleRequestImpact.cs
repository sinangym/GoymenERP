using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Fact]
    public async Task C3_runtime_without_Identity_keeps_the_registered_tool_unavailable_and_catalog_closed()
    {
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(configuration);
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new TestHostEnvironment("Development"));
        services.AddScoped<IErpAuthorityRevalidationService>(_ => new FakeAuthority());
        services.AddAiRuntime(configuration);
        using var provider = services.BuildServiceProvider(); using var scope = provider.CreateScope();
        var registered = scope.ServiceProvider.GetServices<IAiOwnerToolV1>();
        var tool = Assert.IsType<IdentityRoleRequestImpactAiToolV1>(Assert.Single(registered,
            candidate => candidate.Descriptor.ToolId == IdentityRoleRequestImpactAiToolV1.ToolId));
        Assert.Empty(scope.ServiceProvider.GetRequiredService<AiToolCatalog>().Descriptors);
        var input = new AiIdentityRoleRequestImpactToolTests.Fixture();
        var result = await tool.ReadAsync(new(input.Arguments), input.Context);
        Assert.Equal(AiToolOutcomeV1.Unavailable, result.Outcome); Assert.Null(result.ContentJson); Assert.Null(result.Source);
    }

    [Fact]
    public async Task C3_native_role_request_code_impact_is_grounded_and_receipted_without_assigning_a_role()
    {
        var f = new RoleImpactRig(); var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer);
        Assert.Equal(f.Composer.Text, answer.Text); Assert.Equal(1, f.Owner.Calls);
        Assert.Equal(new IdentityRoleRequestImpactQueryV1(Target, f.Role), f.Owner.Query);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((IdentityRoleRequestImpactAiToolV1.TargetKind, Target), (citation.TargetKind, citation.TargetId));
        var grounding = Assert.Single(Assert.Single(f.Composer.Requests).Sources);
        Assert.Equal(AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(f.Owner.Answer.Impact, AiIdentityRoleRequestImpactToolTests.Json)), grounding.ContentJson);
        using var content = JsonDocument.Parse(grounding.ContentJson);
        Assert.Equal(JsonValueKind.Null, content.RootElement.GetProperty("hasSegregationOfDutiesConflict").ValueKind);
        Assert.Equal(JsonValueKind.Null, content.RootElement.GetProperty("expandsScope").ValueKind);
        Assert.Equal(Assert.Single(f.Common.ReceiptStore.Receipts).AnswerId, answer.AnswerId);
        Assert.Equal(Actor.ToString("D"), Assert.Single(f.Common.ReceiptStore.Identities).ActorId);
        f.Common.AssertEveryEventIsValid();
    }

    [Theory]
    [InlineData(IdentityAccessRequestImpactOutcomeV1.NotFound)]
    [InlineData(IdentityAccessRequestImpactOutcomeV1.Unavailable)]
    public async Task C3_native_missing_or_unavailable_owner_never_produces_a_safe_empty_answer(IdentityAccessRequestImpactOutcomeV1 outcome)
    {
        var f = new RoleImpactRig(); f.Owner.Answer = new(outcome);
        var result = await f.Service().AskAsync(f.Request());
        if (outcome == IdentityAccessRequestImpactOutcomeV1.NotFound)
        {
            // Preserve the existing Ask no-source contract: NotFound is CannotAnswer, not an invented safe impact.
            Assert.Equal(AiAskStatusV1.Answered, result.Status);
            Assert.Equal(AiAskOutcomesV1.CannotAnswer, result.Response!.Outcome);
            Assert.Null(result.Response.Answer);
            Assert.Equal(AiToolResultOutcomesV1.NotFound, Assert.Single(result.Response.ToolResults).Outcome);
        }
        else
        {
            Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response);
        }
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task C3_native_permission_revocation_after_composition_hides_the_impact_and_creates_no_receipt()
    {
        var f = new RoleImpactRig(); f.Composer.After = () => f.Authority.Revoke(IdentityPermissionManifestV1.AssignmentsRead);
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status); Assert.Null(result.Response);
        Assert.Empty(f.Common.ReceiptStore.Receipts); Assert.Single(f.Composer.Requests);
    }

    [Fact]
    public async Task C3_current_company_and_actual_target_role_binding_are_required_before_grounding()
    {
        var f = new RoleImpactRig(); f.Owner.Answer = f.Owner.Answer with { Impact = f.Owner.Answer.Impact! with { RoleId = Guid.NewGuid() } };
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task C3_receipt_is_mandatory_after_the_native_impact_read()
    {
        var f = new RoleImpactRig(); var result = await f.Service(receipts: false).AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Unavailable, result.Status); Assert.Null(result.Response);
        Assert.Empty(f.Common.ReceiptStore.Receipts); Assert.Single(f.Composer.Requests);
    }

    [Fact]
    public async Task C3_model_invented_numbers_are_not_supported_by_permission_codes()
    {
        var f = new RoleImpactRig(); f.Composer.Text = "İzin farkı 987654321.123 [1]";
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        Assert.Equal(AiAskOutcomesV1.CannotAnswer, result.Response!.Outcome);
        Assert.Null(result.Response.Answer); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task C3_missing_reviewed_pin_does_not_call_the_owner_or_model()
    {
        var f = new RoleImpactRig(); f.Options.AllowedTools[0].DescriptionSha256 = null;
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status); Assert.Equal(0, f.Owner.Calls);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.GatewayStore.Reservations);
    }

    private sealed class RoleImpactRig
    {
        public Guid Role { get; } = Guid.NewGuid();
        public Harness Common { get; } = new();
        public AiIdentityRoleRequestImpactToolTests.ImpactOwner Owner { get; } = new();
        public FakeAuthority Authority { get; } = new(ErpPermissions.AiPanelUse, IdentityPermissionManifestV1.AssignmentsRead);
        public MarginComposer Composer { get; } = new() { Text = "Talep edilen izin kodu identity.assignments.read [1]" };
        public AiRuntimeOptions Options { get; } = Harness.ReadyOptions();
        private readonly IdentityRoleRequestImpactAiToolV1 tool;
        public RoleImpactRig()
        {
            Owner.Answer = new(IdentityAccessRequestImpactOutcomeV1.Available, AiIdentityRoleRequestImpactToolTests.Impact(Company, Target, Role));
            tool = new(Owner, Common.CompanyScope, new TestUser(Actor, Company), Authority, TimeProvider.System);
            Options.MaxDataClass = AiDataClassV1.Confidential;
            // Synthetic reviewed description pin only; no shipped catalog, allowlist or activation changes.
            Options.AllowedTools = [new() { ToolId = IdentityRoleRequestImpactAiToolV1.ToolId, Version = "1",
                DescriptionSha256 = AiToolDescriptionPinV1.Compute(tool.Descriptor) }];
        }
        public AiAskRequestV1 Request()
        {
            using var arguments = JsonDocument.Parse(JsonSerializer.Serialize(new { targetUserId = Target, roleId = Role }));
            return new("Seçtiğim rol talebinin kayıtlı izin kodu farkı nedir?", IdentityRoleRequestImpactAiToolV1.ToolId, "1", arguments.RootElement.Clone());
        }
        public AiAskService Service(bool receipts = true) => new(Microsoft.Extensions.Options.Options.Create(Options),
            new TestHostEnvironment("Development"), Common.Provider,
            new AiToolCatalog([tool], Microsoft.Extensions.Options.Options.Create(Options)),
            new TestUser(Actor, Company), Common.CompanyScope, Authority, new FixedSessionResolver(), Common.Correlation,
            Common.Writer, TimeProvider.System, AiGatewayTestDoubles.Gateway(Options, Common.GatewayStore, [Composer]),
            receipts ? Common.ReceiptWriter : null);
    }
}
