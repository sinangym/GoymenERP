using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Organization.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>İP-15 / FNS-D142 (Sinan #1189 7874130749): real host/SQL evidence for the minimal employee list (SENTETIK only).</summary>
public sealed class OrganizationEmployeeSqlServerRelationalAcceptanceTests
{
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;
    private const string Root = OrganizationEmployeeEndpoints.EmployeesPath;
    private const string Manage = OrganizationEmployeePermissionManifestV1.Manage;
    private const string AuditCount = "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Organization.Employee'";

    [SqlServerFact]
    public async Task Employees_keep_code_versions_user_link_company_and_audit_on_real_sql()
    {
        await using var run = await HostRun.StartAsync();
        var editorSubject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        var viewerSubject = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, ErpPermissions.SalesDraftsRead);
        var otherSubject = await run.GrantAsync(TestUsers.CompanyB, CompanyB, Manage);
        using var editor = run.Client(editorSubject, CompanyA);
        using var viewer = run.Client(viewerSubject, CompanyA);
        using var other = run.Client(otherSubject, CompanyB);
        var member = await run.UserIdAsync(viewerSubject);

        var choices = await run.GetAsync<OrganizationEmployeeUserChoicesViewV1>(editor, OrganizationEmployeeEndpoints.UserChoicesPath);
        Assert.Contains(choices.Users, user => user.Id == member);
        using (var deniedChoices = await viewer.GetAsync(OrganizationEmployeeEndpoints.UserChoicesPath)) Assert.Equal(HttpStatusCode.Forbidden, deniedChoices.StatusCode);
        using (var badQuery = await editor.GetAsync(OrganizationEmployeeEndpoints.UserChoicesPath + "?companyId=" + CompanyB))
            await ProblemAsync(badQuery, HttpStatusCode.BadRequest, OrganizationEmployeeProblemCodesV1.RequestInvalid);
        using (var longQuery = await editor.GetAsync(OrganizationEmployeeEndpoints.UserChoicesPath + "?query=" + new string('a', 101)))
            await ProblemAsync(longQuery, HttpStatusCode.BadRequest, OrganizationEmployeeProblemCodesV1.RequestInvalid);
        Assert.DoesNotContain((await run.GetAsync<OrganizationEmployeeUserChoicesViewV1>(other, OrganizationEmployeeEndpoints.UserChoicesPath)).Users,
            user => user.Id == member);

        var driver = new CreateOrganizationEmployeeRequestV1("SOF-01", "SENTETIK Şoför", null, "SENTETIK işe giriş");
        using (var denied = await viewer.GetAsync(Root)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var denied = await viewer.SendAsync(Json(Root, "denied", driver))) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var badCode = await editor.SendAsync(Json(Root, "bad-code", driver with { Code = "sof 1" })))
            await ProblemAsync(badCode, HttpStatusCode.BadRequest, OrganizationEmployeeProblemCodesV1.RequestInvalid);
        using (var stranger = await editor.SendAsync(Json(Root, "stranger", driver with { Code = "X-1", UserId = Guid.NewGuid() })))
            await ProblemAsync(stranger, HttpStatusCode.Conflict, OrganizationEmployeeProblemCodesV1.UserInvalid);
        // K3-REVIEW-A P3-6: a real active member of ANOTHER company is not a member here.
        var foreignMember = await run.UserIdAsync(otherSubject);
        using (var foreignUser = await editor.SendAsync(Json(Root, "foreign-user", driver with { Code = "X-2", UserId = foreignMember })))
            await ProblemAsync(foreignUser, HttpStatusCode.Conflict, OrganizationEmployeeProblemCodesV1.UserInvalid);
        Assert.Equal(0, await run.CountAsync("SELECT COUNT(*) FROM [organization].[Employees]"));

        await run.CommandAsync(editor, Root, "driver", driver);
        await run.CommandAsync(editor, Root, "driver", driver, replay: true);
        using (var changed = await editor.SendAsync(Json(Root, "driver", driver with { Name = "SENTETIK başka" })))
            await ProblemAsync(changed, HttpStatusCode.Conflict, OrganizationEmployeeProblemCodesV1.IdempotencyConflict);
        using (var duplicate = await editor.SendAsync(Json(Root, "duplicate", driver)))
            await ProblemAsync(duplicate, HttpStatusCode.Conflict, OrganizationEmployeeProblemCodesV1.CodeConflict);
        await run.CommandAsync(editor, Root, "clerk", new CreateOrganizationEmployeeRequestV1("MUH-01", "SENTETIK Muhasebe", member, "SENTETIK"));
        using (var twice = await editor.SendAsync(Json(Root, "twice", new CreateOrganizationEmployeeRequestV1("MUH-02", "SENTETIK İkinci", member, "SENTETIK"))))
            await ProblemAsync(twice, HttpStatusCode.Conflict, OrganizationEmployeeProblemCodesV1.UserAlreadyLinked);

        var list = (await run.ReadAsync(editor)).Employees;
        Assert.Equal(["MUH-01", "SOF-01"], list.Select(row => row.Code));
        Assert.Equal((member, true, "1"), (list[0].UserId!.Value, list[0].Active, list[0].Version));
        Assert.Equal(choices.Users.Single(user => user.Id == member).DisplayName, list[0].UserDisplayName);
        Assert.Null(list[1].UserDisplayName);
        var versions = $"{Root}/{list[1].Id:D}/versions";
        var leave = new RecordOrganizationEmployeeRequestV1("1", "SENTETIK Şoför", null, false, "SENTETIK ayrılış");
        await run.CommandAsync(editor, versions, "leave", leave);
        await run.CommandAsync(editor, versions, "leave", leave, replay: true);
        using (var stale = await editor.SendAsync(Json(versions, "stale", leave)))
            await ProblemAsync(stale, HttpStatusCode.Conflict, OrganizationEmployeeProblemCodesV1.VersionConflict);
        await run.CommandAsync(editor, versions, "noop", leave with { ExpectedVersion = "2" });
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [organization].[Employees]"));
        Assert.Equal(3, await run.CountAsync("SELECT COUNT(*) FROM [organization].[EmployeeVersions]"));
        Assert.Equal(3, await run.CountAsync(AuditCount));

        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [organization].[EmployeeVersions] WHERE [Active] = 0"));
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [organization].[EmployeeVersions] WHERE [UserId] IS NOT NULL"));

        Assert.Empty((await run.ReadAsync(other)).Employees);
        using (var foreign = await other.SendAsync(Json(versions, "foreign", leave with { ExpectedVersion = "2", Active = true })))
            await ProblemAsync(foreign, HttpStatusCode.NotFound, OrganizationEmployeeProblemCodesV1.NotFound);
    }

    [SqlServerFact]
    public async Task The_employee_migration_Down_passes_on_an_empty_store_and_refuses_while_an_employee_exists()
    {
        await using var run = await HostRun.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddEmployees().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        using var client = run.Client(subject, CompanyA);
        await run.CommandAsync(client, Root, "guard", new CreateOrganizationEmployeeRequestV1("SENTETIK", "SENTETIK", null, "SENTETIK"));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52613, refused.Number);
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [organization].[Employees]"));
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [organization].[EmployeeVersions]"));
    }

    /// <summary>
    /// K3-REVIEW-B P2-2 (#1490): the read port Finance will use, on real SQL. By id: Found, Inactive, NotFound. By linked user:
    /// Found or NotFound; another company than the resolved one is refused; two active employees linked to one user (only
    /// possible by bypassing the service) are Unavailable, never a guess.
    /// </summary>
    [SqlServerFact]
    public async Task The_employee_reader_answers_found_inactive_not_found_refuses_another_company_and_fails_closed_on_a_duplicate_link()
    {
        await using var run = await HostRun.StartAsync();
        var editorSubject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        var memberSubject = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, ErpPermissions.SalesDraftsRead);
        using var editor = run.Client(editorSubject, CompanyA);
        var member = await run.UserIdAsync(memberSubject);
        await run.CommandAsync(editor, Root, "linked", new CreateOrganizationEmployeeRequestV1("MUH-01", "SENTETIK Muhasebe", member, "SENTETIK"));
        await run.CommandAsync(editor, Root, "plain", new CreateOrganizationEmployeeRequestV1("SOF-01", "SENTETIK Şoför", null, "SENTETIK"));
        var rows = (await run.ReadAsync(editor)).Employees;
        var linked = rows.Single(row => row.Code == "MUH-01").Id;
        var plain = rows.Single(row => row.Code == "SOF-01").Id;
        await run.CommandAsync(editor, $"{Root}/{plain:D}/versions", "leave",
            new RecordOrganizationEmployeeRequestV1("1", "SENTETIK Şoför", null, false, "SENTETIK ayrılış"));

        await using (var port = run.Reader(CompanyA))
        {
            var found = await port.Value.GetAsync(CompanyA, linked);
            Assert.Equal((OrganizationEmployeeLookupOutcomeV1.Found, "MUH-01", (Guid?)member, 1L),
                (found.Outcome, found.Employee!.Code, found.Employee.UserId, found.Employee.Version));
            var inactive = await port.Value.GetAsync(CompanyA, plain);
            Assert.Equal((OrganizationEmployeeLookupOutcomeV1.Inactive, false), (inactive.Outcome, inactive.Employee!.Active));
            Assert.Equal(OrganizationEmployeeLookupOutcomeV1.NotFound, (await port.Value.GetAsync(CompanyA, Guid.NewGuid())).Outcome);
            var byUser = await port.Value.FindByUserAsync(CompanyA, member);
            Assert.Equal((OrganizationEmployeeLookupOutcomeV1.Found, linked), (byUser.Outcome, byUser.Employee!.Id));
            Assert.Equal(OrganizationEmployeeLookupOutcomeV1.NotFound, (await port.Value.FindByUserAsync(CompanyA, Guid.NewGuid())).Outcome);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => port.Value.GetAsync(CompanyB, linked));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => port.Value.FindByUserAsync(CompanyB, member));
            // İP-15 review (#1500): the list Finance offers holds the active employees only, by code; another company is refused.
            var active = Assert.Single((await port.Value.ListActiveAsync(CompanyA))!);
            Assert.Equal((linked, "MUH-01", (Guid?)member), (active.Id, active.Code, active.UserId));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => port.Value.ListActiveAsync(CompanyB));
        }

        await using (var port = run.Reader(CompanyB))
        {
            Assert.Equal(OrganizationEmployeeLookupOutcomeV1.NotFound, (await port.Value.GetAsync(CompanyB, linked)).Outcome);
            Assert.Empty((await port.Value.ListActiveAsync(CompanyB))!);
        }

        // A second active link to the same user written around the service: the reader refuses to pick one.
        var duplicate = Guid.NewGuid();
        await run.ExecuteAsync($"""
            INSERT INTO [organization].[Employees] ([CompanyId], [Id], [Code], [CreatedAtUtc], [CreatedBy])
            VALUES ('{CompanyA:D}', '{duplicate:D}', 'MUH-02', SYSDATETIMEOFFSET(), N'SENTETIK');
            INSERT INTO [organization].[EmployeeVersions] ([CompanyId], [EmployeeId], [Version], [Name], [UserId], [Active], [RecordedAtUtc], [RecordedBy], [Reason])
            VALUES ('{CompanyA:D}', '{duplicate:D}', 1, N'SENTETIK ikinci', '{member:D}', 1, SYSDATETIMEOFFSET(), N'SENTETIK', N'SENTETIK');
            """);
        await using (var port = run.Reader(CompanyA))
            Assert.Equal(OrganizationEmployeeLookupOutcomeV1.Unavailable, (await port.Value.FindByUserAsync(CompanyA, member)).Outcome);
    }

    /// <summary>
    /// K3-REVIEW-B P2-1 (#1490): linking a user waits for the (company, user) application lock and decides on the links
    /// committed while it waited. Another session holds the lock, links the same user to another active employee and commits;
    /// the waiting command then refuses, so a user never ends up on two active employees through the service.
    /// </summary>
    [SqlServerFact]
    public async Task A_user_linked_while_another_link_is_being_committed_waits_for_the_lock_and_is_refused()
    {
        await using var run = await HostRun.StartAsync();
        var editorSubject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        var memberSubject = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, ErpPermissions.SalesDraftsRead);
        using var editor = run.Client(editorSubject, CompanyA);
        var member = await run.UserIdAsync(memberSubject);

        await using var holder = new SqlConnection(run.ConnectionString);
        await holder.OpenAsync();
        await using var held = (SqlTransaction)await holder.BeginTransactionAsync();
        await using (var acquire = new SqlCommand(
                   "DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 5000; SELECT @r;",
                   holder, held))
        {
            acquire.Parameters.AddWithValue("@resource", EmployeeUserLinkLock.ResourceName(CompanyA, member));
            Assert.True((int)(await acquire.ExecuteScalarAsync())! >= 0);
        }

        var linking = editor.SendAsync(Json(Root, "link-while-locked",
            new CreateOrganizationEmployeeRequestV1("MUH-01", "SENTETIK Muhasebe", member, "SENTETIK")));
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.False(linking.IsCompleted);

        var other = Guid.NewGuid();
        await using (var write = new SqlCommand($"""
                   INSERT INTO [organization].[Employees] ([CompanyId], [Id], [Code], [CreatedAtUtc], [CreatedBy])
                   VALUES ('{CompanyA:D}', '{other:D}', 'MUH-00', SYSDATETIMEOFFSET(), N'SENTETIK');
                   INSERT INTO [organization].[EmployeeVersions] ([CompanyId], [EmployeeId], [Version], [Name], [UserId], [Active], [RecordedAtUtc], [RecordedBy], [Reason])
                   VALUES ('{CompanyA:D}', '{other:D}', 1, N'SENTETIK önce', '{member:D}', 1, SYSDATETIMEOFFSET(), N'SENTETIK', N'SENTETIK');
                   """, holder, held))
            await write.ExecuteNonQueryAsync();
        await held.CommitAsync();

        using var refused = await linking;
        await ProblemAsync(refused, HttpStatusCode.Conflict, OrganizationEmployeeProblemCodesV1.UserAlreadyLinked);
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [organization].[Employees]"));
    }

    private static HttpRequestMessage Json(string path, string key, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("X-Correlation-Id", $"employee-{key}");
        return request;
    }

    private static async Task ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    private sealed class FixedActor(Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "SENTETIK-employee-reader";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid candidate) => AllowedCompanyIds.Contains(candidate);
    }

    private sealed class ReaderScope(OrganizationDbContext database, IOrganizationEmployeeReaderV1 value) : IAsyncDisposable
    {
        public IOrganizationEmployeeReaderV1 Value { get; } = value;
        public ValueTask DisposeAsync() => database.DisposeAsync();
    }

    private sealed class HostRun(string baseConnectionString, SqlServerRelationalApiFactory factory) : IAsyncDisposable
    {
        public static async Task<HostRun> StartAsync()
        {
            var connection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var run = new HostRun(connection, new SqlServerRelationalApiFactory(connection));
            using var client = run.Client(TestUsers.CompanyA, CompanyA);
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            return run;
        }

        public HttpClient Client(string subject, Guid company)
        {
            var client = factory.CreateClientFor(subject, company);
            client.DefaultRequestHeaders.Remove("Idempotency-Key");
            client.DefaultRequestHeaders.Remove("X-Correlation-Id");
            return client;
        }

        public Task<OrganizationEmployeeListViewV1> ReadAsync(HttpClient client) => GetAsync<OrganizationEmployeeListViewV1>(client, Root);

        public async Task<Guid> UserIdAsync(string subject)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            return (await database.ExternalIdentities.SingleAsync(row => row.Issuer == BootstrapIdentityOptions.Issuer && row.Subject == subject)).UserId;
        }

        public async Task CommandAsync(HttpClient client, string path, string key, object body, bool replay = false)
        {
            using var response = await client.SendAsync(Json(path, key, body));
            Assert.True(response.StatusCode == HttpStatusCode.NoContent, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            Assert.Equal(replay, response.Headers.Contains("Idempotency-Replayed"));
        }

        public async Task<T> GetAsync<T>(HttpClient client, string path)
        {
            using var response = await client.GetAsync(path);
            Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }

        public async Task<string> GrantAsync(string subject, Guid company, string permission)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var link = await database.ExternalIdentities.SingleOrDefaultAsync(row => row.Issuer == BootstrapIdentityOptions.Issuer && row.Subject == subject);
            var actor = link?.UserId ?? Guid.NewGuid();
            if (link is null)
            {
                database.Users.Add(new UserAccount(actor, "SENTETIK çalışan kullanıcısı", null));
                database.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor, BootstrapIdentityOptions.Issuer, subject));
            }
            var roleId = Guid.NewGuid();
            var role = new RoleDefinition(roleId, $"CLS-{roleId:N}", "SENTETIK çalışan rolü", true);
            role.AddPermission(permission);
            var assignment = new RoleAssignment(Guid.NewGuid(), actor, roleId, company, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
            assignment.AddScope(AccessScopeType.Company, company);
            database.Roles.Add(role);
            database.RoleAssignments.Add(assignment);
            await database.SaveChangesAsync();
            return subject;
        }

        public string ConnectionString => factory.DatabaseConnectionString;

        public ReaderScope Reader(Guid company)
        {
            var context = new CompanyContext();
            context.Set(company);
            var database = new OrganizationDbContext(new DbContextOptionsBuilder<OrganizationDbContext>()
                .UseSqlServer(factory.DatabaseConnectionString).Options, context, new OrganizationBootstrapWriteScope());
            return new ReaderScope(database, new OrganizationEmployeeReaderV1(database, context, new FixedActor(company)));
        }

        public async Task<int> CountAsync(string sql)
        {
            await using var connection = new SqlConnection(factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            return (int)(await command.ExecuteScalarAsync())!;
        }

        public async Task ExecuteAsync(string sql)
        {
            await using var connection = new SqlConnection(factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{factory.DatabaseName}];
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }
    }
}
