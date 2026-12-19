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

/// <summary>İP-15 / FNS-D146, FNS-D152, FNS-D153: real host/SQL evidence for the fixed asset card (SENTETIK data only).</summary>
public sealed class OrganizationFixedAssetSqlServerRelationalAcceptanceTests
{
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;
    private const string Root = OrganizationFixedAssetEndpoints.FixedAssetsPath;
    private const string Manage = OrganizationFixedAssetPermissionManifestV1.Manage;
    private const string Classes = SettingsReferenceListEndpoints.ReferenceListsPath + "/fixed-asset-classes";
    private const string AuditCount = "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Organization.FixedAsset'";

    [SqlServerFact]
    public async Task A_card_gets_the_next_number_keeps_versions_and_stays_in_its_company_on_real_sql()
    {
        await using var run = await HostRun.StartAsync();
        var editorSubject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        await run.GrantAsync(TestUsers.CompanyA, CompanyA, SettingsReferenceListPermissionManifestV1.FixedAssetClassesManage);
        var viewerSubject = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, ErpPermissions.SalesDraftsRead);
        var otherSubject = await run.GrantAsync(TestUsers.CompanyB, CompanyB, Manage);
        using var editor = run.Client(editorSubject, CompanyA);
        using var viewer = run.Client(viewerSubject, CompanyA);
        using var other = run.Client(otherSubject, CompanyB);
        var location = await run.LocationAsync(CompanyA, "OSM-H0");
        var foreignLocation = await run.LocationAsync(CompanyB, "OSM-H0");

        var card = new CreateOrganizationFixedAssetRequestV1("SENTETIK Forklift", location, null, " SENTETIK Kişi ", "SN-001", null, "SENTETIK alış");
        using (var denied = await viewer.GetAsync(Root)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var denied = await viewer.SendAsync(Json(Root, "denied", card))) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Empty((await run.ReadAsync(editor)).FixedAssets);
        using (var noReason = await editor.SendAsync(Json(Root, "no-reason", card with { Reason = " " })))
            await ProblemAsync(noReason, HttpStatusCode.BadRequest, OrganizationFixedAssetProblemCodesV1.ReasonRequired);
        using (var noLocation = await editor.SendAsync(Json(Root, "no-location", card with { LocationId = null })))
            await ProblemAsync(noLocation, HttpStatusCode.BadRequest, OrganizationFixedAssetProblemCodesV1.RequestInvalid);
        using (var foreign = await editor.SendAsync(Json(Root, "foreign-location", card with { LocationId = foreignLocation })))
            await ProblemAsync(foreign, HttpStatusCode.Conflict, OrganizationFixedAssetProblemCodesV1.LocationInvalid);
        using (var unknownClass = await editor.SendAsync(Json(Root, "unknown-class", card with { ClassId = Guid.NewGuid() })))
            await ProblemAsync(unknownClass, HttpStatusCode.Conflict, OrganizationFixedAssetProblemCodesV1.ClassInvalid);
        Assert.Equal(0, await run.CountAsync("SELECT COUNT(*) FROM [organization].[FixedAssets]"));

        await run.CommandAsync(editor, Root, "first", card);
        await run.CommandAsync(editor, Root, "first", card, replay: true);
        using (var changed = await editor.SendAsync(Json(Root, "first", card with { Name = "SENTETIK başka" })))
            await ProblemAsync(changed, HttpStatusCode.Conflict, OrganizationFixedAssetProblemCodesV1.IdempotencyConflict);
        await run.CommandAsync(editor, Classes + "/entries", "class", new CreateSettingsReferenceListEntryRequestV1("TASIT", "SENTETIK Taşıt", "SENTETIK"));
        var choices = await run.GetAsync<OrganizationFixedAssetChoicesViewV1>(editor, Root + "/choices");
        Assert.True(choices.ClassesAvailable);
        Assert.Equal(["EUR", "TRY", "USD"], choices.Currencies.Select(currency => currency.Code).Order(StringComparer.Ordinal));
        var vehicle = Assert.Single(choices.Classes);
        Assert.Contains(choices.Locations, choice => choice.Id == location);
        Assert.DoesNotContain(choices.Locations, choice => choice.Id == foreignLocation);
        await run.CommandAsync(editor, Root, "second", card with { Name = "SENTETIK Kamyonet", ClassId = vehicle.Id, SerialNumber = null });

