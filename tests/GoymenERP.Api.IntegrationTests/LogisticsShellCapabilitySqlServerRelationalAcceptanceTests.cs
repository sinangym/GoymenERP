using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Logistics.Application.Contracts;
using static GoymenERP.Api.IntegrationTests.ShellCapabilitySyntheticGrants;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Logistics 1.18 publishes the eight subcontract
/// delivery declarations and the plan excess prepare control and approval route. Through the real host on a real SQL
/// Server each opens only for its exact AND of permissions in the context company, company-wide. Synthetic, isolated
/// grants in this test's own database; no Sinan, role-package (ROL-D30) or production grant.
/// </summary>
public sealed class LogisticsShellCapabilitySqlServerRelationalAcceptanceTests
{
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;

    private static readonly string[] Published =
    [
        "logistics.shipments.plan-excess.approve", "logistics.shipments.plan-excess.prepare",
        "logistics.subcontract-deliveries.create", "logistics.subcontract-deliveries.detail",
        "logistics.subcontract-deliveries.issue", "logistics.subcontract-deliveries.list",
        "logistics.subcontract-deliveries.load", "logistics.subcontract-deliveries.ship",
        "logistics.subcontract-deliveries.weigh", "logistics.subcontract-deliveries.weighing-correct",
    ];

    [SqlServerFact]
    public async Task The_published_IP27_subcontract_delivery_and_plan_excess_surfaces_open_only_for_their_permission_sets()
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(baseConnection);
        try
        {
            using (var startup = factory.CreateClient())
            {
                (await startup.GetAsync("/health/live")).EnsureSuccessStatusCode();
            }

            // The instruction read: the subcontract list and detail.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, LogisticsPermissionManifestV1.InstructionsRead);
            Assert.Equal(new[] { "logistics.subcontract-deliveries.detail", "logistics.subcontract-deliveries.list" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Published));

            // + the load record: the subcontract load control and the plan excess prepare control of the instruction detail.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, LogisticsPermissionManifestV1.LoadsRecord);
            Assert.Equal(new[] { "logistics.shipments.plan-excess.prepare", "logistics.subcontract-deliveries.detail",
                    "logistics.subcontract-deliveries.list", "logistics.subcontract-deliveries.load" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Published));

            // + the instruction create: issue; the create route still waits for the physical allocation write.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, LogisticsPermissionManifestV1.InstructionsCreate);
            Assert.Equal(new[] { "logistics.shipments.plan-excess.prepare", "logistics.subcontract-deliveries.detail",
                    "logistics.subcontract-deliveries.issue", "logistics.subcontract-deliveries.list",
                    "logistics.subcontract-deliveries.load" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Published));

            // + the allocation write: the create route; the ship control still waits for the shipment record.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, ErpPermissions.InventoryPhysicalAllocationWrite);
            Assert.Equal(new[] { "logistics.shipments.plan-excess.prepare", "logistics.subcontract-deliveries.create",
                    "logistics.subcontract-deliveries.detail", "logistics.subcontract-deliveries.issue",
                    "logistics.subcontract-deliveries.list", "logistics.subcontract-deliveries.load" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Published));

            // + shipment, weighing and weighing correction: every subcontract control; the approval stays its own name.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
                LogisticsPermissionManifestV1.WeighingsRecord, LogisticsPermissionManifestV1.WeighingsCorrect);
            Assert.Equal(Published.Where(item => item != "logistics.shipments.plan-excess.approve").ToArray(),
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Published));

            // Every control name without the instruction read and without the allocation write opens nothing.
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, CompanyA, LogisticsPermissionManifestV1.InstructionsCreate,
                LogisticsPermissionManifestV1.LoadsRecord, LogisticsPermissionManifestV1.ShipmentsRecord,
                LogisticsPermissionManifestV1.WeighingsRecord, LogisticsPermissionManifestV1.WeighingsCorrect);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, CompanyA, Published));

            // The plan excess approval is its own single name: it opens alone, with nothing else.
            await GrantAllAsync(factory, TestUsers.SiteAuditReader, CompanyA, ErpPermissions.LogisticsShipmentPlanExcessApprove);
            Assert.Equal(new[] { "logistics.shipments.plan-excess.approve" },
                await CapabilitiesAsync(factory, TestUsers.SiteAuditReader, CompanyA, Published));

            // Company A's grants open nothing in company B for the same actor.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyB, ErpPermissions.OrganizationLocationsRead);
            Assert.True(await ResolvesAsync(factory, TestUsers.CompanyA, CompanyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyB, Published));

            // Company-wide is the rule: every name granted on a site opens nothing.
            await GrantAllAsync(factory, TestUsers.NoAssignment, CompanyB, ErpPermissions.OrganizationLocationsRead);
            foreach (var permission in new[]
                     {
                         LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.InstructionsCreate,
                         LogisticsPermissionManifestV1.LoadsRecord, LogisticsPermissionManifestV1.ShipmentsRecord,
                         LogisticsPermissionManifestV1.WeighingsRecord, LogisticsPermissionManifestV1.WeighingsCorrect,
                         ErpPermissions.InventoryPhysicalAllocationWrite, ErpPermissions.LogisticsShipmentPlanExcessApprove,
                     })
            {
                await GrantAsync(factory, TestUsers.NoAssignment, CompanyB, permission, AccessScopeType.Site, SyntheticSiteOfB);
            }

            Assert.True(await ResolvesAsync(factory, TestUsers.NoAssignment, CompanyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.NoAssignment, CompanyB, Published));
        }
        finally
        {
            await DropAsync(factory, baseConnection);
        }
    }
}
