using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

// Actual Program/auth/company/error pipeline with an explicitly synthetic owner port.
// No route remapping or shell bypass; no native transaction, SQL, Settings policy or scheduler acceptance claim.
public sealed partial class AiScheduledTaskEndpointTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private static readonly Guid Id = Guid.Parse("d7900000-0000-4000-8000-000000000002");
    private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-11-28T06:00:00.1234567Z", CultureInfo.InvariantCulture);
    private static string Path => $"/api/v1/ai/scheduled-tasks/{Id:D}";
    private const string Create = "{\"purpose\":\"work.morning-summary.v1\",\"effect\":1,\"scheduleVersion\":\"settings-v1\"}";
    private const string Version = "{\"expectedVersion\":\"9007199254740993\"}";

    [Theory]
    [InlineData("GetOwnAiScheduledTaskV1", "GET", "", 200)]
    [InlineData("CreateOwnAiScheduledTaskV1", "POST", "", 201)]
    [InlineData("UpdateOwnAiScheduledTaskV1", "POST", "/update", 200)]
    [InlineData("PauseOwnAiScheduledTaskV1", "POST", "/pause", 200)]
    [InlineData("CloseOwnAiScheduledTaskV1", "POST", "/close", 200)]
    [InlineData("RunOwnAiScheduledTaskV1", "POST", "/run-current", 200)]
    public void Real_host_exposes_only_self_routes_with_native_auth_company_and_failure_metadata(string name, string method, string suffix, int success)
    {
        using var host = Host(new Probe()); using var client = Client(host);
        var routes = host.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().ToArray();
        var route = Assert.Single(routes, value => value.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);
        // MapGroup plus the native empty child template retains its trailing slash in endpoint metadata.
        Assert.Equal("/api/v1/ai/scheduled-tasks/{taskId:guid}" + (suffix.Length == 0 ? "/" : suffix), route.RoutePattern.RawText);
        Assert.Equal([method], route.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods);
        Assert.NotEmpty(route.Metadata.GetOrderedMetadata<IAuthorizeData>());
        Assert.NotNull(route.Metadata.GetMetadata<RequiresCompanyContextAttribute>());
        var responses = route.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>();
        Assert.Equal(method == "GET" ? typeof(AiScheduledTaskApiViewV1) : suffix == "/run-current" ? typeof(AiScheduledTaskRunApiResponseV1) : typeof(AiScheduledTaskApiResponseV1),
            Assert.Single(responses, value => value.StatusCode == success).Type);
        foreach (var status in new[] { 400, 401, 403, 404, 503 }) Assert.Contains(responses, value => value.StatusCode == status);
        if (method == "POST")
        {
            foreach (var status in new[] { 409, 415 }) Assert.Contains(responses, value => value.StatusCode == status);
            Assert.Equal(["application/json"], route.Metadata.GetMetadata<IAcceptsMetadata>()!.ContentTypes);
        }
        Assert.Equal(7, routes.Count(value => value.RoutePattern.RawText?.StartsWith("/api/v1/ai/scheduled-tasks/", StringComparison.Ordinal) == true));
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)]
    public async Task Both_independent_features_are_required_before_any_native_read_or_command(bool global, bool feature)
    {
        var probe = new Probe { Global = global, Feature = feature };
        using var host = Host(probe); using var client = Client(host);
        using var request = Request(Create); using var post = await client.SendAsync(request);
        using var get = await client.GetAsync(Path);
        await Problem(post, 503, ErpProblemCodes.ServiceUnavailable);
        await Problem(get, 503, ErpProblemCodes.ServiceUnavailable);
        Assert.Equal(0, probe.Calls); Assert.Equal(0, probe.Reads);
    }

    [Theory]
    [InlineData("unknown")] [InlineData("duplicate")] [InlineData("missing")] [InlineData("null-purpose")]
    [InlineData("null-schedule")] [InlineData("string-effect")] [InlineData("null-body")]
    [InlineData("owner")] [InlineData("system-execution")] [InlineData("system-actor")] [InlineData("missing-key")] [InlineData("duplicate-key")] [InlineData("query")]
    public async Task Malformed_or_client_owned_fields_never_reach_the_native_command(string fault)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        var body = fault switch
        {
            "unknown" => Create.Insert(1, "\"budget\":1,"),
            "duplicate" => Create.Insert(1, "\"effect\":1,"),
            "missing" => "{\"purpose\":\"work.morning-summary.v1\",\"effect\":1}",
            "null-purpose" => Create.Replace("\"work.morning-summary.v1\"", "null", StringComparison.Ordinal),
            "null-schedule" => Create.Replace("\"settings-v1\"", "null", StringComparison.Ordinal),
            "string-effect" => Create.Replace("\"effect\":1", "\"effect\":\"1\"", StringComparison.Ordinal),
            "null-body" => "null",
            "system-execution" => Create.Insert(1, "\"isSystemExecution\":true,"),
            "system-actor" => Create.Insert(1, "\"actorId\":\"ai.scheduled-task.system\","),
            "owner" => Create.Insert(1, "\"ownerActorId\":\"SENTETIK-other\","),
            _ => Create
        };
        using var request = Request(body, fault == "query" ? "?companyId=" + Guid.NewGuid() : "");
        if (fault == "missing-key") request.Headers.Remove("Idempotency-Key");
        if (fault == "duplicate-key") request.Headers.Add("Idempotency-Key", "SENTETIK-other");
        using var response = await client.SendAsync(request);
        await Problem(response, 400, "ai_scheduled_task_invalid");
        Assert.Equal(0, probe.Calls); Assert.Equal(0, probe.Reads);
    }

    [Theory]
    [InlineData("isSystemExecution", "true")]
    [InlineData("actorId", "\"ai.scheduled-task.system\"")]
    [InlineData("ownerActorId", "\"SENTETIK-other-owner\"")]
    public async Task Public_run_cannot_request_internal_system_execution_or_replace_its_actor(string field, string value)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        var body = "{\"expectedVersion\":\"1\",\"slotUtc\":\"2026-11-28T06:00:00.1234567Z\",\"scheduleVersion\":\"settings-v1\"}";
        using var request = Request(body.Insert(1, "\"" + field + "\":" + value + ","), "/run-current");
        using var response = await client.SendAsync(request);
        await Problem(response, 400, "ai_scheduled_task_invalid"); Assert.Equal(0, probe.Calls); Assert.Equal(0, probe.Reads);
    }

    [Theory]
    [InlineData("0")] [InlineData("01")] [InlineData("+1")] [InlineData(" 1")]
    [InlineData("9223372036854775807")] [InlineData("9223372036854775808")]
    public async Task Mutation_version_is_exact_positive_incrementable_Int64_text(string version)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        using var request = Request(JsonSerializer.Serialize(new { expectedVersion = version }), "/pause");
        using var response = await client.SendAsync(request);
        await Problem(response, 400, "ai_scheduled_task_invalid"); Assert.Equal(0, probe.Calls);
    }

    [Fact]
    public async Task Non_JSON_is_415_and_anonymous_or_foreign_company_never_reaches_the_owner()
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        using var request = Request(Create); request.Content = new StringContent(Create, Encoding.UTF8, "text/plain");
        using var media = await client.SendAsync(request); Assert.Equal(HttpStatusCode.UnsupportedMediaType, media.StatusCode); NoStore(media);
        using var anonymous = host.CreateClient(); using var unauthenticated = await anonymous.GetAsync(Path);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        client.DefaultRequestHeaders.Remove("X-Company-Id"); client.DefaultRequestHeaders.Add("X-Company-Id", Guid.NewGuid().ToString("D"));
        using var foreign = await client.GetAsync(Path); Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.Equal(0, probe.Calls); Assert.Equal(0, probe.Reads);
    }

    [Theory]
    [InlineData("", "canonical")] [InlineData("", "trailing")] [InlineData("", "case")]
    [InlineData("/update", "canonical")] [InlineData("/update", "trailing")] [InlineData("/update", "case")]
    [InlineData("/pause", "canonical")] [InlineData("/pause", "trailing")] [InlineData("/pause", "case")]
    [InlineData("/run-current", "canonical")] [InlineData("/run-current", "trailing")] [InlineData("/run-current", "case")]
    [InlineData("/close", "canonical")] [InlineData("/close", "trailing")] [InlineData("/close", "case")]
    public async Task Every_command_media_refusal_remains_private_without_JSON_dispatch_or_owner_IO(string suffix, string variant)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        var path = Path + suffix;
        if (variant == "trailing") path += "/";
        if (variant == "case") path = path.ToUpperInvariant();
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        { Content = new StringContent(Create, Encoding.UTF8, "text/plain") };
        request.Headers.Add("Idempotency-Key", "SENTETIK-media-refusal");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        NoStore(response);
        Assert.False(response.Headers.Contains("Idempotency-Replayed"));
        Assert.False(response.Headers.Contains("Idempotency-Original-Correlation-Id"));
        Assert.Equal(0, probe.Calls); Assert.Equal(0, probe.Reads); Assert.Equal(0, probe.Effects);
    }

    [Theory]
    [InlineData("", "canonical")] [InlineData("", "trailing")] [InlineData("", "case")]
    [InlineData("/update", "canonical")] [InlineData("/update", "trailing")] [InlineData("/update", "case")]
    [InlineData("/pause", "canonical")] [InlineData("/pause", "trailing")] [InlineData("/pause", "case")]
    [InlineData("/run-current", "canonical")] [InlineData("/run-current", "trailing")] [InlineData("/run-current", "case")]
    [InlineData("/close", "canonical")] [InlineData("/close", "trailing")] [InlineData("/close", "case")]
    public async Task Zero_GUID_native_route_media_refusal_is_private_before_business_validation(string suffix, string variant)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        var path = $"/api/v1/ai/scheduled-tasks/{Guid.Empty:D}" + suffix;
        if (variant == "trailing") path += "/";
        if (variant == "case") path = path.ToUpperInvariant();
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        { Content = new StringContent(Create, Encoding.UTF8, "text/plain") };
        request.Headers.Add("Idempotency-Key", "SENTETIK-zero-media-refusal");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        NoStore(response);
        Assert.False(response.Headers.Contains("Idempotency-Replayed"));
        Assert.False(response.Headers.Contains("Idempotency-Original-Correlation-Id"));
        Assert.Equal(0, probe.Calls); Assert.Equal(0, probe.Reads); Assert.Equal(0, probe.Effects);
    }

    [Theory]
    [InlineData("")] [InlineData("/update")] [InlineData("/pause")] [InlineData("/close")]
    public async Task Zero_GUID_with_valid_JSON_still_returns_native_business_400_before_owner_IO(string suffix)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        var body = suffix == "" ? Create : suffix == "/update"
            ? "{\"expectedVersion\":\"1\",\"purpose\":\"work.morning-summary.v1\",\"effect\":1,\"scheduleVersion\":\"settings-v1\",\"active\":false}" : Version;
        using var request = Request(body, suffix);
        request.RequestUri = new Uri($"/api/v1/ai/scheduled-tasks/{Guid.Empty:D}" + suffix, UriKind.Relative);
        using var response = await client.SendAsync(request);
        await Problem(response, 400, "ai_scheduled_task_invalid");
        Assert.Equal(0, probe.Calls); Assert.Equal(0, probe.Reads); Assert.Equal(0, probe.Effects);
    }

    [Theory]
    // Native media matching can return 415 before the GUID route constraint rejects this candidate.
    [InlineData("/api/v1/ai/scheduled-tasks/not-a-guid", HttpStatusCode.UnsupportedMediaType)]
    [InlineData("/api/v1/ai/scheduled-tasks/d7900000-0000-4000-8000-000000000002/run-later", HttpStatusCode.NotFound)]
    [InlineData("/api/v1/ai/scheduled-tasks/d7900000-0000-4000-8000-000000000002/manager", HttpStatusCode.NotFound)]
    [InlineData("/api/v1/ai/scheduled-tasks-unrelated/d7900000-0000-4000-8000-000000000002", HttpStatusCode.NotFound)]
    public async Task Privacy_leaf_does_not_claim_unrelated_invalid_or_unpublished_routes(string path, HttpStatusCode expected)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        { Content = new StringContent(Create, Encoding.UTF8, "text/plain") };
        using var response = await client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
        Assert.Null(response.Headers.CacheControl);
        Assert.Empty(response.Headers.Pragma);
        Assert.Equal(0, probe.Calls); Assert.Equal(0, probe.Reads); Assert.Equal(0, probe.Effects);
    }

    [Theory]
    [InlineData("", 201, "1", AiScheduledTaskStateV1.Active)]
    [InlineData("/update", 200, "9007199254740994", AiScheduledTaskStateV1.Paused)]
    [InlineData("/pause", 200, "9007199254740994", AiScheduledTaskStateV1.Paused)]
    [InlineData("/close", 200, "9007199254740994", AiScheduledTaskStateV1.Closed)]
    public async Task Commands_forward_exact_native_CAS_and_server_metadata_without_a_human_read(string suffix, int status, string version, AiScheduledTaskStateV1 state)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        var body = suffix == "" ? Create : suffix == "/update" ? "{\"expectedVersion\":\"9007199254740993\",\"purpose\":\"work.morning-summary.v1\",\"effect\":1,\"scheduleVersion\":\"settings-v1\",\"active\":false}" : Version;
        using var request = Request(body, suffix); using var response = await client.SendAsync(request);
        Assert.Equal(status, (int)response.StatusCode); NoStore(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(["task", "isReplay", "originalCorrelationId"], json.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        var task = json.RootElement.GetProperty("task");
        Assert.Equal(version, task.GetProperty("version").GetString()); Assert.Equal((int)state, task.GetProperty("state").GetInt32());
        Assert.Equal(TestCompanyIds.CompanyA, task.GetProperty("companyId").GetGuid());
        Assert.Equal(probe.Actor, task.GetProperty("ownerActorId").GetString());
        Assert.Equal(At, task.GetProperty("createdAtUtc").GetDateTimeOffset());
        Assert.False(json.RootElement.GetProperty("isReplay").GetBoolean()); Assert.False(response.Headers.Contains("Idempotency-Replayed"));
        Assert.Equal("SENTETIK-original-key", probe.Metadata!.IdempotencyKey);
        Assert.Equal("SENTETIK-correlation-A", probe.Metadata.CorrelationId);
        Assert.Equal(suffix == "" ? (long?)null : 9007199254740993L, probe.Expected);
        Assert.Equal(1, probe.Calls); Assert.Equal(1, probe.Effects); Assert.Equal(0, probe.Reads);
    }

    [Fact]
    public async Task Read_projects_all_ten_fields_and_max_Int64_without_modifying_native_numeric_wire()
    {
        var probe = new Probe { ReadVersion = long.MaxValue }; using var host = Host(probe); using var client = Client(host);
        using var response = await client.GetAsync(Path); Assert.Equal(HttpStatusCode.OK, response.StatusCode); NoStore(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(["companyId", "taskId", "ownerActorId", "purpose", "effect", "state", "version", "scheduleVersion", "createdAtUtc", "updatedAtUtc"],
            json.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(long.MaxValue.ToString(CultureInfo.InvariantCulture), json.RootElement.GetProperty("version").GetString());
        using var native = JsonDocument.Parse(JsonSerializer.Serialize(probe.ReadView, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(JsonValueKind.Number, native.RootElement.GetProperty("version").ValueKind);
        Assert.Equal(long.MaxValue, native.RootElement.GetProperty("version").GetInt64());
        Assert.Equal(1, probe.Reads); Assert.Equal(0, probe.Calls);
    }

    [Theory]
    [InlineData("{\"expectedVersion\":1}", "/pause")]
    [InlineData("{\"expectedVersion\":null}", "/close")]
    [InlineData("{\"expectedVersion\":\"1\",\"purpose\":\"work.morning-summary.v1\",\"effect\":1,\"scheduleVersion\":\"settings-v1\",\"active\":null}", "/update")]
    [InlineData("{\"expectedVersion\":\"1\",\"purpose\":\"work.morning-summary.v1\",\"effect\":1,\"scheduleVersion\":\"settings-v1\",\"active\":\"false\"}", "/update")]
    public async Task Update_and_state_commands_preserve_explicit_JSON_member_types(string body, string suffix)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        using var request = Request(body, suffix); using var response = await client.SendAsync(request);
        await Problem(response, 400, "ai_scheduled_task_invalid"); Assert.Equal(0, probe.Calls);
    }

    [Fact]
    public async Task Same_key_with_a_different_native_command_is_conflict_and_never_a_second_effect()
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        using (var first = Request(Create)) using (var response = await client.SendAsync(first)) Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var changed = Request("{\"expectedVersion\":\"1\"}", "/pause"); using var conflict = await client.SendAsync(changed);
        await Problem(conflict, 409, "ai_scheduled_task_idempotency_conflict");
        Assert.Equal(2, probe.Calls); Assert.Equal(1, probe.Effects); Assert.Equal(0, probe.Reads);
    }

    [Fact]
    public async Task Final_read_feature_loss_releases_no_task_and_cannot_be_treated_as_a_successful_read()
    {
        var probe = new Probe(); probe.After = () => probe.Feature = false;
        using var host = Host(probe); using var client = Client(host); using var response = await client.GetAsync(Path);
        await Problem(response, 503, ErpProblemCodes.ServiceUnavailable);
        Assert.Equal(1, probe.Reads); Assert.Equal(0, probe.Calls); Assert.Equal(0, probe.Effects);
    }

    [Theory]
    [InlineData(401, ErpProblemCodes.AuthenticationRequired)] [InlineData(403, ErpProblemCodes.Forbidden)]
    [InlineData(503, ErpProblemCodes.ServiceUnavailable)]
    public async Task Native_refusals_expose_only_safe_platform_codes(int status, string code)
    {
        var probe = new Probe { Status = status }; using var host = Host(probe); using var client = Client(host);
        using var request = Request(Create); using var response = await client.SendAsync(request);
        await Problem(response, status, code); Assert.Equal(1, probe.Calls); Assert.Equal(0, probe.Effects);
    }

    [Theory]
    [InlineData("ai_scheduled_task_version_conflict")] [InlineData("ai_scheduled_task_active_limit")]
    [InlineData("ai_scheduled_task_purpose_changed")] [InlineData("ai_scheduled_task_closed")]
    public async Task Exact_native_conflict_codes_are_preserved_without_a_false_success(string code)
    {
        var probe = new Probe { Status = 409, Code = code }; using var host = Host(probe); using var client = Client(host);
        using var request = Request(Create); using var response = await client.SendAsync(request);
        await Problem(response, 409, code); Assert.Equal(1, probe.Calls); Assert.Equal(0, probe.Effects);
    }

    [Theory]
    [InlineData("company")] [InlineData("actor")] [InlineData("id")] [InlineData("version")]
    [InlineData("correlation")] [InlineData("run")]
    public async Task Malformed_native_receipt_is_suppressed_after_the_controlled_effect_without_claiming_rollback(string fault)
    {
        var probe = new Probe { Fault = fault }; using var host = Host(probe); using var client = Client(host);
        using var request = Request(Create); using var response = await client.SendAsync(request);
        await Problem(response, 503, ErpProblemCodes.ServiceUnavailable);
        Assert.Equal(1, probe.Effects); Assert.Equal(1, probe.Calls); Assert.Equal(0, probe.Reads);
    }

    [Fact]
    public async Task Post_effect_feature_loss_is_unknown_then_original_key_recovers_original_result_and_correlation_without_GET()
    {
        var probe = new Probe(); probe.After = () => probe.Feature = false;
        using var host = Host(probe); using var client = Client(host);
        using (var first = Request(Create)) using (var response = await client.SendAsync(first))
            await Problem(response, 503, ErpProblemCodes.ServiceUnavailable);
        Assert.Equal(1, probe.Effects);
        probe.Feature = true; probe.After = null; probe.ReadVersion = 19; // Current state must not replace the retained command answer.
        using var retry = Request(Create); retry.Headers.Remove("X-Correlation-Id"); retry.Headers.Add("X-Correlation-Id", "SENTETIK-correlation-B");
        using var replay = await client.SendAsync(retry); Assert.Equal(HttpStatusCode.Created, replay.StatusCode); NoStore(replay);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal("SENTETIK-correlation-A", Assert.Single(replay.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        using var json = JsonDocument.Parse(await replay.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("isReplay").GetBoolean());
        Assert.Equal("1", json.RootElement.GetProperty("task").GetProperty("version").GetString());
        Assert.Equal("SENTETIK-correlation-A", json.RootElement.GetProperty("originalCorrelationId").GetString());
        Assert.Equal(2, probe.Calls); Assert.Equal(1, probe.Effects); Assert.Equal(0, probe.Reads);
    }

    [Fact]
    public async Task Own_task_discovery_returns_actual_native_identity_without_owner_selector_or_writes()
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        using var response = await client.GetAsync("/api/v1/ai/scheduled-tasks?offset=0&take=20");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); NoStore(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var item = Assert.Single(json.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(Id, item.GetProperty("taskId").GetGuid());
        Assert.Equal("1", item.GetProperty("version").GetString());
        Assert.Equal(1, probe.Reads); Assert.Equal(0, probe.Calls); Assert.Equal(0, probe.Effects);
    }

    [Theory]
    [InlineData("ownerActorId=SENTETIK-other")] [InlineData("companyId=other")]
    [InlineData("offset=-1")] [InlineData("offset=01")] [InlineData("take=101")] [InlineData("take=0")]
    [InlineData("take=20&take=20")]
    public async Task Own_task_discovery_rejects_scope_selectors_and_noncanonical_or_unbounded_pages(string query)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        using var response = await client.GetAsync("/api/v1/ai/scheduled-tasks?" + query);
        await Problem(response, 400, "ai_scheduled_task_invalid"); Assert.Equal(0, probe.Reads);
    }

    private static string RunBody(string version = "9007199254740993", string? slot = null) => JsonSerializer.Serialize(new
    { expectedVersion = version, slotUtc = slot ?? At.ToString("O", CultureInfo.InvariantCulture), scheduleVersion = "settings-v1" });

    [Fact]
    public async Task Explicit_current_owner_read_run_preserves_exact_slot_version_and_original_replay_receipt()
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        using (var request = Request(RunBody(), "/run-current")) using (var response = await client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode); NoStore(response);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("9007199254740993", json.RootElement.GetProperty("task").GetProperty("version").GetString());
            Assert.Equal("9007199254740993", json.RootElement.GetProperty("run").GetProperty("taskVersion").GetString());
            Assert.Equal(At, probe.Run!.SlotUtc); Assert.Equal("settings-v1", probe.Run.ScheduleVersion);
        }
        using var retry = Request(RunBody(), "/run-current"); retry.Headers.Remove("X-Correlation-Id");
        retry.Headers.Add("X-Correlation-Id", "SENTETIK-retry");
        using var replay = await client.SendAsync(retry);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode); NoStore(replay);
        Assert.Equal("SENTETIK-correlation-A", Assert.Single(replay.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        Assert.Equal(2, probe.Calls); Assert.Equal(1, probe.Effects); Assert.Equal(0, probe.Reads);
    }

    [Theory]
    [InlineData("client-owner")] [InlineData("numeric-version")] [InlineData("invalid-slot")]
    [InlineData("non-utc-slot")] [InlineData("null-schedule")] [InlineData("duplicate-slot")]
    public async Task Run_accepts_only_the_exact_current_owner_read_contract_before_dispatch(string fault)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        var body = fault switch
        {
            "client-owner" => RunBody().Insert(1, "\"ownerActorId\":\"SENTETIK-other\","),
            "numeric-version" => RunBody().Replace("\"9007199254740993\"", "9007199254740993", StringComparison.Ordinal),
            "invalid-slot" => RunBody(slot: "2026-11-28"),
            "non-utc-slot" => RunBody(slot: At.ToOffset(TimeSpan.FromHours(3)).ToString("O", CultureInfo.InvariantCulture)),
            "null-schedule" => RunBody().Replace("\"settings-v1\"", "null", StringComparison.Ordinal),
            _ => RunBody().Insert(1, "\"slotUtc\":\"duplicate\",")
        };
        using var request = Request(body, "/run-current"); using var response = await client.SendAsync(request);
        await Problem(response, 400, "ai_scheduled_task_invalid"); Assert.Equal(0, probe.Calls);
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)]
    public async Task Explicit_run_does_not_enable_either_AI_gate(bool global, bool feature)
    {
        var probe = new Probe { Global = global, Feature = feature }; using var host = Host(probe); using var client = Client(host);
        using var request = Request(RunBody(), "/run-current"); using var response = await client.SendAsync(request);
        await Problem(response, 503, ErpProblemCodes.ServiceUnavailable); Assert.Equal(0, probe.Calls);
    }

    [Fact]
    public async Task Run_post_effect_feature_loss_remains_unknown_and_retry_recovers_only_the_original_receipt()
    {
        var probe = new Probe(); probe.After = () => probe.Feature = false;
        using var host = Host(probe); using var client = Client(host);
        using (var request = Request(RunBody(), "/run-current")) using (var response = await client.SendAsync(request))
            await Problem(response, 503, ErpProblemCodes.ServiceUnavailable);
        Assert.Equal(1, probe.Effects);
        probe.Feature = true; probe.After = null;
        using var retry = Request(RunBody(), "/run-current");
        using var replay = await client.SendAsync(retry); Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal(2, probe.Calls); Assert.Equal(1, probe.Effects); Assert.Equal(0, probe.Reads);
    }

    [Theory]
    [InlineData("company")] [InlineData("actor")] [InlineData("task")]
    [InlineData("version")] [InlineData("slot")] [InlineData("schedule")]
    [InlineData("outcome")] [InlineData("empty-source")] [InlineData("recorded-offset")]
    public async Task Run_receipt_must_bind_to_the_exact_current_command_without_disclosing_foreign_or_unknown_results(string fault)
    {
        var probe = new Probe { RunFault = fault }; using var host = Host(probe); using var client = Client(host);
        using var request = Request(RunBody(), "/run-current"); using var response = await client.SendAsync(request);
        await Problem(response, 503, ErpProblemCodes.ServiceUnavailable);
        Assert.Equal(1, probe.Calls); Assert.Equal(1, probe.Effects); Assert.Equal(0, probe.Reads);
    }

    [Theory]
    [InlineData("ai_scheduled_task_slot_already_recorded")] [InlineData("ai_scheduled_task_not_active")]
    [InlineData("ai_scheduled_task_schedule_changed")] [InlineData("ai_scheduled_task_version_conflict")]
    public async Task Native_run_refusals_remain_conflicts_without_fabricated_execution(string code)
    {
        var probe = new Probe { Status = 409, Code = code }; using var host = Host(probe); using var client = Client(host);
        using var request = Request(RunBody(), "/run-current"); using var response = await client.SendAsync(request);
        await Problem(response, 409, code); Assert.Equal(1, probe.Calls); Assert.Equal(0, probe.Effects);
    }

    [Theory]
    [InlineData("ready", 200, 1)]
    [InlineData("missing", 204, 1)]
    [InlineData("foreign", 503, 1)]
    [InlineData("off", 503, 0)]
    [InlineData("late-off", 503, 1)]
    [InlineData("denied", 403, 1)]
    public async Task Current_owner_summary_route_revalidates_flags_scope_and_source_without_writing(string fault, int status, int reads)
    {
        var probe = new Probe { Summary = fault != "missing", Feature = fault != "off",
            Fault = fault == "foreign" ? "company" : null, Status = fault == "denied" ? 403 : null };
        if (fault == "late-off") probe.After = () => probe.Feature = false;
        using var host = Host(probe); using var client = Client(host);
        using var response = await client.GetAsync(Path + "/summary");
        Assert.Equal(status, (int)response.StatusCode);
        // Cache directives are unordered; the native parser may serialize no-store before private.
        // Reuse the stronger transport check, including pragma and absence of cache validators.
        NoStore(response);
        if (status == 200)
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("9007199254740993", document.RootElement.GetProperty("taskVersion").GetString());
            Assert.Equal("SENTETIK kaynaklı özet [1]", document.RootElement.GetProperty("summary").GetProperty("text").GetString());
        }
        else Assert.DoesNotContain("SENTETIK kaynaklı özet", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(reads, probe.Reads); Assert.Equal(0, probe.Calls); Assert.Equal(0, probe.Effects);
    }

    private WebApplicationFactory<Program> Host(Probe probe) => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.RemoveAll<IAiScheduledTaskServiceV1>();
        services.AddScoped<IAiScheduledTaskServiceV1>(p => new ScopedOwner(probe, p.GetRequiredService<ICompanyContext>(), p.GetRequiredService<ICurrentUser>()));
        services.RemoveAll<IOptions<AiRuntimeOptions>>(); services.AddSingleton<IOptions<AiRuntimeOptions>>(new Runtime(probe));
        services.RemoveAll<IOptions<AiScheduledTaskApiOptions>>(); services.AddSingleton<IOptions<AiScheduledTaskApiOptions>>(new Feature(probe));
    }));
    private static HttpClient Client(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient(); client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", TestCompanyIds.CompanyA.ToString("D")); return client;
    }
    private static HttpRequestMessage Request(string body, string suffix = "")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Path + suffix) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Idempotency-Key", "SENTETIK-original-key"); request.Headers.Add("X-Correlation-Id", "SENTETIK-correlation-A"); return request;
    }
    private static void NoStore(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl!.Private); Assert.True(response.Headers.CacheControl.NoStore);
        Assert.Contains(response.Headers.Pragma, value => value.Name == "no-cache");
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Content.Headers.LastModified);
        Assert.Null(response.Content.Headers.Expires);
    }
    private static async Task Problem(HttpResponseMessage response, int status, string code)
    {
        Assert.Equal(status, (int)response.StatusCode); NoStore(response);
        var body = await response.Content.ReadAsStringAsync(); using var json = JsonDocument.Parse(body);
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
        Assert.False(json.RootElement.TryGetProperty("task", out _)); Assert.False(json.RootElement.TryGetProperty("run", out _));
        Assert.DoesNotContain("SENTETIK-private-code", body, StringComparison.Ordinal); Assert.False(response.Headers.Contains("Idempotency-Replayed"));
    }
    private sealed class Runtime(Probe probe) : IOptions<AiRuntimeOptions>
    { public AiRuntimeOptions Value => new() { Enabled = probe.Global }; }
    private sealed class Feature(Probe probe) : IOptions<AiScheduledTaskApiOptions>
    { public AiScheduledTaskApiOptions Value => new() { Enabled = probe.Feature }; }
    private sealed class Probe
    {
        public bool Global = true, Feature = true, Summary;
        public int Calls, Reads, Effects;
        public int? Status;
        public string? Code, Fault, Actor, RunFault;
        public long? Expected;
        public long ReadVersion = 1;
        public AiScheduledTaskMetadataV1? Metadata;
        public AiScheduledTaskRunRequestV1? Run;
        public AiScheduledTaskViewV1? ReadView;
        public Action? After;
        public readonly Dictionary<string, (string Body, AiScheduledTaskResponseV1 Result)> Commands = [];
    }
    private sealed class ScopedOwner(Probe probe, ICompanyContext company, ICurrentUser user) : IAiScheduledTaskServiceV1
    {
        private AiScheduledTaskViewV1 View(Guid id, long version, AiScheduledTaskStateV1 state) => new(company.CompanyId, id, user.UserId!,
            AiScheduledTaskPurposesV1.MorningSummary, AiScheduledTaskEffectV1.Read, state, version, "settings-v1", At, At);
        public async Task<AiScheduledTaskPageV1> ReadOwnPageAsync(int offset, int take, CancellationToken token = default)
        {
            var value = await ReadOwnAsync(Id, token);
            return new(offset == 0 && value is not null ? [value] : [], false);
        }
        public Task<AiScheduledTaskRunReceiptV1?> ReadOwnLatestSummaryAsync(Guid taskId, CancellationToken token = default)
        {
            probe.Reads++;
            if (probe.Status is { } status) throw new AiScheduledTaskException(status, "SENTETIK-private-code");
            AiScheduledTaskRunReceiptV1? result = probe.Summary ? new(
                probe.Fault == "company" ? TestCompanyIds.CompanyB : company.CompanyId, taskId, user.UserId!, 9007199254740993,
                At, "settings-v1", "summarized", Id, At, new("SENTETIK kaynaklı özet [1]", new string('a', 64),
                    new("work.scheduled-morning-summary", "v1", "work.digest", Id, "Sabah iş özeti", new string('a', 64), At), "ai.gateway-policy:7")) : null;
            probe.After?.Invoke();
            return Task.FromResult(result);
        }
        public Task<AiScheduledTaskViewV1?> ReadOwnAsync(Guid taskId, CancellationToken token = default)
        {
            probe.Reads++; probe.Actor = user.UserId; probe.ReadView = View(taskId, probe.ReadVersion, AiScheduledTaskStateV1.Active);
            probe.After?.Invoke(); return Task.FromResult<AiScheduledTaskViewV1?>(probe.ReadView);
        }
        private Task<AiScheduledTaskResponseV1> Command(string action, Guid id, long? expected, AiScheduledTaskStateV1 state,
            AiScheduledTaskDefinitionV1? definition, AiScheduledTaskMetadataV1 metadata, AiScheduledTaskRunRequestV1? run = null)
        {
            probe.Calls++; probe.Actor = user.UserId; probe.Metadata = metadata; probe.Expected = expected;
            if (probe.Status is { } status) throw new AiScheduledTaskException(status, probe.Code ?? "SENTETIK-private-code");
            var body = JsonSerializer.Serialize(new { action, id, expected, definition, state, run });
            if (probe.Commands.TryGetValue(metadata.IdempotencyKey, out var retained))
            {
                if (retained.Body != body) throw new AiScheduledTaskException(409, "ai_scheduled_task_idempotency_conflict");
                return Task.FromResult(retained.Result with { IsReplay = true });
            }
            probe.Effects++;
            var view = View(id, expected is { } version ? run is null ? checked(version + 1) : version : 1, state);
            view = probe.Fault switch { "company" => view with { CompanyId = TestCompanyIds.CompanyB }, "actor" => view with { OwnerActorId = Guid.NewGuid().ToString() },
                "id" => view with { TaskId = Guid.NewGuid() }, "version" => view with { Version = 2 }, _ => view };
            var result = new AiScheduledTaskResponseV1(action == "create" ? 201 : 200, null, view,
                run is not null ? new(company.CompanyId, id, user.UserId!, run.ExpectedVersion, run.SlotUtc, run.ScheduleVersion, "read", Id, At)
                    : probe.Fault == "run" ? new(company.CompanyId, id, user.UserId!, 1, At, "settings-v1", "read", null, At) : null,
                false, probe.Fault == "correlation" ? "SENTETIK-foreign-correlation" : metadata.CorrelationId);
            if (result.Run is { } receipt && run is not null)
                result = result with { Run = probe.RunFault switch
                {
                    "company" => receipt with { CompanyId = TestCompanyIds.CompanyB },
                    "actor" => receipt with { OwnerActorId = "SENTETIK-other" },
                    "task" => receipt with { TaskId = Guid.NewGuid() },
                    "version" => receipt with { TaskVersion = receipt.TaskVersion + 1 },
                    "slot" => receipt with { SlotUtc = receipt.SlotUtc.AddDays(-1) },
                    "schedule" => receipt with { ScheduleVersion = "SENTETIK-other" },
                    "outcome" => receipt with { Outcome = "sent" },
                    "empty-source" => receipt with { SourceReceiptId = Guid.Empty },
                    "recorded-offset" => receipt with { RecordedAtUtc = receipt.RecordedAtUtc.ToOffset(TimeSpan.FromHours(3)) },
                    _ => receipt
                } };
            probe.Commands.Add(metadata.IdempotencyKey, (body, result)); probe.After?.Invoke(); return Task.FromResult(result);
        }
        public Task<AiScheduledTaskResponseV1> CreateAsync(Guid id, AiScheduledTaskDefinitionV1 definition, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default) => Command("create", id, null, AiScheduledTaskStateV1.Active, definition, metadata);
        public Task<AiScheduledTaskResponseV1> UpdateAsync(Guid id, long expected, AiScheduledTaskDefinitionV1 definition, bool active, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default) => Command("update", id, expected, active ? AiScheduledTaskStateV1.Active : AiScheduledTaskStateV1.Paused, definition, metadata);
        public Task<AiScheduledTaskResponseV1> PauseAsync(Guid id, long expected, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default) => Command("pause", id, expected, AiScheduledTaskStateV1.Paused, null, metadata);
        public Task<AiScheduledTaskResponseV1> CloseAsync(Guid id, long expected, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default) => Command("close", id, expected, AiScheduledTaskStateV1.Closed, null, metadata);
        public Task<AiScheduledTaskResponseV1> ViewForManagerAsync(Guid taskId, string ownerActorId, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default) => throw new NotSupportedException();
        public async Task<AiScheduledTaskResponseV1> CloseForManagerAsync(Guid taskId, string ownerActorId, long expectedVersion, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default)
        {
            var result = await Command("manager-close", taskId, expectedVersion, AiScheduledTaskStateV1.Closed, null, metadata);
            return result with { Task = result.Task is { } task ? task with { OwnerActorId = ownerActorId } : null };
        }
        public Task<AiScheduledTaskManagementPageV1> ReadManagementPageAsync(int offset, int take,
            AiScheduledTaskMetadataV1 metadata, CancellationToken token = default)
        {
            probe.Reads++;
            if (probe.Status is { } status) throw new AiScheduledTaskException(status, "SENTETIK-private-code");
            var task = View(Id, 9007199254740993, AiScheduledTaskStateV1.Active) with { OwnerActorId = "SENTETIK-other-owner" };
            if (probe.Fault == "company") task = task with { CompanyId = TestCompanyIds.CompanyB };
            probe.After?.Invoke();
            return Task.FromResult(new AiScheduledTaskManagementPageV1(offset == 0 ? [new(task, At, null)] : [], false));
        }
        public Task<AiScheduledTaskResponseV1> RunCurrentAsync(Guid taskId, AiScheduledTaskRunRequestV1 request, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default)
        { probe.Run = request; return Command("run-current", taskId, request.ExpectedVersion, AiScheduledTaskStateV1.Active, null, metadata, request); }
    }
}
