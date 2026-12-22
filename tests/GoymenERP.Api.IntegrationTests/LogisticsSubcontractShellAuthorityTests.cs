using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Infrastructure.Shell;

namespace GoymenERP.Api.IntegrationTests;

public sealed class LogisticsSubcontractShellAuthorityTests
{
    [Fact]
    public void Plan_excess_purposes_are_published_and_the_approver_needs_only_its_own_authority()
    {
        var declarations = new LogisticsShellCapabilityProvider().GetDeclarations();
        var prepare = Assert.Single(declarations, x => x.CapabilityId == LogisticsShellCapabilityProvider.PlanExcessPrepareCapabilityId);
        Assert.True(prepare.ImplementationAvailable); // IP-27 (Logistics 1.18)
        Assert.Equal(LogisticsShellCapabilityProvider.DetailCapabilityId, prepare.ParentCapabilityId);
        Assert.Equal([LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.LoadsRecord], prepare.RequiredPermissions);
        var approve = Assert.Single(declarations, x => x.CapabilityId == LogisticsShellCapabilityProvider.PlanExcessApproveCapabilityId);
        Assert.True(approve.ImplementationAvailable); // IP-27 (Logistics 1.18)
        Assert.Null(approve.ParentCapabilityId);
        Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, approve.ContextRequirement);
        Assert.Equal([ErpPermissions.LogisticsShipmentPlanExcessApprove], approve.RequiredPermissions);
        Assert.Equal("/lojistik/plan-ustu-sevk-onay", approve.RoutePath);
    }

    [Fact]
    public void Subcontract_delivery_screens_and_actions_are_published_with_their_current_permissions()
    {
        var declarations = new LogisticsShellCapabilityProvider().GetDeclarations()
            .Where(item => item.CapabilityId.StartsWith("logistics.subcontract-deliveries.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(8, declarations.Length);
        Assert.All(declarations, item =>
        {
            Assert.True(item.ImplementationAvailable); // IP-27 (Logistics 1.18)
            Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, item.ContextRequirement);
            Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, item.ScopeRequirement);
            Assert.All(item.RequiredPermissions, permission => Assert.True(ErpPermissions.IsKnown(permission)));
        });
        Assert.Equal(3, declarations.Count(item => item.ParentCapabilityId is null));
        var create = declarations.Single(item => item.CapabilityId == LogisticsShellCapabilityProvider.SubcontractCreateCapabilityId);
        Assert.Equal([LogisticsPermissionManifestV1.InstructionsCreate, ErpPermissions.InventoryPhysicalAllocationWrite], create.RequiredPermissions);
        var correction = declarations.Single(item => item.CapabilityId == "logistics.subcontract-deliveries.weighing-correct");
        Assert.Equal(LogisticsShellCapabilityProvider.SubcontractDetailCapabilityId, correction.ParentCapabilityId);
        Assert.Equal([LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.WeighingsCorrect], correction.RequiredPermissions);
        var ship = declarations.Single(item => item.CapabilityId == "logistics.subcontract-deliveries.ship");
        Assert.Equal([LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.ShipmentsRecord, ErpPermissions.InventoryPhysicalAllocationWrite], ship.RequiredPermissions);
    }
}
