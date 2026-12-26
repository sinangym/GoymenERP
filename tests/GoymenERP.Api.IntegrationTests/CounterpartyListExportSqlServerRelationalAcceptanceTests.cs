using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Seeding;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-039 — the Cari list as a file, through the real API on real SQL Server: KLN-D158: the list's read and its export permission are both
/// needed, the filters
/// and the company limit the rows, every page of the list is in the file, and each file has one export record and one audit event.
/// SENTETIK / NOT_ENV.
/// </summary>
public sealed class CounterpartyListExportSqlServerRelationalAcceptanceTests
{
    private const string Path = "/api/v1/counterparties/export";
    private const int PartiesOfA = 205;

    [SqlServerFact]
    public async Task The_cari_list_leaves_with_its_filters_company_and_permission_and_one_record_and_audit_event_per_file()
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(baseConnection, services => services.PostConfigure<IdentitySeedOptions>(options =>
        {
            // Test-only grant on the disposable database: the operator reads the list and holds no report permission.
            var reader = options.Roles.Single(role => role.Code == "ORGANIZATION_OPERATOR");
            reader.Permissions.Add(ErpPermissions.CounterpartyPartiesRead);
            reader.Permissions.Add(ErpPermissions.CounterpartyPartiesExport);
            Assert.DoesNotContain(ErpPermissions.ReportingExport, reader.Permissions);
            // The viewer reads the same list company-wide and may not take it out.
            var viewer = options.Roles.Single(role => role.Code == "ORGANIZATION_READER");
            viewer.Permissions.Add(ErpPermissions.CounterpartyPartiesRead);
            var scopes = options.Assignments.Single(assignment => assignment.RoleId == viewer.Id).Scopes;
            scopes.Clear();
            scopes.AddRange(options.Assignments.First(assignment => assignment.RoleId == reader.Id && assignment.CompanyId == TestCompanyIds.CompanyA).Scopes);
        }));
        try
        {
            using (var health = factory.CreateClient())
            {
                using var live = await health.GetAsync("/health/live");
                Assert.Equal(HttpStatusCode.OK, live.StatusCode);
            }

            await SeedAsync(factory, TestCompanyIds.CompanyA, 1, PartiesOfA);
            await SeedAsync(factory, TestCompanyIds.CompanyB, 900, 1);
            using var reader = factory.CreateClientFor(TestUsers.CompanyA, TestCompanyIds.CompanyA);

            // The whole list: more rows than one page of the read, none of the other company.
            var all = await CsvAsync(reader, "?format=csv");
            Assert.Equal("Kod,Unvan,Ticari unvan,Tür,Geçmiş ticari sınıflandırma,Taraf durumu,Şirket hesabı durumu", all[0]);
            Assert.Equal(PartiesOfA, all.Length - 1);
            Assert.Equal("CAR-000001,SENTETIK Cari 1,,Tüzel kişi,\"Müşteri, Tedarikçi\",Aktif,Aktif", all[1]);
            Assert.DoesNotContain(all, line => line.StartsWith("CAR-000900", StringComparison.Ordinal));

            // The filter and the sort of the screen.
            var filtered = await CsvAsync(reader, "?format=csv&q=Cari%2020&role=Customer&role=Supplier&roleMatch=all&sort=code&direction=desc");
            Assert.Equal(["CAR-000205", "CAR-000204", "CAR-000203", "CAR-000202", "CAR-000201", "CAR-000200", "CAR-000020"],
                filtered.Skip(1).Select(line => line.Split(',')[0]));

            using (var sheet = await reader.PostAsync(Path + "?format=xlsx&q=Cari%20205", null))
            {
                Assert.Equal((HttpStatusCode.OK, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
                    (sheet.StatusCode, sheet.Content.Headers.ContentType?.MediaType));
                Assert.True(sheet.Headers.CacheControl!.NoStore);
                Assert.StartsWith("cariler-", sheet.Content.Headers.ContentDisposition!.FileName!.Trim('"'), StringComparison.Ordinal);
                using var archive = new ZipArchive(await sheet.Content.ReadAsStreamAsync());
                Assert.NotEmpty(archive.Entries);
            }

            Assert.Equal(
                [("{}", 205), ("""{"direction":"desc","q":"Cari 20","role":"Customer,Supplier","roleMatch":"all","sort":"code"}""", 7), ("""{"q":"Cari 205"}""", 1)],
                await RecordsAsync(factory.DatabaseConnectionString));

            // Refusals: no file, no record.
            foreach (var (query, status) in new[]
            {
                ("", HttpStatusCode.BadRequest), ("?format=pdf", HttpStatusCode.BadRequest), ("?format=csv&pageSize=10", HttpStatusCode.BadRequest),
                ("?format=csv&kind=other", HttpStatusCode.BadRequest), ("?format=csv&companyId=" + TestCompanyIds.CompanyB, HttpStatusCode.BadRequest),
            })
            {
                using var refused = await reader.PostAsync(Path + query, null);
                Assert.Equal(status, refused.StatusCode);
            }

            using var elsewhere = factory.CreateClientFor(TestUsers.CompanyA, TestCompanyIds.CompanyB);
            using var viewer = factory.CreateClientFor(TestUsers.CompanyAViewer, TestCompanyIds.CompanyA);
            using (var list = await viewer.GetAsync("/api/v1/counterparties")) Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            foreach (var client in new[] { elsewhere, viewer })
            {
                using var refused = await client.PostAsync(Path + "?format=csv", null);
                Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            }

            Assert.Equal(3, (await RecordsAsync(factory.DatabaseConnectionString)).Length);
        }
        finally
        {
            await factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnection);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"IF DB_ID(N'{factory.DatabaseName}') IS NOT NULL BEGIN ALTER DATABASE [{factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{factory.DatabaseName}]; END";
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task<string[]> CsvAsync(HttpClient client, string query)
    {
        using var response = await client.PostAsync(Path + query, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()).TrimStart('\uFEFF').TrimEnd().Split("\r\n");
    }

    /// <summary>Filters and row count of every export record, each matched by an audit event of the same person, permission and content.</summary>
    private static async Task<(string Filters, int Rows)[]> RecordsAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("""
            SELECT e.[ParametersJson], e.[RowCount], a.[AfterJson], a.[PermissionCode]
            FROM [reporting].[ExportRecords] e
            JOIN [audit].[AuditEvents] a ON a.[CompanyId] = e.[CompanyId] AND a.[EntityId] = CONVERT(nvarchar(36), e.[Id])
                AND a.[EventType] = 'reporting.list.exported.v1' AND a.[ActorId] = CONVERT(nvarchar(36), e.[ActorUserId])
            WHERE e.[ReportId] = 'list.cariler' ORDER BY e.[RecordedAtUtc]
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<(string, int)>();
        while (await reader.ReadAsync())
        {
            using var after = JsonDocument.Parse(reader.GetString(2));
            Assert.Equal(reader.GetInt32(1), after.RootElement.GetProperty("rowCount").GetInt32());
            Assert.Equal(reader.GetString(0), after.RootElement.GetProperty("filters").GetRawText());
            Assert.Equal(ErpPermissions.CounterpartyPartiesExport, reader.GetString(3));
            rows.Add((reader.GetString(0), reader.GetInt32(1)));
        }

        return [.. rows];
    }

    private static async Task SeedAsync(SqlServerRelationalApiFactory factory, Guid company, int first, int count)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
        var database = scope.ServiceProvider.GetRequiredService<CounterpartyDbContext>();
        foreach (var number in Enumerable.Range(first, count))
        {
            var party = new Party(Guid.NewGuid(), PartyCode.Parse($"CAR-{number:D6}"), PartyKind.LegalEntity, $"SENTETIK Cari {number}");
            database.Parties.Add(party);
            database.CompanyPartyAccounts.Add(new CompanyPartyAccount(Guid.NewGuid(), company, party.Id, PartyRole.Customer | PartyRole.Supplier));
        }

        await database.SaveChangesAsync();
    }
}
