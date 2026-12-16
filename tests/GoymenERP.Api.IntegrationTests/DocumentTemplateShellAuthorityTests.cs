using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Settings.Infrastructure.Shell;

namespace GoymenERP.Api.IntegrationTests;

public sealed class DocumentTemplateShellAuthorityTests
{
    [Fact]
    public void Company_branding_and_each_module_duty_are_separately_registered_without_grants()
    {
        var declarations = new SettingsShellCapabilityProvider().GetDeclarations()
            .Where(item => item.CapabilityId.StartsWith("documents.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(7, declarations.Length);
        Assert.Equal(DocumentBrandingPermissionsV1.Names.Order(StringComparer.Ordinal),
            declarations.Select(item => item.CapabilityId).Order(StringComparer.Ordinal));
        foreach (var item in declarations)
        {
            Assert.Equal(item.CapabilityId, Assert.Single(item.RequiredPermissions));
            Assert.True(ErpPermissions.IsKnown(item.CapabilityId));
            Assert.True(ErpPermissions.RequiresCompanyWideScope(item.CapabilityId));
            Assert.False(ErpPermissions.IsCritical(item.CapabilityId));
            Assert.True(item.ImplementationAvailable); // IP-27 (Settings 1.23)
            Assert.Null(item.ParentCapabilityId); // each duty is its own page (#1189 7740303026 item 4)
        }
        foreach (var module in Enum.GetValues<DocumentTemplateModuleV1>())
        {
            var prepare = Assert.Single(declarations, item => item.CapabilityId == DocumentBrandingPermissionsV1.Prepare(module));
            var publish = Assert.Single(declarations, item => item.CapabilityId == DocumentBrandingPermissionsV1.Publish(module));
            Assert.NotEqual(prepare.RouteId, publish.RouteId);
            Assert.NotEqual(prepare.RoutePath, publish.RoutePath);
            Assert.NotEqual(prepare.ScreenId, publish.ScreenId);
            Assert.DoesNotContain(prepare.CapabilityId, publish.RequiredPermissions);
            Assert.DoesNotContain(publish.CapabilityId, prepare.RequiredPermissions);
        }
    }
}
