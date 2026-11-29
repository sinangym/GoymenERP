using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.Api.Ai.Commands;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.BuildingBlocks.Multitenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Fact]
    public async Task B4_runtime_registration_without_Sales_keeps_existing_platform_tools_resolvable_and_the_margin_tool_closed()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:Enabled"] = "false" }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment("Development"));
        services.AddScoped<IErpAuthorityRevalidationService>(_ => new FakeAuthority());
        services.AddAiRuntime(configuration);
        using var provider = services.BuildServiceProvider(); using var scope = provider.CreateScope();
        var registered = scope.ServiceProvider.GetServices<IAiOwnerToolV1>().ToArray();
        var tool = Assert.IsType<SalesLineMarginExplanationAiToolV1>(Assert.Single(registered,
            x => x.Descriptor.ToolId == SalesLineMarginExplanationAiToolV1.ToolId));
        Assert.Empty(scope.ServiceProvider.GetRequiredService<AiToolCatalog>().Descriptors);
        var input = new AiSalesLineMarginExplanationToolTests.Fixture();
        var answer = await tool.ReadAsync(new(input.Arguments), input.Context);
        Assert.Equal(AiToolOutcomeV1.Unavailable, answer.Outcome); Assert.Null(answer.ContentJson); Assert.Null(answer.Source);
        var workTools = registered.OfType<WorkAiCommandToolV1>().ToArray();
        Assert.Equal(3, workTools.Length);
        foreach (var workTool in workTools)
        {
            var preview = await workTool.PreviewAsync(new("{}"), input.Context);
            Assert.Equal(AiToolOutcomeV1.Unavailable, preview.Outcome);
            Assert.Null(preview.Preview);
        }
        Assert.Empty(scope.ServiceProvider.GetRequiredService<AiCommandToolCatalog>().Descriptors);
    }

    [Fact]
    public async Task Runtime_resolves_a_native_Work_owner_registered_after_AI_without_activating_commands()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:Enabled"] = "false", ["Ai:Commands:PreviewLifetime"] = "00:15:00",
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment("Development"));
        services.AddScoped<IErpAuthorityRevalidationService>(_ => new FakeAuthority());
        services.AddAiRuntime(configuration);
        var input = new AiSalesLineMarginExplanationToolTests.Fixture();
        var owner = new LateRegisteredWorkSource(input.Context);
        services.AddSingleton<IWorkAiCommandSourceV1>(owner);
        services.AddSingleton<ICompanyContext>(input.Company);
        services.AddSingleton<ICurrentUser>(input.User);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var tool = Assert.Single(scope.ServiceProvider.GetServices<IAiOwnerToolV1>().OfType<WorkCompletePersonalTaskAiToolV1>());
        var preview = await tool.PreviewAsync(new(JsonSerializer.Serialize(new { taskId = owner.TaskId, expectedVersion = "7" })), input.Context);
        Assert.Equal(AiToolOutcomeV1.Succeeded, preview.Outcome);
        Assert.Equal(("work.personal-task", owner.TaskId, "7"),
            (preview.Preview!.TargetKind, preview.Preview.TargetId, preview.Preview.TargetVersion));
        Assert.Equal(1, owner.ReadCalls);
        Assert.Empty(scope.ServiceProvider.GetRequiredService<AiToolCatalog>().Descriptors);
        Assert.Empty(scope.ServiceProvider.GetRequiredService<AiCommandToolCatalog>().Descriptors);
    }

    // Synthetic read-only target fixture. Execution/result methods deliberately cannot produce receipts.
    private sealed class LateRegisteredWorkSource(AiServerContextV1 context) : IWorkAiCommandSourceV1
    {
        internal Guid TaskId { get; } = Guid.NewGuid();
        internal int ReadCalls;
        public Task<WorkAiCommandTargetV1> ReadCommandTargetAsync(WorkAiCommandInputV1 input, CancellationToken token = default)
        {
            var complete = Assert.IsType<WorkAiCompleteTaskV1>(input);
            Assert.Equal((TaskId, "7"), (complete.TaskId, complete.ExpectedVersion));
            ReadCalls++;
            return Task.FromResult(new WorkAiCommandTargetV1(context.CompanyId, Guid.Parse(context.ActorId), "work.personal-task", TaskId, "7"));
        }
        public Task<WorkAiCommandReceiptV1> ExecuteCommandAsync(WorkAiCommandInputV1 input, WorkCommandMetadataV1 metadata, CancellationToken token = default)
            => throw new NotSupportedException();
        public Task<WorkAiCommandReceiptV1?> FindCommandResultAsync(WorkAiCommandInputV1 input, WorkCommandMetadataV1 metadata, CancellationToken token = default)
            => throw new NotSupportedException();
    }

    [Fact]
    public async Task B4_margin_trace_uses_one_existing_owner_read_and_the_same_local_grounded_gateway()
    {
        var rig = new MarginRig();
        var result = await rig.Service().AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer);
        Assert.Equal("Marj 20.00 ve oran 20.00 [1]", answer.Text);
        Assert.Equal(InMemoryAiGatewayStore.LocalDeployment, answer.ModelDeployment);
        var receipt = Assert.Single(rig.Common.ReceiptStore.Receipts);
        Assert.Equal(receipt.AnswerId, answer.AnswerId);
        Assert.Equal("Panel", receipt.Feature);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((SalesLineMarginExplanationAiToolV1.ToolId, rig.Owner.Draft), (citation.ToolId, citation.TargetId));
        Assert.Equal(1, rig.Owner.Owner.Calls);
        Assert.Equal(1, rig.Common.Provider.Calls);
        Assert.Equal(AiTaskKindV1.Answer, Assert.Single(rig.Composer.Requests).TaskKind);
        var source = Assert.Single(rig.Composer.Requests[0].Sources);
        Assert.Contains("20.00", source.ContentJson);
        Assert.DoesNotContain("SENTETIK-PRIVATE", source.ContentJson);
        Assert.Equal(AiSourceVersionV1.Of([source.ContentJson]), citation.SourceVersion);
        rig.Common.AssertEveryEventIsValid();
    }

    [Fact]
    public async Task B4_margin_text_with_a_model_invented_number_is_not_released_as_a_supported_answer()
    {
        var rig = new MarginRig(); rig.Composer.Text = "Marj 99999999.123 [1]";
        var result = await rig.Service().AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        Assert.Equal(AiAskOutcomesV1.CannotAnswer, result.Response!.Outcome);
        Assert.Null(result.Response.Answer);
        Assert.Empty(rig.Common.ReceiptStore.Receipts);
        Assert.Single(result.Response.ToolResults);
        Assert.Equal(1, rig.Owner.Owner.Calls);
    }

    [Fact]
    public async Task B4_unknown_measure_is_invalid_before_the_existing_owner_read()
    {
        var rig = new MarginRig();
        var request = rig.Request();
        using var arguments = JsonDocument.Parse(rig.Owner.Arguments.Insert(1, "\"measure\":\"profit-forecast\","));
        var result = await rig.Service().AskAsync(request with { Arguments = arguments.RootElement.Clone() });
        Assert.Equal(AiAskStatusV1.Invalid, result.Status);
        Assert.Equal(0, rig.Owner.Owner.Calls);
        Assert.Empty(rig.Composer.Requests);
    }

    [Fact]
    public async Task B4_registration_without_a_valid_pin_is_refused_without_an_owner_read_or_model_composition()
    {
        var rig = new MarginRig(); rig.Options.AllowedTools[0].DescriptionSha256 = null;
        var result = await rig.Service().AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status);
        Assert.Equal(0, rig.Owner.Owner.Calls);
        Assert.Empty(rig.Composer.Requests);
        Assert.Empty(rig.Common.GatewayStore.Reservations);
    }

    [Fact]
    public async Task B4_price_disclosure_revoked_during_composition_suppresses_the_trace_and_text_at_response_release()
    {
        var rig = new MarginRig();
        rig.Composer.After = () => rig.Authority.Revoke(SalesPermissionManifestV1.OrdersPriceRead);
        var result = await rig.Service().AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status);
        Assert.Null(result.Response);
        Assert.Equal(1, rig.Owner.Owner.Calls);
        Assert.Single(rig.Composer.Requests);
    }

    private sealed class MarginRig
    {
        public Harness Common { get; } = new();
        public AiSalesLineMarginExplanationToolTests.Fixture Owner { get; } = new();
        public FakeAuthority Authority { get; } = new(ErpPermissions.AiPanelUse, SalesPermissionManifestV1.DraftsRead,
            SalesPermissionManifestV1.OrdersPriceRead, SalesPermissionManifestV1.OrdersMarginRead);
        public MarginComposer Composer { get; } = new();
        public AiRuntimeOptions Options { get; } = Harness.ReadyOptions();
        private readonly SalesLineMarginExplanationAiToolV1 tool;
        public MarginRig()
        {
            tool = new(Owner.Service, Common.CompanyScope, new TestUser(Actor, Company), Authority, TimeProvider.System);
            Options.MaxDataClass = AiDataClassV1.Confidential;
            // Synthetic reviewed card only, like the existing ask harness. No shipped allowlist/pin or flag is changed.
            Options.AllowedTools = [new() { ToolId = SalesLineMarginExplanationAiToolV1.ToolId, Version = "1",
                DescriptionSha256 = AiToolDescriptionPinV1.Compute(tool.Descriptor) }];
        }
        public AiAskRequestV1 Request()
        {
            using var arguments = JsonDocument.Parse(Owner.Arguments);
            return new("Bu satırın marjını hesap iziyle açıkla", SalesLineMarginExplanationAiToolV1.ToolId, "1", arguments.RootElement.Clone());
        }
        public AiAskService Service() => new(Microsoft.Extensions.Options.Options.Create(Options), new TestHostEnvironment("Development"),
            Common.Provider, new AiToolCatalog([tool], Microsoft.Extensions.Options.Options.Create(Options)),
            new TestUser(Actor, Company), Common.CompanyScope, Authority, new FixedSessionResolver(), Common.Correlation,
            Common.Writer, TimeProvider.System, AiGatewayTestDoubles.Gateway(Options, Common.GatewayStore, [Composer]), Common.ReceiptWriter);
    }

    /// <summary>Only an injected untrusted-composition fixture; no new production model/provider.</summary>
    private sealed class MarginComposer : IAiAnswerComposerV1
    {
        public string ProviderKind => AiProviderKindsV1.Fake;
        public AiModelPlacementV1 Placement => AiModelPlacementV1.OnPremises;
        public string Text { get; set; } = "Marj 20.00 ve oran 20.00 [1]";
        public List<AiComposeRequestV1> Requests { get; } = [];
        public Action? After { get; set; }
        public Task<AiComposedTextV1> ComposeAsync(AiComposeRequestV1 request, CancellationToken cancellationToken = default)
        { Requests.Add(request); After?.Invoke(); return Task.FromResult(new AiComposedTextV1(Text, [1], 1)); }
    }
}
