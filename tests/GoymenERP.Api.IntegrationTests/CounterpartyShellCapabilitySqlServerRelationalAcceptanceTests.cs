using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using static GoymenERP.Api.IntegrationTests.ShellCapabilitySyntheticGrants;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Counterparty 1.12 publishes the
/// <c>cari.accounts.link</c> workspace. Through the real host on a real SQL Server it opens only for the account create
/// AND the party read, in the context company, company-wide. Synthetic, isolated grants in this test's own database; no
/// Sinan, role-package (ROL-D30) or production grant.
/// </summary>
public sealed class CounterpartyShellCapabilitySqlServerRelationalAcceptanceTests
{
    private static readonly string[] LinkOnly = ["cari.accounts.link"];

    [SqlServerFact]
    public async Task The_published_IP27_account_link_workspace_needs_the_account_create_and_the_party_read_together()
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

            await GrantAllAsync(factory, TestUsers.CompanyAViewer, companyA, ErpPermissions.CounterpartyAccountsCreate);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, companyA, LinkOnly));
            await GrantAllAsync(factory, TestUsers.SiteAuditReader, companyA, ErpPermissions.CounterpartyPartiesRead);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.SiteAuditReader, companyA, LinkOnly));
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, companyA, ErpPermissions.CounterpartyPartiesRead);
            Assert.Equal(LinkOnly, await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, companyA, LinkOnly));

            // Company A's grants open nothing in company B for the same actor.
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, companyB, ErpPermissions.OrganizationLocationsRead);
            Assert.True(await ResolvesAsync(factory, TestUsers.CompanyAViewer, companyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, companyB, LinkOnly));

            // Company-wide is the rule: both names granted on a site open nothing.
            await GrantAllAsync(factory, TestUsers.NoAssignment, companyB, ErpPermissions.OrganizationLocationsRead);
            await GrantAsync(factory, TestUsers.NoAssignment, companyB, ErpPermissions.CounterpartyAccountsCreate,
                AccessScopeType.Site, SyntheticSiteOfB);
            await GrantAsync(factory, TestUsers.NoAssignment, companyB, ErpPermissions.CounterpartyPartiesRead,
                AccessScopeType.Site, SyntheticSiteOfB);
            Assert.True(await ResolvesAsync(factory, TestUsers.NoAssignment, companyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.NoAssignment, companyB, LinkOnly));
        }
        finally
        {
            await DropAsync(factory, baseConnection);
        }
    }
}