        var cards = (await run.ReadAsync(editor)).FixedAssets;
        Assert.Equal(["DMB-000001", "DMB-000002"], cards.Select(row => row.Number));
        var first = cards[0];
        Assert.Equal(("SENTETIK Forklift", "SENTETIK Kişi", "SN-001", "InUse", "1", "OSM-H0"),
            (first.Name, first.Custodian, first.SerialNumber, first.Status, first.Version, first.LocationCode));
        Assert.Equal(vehicle.Id, cards[1].ClassId);

        var versions = $"{Root}/{first.Id:D}/versions";
        var fault = new RecordOrganizationFixedAssetRequestV1("1", first.Name, location, null, first.Custodian, first.SerialNumber, null, "Faulty", "SENTETIK arıza");
        await run.CommandAsync(editor, versions, "fault", fault);
        await run.CommandAsync(editor, versions, "fault", fault, replay: true);
        using (var stale = await editor.SendAsync(Json(versions, "stale", fault)))
            await ProblemAsync(stale, HttpStatusCode.Conflict, OrganizationFixedAssetProblemCodesV1.VersionConflict);
        await run.CommandAsync(editor, versions, "noop", fault with { ExpectedVersion = "2" });

        // A location deactivated later stays valid on the cards that already stand there (no move is forced).
        await run.DeactivateLocationAsync(CompanyA, location);
        var dispose = fault with { ExpectedVersion = "2", Status = "Disposed", Custodian = null, Reason = "SENTETIK elden çıkarma" };
        await run.CommandAsync(editor, versions, "dispose", dispose);
        var disposed = (await run.ReadAsync(editor)).FixedAssets[0];
        Assert.Equal(("Disposed", "3", (string?)null, "DMB-000001"), (disposed.Status, disposed.Version, disposed.Custodian, disposed.Number));
        using (var move = await editor.SendAsync(Json($"{Root}/{cards[1].Id:D}/versions", "move",
                   new RecordOrganizationFixedAssetRequestV1("1", "SENTETIK Kamyonet", location, vehicle.Id, null, null, null, "InUse", "SENTETIK"))))
            Assert.Equal(HttpStatusCode.NoContent, move.StatusCode);

        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [organization].[FixedAssets]"));
        // Card 1: open, fault, dispose (the replay and the no-op add nothing); card 2: open, and the custodian cleared.
        Assert.Equal(5, await run.CountAsync("SELECT COUNT(*) FROM [organization].[FixedAssetVersions]"));
        Assert.Equal(5, await run.CountAsync(AuditCount));

