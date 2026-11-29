using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.OrganizationRuntime;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.CompanySetup;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Domain.Companies;
using GoymenERP.Modules.Organization.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class OrganizationRuntimeSeedSqlServerRelationalAcceptanceTests
{
    private const string SetupStatusPath = "/api/v1/organization/company-setup/status?pageIndex=";
    private static readonly JsonSerializerOptions StatusJson = new(JsonSerializerDefaults.Web);

    [SqlServerFact]
    public async Task Setup_status_refuses_company_role_without_explicit_group_authority_and_has_no_setup_effect()
    {
        var connection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(connection);
        try
        {
            using var client = factory.CreateClientFor(TestUsers.CompanyA, TestCompanyIds.CompanyA);
            using var live = await client.GetAsync("/health/live"); Assert.Equal(HttpStatusCode.OK, live.StatusCode);
            var before = await SetupReadEffectsAsync(factory);
            using var denied = await client.GetAsync(SetupStatusPath + "0");
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("no-store", denied.Headers.CacheControl?.ToString());
            Assert.Equal(before, await SetupReadEffectsAsync(factory));
        }
        finally { await factory.DisposeAsync(); await DropDatabaseAsync(connection, factory.DatabaseName); }
    }

    [SqlServerFact]
    public async Task Setup_status_reads_actual_pending_and_active_pages_versions_without_granting_operational_company_access()
    {
        var connection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(connection);
        try
        {
            using var client = factory.CreateClientFor(TestUsers.CompanyA, TestCompanyIds.CompanyA);
            using var live = await client.GetAsync("/health/live"); Assert.Equal(HttpStatusCode.OK, live.StatusCode);
            Guid actor, assignmentId; var pendingId = Guid.NewGuid();
            await using (var fixture = factory.Services.CreateAsyncScope())
            {
                var identity = fixture.ServiceProvider.GetRequiredService<IdentityDbContext>();
                actor = (await identity.ExternalIdentities.SingleAsync(x => x.Issuer == BootstrapIdentityOptions.Issuer && x.Subject == TestUsers.CompanyA)).UserId;
                assignmentId = Guid.NewGuid();
                // Explicit disposable SQL fixture only, never a runtime grant derived from a company role.
                identity.CompanySetupGroupAssignments.Add(new CompanySetupGroupAssignment(assignmentId, actor,
                    (int)CompanySetupGroupOperationV1.AssignFirstAdmin, Guid.NewGuid(), "SENTETIK setup read fixture", DateTimeOffset.UtcNow.AddDays(-1), null));
                await identity.SaveChangesAsync();
                var organization = fixture.ServiceProvider.GetRequiredService<OrganizationDbContext>();
                using (fixture.ServiceProvider.GetRequiredService<OrganizationBootstrapWriteScope>().BeginBootstrapWrite())
                {
                    for (var i = 0; i < 26; i++) organization.Companies.Add(new Company(Guid.NewGuid(), $"ZZ-STATUS-{i:D2}", "SENTETIK active setup row", null, true, false));
                    organization.Companies.Add(Company.OpenPending(pendingId, "ZZ-STATUS-PENDING", "SENTETIK pending setup row", "9000000033", actor, DateTimeOffset.UtcNow));
                    await organization.SaveChangesAsync();
                }
            }
            var before = await SetupReadEffectsAsync(factory);
            var all = new List<CompanySetupStatusItemV1>();
            for (var page = 0; ; page++)
            {
                using var response = await client.GetAsync(SetupStatusPath + page.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
                var result = (await response.Content.ReadFromJsonAsync<CompanySetupStatusV1>(StatusJson))!;
                Assert.Equal(page, result.PageIndex); Assert.InRange(result.Items.Count, 1, 25);
                all.AddRange(result.Items);
                if (!result.HasMore) break;
                Assert.Equal(25, result.Items.Count);
                Assert.True(page < 10, "Disposable fixture must not require an unbounded page loop.");
            }
            await using (var read = factory.Services.CreateAsyncScope())
            {
                var actual = await read.ServiceProvider.GetRequiredService<OrganizationDbContext>().Companies.AsNoTracking()
                    .OrderBy(row => row.Code).ThenBy(row => row.Id).Select(row => new { row.Id, row.Code, row.LifecycleState, row.Version }).ToListAsync();
                Assert.Equal(actual.Select(row => row.Id), all.Select(row => row.CompanyId));
                foreach (var row in actual)
                {
                    var projected = Assert.Single(all, item => item.CompanyId == row.Id);
                    Assert.Equal((row.Code, row.LifecycleState, row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        (projected.Code, projected.LifecycleState, projected.Version));
                }
            }
            Assert.Contains(all, row => row.CompanyId == TestCompanyIds.CompanyB && row.LifecycleState == "Active");
            Assert.Equal(("SetupPending", "1"), (all.Single(row => row.CompanyId == pendingId).LifecycleState, all.Single(row => row.CompanyId == pendingId).Version));
            using (var normal = await client.GetAsync("/api/v1/organization/companies"))
            {
                Assert.Equal(HttpStatusCode.OK, normal.StatusCode);
                using var document = JsonDocument.Parse(await normal.Content.ReadAsStringAsync());
                Assert.Single(document.RootElement.EnumerateArray());
                Assert.Equal(TestCompanyIds.CompanyA, document.RootElement[0].GetProperty("id").GetGuid());
            }
            Assert.Equal(before, await SetupReadEffectsAsync(factory));
            await using (var change = factory.Services.CreateAsyncScope())
            {
                var db = change.ServiceProvider.GetRequiredService<OrganizationDbContext>();
                using (change.ServiceProvider.GetRequiredService<OrganizationBootstrapWriteScope>().BeginBootstrapWrite())
                {
                    Assert.True((await db.Companies.SingleAsync(row => row.Id == pendingId)).CompleteSetup(DateTimeOffset.UtcNow));
                    await db.SaveChangesAsync();
                }
            }
            using (var updated = await client.GetAsync(SetupStatusPath + "1"))
            {
                Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
                var current = (await updated.Content.ReadFromJsonAsync<CompanySetupStatusV1>(StatusJson))!;
                var pending = Assert.Single(current.Items, row => row.CompanyId == pendingId);
                Assert.Equal(("Active", "2"), (pending.LifecycleState, pending.Version));
            }
            await using (var revoke = factory.Services.CreateAsyncScope())
            {
                var db = revoke.ServiceProvider.GetRequiredService<IdentityDbContext>();
                (await db.CompanySetupGroupAssignments.SingleAsync(row => row.Id == assignmentId))
                    .Revoke(Guid.NewGuid(), "SENTETIK revoke setup read", DateTimeOffset.UtcNow);
                await db.SaveChangesAsync();
            }
            var afterFixture = await SetupReadEffectsAsync(factory);
            using var revoked = await client.GetAsync(SetupStatusPath + "0");
            Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
            Assert.Equal(afterFixture, await SetupReadEffectsAsync(factory));
        }
        finally { await factory.DisposeAsync(); await DropDatabaseAsync(connection, factory.DatabaseName); }
    }

    private static async Task<string> SetupReadEffectsAsync(SqlServerRelationalApiFactory factory)
    {
        await using var sql = new SqlConnection(factory.DatabaseConnectionString); await sql.OpenAsync();
        await using var command = sql.CreateCommand();
        command.CommandText = """
            SELECT (SELECT [Id],[Code],[LifecycleState],[Version] FROM [organization].[Companies] ORDER BY [Code],[Id] FOR JSON PATH),
                (SELECT COUNT_BIG(*) FROM [identity].[RoleAssignments]),
                (SELECT COUNT_BIG(*) FROM [identity].[AccessGrantRequests]),
                (SELECT COUNT_BIG(*) FROM [organization].[CompanyOpeningExecutions]),
                (SELECT COUNT_BIG(*) FROM [organization].[CompanySetupOutboxMessages]);
            """;
        await using var reader = await command.ExecuteReaderAsync(); Assert.True(await reader.ReadAsync());
        return reader.GetString(0) + "|" + string.Join("|", Enumerable.Range(1, 4).Select(reader.GetInt64));
    }
}
