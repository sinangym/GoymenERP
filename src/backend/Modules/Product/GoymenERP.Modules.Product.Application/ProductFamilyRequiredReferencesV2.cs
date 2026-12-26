using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Application;

/// <summary>Accepted released family/template/attribute validation shared by operational paths.
/// Operation-specific unit bindings remain with their own policy; this selects no conversion.</summary>
internal static class ProductFamilyRequiredReferencesV2
{
    internal static async Task<List<ProductFieldError>> ValidateAsync(IProductFamilyDefinitionSourceV2 source,
        ProductCardView card, CancellationToken cancellationToken) => (await ReadAsync(source, card, cancellationToken)).Errors;

    /// <summary>The errors with the card's rule set; the rule set is null when the card's family could not be read.</summary>
    internal static async Task<(List<ProductFieldError> Errors, string? RuleSet)> ReadAsync(IProductFamilyDefinitionSourceV2 source,
        ProductCardView card, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(card);
        cancellationToken.ThrowIfCancellationRequested();
        var definition = await source.GetAsync(cancellationToken);
        ProductFamilyDefinitionRulesV2.RequireWellFormed(definition);

        // A card with no family, or of a family no accepted operational rule set covers, is refused as THIS
        // card's field error (fail-closed, never "no errors"); only a missing or malformed release is 503.
        var family = ProductFamilyDefinitionRulesV2.FamilyOf(definition, card.Product.FamilyId, out var familyError);
        if (familyError is not null)
        {
            return ([familyError], null);
        }

        if (family!.RuleSet == ProductFamilyRuleSetsV2.StockableNonSteel)
        {
            return ([new(ProductFamilyDefinitionRulesV2.FamilyIdField, ProductFamilyPolicyCodesV1.RuleSetUnavailable)], family.RuleSet);
        }

        var template = ProductFamilyDefinitionRulesV2.TemplateOf(definition, family.Id)
            ?? throw new ProductOperationException(ProductFamilyDefinitionRulesV2.InvalidDefinitionCode, 503);
        var errors = new List<ProductFieldError>();
        var references = card.References;
        if (references.TemplateId is null)
        {
            errors.Add(new("references.templateId", ProductFamilyPolicyCodesV1.Required));
        }
        else if (references.TemplateId != template.Id
            || !string.Equals(references.TemplateVersion, template.Version, StringComparison.Ordinal))
        {
            errors.Add(new("references.templateId", ProductFamilyPolicyCodesV1.TemplateMismatch));
        }
        else
        {
            errors.AddRange(ProductFamilyDefinitionRulesV2.ValidateAttributes(definition, template,
                references.Attributes, requireComplete: true));
        }

        return (errors, family.RuleSet);
    }
}
