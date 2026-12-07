using System.Text;
using GoymenERP.Api.Startup;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S5 (Sinan 2026-12-02, Issue #1189 7349142492): <c>setup initial-reference</c> on a freshly migrated synthetic database.
/// The dry run writes nothing; the apply loads the approved companies and the System Administrator role through their
/// owners and assigns nothing; the same file again changes nothing; a file that differs from the stored data, or a database
/// holding a company the file does not name, is refused without any write. SENTETIK data only.
/// </summary>
public sealed class PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests
{
    internal const string AdminRole = "SENTETIK-SYS";
    private static readonly string[] Migrate = [DatabaseCommandLine.CommandGroup, DatabaseCommandLine.MigrateCommand,
        DatabaseCommandLine.BackupConfirmedFlag];

    [SqlServerFact]
    public async Task Initial_reference_dry_run_writes_nothing_apply_loads_once_and_a_different_file_is_refused_without_writes()
    {
        var database = NewDatabase("goymen_erp_initial_reference");
        var directory = Directory.CreateTempSubdirectory("goymen-initial-reference-");
        try
        {
            await database.CreateAsync(rcsiEnabled: true);
            await using var host = Host(database);
            var services = host.Services;
            Assert.Equal(DatabaseCommandLine.ExitCompleted, (await RunDatabaseAsync(services)).ExitCode);
            var approved = Write(directory, "approved.json", File(legalNameOfFirst: "SENTETIK Birinci Şirket A.Ş."));

            var dryRun = await RunAsync(services, approved);
            Assert.True(dryRun.ExitCode == SetupCommandLine.ExitCompleted, dryRun.Error);
            Assert.Contains(SetupCommandTexts.DryRun, dryRun.Output, StringComparison.Ordinal);
            Assert.Equal((0, 0), await CountsAsync(database));

            var apply = await RunAsync(services, approved, apply: true);
            Assert.True(apply.ExitCode == SetupCommandLine.ExitCompleted, apply.Error);
            Assert.Contains(SetupCommandTexts.Company("SNT-A", created: true), apply.Output, StringComparison.Ordinal);
            Assert.Contains(SetupCommandTexts.Company("SNT-P", created: true), apply.Output, StringComparison.Ordinal);
            Assert.Contains(SetupCommandTexts.Role(AdminRole, created: true), apply.Output, StringComparison.Ordinal);
            Assert.Equal((3, 1), await CountsAsync(database));
            Assert.Equal(0, await ScalarAsync(database, "SELECT COUNT(*) FROM [identity].[RoleAssignments]"));
            Assert.Equal(0, await ScalarAsync(database, "SELECT COUNT(*) FROM [identity].[Users]"));
            Assert.Equal(3, await ScalarAsync(database,
                "SELECT COUNT(*) FROM [identity].[RolePermissions] p JOIN [identity].[Roles] r ON r.[Id] = p.[RoleId] "
                + $"WHERE r.[Code] = N'{AdminRole}' AND r.[IsActive] = 1 AND r.[IsSystem] = 1"));
            Assert.Equal(1, await ScalarAsync(database,
                "SELECT COUNT(*) FROM [organization].[Companies] WHERE [Code] = N'SNT-P' AND [IsPlaceholder] = 1 AND [Vkn] IS NULL "
                + "AND [InvoiceCapable] = 0"));

            var again = await RunAsync(services, approved, apply: true);
            Assert.True(again.ExitCode == SetupCommandLine.ExitCompleted, again.Error);
            Assert.Contains(SetupCommandTexts.Company("SNT-A", created: false), again.Output, StringComparison.Ordinal);
            Assert.Contains(SetupCommandTexts.Role(AdminRole, created: false), again.Output, StringComparison.Ordinal);
            Assert.Equal((3, 1), await CountsAsync(database));

            var renamed = await RunAsync(services, Write(directory, "renamed.json", File(legalNameOfFirst: "SENTETIK Değişmiş Unvan A.Ş.")),
                apply: true);
            Assert.Equal(SetupCommandLine.ExitRefused, renamed.ExitCode);
            Assert.Contains("SNT-A", renamed.Error, StringComparison.Ordinal);
            Assert.Equal(1, await ScalarAsync(database,
                "SELECT COUNT(*) FROM [organization].[Companies] WHERE [Code] = N'SNT-A' AND [LegalName] = N'SENTETIK Birinci Şirket A.Ş.'"));

            var fewer = await RunAsync(services, Write(directory, "fewer.json", File(legalNameOfFirst: "SENTETIK Birinci Şirket A.Ş.",
                includeSecond: false)), apply: true);
            Assert.Equal(SetupCommandLine.ExitRefused, fewer.ExitCode);
            Assert.Equal((3, 1), await CountsAsync(database));
        }
        finally
        {
            directory.Delete(recursive: true);
            await database.DropAsync();
        }
    }

    [SqlServerFact]
    public async Task Initial_reference_roles_load_once_with_exact_permissions_and_a_differing_or_missing_role_is_refused_without_writes()
    {
        var database = NewDatabase("goymen_erp_initial_roles");
        var directory = Directory.CreateTempSubdirectory("goymen-initial-roles-");
        try
        {
            await database.CreateAsync(rcsiEnabled: true);
            await using var host = Host(database);
            var services = host.Services;
            Assert.Equal(DatabaseCommandLine.ExitCompleted, (await RunDatabaseAsync(services)).ExitCode);
            var approved = Write(directory, "approved.json", File(legalNameOfFirst: "SENTETIK Birinci Şirket A.Ş.", roles: Roles()));

            var apply = await RunAsync(services, approved, apply: true);
            Assert.True(apply.ExitCode == SetupCommandLine.ExitCompleted, apply.Error);
            Assert.Contains(SetupCommandTexts.CatalogueRoles(2), apply.Output, StringComparison.Ordinal);
            foreach (var code in new[] { AdminRole, "SENTETIK-SAT", ProductMasterAssignment.BackupRoleCode })
                Assert.Contains(SetupCommandTexts.Role(code, created: true), apply.Output, StringComparison.Ordinal);
            Assert.Equal((3, 3), await CountsAsync(database));
            var expected = new Dictionary<string, string>
            {
                [AdminRole] = "1|" + string.Join(",", new[] { ErpPermissions.IdentityRolesManage, ErpPermissions.OrganizationCompaniesOpen,
                    ErpPermissions.OrganizationSitesRead }.Order(StringComparer.Ordinal)),
                ["SENTETIK-SAT"] = "0|" + string.Join(",", new[] { ErpPermissions.OrganizationContextRead,
                    ErpPermissions.OrganizationSitesRead }.Order(StringComparer.Ordinal)),
                [ProductMasterAssignment.BackupRoleCode] = "1|" + string.Join(",", new[] { ErpPermissions.IdentityAccessApprove,
                    ErpPermissions.OrganizationSitesRead }.Order(StringComparer.Ordinal)),
            };
            Assert.Equal(expected, await RoleImagesAsync(database));
            Assert.Equal(0, await ScalarAsync(database, "SELECT COUNT(*) FROM [identity].[RoleAssignments]"));

            var again = await RunAsync(services, approved, apply: true);
            Assert.True(again.ExitCode == SetupCommandLine.ExitCompleted, again.Error);
            foreach (var code in new[] { AdminRole, "SENTETIK-SAT", ProductMasterAssignment.BackupRoleCode })
                Assert.Contains(SetupCommandTexts.Role(code, created: false), again.Output, StringComparison.Ordinal);
            Assert.Equal(expected, await RoleImagesAsync(database));

            // A differing role and an extra company: the role comparison runs before the company load, so neither is written.
            const string extraCompany = """{ "id": "5e000000-0000-4000-8000-000000000004", "code": "SNT-Q", "legalName": "SENTETIK Ek Yer Tutucu", "vkn": null, "isPlaceholder": true, "invoiceCapable": false },""";
            var differing = File(legalNameOfFirst: "SENTETIK Birinci Şirket A.Ş.", roles: Roles(ErpPermissions.OrganizationSitesRead))
                .Replace("\"companies\": [", "\"companies\": [ " + extraCompany, StringComparison.Ordinal);
            var refused = await RunAsync(services, Write(directory, "differing.json", differing), apply: true);
            Assert.Equal(SetupCommandLine.ExitRefused, refused.ExitCode);
            Assert.Contains("SENTETIK-SAT", refused.Error, StringComparison.Ordinal);
            Assert.Equal((3, 3), await CountsAsync(database));
            Assert.Equal(expected, await RoleImagesAsync(database));

            var adminOnly = await RunAsync(services, Write(directory, "admin-only.json", File(legalNameOfFirst: "SENTETIK Birinci Şirket A.Ş.")),
                apply: true);
            Assert.Equal(SetupCommandLine.ExitRefused, adminOnly.ExitCode);
            Assert.Equal(expected, await RoleImagesAsync(database));
        }
        finally
        {
            directory.Delete(recursive: true);
            await database.DropAsync();
        }
    }

    private static async Task<Dictionary<string, string>> RoleImagesAsync(SqlServerTestDatabase database)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT r.[Code], r.[IsSystem], r.[IsActive], p.[PermissionCode] FROM [identity].[Roles] r "
            + "LEFT JOIN [identity].[RolePermissions] p ON p.[RoleId] = r.[Id]";
        var rows = new List<(string Code, bool IsSystem, bool IsActive, string? Permission)>();
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                rows.Add((reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.IsDBNull(3) ? null : reader.GetString(3)));
        Assert.All(rows, row => Assert.True(row.IsActive));
        return rows.GroupBy(row => row.Code).ToDictionary(group => group.Key, group => (group.First().IsSystem ? "1|" : "0|")
            + string.Join(",", group.Select(row => row.Permission).OfType<string>().Order(StringComparer.Ordinal)));
    }

    internal static string File(string legalNameOfFirst, bool includeSecond = true, string? roles = null) => $$"""
        {
          "format": "{{SetupCommandLine.Format}}",
          "approval": { "approvedBy": "SENTETIK Onaylayan", "approvedOn": "2026-12-02", "reference": "SENTETIK kayıt" },
          "companies": [
            { "id": "5e000000-0000-4000-8000-000000000001", "code": "SNT-A", "legalName": "{{legalNameOfFirst}}", "vkn": "9000000017", "isPlaceholder": false, "invoiceCapable": true },
            {{(includeSecond ? """{ "id": "5e000000-0000-4000-8000-000000000002", "code": "SNT-B", "legalName": "SENTETIK İkinci Şirket Ltd.", "vkn": "9000000025", "isPlaceholder": false, "invoiceCapable": false },""" : "")}}
            { "id": "5e000000-0000-4000-8000-000000000003", "code": "SNT-P", "legalName": "SENTETIK Yer Tutucu", "vkn": null, "isPlaceholder": true, "invoiceCapable": false }
          ],
          "systemAdministratorRole": {
            "id": "5e000000-0000-4000-8000-0000000000aa", "code": "{{AdminRole}}", "name": "SENTETIK Sistem Yöneticisi",
            "permissions": ["{{ErpPermissions.OrganizationCompaniesOpen}}", "{{ErpPermissions.IdentityRolesManage}}", "{{ErpPermissions.OrganizationSitesRead}}"]
          }{{(roles is null ? "" : ",\n  \"roles\": " + roles)}}
        }
        """;

    /// <summary>A SENTETIK catalogue role as the setup file spells it.</summary>
    internal static string Role(string id, string code, string name, params string[] permissions) =>
        $$"""{ "id": "{{id}}", "code": "{{code}}", "name": "{{name}}", "permissions": [{{string.Join(", ", permissions.Select(p => "\"" + p + "\""))}}] }""";

    internal const string SalesRoleId = "5e000000-0000-4000-8000-0000000000b1";
    internal const string BackupRoleId = "5e000000-0000-4000-8000-0000000000b2";

    /// <summary>Two SENTETIK catalogue roles: an ordinary business role and the System Administrator Backup.</summary>
    internal static string Roles(params string[] salesPermissions) =>
        "[" + Role(SalesRoleId, "SENTETIK-SAT", "SENTETIK Satış",
                salesPermissions.Length > 0 ? salesPermissions : [ErpPermissions.OrganizationContextRead, ErpPermissions.OrganizationSitesRead])
            + ", " + Role(BackupRoleId, ProductMasterAssignment.BackupRoleCode, "SENTETIK Sistem Yöneticisi Yedeği",
                ErpPermissions.IdentityAccessApprove, ErpPermissions.OrganizationSitesRead) + "]";

    internal static string Write(DirectoryInfo directory, string name, string json)
    {
        var path = Path.Combine(directory.FullName, name);
        System.IO.File.WriteAllText(path, json, new UTF8Encoding(false));
        return path;
    }

    internal static async Task<(int ExitCode, string Output, string Error)> RunAsync(IServiceProvider services, string path,
        bool apply = false, string? extra = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        string[] args = extra is not null
            ? [SetupCommandLine.CommandGroup, SetupCommandLine.InitialReferenceCommand, SetupCommandLine.FileFlag, path, extra]
            : apply
                ? [SetupCommandLine.CommandGroup, SetupCommandLine.InitialReferenceCommand, SetupCommandLine.FileFlag, path, SetupCommandLine.ApplyFlag]
                : [SetupCommandLine.CommandGroup, SetupCommandLine.InitialReferenceCommand, SetupCommandLine.FileFlag, path];
        var exitCode = await SetupCommandLine.RunAsync(services, args, output, error, CancellationToken.None);
        return (exitCode, output.ToString(), error.ToString());
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunDatabaseAsync(IServiceProvider services)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await DatabaseCommandLine.RunAsync(services, Migrate, output, error, CancellationToken.None);
        return (exitCode, output.ToString(), error.ToString());
    }

    private static SqlServerRelationalApiFactory Host(SqlServerTestDatabase database) =>
        new(BaseConnection(), databaseName: database.Name, testDatabase: database,
            configurationOverrides: new Dictionary<string, string?>
            {
                ["DatabaseStartup:Mode"] = "ValidateOnly",
                ["Identity:AdminRoleCode"] = AdminRole,
            });

    private static async Task<(int Companies, int Roles)> CountsAsync(SqlServerTestDatabase database) =>
        (await ScalarAsync(database, "SELECT COUNT(*) FROM [organization].[Companies]"),
            await ScalarAsync(database, "SELECT COUNT(*) FROM [identity].[Roles]"));

    private static async Task<int> ScalarAsync(SqlServerTestDatabase database, string sql)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string BaseConnection() =>
        Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;

    private static SqlServerTestDatabase NewDatabase(string prefix) =>
        new(BaseConnection(), $"{prefix}_{Guid.NewGuid():N}", Environment.GetEnvironmentVariable("GOYMEN_ERP_TEST_SQLSERVER_DATA_DIRECTORY"));
}
