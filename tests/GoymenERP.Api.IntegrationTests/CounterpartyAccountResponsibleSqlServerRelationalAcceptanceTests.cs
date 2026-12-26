using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Seeding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-046 — the responsible person of a company account, against real SQL Server through the real API: assignment with
/// version fence, replay and audit; only an active member of the company; the "my accounts" filter measured on the server;
/// a person who became passive; the refused rollback.
/// </summary>
public sealed class CounterpartyAccountResponsibleSqlServerRelationalAcceptanceTests
{
    private const string ChangedEvent = "counterparty.company-account.responsible.changed.v1";
    private const string AuditCount = "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType]=@Event;";
    private static readonly Guid UserOfA = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid UserOfB = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly Guid Administrator = Guid.Parse("20000000-0000-0000-0000-000000000003");

    [SqlServerFact]
    public async Task The_responsible_person_is_assigned_replayed_changed_and_cleared_with_one_audit_per_real_change()
    {
        await using var test = new ResponsibleTest();
        using var admin = test.Client();
        var party = await CreatePartyAsync(admin, "Temsilcisi Olan");
        var path = AccountPath(party);

        var none = await ReadAsync(admin, path);
        Assert.Equal(JsonValueKind.Null, none.GetProperty("responsible").ValueKind);
        Assert.Equal("1", none.GetProperty("version").GetString());
        Assert.True(none.GetProperty("viewer").GetProperty("canAssign").GetBoolean());

        NewKey(admin);
        var assign = Body(new { expectedVersion = "1", responsibleUserId = UserOfA });
        await ExpectAsync(PutAsync(admin, path, assign), HttpStatusCode.NoContent);
        using (var replay = await PutAsync(admin, path, assign))
        {
            Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
            Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
        }

        // The same key with another person is not a replay.
        using (var reused = await PutAsync(admin, path, Body(new { expectedVersion = "1", responsibleUserId = Administrator })))
        {
            await AssertProblemAsync(reused, HttpStatusCode.Conflict, "idempotency_conflict");
        }

        var view = await ReadAsync(admin, path);
        Assert.Equal(UserOfA, view.GetProperty("responsible").GetProperty("userId").GetGuid());
        Assert.False(string.IsNullOrWhiteSpace(view.GetProperty("responsible").GetProperty("displayName").GetString()));
        Assert.True(view.GetProperty("responsible").GetProperty("isActiveInCompany").GetBoolean());
        Assert.Equal("2", view.GetProperty("version").GetString());

        NewKey(admin);
        using (var stale = await PutAsync(admin, path, Body(new { expectedVersion = "1", responsibleUserId = Administrator })))
        {
            await AssertProblemAsync(stale, HttpStatusCode.Conflict, "version_conflict");
        }

        NewKey(admin);
        await ExpectAsync(PutAsync(admin, path, Body(new { expectedVersion = "2", responsibleUserId = UserOfA })), HttpStatusCode.NoContent);
        Assert.Equal(1, await test.ScalarAsync<int>(AuditCount, ChangedEvent));

        NewKey(admin);
        await ExpectAsync(PutAsync(admin, path, Body(new { expectedVersion = "2", responsibleUserId = Administrator })), HttpStatusCode.NoContent);

        // The property must be present: an omitted person is not a clear.
        NewKey(admin);
        await ExpectAsync(PutAsync(admin, path, Body(new { expectedVersion = "3" })), HttpStatusCode.BadRequest);
        NewKey(admin);
        await ExpectAsync(PutAsync(admin, path, Body(new { expectedVersion = "3", responsibleUserId = (Guid?)null })), HttpStatusCode.NoContent);
        Assert.Equal(JsonValueKind.Null, (await ReadAsync(admin, path)).GetProperty("responsible").ValueKind);
        Assert.Equal(3, await test.ScalarAsync<int>(AuditCount, ChangedEvent));

        NewKey(admin);
        using var missing = await PutAsync(admin, AccountPath(Guid.NewGuid()), assign);
        await AssertProblemAsync(missing, HttpStatusCode.NotFound, "not_found");
    }

    [SqlServerFact]
    public async Task Another_companys_an_unknown_and_a_passive_person_are_never_assigned_and_a_recorded_one_stays_marked()
    {
        await using var test = new ResponsibleTest();
        using var admin = test.Client();
        var party = await CreatePartyAsync(admin, "Şirket Ayrımı");
        var path = AccountPath(party);

        foreach (var refusedUser in new[] { UserOfB, Guid.NewGuid() })
        {
            NewKey(admin);
            using var refused = await PutAsync(admin, path, Body(new { expectedVersion = "1", responsibleUserId = refusedUser }));
            await AssertProblemAsync(refused, HttpStatusCode.UnprocessableEntity, "responsible_user_not_eligible");
        }

        var candidates = (await ReadAsync(admin, CandidatesPath)).GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("userId").GetGuid()).ToArray();
        Assert.Contains(UserOfA, candidates);
        Assert.DoesNotContain(UserOfB, candidates);

