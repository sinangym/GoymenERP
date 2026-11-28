using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Purchasing.UnitTests;

public sealed class PurchaseUnorderedServiceControlPermissionTests
{
    [Fact]
    public void Independent_service_control_is_registered_company_wide_noncritical_and_is_not_invoice_or_recording_authority()
    {
        var permission = PurchaseUnorderedServiceControlContractV1.Permission;
        Assert.Equal("purchasing.unordered-service-control.decide", permission);
        Assert.Equal(ErpPermissions.PurchasingUnorderedServiceControlDecide, permission);
        Assert.Contains(permission, PurchasingPermissionManifestV1.Names);
        Assert.Contains(permission, ErpPermissions.All); Assert.Contains(permission, ErpPermissions.CompanyWideOnly);
        Assert.DoesNotContain(permission, ErpPermissions.Critical);
        Assert.NotEqual(PurchasingPermissionManifestV1.GoodsReceiptsRecord, permission);
        Assert.NotEqual(PurchaseIncomingInvoicePermissionNamesV1.Match, permission);
        Assert.NotEqual(PurchaseUnorderedCommercialReviewContractV1.Permission, permission);
        Assert.Equal(316, ErpPermissions.All.Count); Assert.Equal(17, ErpPermissions.Critical.Count);
    }
}
