using System.Text.Json;
using System.Text.Json.Nodes;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.External;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security.SecretStore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AI-D80 structured output for both providers and AI-D78 on that path: masked text and cleared images only, the
/// answer restored on the server, the backup provider tried once when the primary fails, and the external composer
/// masking every source string. Recording test transport only; no network, no real key. SENTETIK values only.
/// </summary>
public sealed class AiExternalStructuredModelTests
{
    private const string SecretName = "SENTETIK_AI_PROVIDER_KEY";
    private static readonly string ApiKey = "SENTETIK-KEY-" + Guid.NewGuid().ToString("N");
    private static readonly JsonObject Schema = new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray("customer"),
        ["properties"] = new JsonObject { ["customer"] = new JsonObject { ["type"] = "string" } },
    };

    [Fact]
    public void A_string_kind_value_that_does_not_read_as_a_string_is_refused_not_copied()
    {
        using var session = new AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1.Empty,
            AiEgressContentSwitchesV1.AllOpen("SENTETIK-POLICY"));
        // A value built in code (not parsed) can be string-kind on the wire without being a string inside.
        var built = new JsonObject { ["id"] = JsonValue.Create(Guid.Parse("11111111-2222-3333-4444-555555555555")) };
        Assert.Equal(JsonValueKind.String, built["id"]!.GetValueKind());

        Assert.False(ExternalAiAnswerComposer.Mask(built, session, out _));
        Assert.True(ExternalAiAnswerComposer.Mask(JsonNode.Parse("{\"id\":\"SENTETIK\"}"), session, out var parsed));
        Assert.Equal("{\"id\":\"SENTETIK\"}", parsed!.ToJsonString());
    }

    [Fact]
    public async Task The_openai_call_asks_for_a_strict_json_schema_no_storage_and_restores_tokens_on_the_server()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Transport.Respond(200, OpenAiBody("{\"customer\":\"[[kisi:1]]\"}"));
        using var session = Session();

        var result = await harness.Model().ExtractAsync(Request("Sayın Örnekoğlu 40 adet istiyor"), session);

        Assert.Equal(AiStructuredExtractionStatusV1.Extracted, result.Status);
        Assert.Equal("Sayın Örnekoğlu", result.Answer!["customer"]!.GetValue<string>());
        Assert.Equal(15, result.UsageUnits);
        var sent = Assert.Single(harness.Transport.Requests);
        Assert.DoesNotContain("Örnekoğlu", sent.JsonBody, StringComparison.Ordinal);
        using var body = JsonDocument.Parse(sent.JsonBody);
        Assert.False(body.RootElement.GetProperty("store").GetBoolean());
        var format = body.RootElement.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.True(format.GetProperty("json_schema").GetProperty("strict").GetBoolean());
    }

    [Fact]
    public async Task The_anthropic_call_forces_one_tool_and_reads_its_input()
    {
        var harness = new Harness(AiExternalProtocolsV1.AnthropicMessages);
        harness.Transport.Respond(200, JsonSerializer.Serialize(new
        {
            stop_reason = "tool_use",
            usage = new { input_tokens = 7, output_tokens = 3 },
            content = new object[] { new { type = "tool_use", name = "sentetik_extract", input = new { customer = "CARI-1" } } },
        }));
        using var session = Session();

        var result = await harness.Model().ExtractAsync(Request("SENTETIK 40 adet"), session);

        Assert.Equal(AiStructuredExtractionStatusV1.Extracted, result.Status);
        Assert.Equal(10, result.UsageUnits);
        using var body = JsonDocument.Parse(Assert.Single(harness.Transport.Requests).JsonBody);
        Assert.Equal("tool", body.RootElement.GetProperty("tool_choice").GetProperty("type").GetString());
        Assert.Equal("sentetik_extract", body.RootElement.GetProperty("tools")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task An_image_the_inspector_cannot_clear_is_withheld_and_an_image_only_request_sends_nothing()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        using var session = Session();

        var result = await harness.Model().ExtractAsync(
            Request(string.Empty, new AiStructuredImageInputV1("image/png", new byte[] { 1, 2, 3 })), session);

        Assert.Equal(AiStructuredExtractionStatusV1.EgressRefused, result.Status);
        Assert.Equal(1, result.ImagesWithheld);
        Assert.Empty(harness.Transport.Requests);
    }

    [Fact]
    public async Task A_cleared_image_is_sent_as_an_image_part()
    {
        var harness = new Harness(AiExternalProtocolsV1.AnthropicMessages, AiImageInspectionOutcomeV1.Cleared);
        harness.Transport.Respond(200, JsonSerializer.Serialize(new
        {
            stop_reason = "tool_use",
            content = new object[] { new { type = "tool_use", name = "sentetik_extract", input = new { customer = "x" } } },
        }));
        using var session = Session();

        var result = await harness.Model().ExtractAsync(
            Request("SENTETIK", new AiStructuredImageInputV1("image/png", AiSyntheticImagesV1.PngWithMetadata())), session);

        Assert.Equal(AiStructuredExtractionStatusV1.Extracted, result.Status);
        var body = Assert.Single(harness.Transport.Requests).JsonBody;
        Assert.Contains("\"type\":\"image\"", body, StringComparison.Ordinal);
        // AI-D78: the image leaves without its metadata, byte for byte the same file written without it.
        var strings = JsonStrings(JsonDocument.Parse(body).RootElement).ToArray();
        Assert.Contains(Convert.ToBase64String(AiSyntheticImagesV1.Png()), strings);
        Assert.DoesNotContain(Convert.ToBase64String(AiSyntheticImagesV1.PngWithMetadata()), strings);
    }

    [Fact]
    public async Task When_the_primary_is_not_ready_a_ready_backup_serves_and_the_plan_names_it()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Options.Providers.Add(Entry("sentetik-yedek", AiExternalProtocolsV1.OpenAiChatCompletions));
        harness.Options.FallbackProvider = "sentetik-yedek";
        harness.Options.Providers[0].MaxOutputTokens = 0;
        harness.Transport.Queue(200, OpenAiBody("{\"customer\":\"x\"}"));
        using var session = Session();
        var model = harness.Model();

        Assert.Equal("sentetik-yedek/sentetik-model", model.PlannedServedBy());
        var result = await model.ExtractAsync(Request("SENTETIK"), session);

        Assert.Equal(AiStructuredExtractionStatusV1.Extracted, result.Status);
        Assert.Equal("sentetik-yedek", result.ProviderName);
        Assert.Equal("sentetik-yedek/sentetik-model", result.ServedBy);
        Assert.Equal(1, result.Attempts);
        Assert.NotNull(Assert.Single(harness.Transport.Requests).Clearance);
    }

    [Fact]
    public async Task A_send_time_egress_refusal_never_hands_the_call_to_a_processor_other_than_the_plan()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Options.Providers.Add(Entry("sentetik-yedek", AiExternalProtocolsV1.OpenAiChatCompletions));
        harness.Options.FallbackProvider = "sentetik-yedek";
        harness.Transport.RefuseFirst = true;
        harness.Transport.Queue(200, OpenAiBody("{\"customer\":\"x\"}"));
        using var session = Session();
        var model = harness.Model();

        Assert.Equal("sentetik-ana/sentetik-model", model.PlannedServedBy());
        var result = await model.ExtractAsync(Request("SENTETIK"), session);

        Assert.Equal(AiStructuredExtractionStatusV1.Failed, result.Status);
        Assert.Empty(harness.Transport.Requests);
        Assert.Equal(0, harness.Logs.BackupLines);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Through_the_real_gateway_the_ledger_and_the_answer_name_the_planned_backup(bool backupAnswers)
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Options.Providers.Add(Entry("sentetik-yedek", AiExternalProtocolsV1.OpenAiChatCompletions));
        harness.Options.FallbackProvider = "sentetik-yedek";
        harness.Options.Providers[0].MaxOutputTokens = 0;
        if (backupAnswers) harness.Transport.Respond(200, OpenAiBody("{\"text\":\"[1] SENTETIK talimat: 42.\",\"citedSources\":[1]}"));
        else harness.Transport.Respond(500, "{}");
        var company = Guid.Parse("7a9f0000-0000-4000-8000-0000000000c1");
        var store = new InMemoryAiGatewayStore(company);
        store.Policy = store.Policy with
        {
            Routes = [new GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsAiModelRouteV1(
                AiTaskKindV1.Answer, AiDataClassV1.Internal, AiModelPlacementV1.Cloud, InMemoryAiGatewayStore.CloudDeployment)],
        };
        var composer = new ExternalAiAnswerComposer(harness.Model(),
            new FixedPolicySource(new AiExternalEgressPolicyV1(true, [], false, "SENTETIK-POLICY")),
            new FixedDictionarySource(AiPersonalDataDictionaryV1.Empty));
        var gateway = new AiGateway(Microsoft.Extensions.Options.Options.Create(GatewayRuntime()), new TestHostEnvironment(),
            new ReadyExternalPlanner(), [composer], store, store);

        var result = await gateway.ComposeAsync(new AiGatewayRequestV1(AiFeatureV1.Panel, AiTaskKindV1.Answer,
            "SENTETIK bekleyen talimat sayisi nedir?", AiDataClassV1.Internal,
            [new AiGroundingItemV1("test.pending-instructions.v1", "1", "{\"bekleyenTalimat\":42}",
                new AiSourceV1("test.pending-instructions.v1", "1", "loading-instruction", Guid.Parse("7a9f0000-0000-4000-8000-0000000000c2"), "SENTETIK talimat", "rv-9",
                    DateTimeOffset.UnixEpoch, AiDataClassV1.Internal))],
            new AiGatewayCallerV1(company, "sentetik-aktor", "corr-sentetik", null)));

        Assert.Equal("sentetik-yedek/sentetik-model", Assert.Single(store.Reservations).ModelDeployment);
        Assert.Single(harness.Transport.Requests);
        if (backupAnswers)
        {
            Assert.Equal(AiGatewayStatusV1.Answered, result.Status);
            Assert.Equal("sentetik-yedek/sentetik-model", result.Answer!.ModelDeployment);
            Assert.Equal(15, store.CommittedUnits);
        }
        else
        {
            Assert.Equal(AiGatewayStatusV1.Unavailable, result.Status);
            // A provider error status carries no usage: the reservation closes at zero.
            Assert.Equal(0, store.CommittedUnits);
        }
    }

    private static AiRuntimeOptions GatewayRuntime() => new()
    {
        Enabled = true,
        Provider = AiProviderKindsV1.External,
        PolicyRef = "TEST-AI-POLICY",
        PolicyVersion = 3,
        MaxQuestionLength = 400,
        MaxArgumentBytes = 256,
        MaxToolCallsPerRequest = 3,
        MaxDataClass = AiDataClassV1.Confidential,
        AllowedTools = [],
    };

    private sealed class ReadyExternalPlanner : IAiModelProviderV1, IAiProviderReadinessV1
    {
        public string ProviderKind => AiProviderKindsV1.External;
        public bool IsReady(IHostEnvironment environment) => true;
        public Task<AiModelPlanV1> PlanAsync(AiModelRequestV1 request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiModelPlanV1([]));
    }

    [Fact]
    public void The_plan_names_the_primary_when_it_is_ready_and_nothing_when_none_is()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);

        Assert.Equal("sentetik-ana/sentetik-model", harness.Model().PlannedServedBy());
        harness.Options.Providers[0].MaxOutputTokens = 0;
        Assert.Null(harness.Model().PlannedServedBy());
    }

    [Fact]
    public async Task An_entry_whose_provider_and_model_do_not_fit_the_receipt_is_not_ready()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Options.Providers[0].Model = new string('m', AiExternalStructuredModelV1.ServedByMaximumLength);
        using var session = Session();

        Assert.False(harness.Model().IsReady);
        Assert.Null(harness.Model().PlannedServedBy());
        Assert.Equal(AiStructuredExtractionStatusV1.NotReady, (await harness.Model().ExtractAsync(Request("SENTETIK"), session)).Status);
        Assert.Empty(harness.Transport.Requests);
    }

    [Fact]
    public async Task A_cancelled_call_is_not_handed_to_the_backup()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Options.Providers.Add(Entry("sentetik-yedek", AiExternalProtocolsV1.OpenAiChatCompletions));
        harness.Options.FallbackProvider = "sentetik-yedek";
        harness.Transport.Delay = true;
        using var session = Session();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            harness.Model().ExtractAsync(Request("SENTETIK"), session, cancellation.Token));
        Assert.Single(harness.Transport.Requests);
    }

    [Theory]
    [InlineData(AiExternalProtocolsV1.OpenAiChatCompletions)]
    [InlineData(AiExternalProtocolsV1.AnthropicMessages)]
    public async Task The_backup_gets_the_same_masked_body_and_a_cross_protocol_backup_works(string backupProtocol)
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Options.Providers.Add(Entry("sentetik-yedek", backupProtocol));
        harness.Options.FallbackProvider = "sentetik-yedek";
        harness.Options.Providers[0].MaxOutputTokens = 0;
        harness.Transport.Queue(200, backupProtocol == AiExternalProtocolsV1.OpenAiChatCompletions
            ? OpenAiBody("{\"customer\":\"x\"}")
            : JsonSerializer.Serialize(new { stop_reason = "tool_use", content = new object[] { new { type = "tool_use", name = "sentetik_extract", input = new { customer = "x" } } } }));
        using var session = Session();

        var result = await harness.Model().ExtractAsync(Request("Sayın Örnekoğlu 40 adet"), session);

        Assert.Equal(AiStructuredExtractionStatusV1.Extracted, result.Status);
        Assert.DoesNotContain("Örnekoğlu", Assert.Single(harness.Transport.Requests).JsonBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AiExternalProviderFailuresV1.Timeout)]
    [InlineData("status-500")]
    [InlineData("status-503")]
    [InlineData("status-429")]
    [InlineData("truncated")]
    [InlineData("oversize")]
    [InlineData("refusal")]
    public async Task Content_that_may_have_reached_the_primary_is_not_sent_to_the_backup(string failure)
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Options.Providers.Add(Entry("sentetik-yedek", AiExternalProtocolsV1.OpenAiChatCompletions));
        harness.Options.FallbackProvider = "sentetik-yedek";
        switch (failure)
        {
            case AiExternalProviderFailuresV1.Timeout: harness.Transport.Delay = true; harness.Options.Providers[0].TimeoutSeconds = 1; break;
            case "status-500": harness.Transport.Queue(500, "{}"); break;
            case "status-503": harness.Transport.Queue(503, "{}"); break;
            case "status-429": harness.Transport.Queue(429, "{}"); break;
            case "truncated": harness.Transport.Queue(200, "{\"choices\":[{\"finish_reason\":\"length\",\"message\":{\"content\":\"{}\"}}]}"); break;
            case "oversize": harness.Options.Providers[0].MaxResponseBytes = 8; harness.Transport.Queue(200, OpenAiBody("{\"customer\":\"x\"}")); break;
            default: harness.Transport.Queue(200, "{\"choices\":[{\"message\":{\"refusal\":\"SENTETIK\",\"content\":null}}]}"); break;
        }

        using var session = Session();
        var result = await harness.Model().ExtractAsync(Request("SENTETIK"), session);

        Assert.Equal(AiStructuredExtractionStatusV1.Failed, result.Status);
        Assert.Single(harness.Transport.Requests);
    }

    [Fact]
    public async Task When_both_fail_the_result_is_failed_and_no_value_is_returned()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Options.Providers.Add(Entry("sentetik-yedek", AiExternalProtocolsV1.OpenAiChatCompletions));
        harness.Options.FallbackProvider = "sentetik-yedek";
        harness.Options.Providers[0].MaxOutputTokens = 0;
        harness.Transport.Queue(500, "{}");
        using var session = Session();

        var result = await harness.Model().ExtractAsync(Request("SENTETIK"), session);

        Assert.Equal(AiStructuredExtractionStatusV1.Failed, result.Status);
        Assert.Null(result.Answer);
        Assert.Single(harness.Transport.Requests);
    }

    [Fact]
    public async Task A_masking_refusal_never_tries_the_backup()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Options.Providers.Add(Entry("sentetik-yedek", AiExternalProtocolsV1.OpenAiChatCompletions));
        harness.Options.FallbackProvider = "sentetik-yedek";
        using var session = new AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1.Empty,
            new AiEgressContentSwitchesV1([AiEgressContentTypeV1.FreeText], "SENTETIK-POLICY"));

        var result = await harness.Model().ExtractAsync(Request("SENTETIK"), session);

        Assert.Equal(AiStructuredExtractionStatusV1.EgressRefused, result.Status);
        Assert.Empty(harness.Transport.Requests);
        Assert.Equal(0, harness.Logs.BackupLines);
    }

    [Fact]
    public async Task A_refusal_at_the_gate_never_tries_the_backup()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Options.Providers.Add(Entry("sentetik-yedek", AiExternalProtocolsV1.OpenAiChatCompletions));
        harness.Options.FallbackProvider = "sentetik-yedek";
        using var session = Session();

        // The masker lets an opaque blob pass; only the last gate refuses it.
        var result = await harness.Model().ExtractAsync(Request(new string('A', 300)), session);

        Assert.Equal(AiStructuredExtractionStatusV1.EgressRefused, result.Status);
        Assert.Empty(harness.Transport.Requests);
        Assert.Equal(0, harness.Logs.BackupLines);
    }

    [Theory]
    [InlineData("{\"customer\":5}")]
    [InlineData("{\"customer\":\"x\",\"extra\":\"y\"}")]
    [InlineData("{}")]
    public async Task An_answer_outside_the_schema_fails_closed(string answer)
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Transport.Respond(200, OpenAiBody(answer));
        using var session = Session();

        var result = await harness.Model().ExtractAsync(Request("SENTETIK"), session);

        Assert.Equal(AiStructuredExtractionStatusV1.Failed, result.Status);
        Assert.Null(result.Answer);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task The_shared_caller_keeps_its_own_switches(bool runtimeOn, bool policyOn)
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions) { ExternalEnabled = policyOn };
        harness.Runtime.Enabled = runtimeOn;
        using var session = Session();

        var result = await harness.Model().ExtractAsync(Request("SENTETIK"), session);

        Assert.Equal(AiStructuredExtractionStatusV1.NotReady, result.Status);
        Assert.False(harness.Model().IsReady);
        Assert.Empty(harness.Transport.Requests);
    }

    [Fact]
    public async Task An_image_of_a_type_outside_the_raster_allowlist_is_withheld()
    {
        var harness = new Harness(AiExternalProtocolsV1.AnthropicMessages, AiImageInspectionOutcomeV1.Cleared);
        using var session = Session();

        var result = await harness.Model().ExtractAsync(Request(string.Empty, new AiStructuredImageInputV1("image/svg+xml", new byte[] { 1 })), session);

        Assert.Equal(AiStructuredExtractionStatusV1.EgressRefused, result.Status);
        Assert.Equal(1, result.ImagesWithheld);
        Assert.Empty(harness.Transport.Requests);
    }

    [Fact]
    public async Task Closed_free_text_or_a_missing_provider_sends_nothing()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        using var closed = new AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1.Empty,
            new AiEgressContentSwitchesV1([AiEgressContentTypeV1.FreeText], "SENTETIK-POLICY"));
        Assert.Equal(AiStructuredExtractionStatusV1.EgressRefused, (await harness.Model().ExtractAsync(Request("SENTETIK"), closed)).Status);

        harness.Options.ActiveProvider = null;
        using var session = Session();
        Assert.Equal(AiStructuredExtractionStatusV1.NotReady, (await harness.Model().ExtractAsync(Request("SENTETIK"), session)).Status);
        Assert.Empty(harness.Transport.Requests);
    }

    [Fact]
    public async Task The_external_composer_masks_every_source_string_and_returns_restored_text_with_citations()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Transport.Respond(200, OpenAiBody("{\"text\":\"[[kisi:1]] icin 40 adet [1]\",\"citedSources\":[1]}"));
        var composer = new ExternalAiAnswerComposer(harness.Model(),
            new FixedPolicySource(new AiExternalEgressPolicyV1(true, [], false, "SENTETIK-POLICY")),
            new FixedDictionarySource(AiPersonalDataDictionaryV1.Empty));

        var composed = await composer.ComposeAsync(new AiComposeRequestV1("sentetik-model", AiTaskKindV1.Summarize, "Durum nedir?",
            [new AiComposeSourceV1(1, "SENTETIK kaynak", "1", DateTimeOffset.UnixEpoch, "{\"contact\":\"Sayın Örnekoğlu\",\"qty\":40}")]));

        Assert.Equal("Sayın Örnekoğlu icin 40 adet [1]", composed.Text);
        Assert.Equal([1], composed.CitedSources);
        var sent = Assert.Single(harness.Transport.Requests).JsonBody;
        Assert.DoesNotContain("Örnekoğlu", sent, StringComparison.Ordinal);
        Assert.Contains("40", sent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_external_composer_works_over_the_anthropic_protocol()
    {
        var harness = new Harness(AiExternalProtocolsV1.AnthropicMessages);
        harness.Transport.Respond(200, JsonSerializer.Serialize(new
        {
            stop_reason = "tool_use",
            usage = new { input_tokens = 10, output_tokens = 5 },
            content = new object[] { new { type = "tool_use", name = ExternalAiAnswerComposer.SchemaName, input = new { text = "SENTETIK 40 adet [1]", citedSources = new[] { 1 } } } },
        }));
        var composer = new ExternalAiAnswerComposer(harness.Model(),
            new FixedPolicySource(new AiExternalEgressPolicyV1(true, [], false, "SENTETIK-POLICY")),
            new FixedDictionarySource(AiPersonalDataDictionaryV1.Empty));

        var composed = await composer.ComposeAsync(new AiComposeRequestV1("sentetik-model", AiTaskKindV1.Summarize, "Durum nedir?",
            [new AiComposeSourceV1(1, "SENTETIK kaynak", "1", DateTimeOffset.UnixEpoch, "{\"qty\":40}")]));

        Assert.Equal("SENTETIK 40 adet [1]", composed.Text);
        Assert.Equal("sentetik-ana/sentetik-model", composed.ServedBy);
    }

    [Fact]
    public async Task An_answer_outside_the_schema_keeps_its_units_on_the_composer_failure()
    {
        var harness = new Harness(AiExternalProtocolsV1.OpenAiChatCompletions);
        harness.Transport.Respond(200, OpenAiBody("{\"text\":5,\"citedSources\":[1]}"));
        var composer = new ExternalAiAnswerComposer(harness.Model(),
            new FixedPolicySource(new AiExternalEgressPolicyV1(true, [], false, "SENTETIK-POLICY")),
            new FixedDictionarySource(AiPersonalDataDictionaryV1.Empty));

        var failure = await Assert.ThrowsAsync<AiExternalProviderException>(() => composer.ComposeAsync(
            new AiComposeRequestV1("sentetik-model", AiTaskKindV1.Summarize, "Durum nedir?",
                [new AiComposeSourceV1(1, "SENTETIK kaynak", "1", DateTimeOffset.UnixEpoch, "{\"qty\":40}")])));

        Assert.Equal(15, failure.UsageUnits);
    }

    [Theory]
    [InlineData("{\"type\":\"object\",\"anyOf\":[]}")]
    [InlineData("{\"type\":\"object\",\"additionalProperties\":{\"type\":\"string\"}}")]
    [InlineData("{\"type\":\"object\",\"properties\":{\"a\":{\"type\":\"string\",\"pattern\":\"x\"}}}")]
    public void A_schema_keyword_the_check_cannot_enforce_fails_closed(string schema)
    {
        Assert.False(AiJsonSchemaCheckV1.Conforms(JsonNode.Parse("{\"a\":\"x\"}"), (JsonObject)JsonNode.Parse(schema)!));
    }

    [Theory]
    [InlineData("{\"a\":\"x\",\"n\":[1,2]}", true)]
    [InlineData("{\"a\":\"y\",\"n\":[1]}", false)]
    [InlineData("{\"a\":null,\"n\":[1]}", true)]
    [InlineData("{\"a\":\"x\",\"n\":[1.5]}", false)]
    [InlineData("{\"a\":\"x\",\"n\":[[1]]}", false)]
    public void The_schema_check_enforces_enum_type_lists_and_nested_items(string answer, bool conforms)
    {
        var schema = (JsonObject)JsonNode.Parse(
            "{\"type\":\"object\",\"description\":\"SENTETIK\",\"properties\":{\"a\":{\"type\":[\"string\",\"null\"],\"enum\":[\"x\",null]},"
            + "\"n\":{\"type\":\"array\",\"items\":{\"type\":\"integer\"}}}}")!;

        Assert.Equal(conforms, AiJsonSchemaCheckV1.Conforms(JsonNode.Parse(answer), schema));
    }

    [Fact]
    public void The_runtime_registers_the_external_composer_for_the_cloud_placement()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddAiRuntime(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());

        var descriptor = Assert.Single(services, candidate => candidate.ServiceType == typeof(IAiAnswerComposerV1)
            && candidate.ImplementationType == typeof(ExternalAiAnswerComposer));
        Assert.Equal(Microsoft.Extensions.DependencyInjection.ServiceLifetime.Scoped, descriptor.Lifetime);
        var composer = new ExternalAiAnswerComposer(new Harness(AiExternalProtocolsV1.OpenAiChatCompletions).Model(),
            new FixedPolicySource(new AiExternalEgressPolicyV1(true, [], false, "SENTETIK-POLICY")),
            new FixedDictionarySource(AiPersonalDataDictionaryV1.Empty));
        Assert.Equal(AiProviderKindsV1.External, composer.ProviderKind);
        Assert.Equal(AiModelPlacementV1.Cloud, composer.Placement);
    }

    private static AiPersonalDataMaskingSessionV1 Session() =>
        new(AiPersonalDataDictionaryV1.Empty, AiEgressContentSwitchesV1.AllOpen("SENTETIK-POLICY"));

    private static AiStructuredExtractionRequestV1 Request(string text, params AiStructuredImageInputV1[] images) =>
        new("SENTETIK system instruction", text, images, "sentetik_extract", Schema);

    private static string OpenAiBody(string content) => JsonSerializer.Serialize(new
    {
        usage = new { prompt_tokens = 10, completion_tokens = 5 },
        choices = new[] { new { finish_reason = "stop", message = new { content } } },
    });

    private static AiExternalProviderOptions Entry(string name, string protocol) => new()
    {
        Name = name,
        Protocol = protocol,
        Endpoint = "https://ai.example.invalid/v1",
        Model = "sentetik-model",
        ApiKeySecretName = SecretName,
        ProtocolVersion = "SENTETIK-VERSION",
        MaxOutputTokens = 64,
        TimeoutSeconds = 5,
        MaxResponseBytes = 8192,
        PolicyRef = "SENTETIK-PROVIDER-POLICY",
        NoRetentionAttestationRef = "SENTETIK-NO-RETENTION",
        NoTrainingAttestationRef = "SENTETIK-NO-TRAINING",
        KvkkTransferAssessmentRef = "SENTETIK-KVKK",
    };

    private sealed class Harness(string protocol, AiImageInspectionOutcomeV1 imageOutcome = AiImageInspectionOutcomeV1.Unverifiable)
    {
        public AiExternalOptions Options { get; } = new() { ActiveProvider = "sentetik-ana", Providers = [Entry("sentetik-ana", protocol)] };
        public RecordingTransport Transport { get; } = new();

        public AiRuntimeOptions Runtime { get; } = new() { Enabled = true, Provider = AiProviderKindsV1.External };
        public bool ExternalEnabled { get; set; } = true;
        public CountingLogger Logs { get; } = new();

        public AiExternalStructuredModelV1 Model() => new(
            Microsoft.Extensions.Options.Options.Create(Runtime),
            new FixedPolicySource(new AiExternalEgressPolicyV1(ExternalEnabled, [], false, "SENTETIK-POLICY")),
            new StaticOptionsMonitor(Options),
            [new OpenAiChatCompletionsProtocolAdapter(), new AnthropicMessagesProtocolAdapter()],
            new AiExternalEgressGateV1(Transport),
            new FixedSecretReader(),
            new FixedImageInspector(imageOutcome),
            new TestHostEnvironment(),
            Logs);
    }

    private sealed class RecordingTransport : IAiExternalTransportV1
    {
        private readonly Queue<AiExternalHttpResponseV1> queued = new();
        private AiExternalHttpResponseV1 next = new(200, "{}");

        public bool EgressAvailable => true;
        public List<AiExternalHttpRequestV1> Requests { get; } = [];

        public void Respond(int status, string body) => next = new AiExternalHttpResponseV1(status, body);

        public void Queue(int status, string body) => queued.Enqueue(new AiExternalHttpResponseV1(status, body));

        public bool Delay { get; set; }

        /// <summary>The first call is refused locally before anything is sent (no egress).</summary>
        public bool RefuseFirst { get; set; }

        public async Task<AiExternalHttpResponseV1> SendAsync(AiExternalHttpRequestV1 request, CancellationToken cancellationToken)
        {
            if (RefuseFirst)
            {
                RefuseFirst = false;
                throw new AiExternalProviderException(AiExternalProviderFailuresV1.EgressUnavailable);
            }

            Requests.Add(request);
            if (Delay) await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return queued.Count > 0 ? queued.Dequeue() : next;
        }
    }

    private sealed class CountingLogger : Microsoft.Extensions.Logging.ILogger<AiExternalStructuredModelV1>
    {
        public int BackupLines { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception).Contains("backup", StringComparison.Ordinal)) BackupLines++;
        }
    }

    private sealed class FixedSecretReader : IErpSecretReaderV1
    {
        public ErpSecretV1? TryRead(string secretName) => secretName == SecretName ? new ErpSecretV1(secretName, ApiKey) : null;
    }

    private static IEnumerable<string> JsonStrings(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(property => JsonStrings(property.Value)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(JsonStrings),
        JsonValueKind.String => [element.GetString()!],
        _ => [],
    };

    private sealed class FixedImageInspector(AiImageInspectionOutcomeV1 outcome) : IAiImagePersonalDataInspectorV1
    {
        public Task<AiImageInspectionV1> InspectAsync(ReadOnlyMemory<byte> content, string mediaType, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiImageInspectionV1(outcome));
    }

    private sealed class FixedPolicySource(AiExternalEgressPolicyV1 policy) : IAiExternalEgressPolicySourceV1
    {
        public AiExternalEgressPolicyV1 Current() => policy;
    }

    private sealed class FixedDictionarySource(AiPersonalDataDictionaryV1? dictionary) : IAiPersonalDataDictionarySourceV1
    {
        public Task<AiPersonalDataDictionaryV1?> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult(dictionary);
    }

    private sealed class StaticOptionsMonitor(AiExternalOptions value) : IOptionsMonitor<AiExternalOptions>
    {
        public AiExternalOptions CurrentValue => value;
        public AiExternalOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<AiExternalOptions, string?> listener) => null;
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "GoymenERP.Api.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
