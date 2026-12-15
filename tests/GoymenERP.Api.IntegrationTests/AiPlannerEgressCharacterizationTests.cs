using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.External;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security.SecretStore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AI Lab plan AI-T1 (AI-D62/AI-D63/AI-D64): characterization of what the external planner sends, pinned with
/// <see cref="AiEgressPayloadAssert"/>. Only a recording test transport is used: no network, no real key, no provider
/// selected by default. These tests describe today's behaviour and are expected to pass as written; they change no
/// production code. SENTETIK values only.
/// </summary>
public sealed class AiPlannerEgressCharacterizationTests
{
    private const string SecretName = "SENTETIK_AI_PROVIDER_KEY";
    private const string ProviderName = "sentetik-provider";
    private const string ToolId = "test.item-summary.v1";
    private const string ToolVersion = "1";
    private const string CleanQuestion = "SENTETIK aktif kalemleri listele";
    private const string DescriptionCanary = "SENTETIK-KANARYA-ACIKLAMA-7Q";
    private static readonly string ApiKey = "SENTETIK-KEY-" + Guid.NewGuid().ToString("N");

    [Fact]
    public void Payload_assert_finds_a_canary_inside_escaped_json_and_reports_only_the_kind()
    {
        const string canary = "SENTETIK-KANARYA-ÇİĞ";
        var inner = JsonSerializer.Serialize(new { question = canary });
        var outer = JsonSerializer.Serialize(new { messages = new[] { new { content = inner } } });
        Assert.DoesNotContain(canary, outer, StringComparison.Ordinal);

        Assert.Equal("canary", AiEgressPayloadAssert.FirstFinding(outer, [canary]));
        var failure = Assert.ThrowsAny<Exception>(() => AiEgressPayloadAssert.Clean(outer, "sentetik body", canary));
        Assert.DoesNotContain(canary, failure.Message, StringComparison.Ordinal);
        Assert.Contains("canary", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\"q\":\"fiyati 1.250,00 TL olan kalemler\"}")]
    [InlineData("{\"q\":\"sentetik@example.invalid kimdir\"}")]
    [InlineData("{\"q\":\"Kerem Bey siparisi\"}")]
    public void Payload_assert_reports_a_sensitive_value_by_kind_without_echoing_it(string body)
    {
        var finding = AiEgressPayloadAssert.FirstFinding(body, []);

        Assert.NotNull(finding);
        var failure = Assert.ThrowsAny<Exception>(() => AiEgressPayloadAssert.Clean(body, "sentetik body"));
        Assert.DoesNotContain("1.250", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("example.invalid", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Kerem", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Payload_assert_passes_a_clean_body()
    {
        var body = JsonSerializer.Serialize(new { question = CleanQuestion, tools = new[] { new { toolId = ToolId } } });

        Assert.Null(AiEgressPayloadAssert.FirstFinding(body, [DescriptionCanary]));
    }

    [Theory]
    [InlineData(AiExternalProtocolsV1.OpenAiChatCompletions)]
    [InlineData(AiExternalProtocolsV1.AnthropicMessages)]
    public async Task The_planner_body_holds_only_the_instruction_question_and_tool_identities(string protocol)
    {
        var harness = new Harness(protocol);
        harness.Transport.Respond(200, protocol == AiExternalProtocolsV1.OpenAiChatCompletions ? OpenAiBody(PlanJson()) : AnthropicBody(PlanJson()));

        await harness.Provider().PlanAsync(Request());

        var sent = Assert.Single(harness.Transport.Requests);
        AiEgressPayloadAssert.Clean(harness.Transport.Requests, DescriptionCanary, ApiKey);
        using var body = JsonDocument.Parse(sent.JsonBody);
        var messages = body.RootElement.GetProperty("messages");
        var userContent = protocol == AiExternalProtocolsV1.OpenAiChatCompletions
            ? messages[1].GetProperty("content").GetString()!
            : messages[0].GetProperty("content").GetString()!;
        using var user = JsonDocument.Parse(userContent);
        Assert.Equal(["question", "tools"], user.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(CleanQuestion, user.RootElement.GetProperty("question").GetString());
        var tool = Assert.Single(user.RootElement.GetProperty("tools").EnumerateArray());
        Assert.Equal(["fields", "toolId", "version"], tool.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["itemId"], tool.GetProperty("fields").EnumerateArray().Select(field => field.GetString()));
    }

    [Fact]
    public async Task A_timeout_closes_after_exactly_one_request_without_a_retry()
    {
        var harness = new Harness();
        harness.Transport.Failure = () => new OperationCanceledException();

        var failure = await Assert.ThrowsAsync<AiExternalProviderException>(() => harness.Provider().PlanAsync(Request()));

        Assert.Equal(AiExternalProviderFailuresV1.Timeout, failure.FailureCode);
        Assert.Single(harness.Transport.Requests);
    }

    [Fact]
    public async Task An_oversize_answer_closes_after_exactly_one_request_without_a_retry()
    {
        var harness = new Harness();
        harness.Options.Providers[0].MaxResponseBytes = 16;
        harness.Transport.Respond(200, OpenAiBody(PlanJson()));

        var failure = await Assert.ThrowsAsync<AiExternalProviderException>(() => harness.Provider().PlanAsync(Request()));

        Assert.Equal(AiExternalProviderFailuresV1.ResponseTooLarge, failure.FailureCode);
        Assert.Single(harness.Transport.Requests);
    }

    [Fact]
    public async Task A_provider_error_body_with_a_canary_is_not_carried_by_the_failure()
    {
        const string canary = "SENTETIK-KANARYA-HATA-7Q";
        var harness = new Harness();
        harness.Transport.Respond(500, "{\"error\":\"" + canary + "\"}");

        var failure = await Assert.ThrowsAsync<AiExternalProviderException>(() => harness.Provider().PlanAsync(Request()));

        Assert.Equal(AiExternalProviderFailuresV1.HttpStatus, failure.FailureCode);
        AiEgressPayloadAssert.NoCanary(failure.ToString(), "provider failure", canary);
        Assert.Single(harness.Transport.Requests);
    }

    [Fact]
    public void The_shipped_configuration_keeps_external_ai_without_providers_egress_or_an_open_policy()
    {
        var path = Path.Combine(FindRepositoryRoot(), "src", "backend", "GoymenERP.Api", "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(path, optional: false, reloadOnChange: false).Build();

        var external = configuration.GetSection(AiExternalOptions.SectionName).Get<AiExternalOptions>() ?? new AiExternalOptions();
        Assert.Null(external.ActiveProvider);
        Assert.Empty(external.Providers);
        Assert.Null(external.ProductionActivationRef);

        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(Environments.Production));
        services.AddAiRuntime(configuration);
        services.AddErpSecretStore(configuration);
        using var root = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = root.CreateScope();
        Assert.IsType<FakeAiModelProvider>(scope.ServiceProvider.GetRequiredService<IAiModelProviderV1>());
        Assert.False(scope.ServiceProvider.GetRequiredService<IAiExternalTransportV1>().EgressAvailable);
        Assert.False(scope.ServiceProvider.GetRequiredService<IAiExternalEgressPolicySourceV1>().Current().ExternalEnabled);
        Assert.Equal(AiExternalReadinessV1.NotSelected,
            scope.ServiceProvider.GetRequiredService<ExternalAiModelProvider>().Evaluate(new TestHostEnvironment(Environments.Production)).Readiness);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static string PlanJson() =>
        "{\"toolCalls\":[{\"toolId\":\"" + ToolId + "\",\"toolVersion\":\"" + ToolVersion + "\",\"arguments\":{\"itemId\":\"SENTETIK-1\"}}]}";

    private static string OpenAiBody(string text) =>
        JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "stop", message = new { content = text } } } });

    private static string AnthropicBody(string text) =>
        JsonSerializer.Serialize(new { stop_reason = "end_turn", content = new[] { new { type = "text", text } } });

    private static AiModelRequestV1 Request(string question = CleanQuestion) =>
        new(question, [new AiModelToolV1(ToolId, ToolVersion, AiDataClassV1.Internal, ["itemId"], DescriptionCanary)], null);

    private static AiExternalProviderOptions Entry(string protocol) => new()
    {
        Name = ProviderName,
        Protocol = protocol,
        Endpoint = "https://ai.example.invalid/v1",
        Model = "sentetik-model",
        ApiKeySecretName = SecretName,
        ProtocolVersion = "SENTETIK-VERSION",
        MaxOutputTokens = 64,
        TimeoutSeconds = 5,
        MaxResponseBytes = 4096,
        PolicyRef = "SENTETIK-PROVIDER-POLICY",
        NoRetentionAttestationRef = "SENTETIK-NO-RETENTION",
        NoTrainingAttestationRef = "SENTETIK-NO-TRAINING",
        KvkkTransferAssessmentRef = "SENTETIK-KVKK",
    };

    private sealed class Harness
    {
        public Harness(string protocol = AiExternalProtocolsV1.OpenAiChatCompletions)
        {
            Options = new AiExternalOptions { ActiveProvider = ProviderName, Providers = [Entry(protocol)] };
            Secrets.Values[SecretName] = ApiKey;
        }

        public AiExternalOptions Options { get; }
        public RecordingTransport Transport { get; } = new();
        public DictionarySecretReader Secrets { get; } = new();

        public ExternalAiModelProvider Provider() => new(
            new StaticOptionsMonitor<AiExternalOptions>(Options),
            [new OpenAiChatCompletionsProtocolAdapter(), new AnthropicMessagesProtocolAdapter()],
            new AiExternalEgressGateV1(Transport),
            Secrets,
            new FixedPolicySource(new AiExternalEgressPolicyV1(true, [], false, "SENTETIK-POLICY")),
            new TestHostEnvironment(Environments.Development),
            new FixedDictionarySource(AiPersonalDataDictionaryV1.Empty));
    }

    private sealed class RecordingTransport : IAiExternalTransportV1
    {
        private AiExternalHttpResponseV1 next = new(200, "{}");

        public bool EgressAvailable => true;
        public List<AiExternalHttpRequestV1> Requests { get; } = [];
        public Func<Exception>? Failure { get; set; }

        public void Respond(int status, string body) => next = new AiExternalHttpResponseV1(status, body);

        public Task<AiExternalHttpResponseV1> SendAsync(AiExternalHttpRequestV1 request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Failure is { } failure ? throw failure() : Task.FromResult(next);
        }
    }

    private sealed class DictionarySecretReader : IErpSecretReaderV1
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

        public ErpSecretV1? TryRead(string secretName) =>
            Values.TryGetValue(secretName, out var value) ? new ErpSecretV1(secretName, value) : null;
    }

    private sealed class FixedPolicySource(AiExternalEgressPolicyV1 policy) : IAiExternalEgressPolicySourceV1
    {
        public AiExternalEgressPolicyV1 Current() => policy;
    }

    private sealed class FixedDictionarySource(AiPersonalDataDictionaryV1? dictionary) : IAiPersonalDataDictionarySourceV1
    {
        public Task<AiPersonalDataDictionaryV1?> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult(dictionary);
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;

        public T Get(string? name) => value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "GoymenERP.Api.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