        Assert.Empty((await run.ReadAsync(other)).FixedAssets);
        using (var foreignRecord = await other.SendAsync(Json(versions, "foreign", dispose with { ExpectedVersion = "3" })))
            await ProblemAsync(foreignRecord, HttpStatusCode.NotFound, OrganizationFixedAssetProblemCodesV1.NotFound);
        var otherLocation = await run.LocationAsync(CompanyB, "OSM-H0");
        await run.CommandAsync(other, Root, "b-first", card with { LocationId = otherLocation });
        Assert.Equal("DMB-000001", Assert.Single((await run.ReadAsync(other)).FixedAssets).Number);
    }

    [SqlServerFact]
    public async Task An_acquisition_amount_is_refused_without_its_money_profile_and_kept_exact_at_the_authored_scale()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        await run.GrantAsync(TestUsers.CompanyA, CompanyA, SettingsMoneyProfilePermissionManifestV1.Manage);
        using var client = run.Client(subject, CompanyA);
        var location = await run.LocationAsync(CompanyA, "OSM-H0");
        var profiles = await run.GetAsync<MoneyProfileViewV1>(client, SettingsMoneyProfileEndpoints.MoneyProfilesPath);
        var target = Assert.Single(profiles.Profiles, series => series.Operation == OrganizationFixedAssetAcquisitionV1.OperationV1
            && series.CurrencyCode == "TRY");
        Assert.Equal("0", target.Version);
        var card = new CreateOrganizationFixedAssetRequestV1("SENTETIK Pres", location, null, null, null, null, "SENTETIK alış",
            profiles.Today, "1250.50", target.CurrencyId);

        using (var noDate = await client.SendAsync(Json(Root, "no-date", card with { AcquiredOn = null })))
            await ProblemAsync(noDate, HttpStatusCode.BadRequest, OrganizationFixedAssetProblemCodesV1.RequestInvalid);
        using (var noCurrency = await client.SendAsync(Json(Root, "no-currency", card with { AcquisitionCurrencyId = null })))
            await ProblemAsync(noCurrency, HttpStatusCode.BadRequest, OrganizationFixedAssetProblemCodesV1.RequestInvalid);
        using (var negative = await client.SendAsync(Json(Root, "negative", card with { AcquisitionAmount = "-5" })))
            await ProblemAsync(negative, HttpStatusCode.BadRequest, OrganizationFixedAssetProblemCodesV1.RequestInvalid);
        using (var noProfile = await client.SendAsync(Json(Root, "no-profile", card)))
            await ProblemAsync(noProfile, HttpStatusCode.Conflict, OrganizationFixedAssetProblemCodesV1.MoneyProfileUnavailable);
        Assert.Equal(0, await run.CountAsync("SELECT COUNT(*) FROM [organization].[FixedAssets]"));

        await run.CommandAsync(client, SettingsMoneyProfileEndpoints.MoneyProfilesPath + "/versions", "profile",
            new RecordMoneyProfileRequestV1("0", target.CurrencyId, OrganizationFixedAssetAcquisitionV1.OperationV1, 2, null, true,
                "SENTETIK demirbaş alış tutarı profili"));
        using (var tooPrecise = await client.SendAsync(Json(Root, "precise", card with { AcquisitionAmount = "1250.555" })))
            await ProblemAsync(tooPrecise, HttpStatusCode.BadRequest, OrganizationFixedAssetProblemCodesV1.RequestInvalid);
        // K3-REVIEW-A P3-3: a fraction longer than decimal can hold is refused, never silently rounded to "1".
        using (var rounded = await client.SendAsync(Json(Root, "rounded", card with { AcquisitionAmount = "1.00000000000000000000000000001" })))
            await ProblemAsync(rounded, HttpStatusCode.BadRequest, OrganizationFixedAssetProblemCodesV1.RequestInvalid);
        // K3-REVIEW-A P2-1: the earlier "no profile" refusal was not stored under its key, so the same key now succeeds.
        await run.CommandAsync(client, Root, "no-profile", card);
        await run.CommandAsync(client, Root, "without-amount", card with { Name = "SENTETIK Masa", AcquisitionAmount = null,
            AcquisitionCurrencyId = null });

        var rows = (await run.ReadAsync(client)).FixedAssets;
        Assert.Equal((profiles.Today, "1250.5", target.CurrencyId, "TRY"),
            (rows[0].AcquiredOn, rows[0].AcquisitionAmount, rows[0].AcquisitionCurrencyId, rows[0].AcquisitionCurrencyCode));
        Assert.Equal((profiles.Today, (string?)null, (string?)null), (rows[1].AcquiredOn, rows[1].AcquisitionAmount, rows[1].AcquisitionCurrencyCode));
        Assert.Equal(1, await run.CountAsync(
            "SELECT COUNT(*) FROM [organization].[FixedAssetVersions] WHERE [MoneyProfileId] IS NOT NULL AND [MoneyProfileVersion] = 1"));

        // An unchanged amount keeps its stored snapshot on a new version; a half-filled amount is refused by the store too.
        var versions = $"{Root}/{rows[0].Id:D}/versions";
        await run.CommandAsync(client, versions, "fault", new RecordOrganizationFixedAssetRequestV1("1", "SENTETIK Pres", location, null,
            null, null, null, "Faulty", "SENTETIK arıza", profiles.Today, "1250.50", target.CurrencyId));
        Assert.Equal(2, await run.CountAsync(
            "SELECT COUNT(*) FROM [organization].[FixedAssetVersions] WHERE [AcquisitionAmountText] = '1250.5'"));
        var halfFilled = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync($"""
            INSERT INTO [organization].[FixedAssetVersions] ([CompanyId], [FixedAssetId], [Version], [Name], [LocationId], [Status], [AcquisitionAmountText], [RecordedAtUtc], [RecordedBy], [Reason])
            VALUES ('{CompanyA:D}', '{rows[1].Id:D}', 2, N'SENTETIK', '{location:D}', 'InUse', '10', SYSDATETIMEOFFSET(), N'SENTETIK', N'SENTETIK');
            """));
        Assert.Equal(547, halfFilled.Number);
    }

    [SqlServerFact]
    public async Task The_fixed_asset_migration_Down_passes_on_an_empty_store_and_refuses_while_a_card_exists()
    {
        await using var run = await HostRun.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddFixedAssets().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        using var client = run.Client(subject, CompanyA);
        var location = await run.LocationAsync(CompanyA, "OSM-H0");
        await run.CommandAsync(client, Root, "guard",
            new CreateOrganizationFixedAssetRequestV1("SENTETIK", location, null, null, null, null, "SENTETIK"));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52612, refused.Number);
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [organization].[FixedAssets]"));
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [organization].[FixedAssetVersions]"));
    }

    [SqlServerFact]
    public async Task The_store_refuses_a_foreign_location_a_wrong_number_and_a_duplicate_number()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        using var client = run.Client(subject, CompanyA);
        var location = await run.LocationAsync(CompanyA, "OSM-H0");
        var foreignLocation = await run.LocationAsync(CompanyB, "OSM-H0");
        await run.CommandAsync(client, Root, "one", new CreateOrganizationFixedAssetRequestV1("SENTETIK", location, null, null, null, null, "SENTETIK"));
        var id = Assert.Single((await run.ReadAsync(client)).FixedAssets).Id;

        var foreign = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync($"""
            INSERT INTO [organization].[FixedAssetVersions] ([CompanyId], [FixedAssetId], [Version], [Name], [LocationId], [Status], [RecordedAtUtc], [RecordedBy], [Reason])
            VALUES ('{CompanyA:D}', '{id:D}', 2, N'SENTETIK', '{foreignLocation:D}', 'InUse', SYSDATETIMEOFFSET(), N'SENTETIK', N'SENTETIK');
            """));
        Assert.Equal(547, foreign.Number);
        var number = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync($"""
            INSERT INTO [organization].[FixedAssets] ([CompanyId], [Id], [Sequence], [Number], [CreatedAtUtc], [CreatedBy])
            VALUES ('{CompanyA:D}', '{Guid.NewGuid():D}', 2, 'DMB-000003', SYSDATETIMEOFFSET(), N'SENTETIK');
            """));
        Assert.Equal(547, number.Number);
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync($"""
            INSERT INTO [organization].[FixedAssets] ([CompanyId], [Id], [Sequence], [Number], [CreatedAtUtc], [CreatedBy])
            VALUES ('{CompanyA:D}', '{Guid.NewGuid():D}', 1, 'DMB-000001', SYSDATETIMEOFFSET(), N'SENTETIK');
            """));
        Assert.True(duplicate.Number is 2601 or 2627);
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [organization].[FixedAssets]"));
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [organization].[FixedAssetVersions]"));
    }

    private static HttpRequestMessage Json(string path, string key, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("X-Correlation-Id", $"fixed-asset-{key}");
        return request;
    }

    private static async Task ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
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

        public Task<OrganizationFixedAssetListViewV1> ReadAsync(HttpClient client) => GetAsync<OrganizationFixedAssetListViewV1>(client, Root);

        public async Task CommandAsync(HttpClient client, string path, string key, object body, bool replay = false)
        {
            using var response = await client.SendAsync(Json(path, key, body));
            Assert.True(response.StatusCode == HttpStatusCode.NoContent, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            Assert.Equal(replay, response.Headers.Contains("Idempotency-Replayed"));
        }

        public async Task<Guid> LocationAsync(Guid company, string code)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
            var database = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            return (await database.Locations.SingleAsync(location => location.Code == code)).Id;
        }

        public async Task DeactivateLocationAsync(Guid company, Guid locationId)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
            var database = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            (await database.Locations.SingleAsync(location => location.Id == locationId)).SetActive(false);
            await database.SaveChangesAsync();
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
                database.Users.Add(new UserAccount(actor, "SENTETIK demirbaş kullanıcısı", null));
                database.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor, BootstrapIdentityOptions.Issuer, subject));
            }
            var roleId = Guid.NewGuid();
            var role = new RoleDefinition(roleId, $"DMB-{roleId:N}", "SENTETIK demirbaş rolü", true);
            role.AddPermission(permission);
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
