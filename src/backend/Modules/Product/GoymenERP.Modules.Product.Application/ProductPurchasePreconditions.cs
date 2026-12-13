using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Application;

/// <summary>
/// Necessary local conditions from DEC-PRD-006/007/010 and P-04 purchase selection.
/// Empty errors mean only that owner reference validation may proceed, never usable.
/// This does not activate a Product, authorize a caller, validate a unit registry,
/// select a family policy, or substitute completeness labels for reference checks.
/// </summary>
public static class ProductPurchasePreconditions
{
    public static IReadOnlyList<ProductFieldError> Check(ProductCardView card,
        ProductPurchaseSelectionV1 selection)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(selection);
        var errors = new List<ProductFieldError>();
        if (selection.ProductId == Guid.Empty || selection.ProductId != card.Product.Id)
            errors.Add(new("productId", "invalid_reference"));

        try
        {
            var expected = ProductVersion.Parse(selection.ExpectedProductVersion);
            var actual = ProductVersion.Parse(card.Product.Version);
            if (expected != actual) errors.Add(new("expectedProductVersion", ProductApiV1.VersionConflict));
        }
        catch (ArgumentException)
        {
            errors.Add(new("expectedProductVersion", "invalid_version"));
        }

        if (card.Product.Lifecycle != "Active")
            errors.Add(new("productId", ProductApiV1.LifecycleConflict));
        if (card.Product.Roles.Purchasable is not { Value: true, Provenance: "manual" or "derived" })
            errors.Add(new("productId", "not_purchasable"));

        // B2c-2 (SINAN-CEVAP 2026-12-09, #1189 7560369948; KIM-D108): a service (HZM) card has no stock unit and no family;
        // a stored one of either is not a service card the decision describes and is refused, never ignored (the sales rule).
        if (ProductServiceCodeGroupV1.IsService(card.Product.GroupId))
        {
            if (card.References.Units?.Stock is not null)
                errors.Add(new("references.units.stock", "invalid_reference"));
            if (card.Product.FamilyId is not null)
                errors.Add(new("familyId", "invalid_reference"));
        }

        if (card.References.Units?.Purchase is not Guid purchase || purchase == Guid.Empty)
            errors.Add(new("references.units.purchase", "invalid_reference"));
        if (selection.UnitId == Guid.Empty)
            errors.Add(new("unitId", "invalid_reference"));

        // Equality is not profile validation; the Settings owner must still answer.
        return errors;
    }
}
