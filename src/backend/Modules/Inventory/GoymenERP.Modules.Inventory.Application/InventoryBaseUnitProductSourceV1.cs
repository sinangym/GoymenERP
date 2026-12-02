namespace GoymenERP.Modules.Inventory.Application;

/// <summary>Native Product/Settings eligibility proof for a future base-unit physical command. Not a kilogram conversion,
/// a stored balance, a stock movement, a price or authority to write. The consumer must revalidate and persist this binding.</summary>
public sealed record InventoryBaseUnitProductSourceV1(Guid CompanyId, Guid ProductId, string ProductVersion, Guid FamilyId,
    string FamilyRuleSet, string FamilySourceRef, Guid TemplateId, string TemplateVersion,
    Guid UnitId, Guid UnitProfileId, long UnitProfileVersion, int QuantityScale, bool IsKilogram, DateOnly EffectiveOn);
public interface IInventoryBaseUnitProductSourceV1
{
    Task<InventoryBaseUnitProductSourceV1?> ReadAsync(Guid productId, string expectedProductVersion, DateOnly effectiveOn,
        CancellationToken cancellationToken = default);
}
