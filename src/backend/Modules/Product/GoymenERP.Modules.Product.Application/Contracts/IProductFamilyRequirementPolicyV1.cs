namespace GoymenERP.Modules.Product.Application.Contracts;

/// <summary>
/// Family-required field, reference and tracking validation that a Product must pass
/// before a Sales selection can use it (DEC-PRD-002/010, Business #254 section 4).
/// The first family's rules are accepted (GDC band/coil, kg→kg; Business #265 5722701085) and
/// encoded by <c>ProductFamilyRequirementPolicyV2</c>; its data (families, template fields,
/// controlled dictionaries) comes from the Product-owned registry through
/// <see cref="IProductFamilyDefinitionSourceV2"/> (PRD-FAM-1). An
/// implementation must never report "no errors" for a
/// family it holds no accepted rule set for (it answers the field error instead), and must not infer requiredness, scale or
/// tracking from completeness labels, examples or the U-09 candidate table.
/// </summary>
public interface IProductFamilyRequirementPolicyV1
{
    /// <returns>Empty only when an accepted rule set covers the card's family and passes. A card with no
    /// family is <c>familyId</c> <c>required</c>; a family no accepted rule set covers is <c>familyId</c>
    /// <c>family_rule_set_unavailable</c> (<see cref="ProductFamilyPolicyCodesV1"/>).</returns>
    /// <exception cref="ProductOperationException">503 when no released definition (or no policy) is available
    /// at all, or the release is malformed.</exception>
    Task<IReadOnlyList<ProductFieldError>> ValidateAsync(ProductCardView card, CancellationToken cancellationToken);
}

/// <summary>
/// A policy for no family at all: every evaluation is unavailable, never a positive result.
/// </summary>
public sealed class UnacceptedProductFamilyRequirementPolicyV1 : IProductFamilyRequirementPolicyV1
{
    public const string UnavailableCode = "product_family_policy_unavailable";

    public Task<IReadOnlyList<ProductFieldError>> ValidateAsync(ProductCardView card, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(card);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromException<IReadOnlyList<ProductFieldError>>(new ProductOperationException(UnavailableCode, 503));
    }
}
