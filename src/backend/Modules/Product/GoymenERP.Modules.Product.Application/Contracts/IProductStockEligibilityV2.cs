namespace GoymenERP.Modules.Product.Application.Contracts;

/// <summary>URN-D27 distinct base-unit stock source. Legacy V1 remains steel/kg only. No physical movement or permission
/// is granted by a successful selection; the Inventory command still owns authorization and immutable quantity persistence.</summary>
public interface IProductStockEligibilityV2
{
    Task<ProductStockEligibilityV2> EvaluateBaseUnitAsync(ProductStockSelectionV1 selection, CancellationToken cancellationToken);
}
public enum ProductStockCategoryV2 { StockableNonSteelMaterial = 1 }
public sealed record ProductStockSnapshotV2(Guid CompanyId, Guid ProductId, string ProductVersion, Guid FamilyId,
    string FamilyRuleSet, string FamilySourceRef, Guid TemplateId, string TemplateVersion, ProductStockCategoryV2 Category,
    Guid UnitId, Guid UnitProfileId, long UnitProfileVersion, int QuantityScale, bool IsKilogram, DateOnly EffectiveOn);
public sealed record ProductStockEligibilityV2(ProductStockSnapshotV2? Snapshot, IReadOnlyList<ProductFieldError> Errors);
