using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 (review #1500 P1/P2) on the REAL host composition over SQL Server: the Document Vault and the expense claim service
/// are resolved together (the owner-link port resolves the claim service on use, so the vault's owner-port collection is not
/// cyclic), and the claim routes keep the house HTTP contract: Idempotency-Key, strict JSON (415), the route/body id, codeless
/// 403/404 problems, 409 on a stale version, 422 with the code, and the replay headers. Grants are SENTETIK test roles.
/// </summary>
public sealed class FinanceExpenseClaimHttpSqlServerRelationalAcceptanceTests
{
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private const string Root = "/api/v1/finance/expense-claims";
    private static readonly TimeSpan NoHang = TimeSpan.FromSeconds(60);

    [SqlServerFact]
    public async Task The_vault_and_the_claim_routes_resolve_together_in_the_real_host_and_refuse_without_a_claim_code()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, ErpPermissions.DocumentsFilesRead, FinanceExpenseClaimPermissionsV1.Manage);
        using var finance = run.Client(subject);
        using var timeout = new CancellationTokenSource(NoHang);

        // The vault builds every owner port; the claim's port must not deadlock it (it answers "not readable" as 404). A
        // constructor-captured claim service re-enters the vault's factory and hangs this request: WaitAsync fails it fast.
        using (var claimDocuments = await finance.GetAsync($"/api/v1/documents?ownerKind=finance.expense-claim&ownerId={Guid.NewGuid():D}", timeout.Token).WaitAsync(NoHang))
            Assert.Equal(HttpStatusCode.NotFound, claimDocuments.StatusCode);
        using (var partyDocuments = await finance.GetAsync($"/api/v1/documents?ownerKind=counterparty.party&ownerId={Guid.NewGuid():D}", timeout.Token).WaitAsync(NoHang))
            Assert.Equal(HttpStatusCode.NotFound, partyDocuments.StatusCode);
        using (var list = await finance.GetAsync(Root, timeout.Token).WaitAsync(NoHang))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.Empty((await list.Content.ReadFromJsonAsync<FinanceExpenseClaimListViewV1>(JsonSerializerOptions.Web, timeout.Token))!.Claims);
        }
        using (var missing = await finance.GetAsync($"{Root}/{Guid.NewGuid():D}", timeout.Token))
            await CodeLess(missing, HttpStatusCode.NotFound);

        var plain = await run.GrantAsync(TestUsers.CompanyAViewer, ErpPermissions.SalesDraftsRead);
        using var stranger = run.Client(plain);
        using (var denied = await stranger.GetAsync(Root, timeout.Token))
        {
            // The authenticated boundary's own 403 problem (code "forbidden"), never a claim-specific code.
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using var problem = JsonDocument.Parse(await denied.Content.ReadAsStringAsync(timeout.Token));
            Assert.Equal("forbidden", problem.RootElement.GetProperty("code").GetString());
        }
    }

    [SqlServerFact]
    public async Task Claim_commands_keep_the_key_the_body_the_route_the_version_and_the_replay_headers()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, OrganizationEmployeePermissionManifestV1.Manage, FinanceExpenseClaimPermissionsV1.Manage);
        using var finance = run.Client(subject);
        using (var created = await finance.SendAsync(Json("/api/v1/organization/employees", "employee",
                   new CreateOrganizationEmployeeRequestV1("SENT-1", "SENTETIK Çalışan", null, "SENTETIK"))))
            Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        var employee = (await finance.GetFromJsonAsync<OrganizationEmployeeListViewV1>("/api/v1/organization/employees", JsonSerializerOptions.Web))!
            .Employees.Single().Id;
        var claimId = Guid.NewGuid();
        await run.ExecuteAsync($"""
            INSERT INTO [finance].[ExpenseClaims] ([Id], [CompanyId], [Version], [LinesRevision], [EmployeeId], [EmployeeUserId], [CurrencyId],
                [Description], [Status], [TotalText], [PreparedBy], [PreparedAtUtc], [LastSavedBy], [LastSavedAtUtc])
            VALUES ('{claimId:D}', '{CompanyA:D}', 1, 1, '{employee:D}', NULL, NEWID(), N'SENTETIK', 0, '1', N'SENTETIK', SYSDATETIMEOFFSET(),
                N'SENTETIK', SYSDATETIMEOFFSET());
            """);
        var withdraw = new ChangeFinanceExpenseClaimStateV1(claimId, "1", "SENTETIK vazgeç");

        using (var noKey = await finance.SendAsync(Json($"{Root}/{claimId:D}/withdraw", null, withdraw)))
            Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        using (var text = await finance.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"{Root}/{claimId:D}/withdraw")
               { Content = new StringContent("{}", Encoding.UTF8, "text/plain"), Headers = { { "Idempotency-Key", "text" } } }))
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, text.StatusCode);
        using (var mismatch = await finance.SendAsync(Json($"{Root}/{Guid.NewGuid():D}/withdraw", "mismatch", withdraw)))
            Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        using (var unknown = await finance.SendAsync(Json($"{Root}/{Guid.NewGuid():D}/submit", "unknown",
                   withdraw with { ClaimId = Guid.Empty })))
            Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        string original;
        using (var first = await finance.SendAsync(Json($"{Root}/{claimId:D}/withdraw", "withdraw", withdraw)))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.False(first.Headers.Contains("Idempotency-Replayed"));
            var body = (await first.Content.ReadFromJsonAsync<FinanceExpenseClaimCommandResultV1>(JsonSerializerOptions.Web))!;
            Assert.Equal((CommandOutcome.Succeeded, FinanceExpenseClaimStatusV1.Withdrawn, "2"), (body.Outcome, body.Resource!.Status, body.Resource.Version));
            original = body.OriginalCorrelationId!;
        }
        using (var replay = await finance.SendAsync(Json($"{Root}/{claimId:D}/withdraw", "withdraw", withdraw)))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal(original, Assert.Single(replay.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        }
        using (var stale = await finance.SendAsync(Json($"{Root}/{claimId:D}/withdraw", "stale", withdraw)))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using (var unknownClaim = await finance.SendAsync(Json($"{Root}/{Guid.Parse("f3870000-0000-4000-8000-000000000009"):D}/submit", "missing",
                   withdraw with { ClaimId = Guid.Parse("f3870000-0000-4000-8000-000000000009") })))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, unknownClaim.StatusCode);
            Assert.Equal(FinanceExpenseClaimCodesV1.NotFound,
                (await unknownClaim.Content.ReadFromJsonAsync<FinanceExpenseClaimCommandResultV1>(JsonSerializerOptions.Web))!.Code);
        }
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [finance].[ExpenseClaimCommands]"));
    }

    private static async Task CodeLess(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(document.RootElement.TryGetProperty("code", out var code), code.ToString());
    }

    [SqlServerFact]
    public async Task The_approver_reads_a_waiting_claims_documents_in_the_real_host_and_cannot_add_to_them()
    {
        // İP-15 (20 December 15.15): the approver sees the receipts read-only; the vault asks the claim's owner port to read
        // (approver decision view) and to write (claim read only) separately.
        await using var run = await HostRun.StartAsync();
        var financeSubject = await run.GrantAsync(TestUsers.CompanyA, OrganizationEmployeePermissionManifestV1.Manage,
            FinanceExpenseClaimPermissionsV1.Manage, ErpPermissions.DocumentsFilesRead, ErpPermissions.DocumentsFilesUpload);
        using var finance = run.Client(financeSubject);
        using (var created = await finance.SendAsync(Json("/api/v1/organization/employees", "employee-ro",
                   new CreateOrganizationEmployeeRequestV1("SENT-2", "SENTETIK Şoför", null, "SENTETIK"))))
            Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        var employee = (await finance.GetFromJsonAsync<OrganizationEmployeeListViewV1>("/api/v1/organization/employees", JsonSerializerOptions.Web))!
            .Employees.Single().Id;
        var waiting = Guid.NewGuid();
        var draft = Guid.NewGuid();
        await run.ExecuteAsync($"""
            INSERT INTO [finance].[ExpenseClaims] ([Id], [CompanyId], [Version], [LinesRevision], [EmployeeId], [EmployeeUserId], [CurrencyId],
                [Description], [Status], [TotalText], [PreparedBy], [PreparedAtUtc], [LastSavedBy], [LastSavedAtUtc], [SubmittedBy], [SubmittedAtUtc])
            VALUES ('{waiting:D}', '{CompanyA:D}', 2, 1, '{employee:D}', NULL, NEWID(), N'SENTETIK', 1, '1', N'SENTETIK-maker', SYSDATETIMEOFFSET(),
                N'SENTETIK-maker', SYSDATETIMEOFFSET(), N'SENTETIK-maker', SYSDATETIMEOFFSET()),
                   ('{draft:D}', '{CompanyA:D}', 1, 1, '{employee:D}', NULL, NEWID(), N'SENTETIK', 0, '1', N'SENTETIK-maker', SYSDATETIMEOFFSET(),
                N'SENTETIK-maker', SYSDATETIMEOFFSET(), NULL, NULL);
            """);

        var approverSubject = await run.GrantAsync(TestUsers.CompanyAViewer, FinanceExpenseClaimPermissionsV1.Approve,
            ErpPermissions.DocumentsFilesRead, ErpPermissions.DocumentsFilesUpload);
        using var approver = run.Client(approverSubject);
        using (var view = await approver.GetAsync($"{Root}/{waiting:D}/decision-view"))
            Assert.Equal(HttpStatusCode.OK, view.StatusCode);
        using (var plain = await approver.GetAsync($"{Root}/{waiting:D}"))
            Assert.Equal(HttpStatusCode.Forbidden, plain.StatusCode);
        var documents = $"/api/v1/documents?ownerKind=finance.expense-claim&ownerId={waiting:D}";
        using (var list = await approver.GetAsync(documents))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            using var body = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
            Assert.False(body.RootElement.GetProperty("canUpload").GetBoolean());
        }
        using (var ownList = await finance.GetAsync(documents))
        {
            using var body = JsonDocument.Parse(await ownList.Content.ReadAsStringAsync());
            Assert.True(body.RootElement.GetProperty("canUpload").GetBoolean());
        }

        // The approver's upload onto the waiting claim is refused before any scan or store; a draft is not readable either.
        var upload = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents")
        {
            Content = new MultipartFormDataContent
            {
                { new StringContent("finance.expense-claim"), "ownerKind" },
                { new StringContent(waiting.ToString("D")), "ownerId" },
                { new ByteArrayContent("%PDF-1.4 SENTETIK"u8.ToArray()) { Headers = { ContentType = new("application/pdf") } }, "file", "fis.pdf" },
            },
            Headers = { { "Idempotency-Key", "approver-upload" } },
        };
        using (var refused = await approver.SendAsync(upload))
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        using (var draftList = await approver.GetAsync($"/api/v1/documents?ownerKind=finance.expense-claim&ownerId={draft:D}"))
            Assert.Equal(HttpStatusCode.NotFound, draftList.StatusCode);
        Assert.Equal(0, await run.CountAsync("SELECT COUNT(*) FROM [documents].[Documents]"));
    }

    private static HttpRequestMessage Json(string path, string? key, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"),
        };
        if (key is not null) request.Headers.Add("Idempotency-Key", key);
        return request;
    }

    private sealed class HostRun(string baseConnectionString, SqlServerRelationalApiFactory factory) : IAsyncDisposable
    {
        public static async Task<HostRun> StartAsync()
        {
            var connection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var run = new HostRun(connection, new SqlServerRelationalApiFactory(connection));
            using var client = run.Client(TestUsers.CompanyA);
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            return run;
        }

        public HttpClient Client(string subject)
        {
            var client = factory.CreateClientFor(subject, CompanyA);
            client.DefaultRequestHeaders.Remove("Idempotency-Key");
            client.DefaultRequestHeaders.Remove("X-Correlation-Id");
            return client;
        }

        public async Task<string> GrantAsync(string subject, params string[] permissions)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var link = await database.ExternalIdentities.SingleOrDefaultAsync(row => row.Issuer == BootstrapIdentityOptions.Issuer && row.Subject == subject);
            var actor = link?.UserId ?? Guid.NewGuid();
            if (link is null)
            {
                database.Users.Add(new UserAccount(actor, "SENTETIK masraf kullanıcısı", null));
                database.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor, BootstrapIdentityOptions.Issuer, subject));
            }
            var roleId = Guid.NewGuid();
            var role = new RoleDefinition(roleId, $"EXC-{roleId:N}", "SENTETIK masraf rolü", true);
            foreach (var permission in permissions) role.AddPermission(permission);
            var assignment = new RoleAssignment(Guid.NewGuid(), actor, roleId, CompanyA, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
            assignment.AddScope(AccessScopeType.Company, CompanyA);
            database.Roles.Add(role);
            database.RoleAssignments.Add(assignment);
            await database.SaveChangesAsync();
            return subject;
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
            command.CommandText = $"IF DB_ID(N'{factory.DatabaseName}') IS NOT NULL BEGIN ALTER DATABASE [{factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{factory.DatabaseName}]; END;";
            await command.ExecuteNonQueryAsync();
        }
    }
}
