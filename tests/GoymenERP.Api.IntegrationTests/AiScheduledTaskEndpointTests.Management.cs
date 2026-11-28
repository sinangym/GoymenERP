using System.Net;
using System.Text.Json;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiScheduledTaskEndpointTests
{
    private const string ManagementPath = "/api/v1/ai/scheduled-task-management";

    [Theory]
    [InlineData("ready", 200, 1)]
    [InlineData("off", 503, 0)]
    [InlineData("late-off", 503, 1)]
    [InlineData("foreign", 503, 1)]
    [InlineData("denied", 403, 1)]
    public async Task Native_oversight_HTTP_returns_only_company_metadata_after_fresh_flags_and_authority(string fault, int status, int reads)
    {
        var probe = new Probe { Feature = fault != "off", Fault = fault == "foreign" ? "company" : null,
            Status = fault == "denied" ? 403 : null };
        if (fault == "late-off") probe.After = () => probe.Feature = false;
        using var host = Host(probe); using var client = Client(host);
        using var response = await client.GetAsync(ManagementPath + "?offset=0&take=20");
        Assert.Equal(status, (int)response.StatusCode); NoStore(response);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"summary\":", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ReceiptJson", body, StringComparison.Ordinal);
        if (status == 200)
        {
            using var json = JsonDocument.Parse(body);
            var item = Assert.Single(json.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal("SENTETIK-other-owner", item.GetProperty("task").GetProperty("ownerActorId").GetString());
            Assert.Equal("9007199254740993", item.GetProperty("task").GetProperty("version").GetString());
            Assert.Equal(3, item.EnumerateObject().Count());
        }
        else Assert.DoesNotContain("SENTETIK-other-owner", body, StringComparison.Ordinal);
        Assert.Equal(reads, probe.Reads); Assert.Equal(0, probe.Calls);
    }

    [Theory]
    [InlineData("numeric")]
    [InlineData("unknown")]
    [InlineData("duplicate")]
    public async Task Oversight_close_rejects_noncanonical_or_unknown_fields_before_native_owner(string fault)
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        var body = "{\"ownerActorId\":\"SENTETIK-other-owner\",\"expectedVersion\":\"9007199254740993\"}";
        body = fault switch {
            "numeric" => body.Replace("\"9007199254740993\"", "9007199254740993", StringComparison.Ordinal),
            "unknown" => body.Insert(1, "\"summary\":\"private\","),
            _ => body.Insert(1, "\"ownerActorId\":\"other\",")
        };
        using var request = Request(body);
        request.RequestUri = new Uri(ManagementPath + $"/{Id:D}/close", UriKind.Relative);
        using var response = await client.SendAsync(request);
        await Problem(response, 400, "ai_scheduled_task_invalid"); Assert.Equal(0, probe.Calls);
    }

    [Fact]
    public async Task Oversight_close_preserves_native_original_command_key_and_textual_version_on_retry()
    {
        var probe = new Probe(); using var host = Host(probe); using var client = Client(host);
        const string body = "{\"ownerActorId\":\"SENTETIK-other-owner\",\"expectedVersion\":\"9007199254740993\"}";
        foreach (var replay in new[] { false, true })
        {
            using var request = Request(body);
            request.RequestUri = new Uri(ManagementPath + $"/{Id:D}/close", UriKind.Relative);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode); NoStore(response);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("SENTETIK-other-owner", json.RootElement.GetProperty("task").GetProperty("ownerActorId").GetString());
            Assert.Equal("9007199254740994", json.RootElement.GetProperty("task").GetProperty("version").GetString());
            Assert.Equal(replay, json.RootElement.GetProperty("isReplay").GetBoolean());
            Assert.False(json.RootElement.TryGetProperty("run", out _));
            Assert.Equal("SENTETIK-original-key", probe.Metadata!.IdempotencyKey);
        }
        Assert.Equal(2, probe.Calls); Assert.Equal(1, probe.Effects);
    }
}