        NewKey(admin);
        await ExpectAsync(PutAsync(admin, path, Body(new { expectedVersion = "1", responsibleUserId = UserOfA })), HttpStatusCode.NoContent);
        await test.ExecuteAsync("UPDATE [identity].[Users] SET [IsActive]=0 WHERE [Id]=@User;", user: UserOfA);

        var passive = (await ReadAsync(admin, path)).GetProperty("responsible");
        Assert.Equal(UserOfA, passive.GetProperty("userId").GetGuid());
        Assert.False(passive.GetProperty("isActiveInCompany").GetBoolean());
        Assert.DoesNotContain(UserOfA, (await ReadAsync(admin, CandidatesPath)).GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("userId").GetGuid()));

        var other = await CreatePartyAsync(admin, "Pasif Atanamaz");
        NewKey(admin);
        using var again = await PutAsync(admin, AccountPath(other), Body(new { expectedVersion = "1", responsibleUserId = UserOfA }));
        await AssertProblemAsync(again, HttpStatusCode.UnprocessableEntity, "responsible_user_not_eligible");
        Assert.Equal(1, await test.ScalarAsync<int>(AuditCount, ChangedEvent));
    }

    [SqlServerFact]
    public async Task The_my_accounts_filter_lists_only_the_actors_own_accounts_and_the_unfiltered_list_is_unchanged()
    {
        await using var test = new ResponsibleTest();
        using var admin = test.Client();
        using var adminOfB = test.Client(TestCompanyIds.CompanyB);
        var mine = await CreatePartyAsync(admin, "Benim Carim");
        var theirs = await CreatePartyAsync(admin, "Başkasının Carisi");
        var unassigned = await CreatePartyAsync(admin, "Temsilcisiz Cari");
        var mineInB = await CreatePartyAsync(adminOfB, "B Şirketinde Benim");
        await AssignAsync(admin, mine, Administrator);
        await AssignAsync(admin, theirs, UserOfA);
        await AssignAsync(adminOfB, mineInB, Administrator);

        var filtered = await ReadAsync(admin, "/api/v1/counterparties?responsibleToMe=true&includeCount=true");
        Assert.Equal([mine], Ids(filtered));
        Assert.Equal(1, filtered.GetProperty("totalCount").GetInt64());

        // A filter, never a visibility rule: the ordinary list still shows every account of the company.
        var all = Ids(await ReadAsync(admin, "/api/v1/counterparties"));
        Assert.All(new[] { mine, theirs, unassigned }, id => Assert.Contains(id, all));

        // Whose accounts are listed is never a request value.
        await ExpectAsync(admin.GetAsync($"/api/v1/counterparties?responsibleUserId={UserOfA}"), HttpStatusCode.BadRequest);
        await ExpectAsync(admin.GetAsync("/api/v1/counterparties?responsibleToMe=belki"), HttpStatusCode.BadRequest);
    }

    [SqlServerFact]
    public async Task Without_the_grant_the_person_is_readable_but_assignment_and_candidates_are_403_and_nothing_is_written()
    {
        await using var test = new ResponsibleTest(grant: false);
        using var reader = test.Client();
        var party = await CreatePartyAsync(reader, "Yetkisiz");

        Assert.False((await ReadAsync(reader, AccountPath(party))).GetProperty("viewer").GetProperty("canAssign").GetBoolean());
        NewKey(reader);
        await ExpectAsync(PutAsync(reader, AccountPath(party), Body(new { expectedVersion = "1", responsibleUserId = UserOfA })), HttpStatusCode.Forbidden);
        await ExpectAsync(reader.GetAsync(CandidatesPath), HttpStatusCode.Forbidden);
        Assert.Equal(0, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[CompanyPartyAccounts] WHERE [ResponsibleUserId] IS NOT NULL;"));
        Assert.Equal(0, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [idempotency].[CommandExecutions] WHERE [CommandName] LIKE N'counterparty.%responsible%';"));
    }

    [SqlServerFact]
    public async Task Rollback_is_refused_while_a_person_is_recorded_and_allowed_when_none_is()
    {
        await using var test = new ResponsibleTest();
        using var admin = test.Client();
        var party = await CreatePartyAsync(admin, "Geri Dönüş");
        await AssignAsync(admin, party, UserOfA);

        var error = await Assert.ThrowsAnyAsync<SqlException>(() => test.MigrateCounterpartyToAsync(PreviousMigration));
        Assert.Equal(52641, error.Number);
        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[CompanyPartyAccounts] WHERE [ResponsibleUserId] IS NOT NULL;"));

        await test.ExecuteAsync("UPDATE [counterparty].[CompanyPartyAccounts] SET [ResponsibleUserId]=NULL;");
        await test.MigrateCounterpartyToAsync(PreviousMigration);
        Assert.Equal(0, await test.ScalarAsync<int>(ColumnCount));
        await test.MigrateCounterpartyToAsync(null);
        Assert.Equal(1, await test.ScalarAsync<int>(ColumnCount));
    }

    private const string PreviousMigration = "20261206191503_RemoveServicePartyRole";
    private const string CandidatesPath = "/api/v1/counterparties/responsible-candidates";
    private const string ColumnCount =
        "SELECT COUNT(*) FROM sys.columns WHERE [object_id]=OBJECT_ID(N'[counterparty].[CompanyPartyAccounts]') AND [name]=N'ResponsibleUserId';";

    private static string AccountPath(Guid party) => $"/api/v1/counterparties/{party}/company-account/responsible";

    private static Guid[] Ids(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToArray();

    private static async Task AssignAsync(HttpClient client, Guid party, Guid user)
    {
        NewKey(client);
        await ExpectAsync(PutAsync(client, AccountPath(party), Body(new { expectedVersion = "1", responsibleUserId = user })), HttpStatusCode.NoContent);
    }

    private static async Task ExpectAsync(Task<HttpResponseMessage> request, HttpStatusCode status)
    {
        using var response = await request;
        Assert.Equal(status, response.StatusCode);
    }

    private static string Body(object value) => JsonSerializer.Serialize(value);

    private static async Task<Guid> CreatePartyAsync(HttpClient client, string legalName)
    {
        NewKey(client);
        using var response = await client.PostAsJsonAsync("/api/v1/counterparties", new { kind = 1, legalName, roles = 1 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await JsonAsync(response)).GetProperty("code").GetString());
    }

    private static async Task<JsonElement> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonAsync(response);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string path, string body) =>
        client.PutAsync(path, new StringContent(body, Encoding.UTF8, "application/json"));

    private static string NewKey(HttpClient client)
    {
        var key = Guid.NewGuid().ToString("N");
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Add("Idempotency-Key", key);
        client.DefaultRequestHeaders.Remove("X-Correlation-Id");
        client.DefaultRequestHeaders.Add("X-Correlation-Id", Guid.NewGuid().ToString("N"));
        return key;
    }

    private sealed class ResponsibleTest : IAsyncDisposable
    {
        private readonly string _baseConnection = Environment.GetEnvironmentVariable(
            SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;

        public ResponsibleTest(bool grant = true)
        {
            Factory = new SqlServerRelationalApiFactory(_baseConnection, services =>
            {
                if (!grant)
                {
                    return;
                }

                // Test-only grants on the disposable database; no shipped seed role carries these names.
                services.PostConfigure<IdentitySeedOptions>(options =>
                {
                    var administrator = options.Roles.Single(role => role.Code == "SYSTEM_ADMINISTRATOR");
                    administrator.Permissions.Add(CounterpartyAccountResponsiblePermissionsV1.Assign);
                });
            });
        }

        public SqlServerRelationalApiFactory Factory { get; }

        public HttpClient Client(Guid? company = null, string user = TestUsers.GroupAdmin) =>
            Factory.CreateClientFor(user, company ?? TestCompanyIds.CompanyA);

        public async Task MigrateCounterpartyToAsync(string? migration)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<CounterpartyDbContext>();
            await dbContext.GetService<IMigrator>().MigrateAsync(migration);
        }

        public async Task<T> ScalarAsync<T>(string sql, string? eventType = null)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            if (sql.Contains("@Event", StringComparison.Ordinal)) command.Parameters.AddWithValue("@Event", eventType!);
            if (sql.Contains("@Company", StringComparison.Ordinal)) command.Parameters.AddWithValue("@Company", TestCompanyIds.CompanyA);
            return Assert.IsType<T>(await command.ExecuteScalarAsync());
        }

        public async Task ExecuteAsync(string sql, Guid party = default, Guid user = default)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            if (sql.Contains("@Party", StringComparison.Ordinal)) command.Parameters.AddWithValue("@Party", party);
            if (sql.Contains("@User", StringComparison.Ordinal)) command.Parameters.AddWithValue("@User", user);
            await command.ExecuteNonQueryAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            Assert.Matches("^goymen_erp_ci_[a-f0-9]{32}$", Factory.DatabaseName);
            var builder = new SqlConnectionStringBuilder(_baseConnection) { InitialCatalog = "master" };
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{Factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{Factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{Factory.DatabaseName}];
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }
    }
}
