using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using static GoymenERP.Api.IntegrationTests.ShellCapabilitySyntheticGrants;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Settings 1.23 publishes its formerly staged
/// screens. Through the real host on a real SQL Server each opens only for its own permission set in the context company,
/// company-wide. Document templates (item 4, "Her iş ayrı sayfa"): the prepare and publish pages of a module are separate
/// and each opens under its own permission ALONE — holding one never opens the other. Synthetic, isolated grants in this
/// test's own database; no Sinan, role-package (ROL-D30) or production grant.
/// </summary>
public sealed class SettingsShellCapabilitySqlServerRelationalAcceptanceTests
{
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;

    private static readonly string[] Published =
    [
        "documents.company-branding.manage",
        "documents.templates.inventory.prepare", "documents.templates.inventory.publish",
        "documents.templates.logistics.prepare", "documents.templates.logistics.publish",
        "documents.templates.sales.prepare", "documents.templates.sales.publish",
        "settings.bank-institutions.prepare", "settings.cash-count-difference-policies.prepare",
        "settings.collateral-rate-policies.prepare", "settings.finance-policies.prepare",
        "settings.finance-policies.publish", "settings.finance-policies.publish-critical",
        "settings.purchasing-subcontract-tax-default.manage", "settings.sales-subcontract-tax-default.manage",
    ];

    [SqlServerFact]
    public async Task The_published_IP27_Settings_screens_open_only_for_their_own_permission_and_template_pages_stay_separate()
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(baseConnection);
        try
        {
            using (var startup = factory.CreateClient())
            {
                (await startup.GetAsync("/health/live")).EnsureSuccessStatusCode();
            }

            // Each template purpose alone opens exactly its own page.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, ErpPermissions.DocumentsSalesTemplatePrepare);
            Assert.Equal(new[] { "documents.templates.sales.prepare" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Published));
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, CompanyA, ErpPermissions.DocumentsSalesTemplatePublish);
            Assert.Equal(new[] { "documents.templates.sales.publish" },
                await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, CompanyA, Published));
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, ErpPermissions.DocumentsInventoryTemplatePublish,
                ErpPermissions.DocumentsLogisticsTemplatePrepare, ErpPermissions.DocumentsCompanyBrandingManage);
            Assert.Equal(new[] { "documents.company-branding.manage", "documents.templates.inventory.publish",
                    "documents.templates.logistics.prepare", "documents.templates.sales.prepare" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Published));

            // The policy prepare opens the four policy pages; publish and publish-critical are controls that AND it.
            await GrantAllAsync(factory, TestUsers.SiteAuditReader, CompanyA, ErpPermissions.SettingsPoliciesPublish,
                ErpPermissions.SettingsPoliciesPublishCritical);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.SiteAuditReader, CompanyA, Published));
            await GrantAllAsync(factory, TestUsers.SiteAuditReader, CompanyA, ErpPermissions.SettingsPoliciesPrepare);
            Assert.Equal(new[] { "settings.bank-institutions.prepare", "settings.cash-count-difference-policies.prepare",
                    "settings.collateral-rate-policies.prepare", "settings.finance-policies.prepare",
                    "settings.finance-policies.publish", "settings.finance-policies.publish-critical" },
                await CapabilitiesAsync(factory, TestUsers.SiteAuditReader, CompanyA, Published));
            await GrantAllAsync(factory, TestUsers.NoAssignment, CompanyA, ErpPermissions.SettingsPoliciesPrepare,
                ErpPermissions.SettingsPoliciesPublish);
            Assert.Equal(new[] { "settings.bank-institutions.prepare", "settings.cash-count-difference-policies.prepare",
                    "settings.collateral-rate-policies.prepare", "settings.finance-policies.prepare",
                    "settings.finance-policies.publish" },
                await CapabilitiesAsync(factory, TestUsers.NoAssignment, CompanyA, Published));

            // The subcontract tax default pages follow their own module's order approval.
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, CompanyB, ErpPermissions.SalesOrdersApprove);
            Assert.Equal(new[] { "settings.sales-subcontract-tax-default.manage" },
                await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, CompanyB, Published));
            await GrantAllAsync(factory, TestUsers.CompanyB, CompanyB, ErpPermissions.PurchasingOrdersApprove);
            Assert.Equal(new[] { "settings.purchasing-subcontract-tax-default.manage" },
                await CapabilitiesAsync(factory, TestUsers.CompanyB, CompanyB, Published));

            // Company A's grants open nothing in company B for the same actor.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyB, ErpPermissions.OrganizationLocationsRead);
            Assert.True(await ResolvesAsync(factory, TestUsers.CompanyA, CompanyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyB, Published));

            // Company-wide is the rule: every name granted on a site opens nothing.
            await GrantAllAsync(factory, TestUsers.Unprovisioned, CompanyB, ErpPermissions.OrganizationLocationsRead);
            foreach (var permission in new[]
                     {
                         ErpPermissions.DocumentsCompanyBrandingManage, ErpPermissions.DocumentsSalesTemplatePrepare,
                         ErpPermissions.DocumentsSalesTemplatePublish, ErpPermissions.DocumentsInventoryTemplatePrepare,
                         ErpPermissions.DocumentsInventoryTemplatePublish, ErpPermissions.DocumentsLogisticsTemplatePrepare,
                         ErpPermissions.DocumentsLogisticsTemplatePublish, ErpPermissions.SettingsPoliciesPrepare,
                         ErpPermissions.SettingsPoliciesPublish, ErpPermissions.SettingsPoliciesPublishCritical,
                         ErpPermissions.SalesOrdersApprove, ErpPermissions.PurchasingOrdersApprove,
                     })
            {
                await GrantAsync(factory, TestUsers.Unprovisioned, CompanyB, permission, AccessScopeType.Site, SyntheticSiteOfB);
            }

            Assert.True(await ResolvesAsync(factory, TestUsers.Unprovisioned, CompanyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.Unprovisioned, CompanyB, Published));
        }
        finally
        {
            await DropAsync(factory, baseConnection);
        }
    }
}
