using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Api.Security;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Shell;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-064 over HTTP: the real host, authentication, company context and native grants; in-memory stores, no dispatch.</summary>
public sealed class WorkOutboxRequeueEndpointTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private const string Path = "/api/v1/work/outbox/stuck-deliveries";
    private static readonly Guid Message = Guid.Parse("a6400000-0000-4000-8000-000000000001");

    [Fact]
    public async Task Without_the_permission_both_operations_answer_403_and_the_delivery_stays_poisoned()
    {
        using var host = await HostAsync(grant: false);
        using var client = Client(host, TestCompanyIds.CompanyA);
        using var list = await client.GetAsync(Path);
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        using var requeue = await RequeueAsync(client, "key-1");
        Assert.Equal(HttpStatusCode.Forbidden, requeue.StatusCode);
        Assert.Equal(((int)WorkOutboxDeliveryStatus.Poisoned, 0), await StoredAsync(host));
        using var anonymous = host.CreateClient();
        using var unauthorized = await anonymous.GetAsync(Path);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task Another_company_does_not_list_the_delivery_and_its_requeue_answers_404()
    {
        using var host = await HostAsync(grant: true);
        using var client = Client(host, TestCompanyIds.CompanyB);
        var page = await client.GetFromJsonAsync<JsonElement>(Path);
        Assert.Equal(TestCompanyIds.CompanyB, page.GetProperty("companyId").GetGuid());
        Assert.Equal(0, page.GetProperty("total").GetInt32());
        using var requeue = await RequeueAsync(client, "key-1");
        Assert.Equal(HttpStatusCode.NotFound, requeue.StatusCode);
        Assert.Equal(((int)WorkOutboxDeliveryStatus.Poisoned, 0), await StoredAsync(host));
    }

    [Fact]
    public async Task The_same_command_twice_is_one_requeue_with_a_replayed_answer_and_a_second_key_is_refused()
    {
        using var host = await HostAsync(grant: true);
        using var client = Client(host, TestCompanyIds.CompanyA);
        var item = Assert.Single((await client.GetFromJsonAsync<JsonElement>(Path)).GetProperty("items").EnumerateArray());
        Assert.Equal(("Poisoned", "3"), (item.GetProperty("state").GetString(), item.GetProperty("version").GetString()));

        using var first = await RequeueAsync(client, "key-1");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.False(first.Headers.Contains("Idempotency-Replayed"));
        Assert.True(first.Headers.CacheControl!.NoStore);
        using var second = await RequeueAsync(client, "key-1");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("true", Assert.Single(second.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal("Requeued", (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("state").GetString());
        Assert.Equal(((int)WorkOutboxDeliveryStatus.Failing, 1), await StoredAsync(host));

        using var other = await RequeueAsync(client, "key-2");
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        Assert.Equal(WorkOutboxRequeueProblemCodesV1.NotPoisoned, (await other.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(((int)WorkOutboxDeliveryStatus.Failing, 1), await StoredAsync(host));
    }

    [Theory]
    [InlineData(WorkOutboxDispatcherStatesV1.Off, "Healthy")]
    [InlineData(WorkOutboxDispatcherStatesV1.BlockedMissingConsumer, "Degraded")]
    public async Task A_blocked_dispatcher_is_visible_in_the_health_answer_and_the_list_while_the_application_stays_up(string state, string health)
    {
        using var host = await HostAsync(grant: true, state);
        using var client = Client(host, TestCompanyIds.CompanyA);
        using var live = await client.GetAsync("/health/live");
        Assert.Equal((HttpStatusCode.OK, health), (live.StatusCode, await live.Content.ReadAsStringAsync()));
        Assert.Equal(state, (await client.GetFromJsonAsync<JsonElement>(Path)).GetProperty("dispatcherState").GetString());
    }

    /// <summary>
    /// A person whose only permission is <c>work.outbox.requeue</c>, in company A: the shell offers them the page and the list tells them
    /// that the dispatcher stopped. Without the permission, or in another company, the page is not offered and the server refuses.
    /// </summary>
    [Fact]
    public async Task A_holder_of_the_requeue_permission_alone_is_offered_the_page_and_reads_there_that_the_dispatcher_stopped()
    {
        using var host = await HostAsync(grant: false, WorkOutboxDispatcherStatesV1.BlockedMissingConsumer);
        await GrantAsync(host, TestUsers.NoAssignment, ErpPermissions.WorkOutboxRequeue, TestCompanyIds.CompanyA);
        await GrantAsync(host, TestUsers.NoAssignment, ErpPermissions.WorkTasksComplete, TestCompanyIds.CompanyB);

        using var holder = Client(host, TestCompanyIds.CompanyA, TestUsers.NoAssignment);
        Assert.Equal([WorkShellCapabilityProvider.StuckDeliveriesCapabilityId], await CapabilitiesAsync(holder));
        var page = await holder.GetFromJsonAsync<JsonElement>(Path);
        Assert.Equal((WorkOutboxDispatcherStatesV1.BlockedMissingConsumer, 1), (page.GetProperty("dispatcherState").GetString(), page.GetProperty("total").GetInt32()));

        using var elsewhere = Client(host, TestCompanyIds.CompanyB, TestUsers.NoAssignment);
        using var without = Client(host, TestCompanyIds.CompanyA);
        foreach (var client in new[] { elsewhere, without })
        {
            var offered = await CapabilitiesAsync(client);
            Assert.NotEmpty(offered);
            Assert.DoesNotContain(WorkShellCapabilityProvider.StuckDeliveriesCapabilityId, offered);
            using var list = await client.GetAsync(Path);
            using var requeue = await RequeueAsync(client, "key-1");
            Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (list.StatusCode, requeue.StatusCode));
        }

        Assert.Equal(((int)WorkOutboxDeliveryStatus.Poisoned, 0), await StoredAsync(host));
    }

    private static async Task<string[]> CapabilitiesAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/shell/capabilities");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return [.. (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("capabilities").EnumerateArray()
            .Select(item => item.GetString()!)];
    }

    private sealed record State(string Value) : IWorkOutboxDispatcherStateV1
    {
        string IWorkOutboxDispatcherStateV1.State => Value;
    }

    private static async Task<HttpResponseMessage> RequeueAsync(HttpClient client, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path + "/requeue")
        {
            Content = JsonContent.Create(new { consumerName = "sentetik.consumer", messageId = Message, expectedVersion = "3", reason = "SENTETIK" }),
        };
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request);
    }

    /// <summary>The delivery's status and how many requeue audit events exist.</summary>
    private static async Task<(int Status, int Audited)> StoredAsync(WebApplicationFactory<Program> host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
        var work = scope.ServiceProvider.GetRequiredService<WorkDbContext>();
        return ((await work.OutboxDeliveries.AsNoTracking().SingleAsync()).Status,
            await work.Set<AuditEvent>().CountAsync(row => row.EventType == "work.outbox-delivery.requeued.v1"));
    }

    /// <summary>A host with databases of its own, one poisoned delivery of company A and, when asked, the grant in both companies.</summary>
    private async Task<WebApplicationFactory<Program>> HostAsync(bool grant, string state = WorkOutboxDispatcherStatesV1.Off)
    {
        var databaseName = $"outbox-requeue-{Guid.NewGuid():N}";
        var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            GoymenErpApiFactory.UseInMemoryDatabases(services, databaseName);
            services.AddSingleton<IWorkOutboxDispatcherStateV1>(new State(state));
        }));
        using (host.CreateClient()) { }
        await using var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
        var work = scope.ServiceProvider.GetRequiredService<WorkDbContext>();
        var at = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
        work.OutboxDeliveries.Add(new WorkOutboxDeliveryRow
        {
            CompanyId = TestCompanyIds.CompanyA, SourceName = "sentetik", ConsumerName = "sentetik.consumer", MessageId = Message,
            EventType = "sentetik.event.v1", SchemaVersion = 1, PayloadSha256 = new string('a', 64),
            Status = (int)WorkOutboxDeliveryStatus.Poisoned, AttemptCount = 3, FirstAttemptAtUtc = at, LastAttemptAtUtc = at,
            LastErrorCode = "consumer_failed",
        });
        await work.SaveChangesAsync();
        if (grant)
        {
            await GrantAsync(host, TestUsers.GroupAdmin, ErpPermissions.WorkOutboxRequeue, TestCompanyIds.CompanyA, TestCompanyIds.CompanyB);
        }

        return host;
    }

    private static async Task GrantAsync(WebApplicationFactory<Program> host, string subject, string permission, params Guid[] companies)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var user = await identity.ExternalIdentities.SingleOrDefaultAsync(x => x.Issuer == BootstrapIdentityOptions.Issuer && x.Subject == subject);
        if (user is null)
        {
            var account = new UserAccount(Guid.NewGuid(), "SENTETIK " + subject, null);
            user = new ExternalIdentityLink(Guid.NewGuid(), account.Id, BootstrapIdentityOptions.Issuer, subject);
            identity.Users.Add(account);
            identity.ExternalIdentities.Add(user);
            await identity.SaveChangesAsync();
        }

        var role = new RoleDefinition(Guid.NewGuid(), $"SENTETIK-{permission}", "SENTETIK " + permission, true);
        role.AddPermission(permission);
        identity.Roles.Add(role);
        foreach (var company in companies)
        {
            var assignment = new RoleAssignment(Guid.NewGuid(), user.UserId, role.Id, company, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
            assignment.AddScope(AccessScopeType.Company, company);
            identity.RoleAssignments.Add(assignment);
        }

        await identity.SaveChangesAsync();
    }

    private static HttpClient Client(WebApplicationFactory<Program> host, Guid company, string user = TestUsers.GroupAdmin)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", user);
        client.DefaultRequestHeaders.Add("X-Company-Id", company.ToString("D"));
        return client;
    }
}
