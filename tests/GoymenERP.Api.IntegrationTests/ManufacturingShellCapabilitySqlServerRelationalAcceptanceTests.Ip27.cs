using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using static GoymenERP.Api.IntegrationTests.ShellCapabilitySyntheticGrants;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Manufacturing 1.16 publishes the order reopen
/// control. Through the real host on a real SQL Server it opens only for the order read AND the reopen AND the
/// caller's Accounting period read, in the context company, company-wide. Synthetic, isolated grants in this test's own
/// database; no Sinan, role-package (ROL-D30) or production grant.
/// </summary>
public sealed partial class ManufacturingShellCapabilitySqlServerRelationalAcceptanceTests
{
    private static readonly string[] ReopenOnly = ["manufacturing.orders.reopen"];

    [SqlServerFact]
    public async Task The_published_IP27_order_reopen_control_needs_the_order_read_the_reopen_and_the_period_read_together()
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(baseConnection);
        try
        {
            using (var startup = factory.CreateClient())
            {
                (await startup.GetAsync("/health/live")).EnsureSuccessStatusCode();
            }

            var companyA = TestCompanyIds.CompanyA;
            var companyB = TestCompanyIds.CompanyB;

            // Any two of the three names open nothing.
            await GrantAllAsync(factory, TestUsers.CompanyA, companyA, ErpPermissions.ManufacturingOrdersRead,
                ErpPermissions.ManufacturingOrdersReopen);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyA, companyA, ReopenOnly));
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, companyA, ErpPermissions.ManufacturingOrdersRead,
                ErpPermissions.AccountingPeriodsRead);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, companyA, ReopenOnly));
            await GrantAllAsync(factory, TestUsers.SiteAuditReader, companyA, ErpPermissions.ManufacturingOrdersReopen,
                ErpPermissions.AccountingPeriodsRead);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.SiteAuditReader, companyA, ReopenOnly));

            // All three: the control opens.
            await GrantAllAsync(factory, TestUsers.CompanyA, companyA, ErpPermissions.AccountingPeriodsRead);
            Assert.Equal(ReopenOnly, await CapabilitiesAsync(factory, TestUsers.CompanyA, companyA, ReopenOnly));

            // Company A's grants open nothing in company B for the same actor.
            await GrantAllAsync(factory, TestUsers.CompanyA, companyB, ErpPermissions.OrganizationLocationsRead);
            Assert.True(await ResolvesAsync(factory, TestUsers.CompanyA, companyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyA, companyB, ReopenOnly));

            // Company-wide is the rule: the three names granted on a site open nothing.
            await GrantAllAsync(factory, TestUsers.NoAssignment, companyB, ErpPermissions.OrganizationLocationsRead);
            foreach (var permission in new[]
                     {
                         ErpPermissions.ManufacturingOrdersRead, ErpPermissions.ManufacturingOrdersReopen,
                         ErpPermissions.AccountingPeriodsRead,
                     })
            {
                await GrantAsync(factory, TestUsers.NoAssignment, companyB, permission, AccessScopeType.Site, SyntheticSiteOfB);
            }

            Assert.True(await ResolvesAsync(factory, TestUsers.NoAssignment, companyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.NoAssignment, companyB, ReopenOnly));
        }
        finally
        {
            await DropAsync(factory, baseConnection);
        }
    }
}
