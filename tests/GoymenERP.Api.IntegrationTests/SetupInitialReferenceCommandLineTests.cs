using GoymenERP.Api.Startup;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S5 <c>setup initial-reference</c> file checks without a database (SENTETIK): unknown fields, a missing approval, a bad VKN
/// check digit, an invoice-capable placeholder, a role code other than <c>Identity:AdminRoleCode</c>, an uncatalogued
/// permission, the first-administrator selection permission (KIM-D56) and a role without a Critical permission are refused
/// before any read or write; extra arguments are a usage error.
/// </summary>
public sealed class SetupInitialReferenceCommandLineTests
{
    [Fact]
    public async Task The_file_must_be_exact_and_approved_and_the_role_must_be_a_catalogued_critical_package_without_first_admin_selection()
    {
        var directory = Directory.CreateTempSubdirectory("goymen-initial-reference-");
        try
        {
            var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection()
                .AddSingleton(Microsoft.Extensions.Options.Options.Create(
                    new GoymenERP.Modules.Identity.Infrastructure.Bootstrap.IdentityBootstrapOptions { AdminRoleCode = PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.AdminRole }))
                .BuildServiceProvider();
            var good = PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.File(legalNameOfFirst: "SENTETIK Birinci Şirket A.Ş.");
            var cases = new (string Name, string Json)[]
            {
                ("unknown-field", good.Replace("\"format\"", "\"extra\": 1, \"format\"", StringComparison.Ordinal)),
                ("no-approval", good.Replace("\"approvedBy\": \"SENTETIK Onaylayan\"", "\"approvedBy\": \"\"", StringComparison.Ordinal)),
                ("bad-check-digit", good.Replace("9000000017", "9000000018", StringComparison.Ordinal)),
                ("placeholder-invoice", good.Replace("\"isPlaceholder\": true, \"invoiceCapable\": false",
                    "\"isPlaceholder\": true, \"invoiceCapable\": true", StringComparison.Ordinal)),
                ("role-code", good.Replace($"\"code\": \"{PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.AdminRole}\"", "\"code\": \"BASKA\"", StringComparison.Ordinal)),
                ("unknown-permission", good.Replace(ErpPermissions.OrganizationSitesRead, "sentetik.unknown.permission", StringComparison.Ordinal)),
                ("first-admin", good.Replace(ErpPermissions.OrganizationSitesRead, ErpPermissions.IdentityCompanyFirstAdminAssign, StringComparison.Ordinal)),
                ("no-critical", good.Replace(ErpPermissions.OrganizationCompaniesOpen, ErpPermissions.OrganizationLocationsRead, StringComparison.Ordinal)
                    .Replace(ErpPermissions.IdentityRolesManage, ErpPermissions.OrganizationWorkCentersRead, StringComparison.Ordinal)),
            };
            foreach (var (name, json) in cases)
            {
                var run = await PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.RunAsync(services, PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.Write(directory, name + ".json", json));
                Assert.True(run.ExitCode == SetupCommandLine.ExitRefused, $"{name}: {run.ExitCode} {run.Error}");
                Assert.DoesNotContain(SetupCommandTexts.DryRun, run.Output, StringComparison.Ordinal);
            }

            var usage = await PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.RunAsync(services, PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.Write(directory, "good.json", good), apply: false, extra: "--yes");
            Assert.Equal(SetupCommandLine.ExitUsage, usage.ExitCode);
            var dry = await PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.RunAsync(services, PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.Write(directory, "good2.json", good));
            Assert.True(dry.ExitCode == SetupCommandLine.ExitCompleted, dry.Error);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task The_optional_roles_list_is_checked_whole_before_any_read_and_a_file_without_it_is_unchanged()
    {
        var directory = Directory.CreateTempSubdirectory("goymen-initial-roles-");
        try
        {
            var services = Services();
            const string first = "SENTETIK Birinci Şirket A.Ş.";
            const string admin = PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.AdminRole;
            static string Sales(string code = "SENTETIK-SAT", string name = "SENTETIK Satış", string id = PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.SalesRoleId,
                params string[] permissions) =>
                PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.Role(id, code, name,
                    permissions.Length > 0 ? permissions : [ErpPermissions.OrganizationSitesRead]);
            var cases = new (string Name, string Roles)[]
            {
                ("empty-list", "[]"),
                ("null-element", "[null]"),
                ("missing-permissions", """[{ "id": "5e000000-0000-4000-8000-0000000000b1", "code": "SENTETIK-SAT", "name": "SENTETIK Satış" }]"""),
                ("unknown-field", """[{ "id": "5e000000-0000-4000-8000-0000000000b1", "code": "SENTETIK-SAT", "name": "SENTETIK Satış", "permissions": ["organization.sites.read"], "isSystem": true }]"""),
                ("empty-permissions", "[" + Sales().Replace("\"organization.sites.read\"", "", StringComparison.Ordinal) + "]"),
                ("duplicate-permission", "[" + Sales(permissions: [ErpPermissions.OrganizationSitesRead, ErpPermissions.OrganizationSitesRead]) + "]"),
                ("unknown-permission", "[" + Sales(permissions: ["sentetik.unknown.permission"]) + "]"),
                ("first-admin", "[" + Sales(permissions: [ErpPermissions.IdentityCompanyFirstAdminAssign]) + "]"),
                ("companies-open", "[" + Sales(permissions: [ErpPermissions.OrganizationCompaniesOpen]) + "]"),
                ("admin-id", "[" + Sales(id: "5e000000-0000-4000-8000-0000000000aa") + "]"),
                ("admin-code", "[" + Sales(code: admin.ToLowerInvariant()) + "]"),
                ("duplicate-id", "[" + Sales() + ", " + Sales(code: "SENTETIK-ALM") + "]"),
                ("duplicate-code", "[" + Sales() + ", " + Sales(id: PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.BackupRoleId) + "]"),
                ("long-code", "[" + Sales(code: new string('C', 65)) + "]"),
                ("blank-name", "[" + Sales(name: " ") + "]"),
                ("system-administrator-code", "[" + Sales(code: GoymenERP.Modules.Identity.Domain.Assignments.ProductMasterAssignment.RequiredRoleCode) + "]"),
            };
            foreach (var (name, roles) in cases)
            {
                var run = await PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.RunAsync(services,
                    PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.Write(directory, name + ".json",
                        PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.File(first, roles: roles)));
                Assert.True(run.ExitCode == SetupCommandLine.ExitRefused, $"{name}: {run.ExitCode} {run.Error}");
                Assert.DoesNotContain(SetupCommandTexts.DryRun, run.Output, StringComparison.Ordinal);
            }

            var withRoles = await PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.RunAsync(services,
                PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.Write(directory, "roles.json",
                    PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.File(first,
                        roles: PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.Roles())));
            Assert.True(withRoles.ExitCode == SetupCommandLine.ExitCompleted, withRoles.Error);
            Assert.Contains(SetupCommandTexts.CatalogueRoles(2), withRoles.Output, StringComparison.Ordinal);
            Assert.Contains(SetupCommandTexts.DryRun, withRoles.Output, StringComparison.Ordinal);

            foreach (var (name, json) in new[]
                     {
                         ("without-roles", PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.File(first)),
                         ("null-roles", PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.File(first, roles: "null")),
                     })
            {
                var run = await PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.RunAsync(services,
                    PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.Write(directory, name + ".json", json));
                Assert.True(run.ExitCode == SetupCommandLine.ExitCompleted, $"{name}: {run.Error}");
                Assert.DoesNotContain("katalog rolü", run.Output, StringComparison.Ordinal);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task The_synthetic_sample_file_of_the_operations_guide_passes_the_dry_run()
    {
        var sample = Path.Combine(RepositoryRoot(), "docs", "operations", "veri", "ilk_kurulum_referansi_v1.ornek.json");
        var run = await PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.RunAsync(Services(), sample);
        Assert.True(run.ExitCode == SetupCommandLine.ExitCompleted, run.Error);
        Assert.Contains(SetupCommandTexts.CatalogueRoles(2), run.Output, StringComparison.Ordinal);
    }

    private static ServiceProvider Services() => new ServiceCollection()
        .AddSingleton(Microsoft.Extensions.Options.Options.Create(
            new GoymenERP.Modules.Identity.Infrastructure.Bootstrap.IdentityBootstrapOptions { AdminRoleCode = PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.AdminRole }))
        .BuildServiceProvider();

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) return directory.FullName;
        throw new InvalidOperationException("SENTETIK repository root not found.");
    }
}
