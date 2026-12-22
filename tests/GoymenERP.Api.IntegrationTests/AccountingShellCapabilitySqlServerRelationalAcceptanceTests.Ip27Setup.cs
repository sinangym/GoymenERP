using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Identity.Domain.Assignments;
using static GoymenERP.Api.IntegrationTests.ShellCapabilitySyntheticGrants;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Accounting 1.25 publishes the account plan,
/// fiscal classification, posting mapping (read, prepare, activate), source voucher (list, approve) and journal reversal
/// (propose control, approval route) declarations. Through the real host on a real SQL Server each opens only for its
/// whole permission set in the context company, company-wide: every AND side alone opens nothing of its pair, company A's
/// names open nothing in company B, and every name granted on a site opens nothing. Synthetic, isolated grants in this
/// test's own database; no Sinan, role-package (ROL-D30) or production grant.
/// </summary>
public sealed partial class AccountingShellCapabilitySqlServerRelationalAcceptanceTests
{
    private static readonly string[] Setup =
    [
        "accounting.account-plan", "accounting.fiscal-classifications.manage",
        "accounting.journal-reversals.approve", "accounting.journal-reversals.propose",
        "accounting.posting-mappings.activate", "accounting.posting-mappings.prepare", "accounting.posting-mappings.read",
        "accounting.source-vouchers.approve", "accounting.source-vouchers.list",
    ];

    [SqlServerFact]
    public async Task The_published_IP27_accounting_setup_and_reversal_surfaces_open_only_for_their_whole_permission_sets()
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(baseConnection);
        try
        {
            using (var startup = factory.CreateClient())
            {
                (await startup.GetAsync("/health/live")).EnsureSuccessStatusCode();
            }

            // The journal read alone: the source voucher list only; the propose and approve controls wait for their pair.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, AccountingPermissionManifestV1.JournalsRead);
            Assert.Equal(new[] { "accounting.source-vouchers.list" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Setup));
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, AccountingJournalReversalPermissionNamesV1.Propose);
            Assert.Equal(new[] { "accounting.journal-reversals.propose", "accounting.source-vouchers.list" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Setup));
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, NormalJournalPermissionNamesV1.DraftApprove);
            Assert.Equal(new[] { "accounting.journal-reversals.propose", "accounting.source-vouchers.approve",
                    "accounting.source-vouchers.list" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Setup));

            // The other side of each pair alone opens nothing: propose, draft approve, mapping prepare and activate.
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, CompanyA, AccountingJournalReversalPermissionNamesV1.Propose,
                NormalJournalPermissionNamesV1.DraftApprove, AccountingPostingAccountMappingPermissionNamesV1.Prepare,
                AccountingPostingAccountMappingPermissionNamesV1.Activate);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, CompanyA, Setup));

            // With the mapping read, the mapping route and both its controls open; the journal pairs still wait.
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, CompanyA, AccountingPostingAccountMappingPermissionNamesV1.Read);
            Assert.Equal(new[] { "accounting.posting-mappings.activate", "accounting.posting-mappings.prepare",
                    "accounting.posting-mappings.read" },
                await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, CompanyA, Setup));

            // Single-name routes: each opens only for its own name.
            await GrantAllAsync(factory, TestUsers.SiteAuditReader, CompanyA, AccountingJournalReversalPermissionNamesV1.Approve);
            Assert.Equal(new[] { "accounting.journal-reversals.approve" },
                await CapabilitiesAsync(factory, TestUsers.SiteAuditReader, CompanyA, Setup));
            await GrantAllAsync(factory, TestUsers.SiteAuditReader, CompanyA, AccountingFiscalClassificationPermissionNamesV1.Manage);
            Assert.Equal(new[] { "accounting.fiscal-classifications.manage", "accounting.journal-reversals.approve" },
                await CapabilitiesAsync(factory, TestUsers.SiteAuditReader, CompanyA, Setup));
            await GrantAllAsync(factory, TestUsers.SiteAuditReader, CompanyA, AccountPlanPermissionNamesV1.Read);
            Assert.Equal(new[] { "accounting.account-plan", "accounting.fiscal-classifications.manage",
                    "accounting.journal-reversals.approve" },
                await CapabilitiesAsync(factory, TestUsers.SiteAuditReader, CompanyA, Setup));

            // Company A's grants open nothing in company B for the same actor.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyB, ErpPermissions.OrganizationLocationsRead);
            Assert.True(await ResolvesAsync(factory, TestUsers.CompanyA, CompanyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyB, Setup));

            // Company-wide is the rule: every name granted on a site opens nothing.
            await GrantAllAsync(factory, TestUsers.NoAssignment, CompanyB, ErpPermissions.OrganizationLocationsRead);
            foreach (var permission in new[]
                     {
                         AccountingPermissionManifestV1.JournalsRead, AccountingJournalReversalPermissionNamesV1.Propose,
                         AccountingJournalReversalPermissionNamesV1.Approve, NormalJournalPermissionNamesV1.DraftApprove,
                         AccountingPostingAccountMappingPermissionNamesV1.Read,
                         AccountingPostingAccountMappingPermissionNamesV1.Prepare,
                         AccountingPostingAccountMappingPermissionNamesV1.Activate,
                         AccountingFiscalClassificationPermissionNamesV1.Manage, AccountPlanPermissionNamesV1.Read,
                     })
            {
                await GrantAsync(factory, TestUsers.NoAssignment, CompanyB, permission, AccessScopeType.Site, SyntheticSiteOfB);
            }

            Assert.True(await ResolvesAsync(factory, TestUsers.NoAssignment, CompanyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.NoAssignment, CompanyB, Setup));
        }
        finally
        {
            await DropAsync(factory, baseConnection);
        }
    }
}
