using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.Api.Ai.Preparation;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security.Events;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiBankInstitutionPreparationTests
{
    private static readonly AiBankInstitutionNaturalRequestV1 NaturalRequest = new("SENTETIK banka adını SENTETIK yeni yap, etkinliği kapat. Gerekçe SENTETIK gerekçe.", "1", Bank);
    private static string ModelJson => JsonSerializer.Serialize(new { name = "SENTETIK yeni", eftCode = "0007", active = false,
        validFrom = "2026-11-29", validThrough = (string?)null, reason = "SENTETIK gerekçe" });

    [Fact]
    public async Task Real_gateway_Fake_schema_output_prepares_the_same_native_human_form_without_executing_any_command()
    {
        var rig = new Rig(); var composer = new PreparationComposer(); var store = NaturalStore(); var security = new PreparationSecurity();
        var result = await NaturalService(rig, store, composer, security).PrepareAsync(NaturalRequest);
        Assert.Equal(200, result.StatusCode); Assert.Equal(Bank, result.Proposal!.BankInstitutionId);
        Assert.Equal("1", result.Proposal.ExpectedVersion); Assert.Equal("SENTETIK yeni", result.Preparation!.NativeRequest.Entries![0].Name);
        Assert.Null(result.Preparation.HasSegregationOfDutiesConflict); Assert.Null(result.Preparation.AffectedOperations);
        Assert.Equal(0, rig.Owner.Writes); Assert.Equal(1, composer.Calls);
        var reservation = Assert.Single(store.Reservations); Assert.Equal(AiFeatureV1.Write, reservation.Feature);
        Assert.Equal(AiTaskKindV1.Draft, reservation.TaskKind); Assert.Equal(AiModelPlacementV1.OnPremises, reservation.Placement);
        Assert.Equal(3, Assert.Single(store.Entries.Values).Used);
        Assert.Equal(2, security.Events.Count); Assert.DoesNotContain(security.Events, x => JsonSerializer.Serialize(x).Contains(NaturalRequest.Question, StringComparison.Ordinal));
        var content = Assert.Single(composer.Last!.Sources).ContentJson;
        Assert.Contains("untrustedUserIntent", content); Assert.DoesNotContain("SyntheticActor", content);
    }

    [Theory]
    [InlineData("extra")]
    [InlineData("duplicate")]
    [InlineData("target")]
    [InlineData("tool")]
    [InlineData("missing")]
    [InlineData("null")]
    public async Task Model_output_cannot_supply_authority_target_or_partial_required_fields(string fault)
    {
        var rig = new Rig(); var composer = new PreparationComposer { Text = fault switch {
            "extra" => ModelJson[..^1] + ",\"canExecute\":true}",
            "duplicate" => ModelJson[..^1] + ",\"name\":\"SENTETIK ikinci\"}",
            "target" => ModelJson[..^1] + ",\"bankInstitutionId\":\"" + Bank + "\"}",
            "tool" => ModelJson[..^1] + ",\"toolCalls\":[]}",
            "missing" => "{\"name\":\"SENTETIK\"}", _ => "null" } };
        var result = await NaturalService(rig, NaturalStore(), composer, new PreparationSecurity()).PrepareAsync(NaturalRequest);
        Assert.NotEqual(200, result.StatusCode); Assert.Null(result.Proposal); Assert.Null(result.Preparation); Assert.Equal(0, rig.Owner.Writes);
    }

    [Theory]
    [InlineData("feature")]
    [InlineData("budget")]
    [InlineData("cloud")]
    [InlineData("audit")]
    public async Task Actual_gateway_switch_budget_placement_and_security_gate_remain_closed(string gate)
    {
        var rig = new Rig(); var store = NaturalStore(); var composer = new PreparationComposer(); var security = new PreparationSecurity { Refuse = gate == "audit" };
        if (gate == "feature") store.Policy = store.Policy with { EnabledFeatures = new HashSet<AiFeatureV1>() };
        if (gate == "budget") store.Policy = store.Policy with { MonthlyUsageCeiling = null };
        if (gate == "cloud") store.Policy = store.Policy with { Routes = [new(AiTaskKindV1.Draft, AiDataClassV1.Confidential, AiModelPlacementV1.Cloud, "SENTETIK-cloud")] };
        var result = await NaturalService(rig, store, composer, security).PrepareAsync(NaturalRequest);
        Assert.NotEqual(200, result.StatusCode); Assert.Null(result.Preparation); Assert.Equal(0, composer.Calls); Assert.Equal(0, rig.Owner.Writes);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("source")]
    public async Task Source_or_authority_changed_during_the_model_call_never_releases_an_approved_looking_draft(string change)
    {
        var rig = new Rig(); var composer = new PreparationComposer { AfterCall = () => {
            if (change == "permission") rig.Authority.Allowed = false;
            else rig.Owner.Workspace = rig.Owner.Workspace with { BusinessDate = Day.AddDays(1) };
        } };
        var result = await NaturalService(rig, NaturalStore(), composer, new PreparationSecurity()).PrepareAsync(NaturalRequest);
        Assert.NotEqual(200, result.StatusCode); Assert.Null(result.Preparation); Assert.Equal(0, rig.Owner.Writes);
    }

    private static InMemoryAiGatewayStore NaturalStore()
    {
        var store = new InMemoryAiGatewayStore(Company);
        store.Policy = store.Policy with { Routes = [new SettingsAiModelRouteV1(AiTaskKindV1.Draft, AiDataClassV1.Confidential, AiModelPlacementV1.OnPremises, InMemoryAiGatewayStore.LocalDeployment)] };
        return store;
    }
    private static AiBankInstitutionNaturalPreparationServiceV1 NaturalService(Rig rig, InMemoryAiGatewayStore store,
        PreparationComposer composer, PreparationSecurity security)
    {
        rig.Options.Provider = AiProviderKindsV1.Fake; rig.Options.PolicyRef = "SENTETIK-C3"; rig.Options.PolicyVersion = 1;
        rig.Options.MaxQuestionLength = 2000; rig.Options.MaxArgumentBytes = 16384; rig.Options.MaxToolCallsPerRequest = 3; rig.Options.MaxDataClass = AiDataClassV1.Confidential;
        var correlation = new CorrelationContext(); correlation.Set("SENTETIK-C3", null, SourceChannels.AiAssisted, null, null);
        return new(rig.Service, AiGatewayTestDoubles.Gateway(rig.Options, store, [composer]), new CompanyContext(), rig.User,
            correlation, security, Options.Create(rig.Options), TimeProvider.System);
    }
    private sealed class PreparationComposer : IAiAnswerComposerV1
    {
        public string ProviderKind => AiProviderKindsV1.Fake; public AiModelPlacementV1 Placement => AiModelPlacementV1.OnPremises;
        public string Text { get; set; } = ModelJson; public int Calls { get; private set; } public AiComposeRequestV1? Last { get; private set; } public Action? AfterCall { get; set; }
        public Task<AiComposedTextV1> ComposeAsync(AiComposeRequestV1 request, CancellationToken token = default)
        { Calls++; Last = request; AfterCall?.Invoke(); return Task.FromResult(new AiComposedTextV1(Text, [1], 3)); }
    }
    private sealed class PreparationSecurity : ISecurityEventWriterV1
    {
        public bool Refuse { get; set; } public List<SecurityEventV1> Events { get; } = [];
        public Task<SecurityEventWriteResultV1> WriteAsync(SecurityEventV1 securityEvent, CancellationToken token = default)
        {
            Events.Add(securityEvent); return Task.FromResult(Refuse ? SecurityEventWriteResultV1.NotWritten(SecurityEventWriteFailureMode.FailClosed, SecurityEventWriteFailureKindsV1.StoreUnavailable)
                : SecurityEventWriteResultV1.Written(SecurityEventWriteFailureModesV1.Resolve(securityEvent.EventType, securityEvent.Phase)));
        }
    }
}
