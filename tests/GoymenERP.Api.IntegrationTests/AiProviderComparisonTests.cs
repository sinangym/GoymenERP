using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Evaluation;
using GoymenERP.Api.Ai.External;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security.SecretStore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AI-D80: each comparison candidate is pinned to one provider entry (no fallback to the other), is an External
/// candidate for <see cref="AiEvalRunner.CompareAsync"/>, and the run is refused in Production. Recording transport only.
/// </summary>
public sealed class AiProviderComparisonTests
{
    private static readonly Guid Company = Guid.Parse("aaaaaaaa-0000-4000-8000-0000000000d8");

    [Fact]
    public async Task Each_candidate_plans_only_on_its_own_provider_entry_and_never_falls_back()
    {
        var transport = new RecordingTransport();
        var factory = Factory(transport, Environments.Development);

        var openAi = factory.Create("sentetik-openai");
        var anthropic = factory.Create("sentetik-anthropic");
        await Assert.ThrowsAsync<AiExternalProviderException>(() => openAi.Planner.PlanAsync(Request()));
        await Assert.ThrowsAsync<AiExternalProviderException>(() => anthropic.Planner.PlanAsync(Request()));

        Assert.Equal(AiEvalCandidateKindV1.External, openAi.Kind);
        Assert.Equal("sentetik-openai", openAi.Name);
        Assert.Equal(AiEvalCandidateKindV1.External, anthropic.Kind);
        Assert.Equal("sentetik-anthropic", anthropic.Name);
        Assert.Equal(2, transport.Requests.Count);
        Assert.Equal("sentetik-model-openai", Model(transport.Requests[0]));
        Assert.Equal("sentetik-model-anthropic", Model(transport.Requests[1]));
    }

    [Fact]
    public void The_comparison_is_refused_in_production_and_for_an_unknown_entry()
    {
        Assert.Throws<InvalidOperationException>(() => Factory(new RecordingTransport(), Environments.Production).Create("sentetik-openai"));
        Assert.Throws<ArgumentException>(() => Factory(new RecordingTransport(), Environments.Development).Create(" "));
        Assert.Throws<ArgumentException>(() => Factory(new RecordingTransport(), Environments.Development).Create("olmayan-girdi"));
    }

    private static string Model(AiExternalHttpRequestV1 request)
    {
        using var body = JsonDocument.Parse(request.JsonBody);
        return body.RootElement.GetProperty("model").GetString()!;
    }

    private static AiModelRequestV1 Request() =>
        new("SENTETIK aktif kalemleri listele", [new AiModelToolV1("test.item-summary.v1", "1", AiDataClassV1.Internal, ["itemId"])], null);

    private static AiProviderComparisonCandidateFactoryV1 Factory(RecordingTransport transport, string environment)
    {
        var store = new InMemoryAiGatewayStore(Company);
        return new AiProviderComparisonCandidateFactoryV1(
            Options.Create(new AiRuntimeOptions { Enabled = true, Provider = AiProviderKindsV1.External }),
            new TestHostEnvironment(environment),
            new StaticMonitor(new AiExternalOptions
            {
                ActiveProvider = "sentetik-openai",
                FallbackProvider = "sentetik-anthropic",
                Providers = [Entry("sentetik-openai", AiExternalProtocolsV1.OpenAiChatCompletions), Entry("sentetik-anthropic", AiExternalProtocolsV1.AnthropicMessages)],
            }),
            [new OpenAiChatCompletionsProtocolAdapter(), new AnthropicMessagesProtocolAdapter()],
            new AiExternalEgressGateV1(transport),
            new Secrets(),
            new Policy(),
            new Dictionary(),
            new UnavailableAiImagePersonalDataInspector(),
            store,
            store);
    }

    private static AiExternalProviderOptions Entry(string name, string protocol) => new()
    {
        Name = name,
        Protocol = protocol,
        Endpoint = "https://ai.example.invalid/v1",
        Model = name.Replace("sentetik-", "sentetik-model-", StringComparison.Ordinal),
        ApiKeySecretName = "SENTETIK_AI_PROVIDER_KEY",
        ProtocolVersion = "SENTETIK-VERSION",
        MaxOutputTokens = 64,
        TimeoutSeconds = 5,
        MaxResponseBytes = 4096,
        PolicyRef = "SENTETIK-PROVIDER-POLICY",
        NoRetentionAttestationRef = "SENTETIK-NO-RETENTION",
        NoTrainingAttestationRef = "SENTETIK-NO-TRAINING",
        KvkkTransferAssessmentRef = "SENTETIK-KVKK",
    };

    private sealed class RecordingTransport : IAiExternalTransportV1
    {
        public bool EgressAvailable => true;
        public List<AiExternalHttpRequestV1> Requests { get; } = [];

        public Task<AiExternalHttpResponseV1> SendAsync(AiExternalHttpRequestV1 request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new AiExternalHttpResponseV1(500, "{}"));
        }
    }

    private sealed class Secrets : IErpSecretReaderV1
    {
        public ErpSecretV1? TryRead(string secretName) => new(secretName, "SENTETIK-KEY-" + Guid.NewGuid().ToString("N"));
    }

    private sealed class Policy : IAiExternalEgressPolicySourceV1
    {
        public AiExternalEgressPolicyV1 Current() => new(true, [], false, "SENTETIK-POLICY");
    }

    private sealed class Dictionary : IAiPersonalDataDictionarySourceV1
    {
        public Task<AiPersonalDataDictionaryV1?> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<AiPersonalDataDictionaryV1?>(AiPersonalDataDictionaryV1.Empty);
    }

    private sealed class StaticMonitor(AiExternalOptions value) : IOptionsMonitor<AiExternalOptions>
    {
        public AiExternalOptions CurrentValue => value;
        public AiExternalOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<AiExternalOptions, string?> listener) => null;
    }

    private sealed class TestHostEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "GoymenERP.Api.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
