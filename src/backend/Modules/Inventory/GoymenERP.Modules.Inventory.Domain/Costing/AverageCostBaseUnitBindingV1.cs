namespace GoymenERP.Modules.Inventory.Domain.Costing;

/// <summary>Structural historical identity only, never proof of approved Settings, company ownership or currency.
/// The runtime owner must validate the actual active/effective UnitProfile and company base currency before use.
/// Profile versions and units never convert or relabel an existing pool.</summary>
public sealed record AverageCostBaseUnitBindingV1
{
    public AverageCostBaseUnitBindingV1(Guid companyId, Guid unitId, Guid unitProfileId, long unitProfileVersion,
        int quantityScale, Guid baseCurrencyId)
    {
        if (companyId == Guid.Empty || unitId == Guid.Empty || unitProfileId == Guid.Empty || baseCurrencyId == Guid.Empty)
            throw new ArgumentException("A complete company, unit, profile and base-currency identity is required.");
        if (unitProfileVersion <= 0) throw new ArgumentOutOfRangeException(nameof(unitProfileVersion));
        // CLR decimal's representational bound, not a selected business precision or a default profile.
        if (quantityScale is < 0 or > 28) throw new ArgumentOutOfRangeException(nameof(quantityScale));
        CompanyId = companyId; UnitId = unitId; UnitProfileId = unitProfileId; UnitProfileVersion = unitProfileVersion;
        QuantityScale = quantityScale; BaseCurrencyId = baseCurrencyId;
    }
    public Guid CompanyId { get; }
    public Guid UnitId { get; }
    public Guid UnitProfileId { get; }
    public long UnitProfileVersion { get; }
    public int QuantityScale { get; }
    public Guid BaseCurrencyId { get; }
    internal void RequireQuantity(decimal quantity)
    {
        if (quantity < 0m || decimal.Round(quantity, QuantityScale) != quantity)
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must retain the supplied profile scale exactly.");
    }
    internal void RequireSame(AverageCostBaseUnitBindingV1? other)
    {
        if (other != this) throw new InvalidOperationException("Cost pools require the same historical unit/profile/company/currency binding.");
    }
}
