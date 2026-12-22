using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Identity.Domain.Assignments;
using static GoymenERP.Api.IntegrationTests.ShellCapabilitySyntheticGrants;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Accounting 1.24 publishes the ten stock cost
/// routes. Through the real host on a real SQL Server each opens only for its own permission set in the context company,
/// company-wide: the maker routes under the reversal propose (manufacturing cost difference also needs the period and
/// account plan reads) or the normal journal draft create, the checker routes under the reversal approve or the draft
/// approve. Synthetic, isolated grants in this test's own database; no Sinan, role-package (ROL-D30) or production grant.
/// </summary>
public sealed partial class AccountingShellCapabilitySqlServerRelationalAcceptanceTests
{
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;

    private static readonly string[] StockCost =
    [
        "accounting.invoice-line-cogs.approve", "accounting.invoice-line-cogs.prepare",
        "accounting.invoiced-shipment-costs.approve", "accounting.invoiced-shipment-costs.prepare",
        "accounting.invoiced-shipment-costs.reverse", "accounting.invoiced-shipment-costs.reverse-approve",
        "accounting.manufacturing-cost-differences.approve", "accounting.manufacturing-cost-differences.prepare",
        "accounting.purchase-cost-differences.approve", "accounting.purchase-cost-differences.prepare",
    ];

    [SqlServerFact]
    public async Task The_published_IP27_stock_cost_routes_open_only_for_their_maker_or_checker_permission_sets()
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(baseConnection);
        try
        {
            using (var startup = factory.CreateClient())
            {
                (await startup.GetAsync("/health/live")).EnsureSuccessStatusCode();
            }

            // The reversal propose: three maker routes; the manufacturing one waits for its two reads.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, AccountingJournalReversalPermissionNamesV1.Propose);
            Assert.Equal(new[] { "accounting.invoice-line-cogs.prepare", "accounting.invoiced-shipment-costs.reverse",
                    "accounting.purchase-cost-differences.prepare" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, StockCost));
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, AccountingPermissionManifestV1.PeriodsRead);
            Assert.Equal(new[] { "accounting.invoice-line-cogs.prepare", "accounting.invoiced-shipment-costs.reverse",
                    "accounting.purchase-cost-differences.prepare" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, StockCost));
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, AccountPlanPermissionNamesV1.Read);
            Assert.Equal(new[] { "accounting.invoice-line-cogs.prepare", "accounting.invoiced-shipment-costs.reverse",
                    "accounting.manufacturing-cost-differences.prepare", "accounting.purchase-cost-differences.prepare" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, StockCost));

            // The reversal approve alone: the four checker routes, none of the maker's.
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, CompanyA, AccountingJournalReversalPermissionNamesV1.Approve);
            Assert.Equal(new[] { "accounting.invoice-line-cogs.approve", "accounting.invoiced-shipment-costs.reverse-approve",
                    "accounting.manufacturing-cost-differences.approve", "accounting.purchase-cost-differences.approve" },
                await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, CompanyA, StockCost));

            // The normal journal draft names: the invoiced shipment cost prepare and approve routes, each its own.
            await GrantAllAsync(factory, TestUsers.SiteAuditReader, CompanyA, NormalJournalPermissionNamesV1.DraftCreate);
            Assert.Equal(new[] { "accounting.invoiced-shipment-costs.prepare" },
                await CapabilitiesAsync(factory, TestUsers.SiteAuditReader, CompanyA, StockCost));
            await GrantAllAsync(factory, TestUsers.SiteAuditReader, CompanyB, NormalJournalPermissionNamesV1.DraftApprove);
            Assert.Equal(new[] { "accounting.invoiced-shipment-costs.approve" },
                await CapabilitiesAsync(factory, TestUsers.SiteAuditReader, CompanyB, StockCost));

            // The two reads without the reversal propose open nothing.
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, CompanyB, AccountingPermissionManifestV1.PeriodsRead,
                AccountPlanPermissionNamesV1.Read);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, CompanyB, StockCost));

            // Company A's grants open nothing in company B for the same actor.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyB, ErpPermissions.OrganizationLocationsRead);
            Assert.True(await ResolvesAsync(factory, TestUsers.CompanyA, CompanyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyB, StockCost));

            // Company-wide is the rule: every name granted on a site opens nothing.
            await GrantAllAsync(factory, TestUsers.NoAssignment, CompanyB, ErpPermissions.OrganizationLocationsRead);
            foreach (var permission in new[]
                     {
                         AccountingJournalReversalPermissionNamesV1.Propose, AccountingJournalReversalPermissionNamesV1.Approve,
                         NormalJournalPermissionNamesV1.DraftCreate, NormalJournalPermissionNamesV1.DraftApprove,
                         AccountingPermissionManifestV1.PeriodsRead, AccountPlanPermissionNamesV1.Read,
                     })
            {
                await GrantAsync(factory, TestUsers.NoAssignment, CompanyB, permission, AccessScopeType.Site, SyntheticSiteOfB);
            }

            Assert.True(await ResolvesAsync(factory, TestUsers.NoAssignment, CompanyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.NoAssignment, CompanyB, StockCost));
        }
        finally
        {
            await DropAsync(factory, baseConnection);
        }
    }
}
