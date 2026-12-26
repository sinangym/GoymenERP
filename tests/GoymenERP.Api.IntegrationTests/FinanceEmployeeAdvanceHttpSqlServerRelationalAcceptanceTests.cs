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
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 3b-2 (proje kuralı decision (a), 22 Aralık 2026): the work advance page's authority on the REAL host over HTTP and
/// SQL Server. No new permission name: an approve-only user (<c>finance.expense-claims.approve</c> without manage) reads the
/// advances and approves another person's draft, but cannot save a draft or record a cash movement; the preparer cannot
/// approve their own; a user with no advance name gets the boundary's 403; another company's user sees 404; the same
/// Idempotency-Key twice stores one draft. Only the Settings policy, currency list and money profile are SENTETIK stand-ins
/// (their owners have their own tests); grants are SENTETIK test roles, never a real role.
/// </summary>
public sealed class FinanceEmployeeAdvanceHttpSqlServerRelationalAcceptanceTests
{
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;
    private static readonly Guid Currency = Guid.Parse("f3880000-0000-4000-8000-000000000001");
    private const string Root = "/api/v1/finance/employee-advances";

    [SqlServerFact]
    public async Task An_approve_only_user_opens_and_approves_the_preparer_cannot_approve_own_and_strangers_get_403_or_404()
    {
        await using var run = await HostRun.StartAsync();
        var preparer = await run.GrantAsync(TestUsers.CompanyA, CompanyA, OrganizationEmployeePermissionManifestV1.Manage,
            FinanceExpenseClaimPermissionsV1.Manage);
        var approver = await run.GrantAsync(TestUsers.NoAssignment, CompanyA, FinanceExpenseClaimPermissionsV1.Approve);
        var stranger = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, ErpPermissions.SalesDraftsRead);
        var other = await run.GrantAsync(TestUsers.CompanyB, CompanyB, FinanceExpenseClaimPermissionsV1.Manage,
            FinanceExpenseClaimPermissionsV1.Approve);
        using var finance = run.Client(preparer, CompanyA);
        using var checker = run.Client(approver, CompanyA);

        using (var created = await finance.SendAsync(Json("/api/v1/organization/employees", "employee",
                   new CreateOrganizationEmployeeRequestV1("SENT-ADV-1", "SENTETIK Avanslı Çalışan", null, "SENTETIK"))))
            Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        var employee = (await finance.GetFromJsonAsync<OrganizationEmployeeListViewV1>("/api/v1/organization/employees", JsonSerializerOptions.Web))!
            .Employees.Single().Id;

