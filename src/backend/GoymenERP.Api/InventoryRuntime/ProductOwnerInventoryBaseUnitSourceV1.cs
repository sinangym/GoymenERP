using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Api.InventoryRuntime;

/// <summary>The typed Product V2 owner is the only source. No legacy-kg fallback, synthesized Settings profile or quantity.</summary>
public sealed class ProductOwnerInventoryBaseUnitSourceV1(IProductStockEligibilityV2 products, ICompanyContext company)
    : IInventoryBaseUnitProductSourceV1
{
    public async Task<InventoryBaseUnitProductSourceV1?> ReadAsync(Guid productId, string expectedProductVersion,
        DateOnly effectiveOn, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!company.IsResolved || company.CompanyId == Guid.Empty) return null;
        var companyId = company.CompanyId;
        var result = await products.EvaluateBaseUnitAsync(new(productId, expectedProductVersion, effectiveOn), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var source = result.Snapshot;
        if (!company.IsResolved || company.CompanyId != companyId || source is null || result.Errors.Count != 0
            || source.CompanyId != companyId || source.ProductId != productId || source.ProductVersion != expectedProductVersion
            || source.Category != ProductStockCategoryV2.StockableNonSteelMaterial
            || source.FamilyRuleSet != ProductFamilyRuleSetsV2.StockableNonSteel || source.FamilyId == Guid.Empty
            || string.IsNullOrWhiteSpace(source.FamilySourceRef) || source.TemplateId == Guid.Empty
            || string.IsNullOrWhiteSpace(source.TemplateVersion) || source.UnitId == Guid.Empty || source.UnitProfileId == Guid.Empty
            || source.UnitProfileVersion <= 0 || source.QuantityScale is < 0 or > 28 || source.EffectiveOn != effectiveOn) return null;
        return new(companyId, source.ProductId, source.ProductVersion, source.FamilyId, source.FamilyRuleSet,
            source.FamilySourceRef, source.TemplateId, source.TemplateVersion, source.UnitId, source.UnitProfileId,
            source.UnitProfileVersion, source.QuantityScale, source.IsKilogram, source.EffectiveOn);
    }
}
