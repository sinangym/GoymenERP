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

}