        // The same key twice stores one draft; the replay says so.
        var advanceId = Guid.NewGuid();
        var draft = new SaveFinanceEmployeeAdvanceDraftV1(advanceId, null, employee, Currency, "4000", "SENTETIK iş avansı");
        string version;
        using (var first = await finance.SendAsync(Json($"{Root}/drafts", "adv-draft", draft)))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            version = (await first.Content.ReadFromJsonAsync<FinanceEmployeeAdvanceCommandResultV1>(JsonSerializerOptions.Web))!.Resource!.Version;
        }
        using (var replay = await finance.SendAsync(Json($"{Root}/drafts", "adv-draft", draft)))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        }
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [finance].[EmployeeAdvances]"));

        // The preparer cannot approve their own draft (S28.1): 403, nothing changes.
        using (var own = await finance.SendAsync(Json($"{Root}/{advanceId:D}/approve", "adv-own", new ApproveFinanceEmployeeAdvanceV1(advanceId, version))))
            Assert.Equal(HttpStatusCode.Forbidden, own.StatusCode);

        // The approve-only user opens the page's reads but cannot save a draft or record a cash movement.
        using (var list = await checker.GetAsync(Root))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.Equal(advanceId, Assert.Single((await list.Content.ReadFromJsonAsync<FinanceEmployeeAdvanceListItemV1[]>(JsonSerializerOptions.Web))!)
                .Advance.Id);
        }
        using (var check = await checker.GetAsync($"{Root}/{advanceId:D}/approval-check"))
            Assert.Equal(HttpStatusCode.OK, check.StatusCode);
        using (var save = await checker.SendAsync(Json($"{Root}/drafts", "adv-approver-draft",
                   draft with { AdvanceId = Guid.NewGuid(), Description = "SENTETIK onaycı taslağı" })))
            Assert.Equal(HttpStatusCode.Forbidden, save.StatusCode);
        using (var pay = await checker.SendAsync(Json($"{Root}/{advanceId:D}/movements", "adv-approver-pay",
                   new RecordFinanceEmployeeAdvanceMovementV1(Guid.NewGuid(), advanceId, version, FinanceEmployeeAdvanceMovementKindV1.Payment,
                       ExpensePaymentSourceKind.Cash, Guid.NewGuid(), "4000", new DateOnly(2026, 12, 22)))))
            Assert.Equal(HttpStatusCode.Forbidden, pay.StatusCode);
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [finance].[EmployeeAdvances]"));

        // …and approves another person's draft.
        using (var approved = await checker.SendAsync(Json($"{Root}/{advanceId:D}/approve", "adv-approve", new ApproveFinanceEmployeeAdvanceV1(advanceId, version))))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            Assert.Equal(FinanceEmployeeAdvanceStatusV1.Approved,
                (await approved.Content.ReadFromJsonAsync<FinanceEmployeeAdvanceCommandResultV1>(JsonSerializerOptions.Web))!.Resource!.Status);
        }

        // No advance name: the authenticated boundary's codeless 403 ("forbidden"), never the data.
        using (var plain = run.Client(stranger, CompanyA))
        using (var denied = await plain.GetAsync(Root))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using var problem = JsonDocument.Parse(await denied.Content.ReadAsStringAsync());
            Assert.Equal("forbidden", problem.RootElement.GetProperty("code").GetString());
        }

        // FNS-D252 over HTTP: a user without the approve name gets the codeless 403; another company's approver does not find it
        // (422 not found). Nothing changes. kural FNS-D282: the advance's own approver then cancels it (200).
        var approvedVersion = (await checker.GetFromJsonAsync<FinanceEmployeeAdvanceViewV1>($"{Root}/{advanceId:D}", JsonSerializerOptions.Web))!.Version;
        var cancel = new CancelFinanceEmployeeAdvanceV1(advanceId, approvedVersion, "SENTETIK yanlış çalışan");
        using (var plain = run.Client(stranger, CompanyA))
        using (var denied = await plain.SendAsync(Json($"{Root}/{advanceId:D}/cancel", "adv-cancel-stranger", cancel)))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var foreign = run.Client(other, CompanyB))
        using (var elsewhere = await foreign.SendAsync(Json($"{Root}/{advanceId:D}/cancel", "adv-cancel-foreign", cancel)))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, elsewhere.StatusCode);
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.NotFound,
                (await elsewhere.Content.ReadFromJsonAsync<FinanceEmployeeAdvanceCommandResultV1>(JsonSerializerOptions.Web))!.Code);
        }
        Assert.Equal(0, await run.CountAsync("SELECT COUNT(*) FROM [finance].[EmployeeAdvances] WHERE [Status] = 3"));
        using (var own = await checker.SendAsync(Json($"{Root}/{advanceId:D}/cancel", "adv-cancel-own", cancel)))
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [finance].[EmployeeAdvances] WHERE [Status] = 3"));

        // Another company's user holding both names: the advance does not exist there (404), and its list is empty.
        using (var foreign = run.Client(other, CompanyB))
        {
            using (var missing = await foreign.GetAsync($"{Root}/{advanceId:D}"))
                Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            using var list = await foreign.GetAsync(Root);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.Empty((await list.Content.ReadFromJsonAsync<FinanceEmployeeAdvanceListItemV1[]>(JsonSerializerOptions.Web))!);
        }
    }

    [SqlServerFact]
    public async Task Every_command_route_refuses_a_body_for_another_id_and_a_malformed_route_id_finds_no_route()
    {
        // 422d76ee review: the six command routes bind their id as a typed route parameter; the body naming another id is still a
        // 400 before any read or write, and a route id that is not a Guid matches no route (404), as before the change.
        await using var run = await HostRun.StartAsync();
        var preparer = await run.GrantAsync(TestUsers.CompanyA, CompanyA, FinanceExpenseClaimPermissionsV1.Manage);
        using var finance = run.Client(preparer, CompanyA);
        var routeId = Guid.NewGuid();
        var other = Guid.NewGuid();
        var day = new DateOnly(2026, 12, 22);
        (string Path, object Body)[] mismatched =
        [
            ($"{Root}/{routeId:D}/approve", new ApproveFinanceEmployeeAdvanceV1(other, "1")),
            ($"{Root}/{routeId:D}/withdraw", new WithdrawFinanceEmployeeAdvanceV1(other, "1", "SENTETIK")),
            // FNS-D252.
            ($"{Root}/{routeId:D}/cancel", new CancelFinanceEmployeeAdvanceV1(other, "2", "SENTETIK")),
            ($"/api/v1/finance/employee-advance-movements/{routeId:D}/reversal", new ReverseFinanceEmployeeAdvancePaymentV1(other, "2", "SENTETIK")),
            ($"{Root}/{routeId:D}/movements", new RecordFinanceEmployeeAdvanceMovementV1(Guid.NewGuid(), other, "2",
                FinanceEmployeeAdvanceMovementKindV1.Payment, ExpensePaymentSourceKind.Cash, Guid.NewGuid(), "1", day)),
            ($"/api/v1/finance/employee-advance-movements/{routeId:D}/decision", new DecideFinanceEmployeeAdvanceMovementV1(other, "1", true, null)),
            ($"/api/v1/finance/expense-claims/{routeId:D}/advance-offset", new OffsetFinanceExpenseClaimV1(other, "3")),
            ($"/api/v1/finance/expense-claims/{routeId:D}/cash-payments", new RecordFinanceExpenseClaimPaymentV1(Guid.NewGuid(), other, "3",
                ExpensePaymentSourceKind.Cash, Guid.NewGuid(), "1", day)),
            ($"/api/v1/finance/expense-claim-payments/{routeId:D}/decision", new DecideFinanceEmployeeAdvanceMovementV1(other, "1", true, null)),
        ];
        var index = 0;
        foreach (var (path, body) in mismatched)
        {
            using var response = await finance.SendAsync(Json(path, $"mismatch-{index++}", body));
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{path}: {(int)response.StatusCode}");
        }

        // inceleme (FNS-D258): a movement body without sourceKind would bind Bank (the enum's zero); it is malformed instead.
        using (var noSource = await finance.SendAsync(Json($"{Root}/{routeId:D}/movements", "no-source-kind", new
               {
                   movementId = Guid.NewGuid(), advanceId = routeId, expectedAdvanceVersion = "2", kind = "Payment",
                   treasuryAccountId = Guid.NewGuid(), amount = "1", occurredOn = day,
               })))
            Assert.Equal(HttpStatusCode.BadRequest, noSource.StatusCode);

        foreach (var path in new[] { $"{Root}/not-a-guid/approve", "/api/v1/finance/expense-claim-payments/not-a-guid/decision" })
        {
            using var response = await finance.SendAsync(Json(path, "malformed", new { }));
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{path}: {(int)response.StatusCode}");
        }
        Assert.Equal(0, await run.CountAsync("SELECT COUNT(*) FROM [finance].[EmployeeAdvanceCommands]"));
    }

    private static HttpRequestMessage Json(string path, string key, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", key);
        return request;
    }

    private sealed class Policies : ISettingsEmployeeAdvancePolicyProviderV1
    {
        public Task<SettingsEmployeeAdvancePolicyReadV1> GetEmployeeAdvancePolicyAsync(Guid companyId, CancellationToken token = default) =>
            Task.FromResult(new SettingsEmployeeAdvancePolicyReadV1(SettingsEmployeeAdvancePolicyOutcomeV1.Available, Currency, "10000", 30, 1));
    }

    private sealed class CurrencyChoices : IFinanceExpenseClaimCurrencyPortV1
    {
        public IReadOnlyList<FinanceExpenseClaimChoiceV1> Currencies { get; } = [new(Currency, "TRY", "SENTETIK")];
    }

    /// <summary>Only the advance's money profile is asked on these routes; anything else is outside this test.</summary>
    private sealed class Profiles : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn, CancellationToken token = default) =>
            currencyId == Currency
                ? Task.FromResult(new MoneyProfileV1(CompanyA, currencyId, "TRY", operation,
                    new(Guid.Parse("f3880000-0000-4000-8000-000000000002"), 1), 2, true, new(2026, 1, 1), null))
                : throw new SettingsPrerequisiteException("settings_provider_unavailable");

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken token = default) =>
            throw new SettingsPrerequisiteException("settings_provider_unavailable");

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken token = default) => throw new SettingsPrerequisiteException("settings_provider_unavailable");
    }

    private sealed class HostRun(string baseConnectionString, SqlServerRelationalApiFactory factory) : IAsyncDisposable
    {
        public static async Task<HostRun> StartAsync()
        {
            var connection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var run = new HostRun(connection, new SqlServerRelationalApiFactory(connection, services =>
            {
                services.RemoveAll<ISettingsEmployeeAdvancePolicyProviderV1>();
                services.AddScoped<ISettingsEmployeeAdvancePolicyProviderV1, Policies>();
                services.RemoveAll<IFinanceExpenseClaimCurrencyPortV1>();
                services.AddScoped<IFinanceExpenseClaimCurrencyPortV1, CurrencyChoices>();
                services.RemoveAll<ISettingsPrerequisiteProvider>();
                services.AddScoped<ISettingsPrerequisiteProvider, Profiles>();
            }));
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

        public async Task<string> GrantAsync(string subject, Guid company, params string[] permissions)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var link = await database.ExternalIdentities.SingleOrDefaultAsync(row => row.Issuer == BootstrapIdentityOptions.Issuer && row.Subject == subject);
            var actor = link?.UserId ?? Guid.NewGuid();
            if (link is null)
            {
                database.Users.Add(new UserAccount(actor, "SENTETIK avans kullanıcısı", null));
                database.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor, BootstrapIdentityOptions.Issuer, subject));
            }
            var roleId = Guid.NewGuid();
            var role = new RoleDefinition(roleId, $"ADV-{roleId:N}", "SENTETIK avans rolü", true);
            foreach (var permission in permissions) role.AddPermission(permission);
            var assignment = new RoleAssignment(Guid.NewGuid(), actor, roleId, company, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
            assignment.AddScope(AccessScopeType.Company, company);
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
