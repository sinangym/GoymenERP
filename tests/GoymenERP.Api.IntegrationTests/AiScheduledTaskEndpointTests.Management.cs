using System.Net;
using System.Text.Json;
using GoymenERP.Api.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
        using var host = ManagementHost(probe); using var client = await ManagerClientAsync(host);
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
        var probe = new Probe(); using var host = ManagementHost(probe); using var client = await ManagerClientAsync(host);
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
        var probe = new Probe(); using var host = ManagementHost(probe); using var client = await ManagerClientAsync(host);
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

    [Fact]
    public async Task Oversight_without_native_management_assignment_is_forbidden_before_owner_and_is_not_cacheable()
    {
        var probe = new Probe();
        using var host = ManagementHost(probe);
        using var client = Client(host);
        using var response = await client.GetAsync(ManagementPath);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        NoStore(response);
        Assert.Equal(0, probe.Reads);
        Assert.Equal(0, probe.Calls);
        Assert.Equal(0, probe.Effects);
    }

    // Each management case owns its native Identity database. A synthetic grant must never
    // change the shared factory's default user or another test's negative authorization state.
    private WebApplicationFactory<Program> ManagementHost(Probe probe)
    {
        var databaseName = $"scheduled-management-{Guid.NewGuid():N}";
        return Host(probe).WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            GoymenErpApiFactory.UseInMemoryDatabases(services, databaseName)));
    }

    private static async Task<HttpClient> ManagerClientAsync(WebApplicationFactory<Program> host)
    {
        // Resolve the same bootstrap external identity as the real authentication pipeline;
        // do not manufacture claims or replace the native authorization service.
        await using var scope = host.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var external = await identity.ExternalIdentities.SingleAsync(x =>
            x.Issuer == BootstrapIdentityOptions.Issuer && x.Subject == TestUsers.GroupAdmin);
        var roleId = Guid.NewGuid();
        var role = new RoleDefinition(roleId, $"SENTETIK-SCHEDULED-{roleId:N}", "SENTETIK scheduled management", true);
        role.AddPermission(SettingsAiGatewayPermissionsV1.Manage);
        var assignment = new RoleAssignment(Guid.NewGuid(), external.UserId, roleId,
            TestCompanyIds.CompanyA, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
        assignment.AddScope(AccessScopeType.Company, TestCompanyIds.CompanyA);
        identity.Roles.Add(role);
        identity.RoleAssignments.Add(assignment);
        await identity.SaveChangesAsync();
        return Client(host);
    }

}
