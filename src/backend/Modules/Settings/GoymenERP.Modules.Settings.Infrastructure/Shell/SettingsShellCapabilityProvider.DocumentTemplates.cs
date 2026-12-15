using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Shell;

namespace GoymenERP.Modules.Settings.Infrastructure.Shell;

public sealed partial class SettingsShellCapabilityProvider
{
    /// <summary>STK-S29 Ayarlar routes use the Documents owner's registered permissions.
    /// IP-27 (1.23; Sinan, Issue #1189 comment 7740303026 item 4, "Her iş ayrı sayfa"): preparing and publishing a
    /// module's template are SEPARATE pages, each opened by its own permission alone; publishing still does not require
    /// preparing and preparing does not imply publishing. The former permission-neutral shared workspace is removed, so
    /// no published declaration is without a permission. The company branding page keeps its own manage permission.</summary>
    private static IReadOnlyCollection<ShellCapabilityDeclaration> DocumentTemplateDeclarations()
    {
        var declarations = new List<ShellCapabilityDeclaration>
        { TemplateRoute(ErpPermissions.DocumentsCompanyBrandingManage, "/ayarlar/belge-kimligi", "AY-BK-01") };
        foreach (var (prepare, publish, segment, screen) in new[]
                 { (ErpPermissions.DocumentsSalesTemplatePrepare, ErpPermissions.DocumentsSalesTemplatePublish, "satis", "AY-BS-SAT"),
                   (ErpPermissions.DocumentsInventoryTemplatePrepare, ErpPermissions.DocumentsInventoryTemplatePublish, "stok", "AY-BS-STK"),
                   (ErpPermissions.DocumentsLogisticsTemplatePrepare, ErpPermissions.DocumentsLogisticsTemplatePublish, "lojistik", "AY-BS-LOJ") })
        {
            declarations.Add(TemplateRoute(prepare, "/ayarlar/belge-sablonlari/" + segment + "/hazirla", screen + "-HAZIRLA"));
            declarations.Add(TemplateRoute(publish, "/ayarlar/belge-sablonlari/" + segment + "/yayimla", screen + "-YAYIMLA"));
        }
        return declarations.AsReadOnly();
    }

    private static ShellCapabilityDeclaration TemplateRoute(string permission, string path, string screen) => new(
        permission, permission, path, screen, ShellCapabilityRoutePrecedence.Static,
        ShellCapabilityContextRequirement.SingleCompany, ShellCapabilityScopeRequirement.CompanyWide,
        [permission], ImplementationAvailable: true);
}
