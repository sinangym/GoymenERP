using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

public sealed partial class ProductStockEligibilityService
{
    public async Task<ProductStockEligibilityV2> EvaluateBaseUnitAsync(ProductStockSelectionV1 selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireScopeAsync(cancellationToken);
        ArgumentNullException.ThrowIfNull(selection);
        if (selection.ProductId == Guid.Empty) return BaseRejected("productId", "invalid_reference");
        if (selection.EffectiveOn == default) return BaseRejected("effectiveOn", "invalid_reference");
        var definitions = stockBaseUnitDefinitions;
        if (definitions is null)
            throw new ProductOperationException(UnacceptedProductFamilyRequirementPolicyV1.UnavailableCode, 503);
        var record = await FencedAsync(scope,
            () => records.ReadForSalesSelectionAsync(scope, selection.ProductId, cancellationToken), cancellationToken);
        if (record is null) return BaseRejected("productId", "invalid_reference");
        var card = Restore(record);
        var errors = ProductStockPreconditions.Check(card, selection);
        if (errors.Count != 0) return new(null, errors);
        var definition = await FencedAsync(scope, () => definitions.GetAsync(cancellationToken), cancellationToken);
        ProductFamilyDefinitionRulesV2.RequireWellFormed(definition);
        var definitionJson = System.Text.Json.JsonSerializer.Serialize(definition);
        var cardJson = System.Text.Json.JsonSerializer.Serialize(card);
        var family = definition.Families.SingleOrDefault(x => x.Id == card.Product.FamilyId);
        if (family is null || family.RuleSet != ProductFamilyRuleSetsV2.StockableNonSteel)
            return BaseRejected("productId", "base_unit_family_unsupported");
        var template = ProductFamilyDefinitionRulesV2.TemplateOf(definition, family.Id)!;
        if (card.References.TemplateId != template.Id || card.References.TemplateVersion != template.Version)
            return BaseRejected("references.templateId", ProductFamilyPolicyCodesV1.TemplateMismatch);
        errors = ProductFamilyDefinitionRulesV2.ValidateAttributes(definition, template, card.References.Attributes, requireComplete: true);
        if (errors.Count != 0) return new(null, errors);
        var unit = await FencedAsync(scope, () => unitProfiles.ReadAsync(card.References.Units!.Stock!.Value,
            selection.EffectiveOn, requiresKilogram: false, cancellationToken), cancellationToken);
        if (!unit.IsUsable || unit.Profile.Scale is < 0 or > 28
            || unit.Profile.IsKilogram && unit.Profile.Scale > UnitProfileInputLimitsV1.KilogramMaximumScale
            || !ProductPhysicalStockUnitV2.IsStockable(unit.Profile.UnitId, unit.Profile.DimensionCode))
            return BaseRejected("references.units.stock", "invalid_reference");
        // The same immutable released definition must still answer; no family/profile/card is created or activated.
        var fresh = await FencedAsync(scope, () => definitions.GetAsync(cancellationToken), cancellationToken);
        ProductFamilyDefinitionRulesV2.RequireWellFormed(fresh);
        var freshRecord = await FencedAsync(scope,
            () => records.ReadForSalesSelectionAsync(scope, selection.ProductId, cancellationToken), cancellationToken);
        var freshUnit = await FencedAsync(scope, () => unitProfiles.ReadAsync(unit.Profile.UnitId,
            selection.EffectiveOn, requiresKilogram: false, cancellationToken), cancellationToken);
        if (System.Text.Json.JsonSerializer.Serialize(fresh) != definitionJson || freshRecord is null
            || System.Text.Json.JsonSerializer.Serialize(Restore(freshRecord)) != cardJson || freshUnit != unit)
            throw new ProductOperationException(ProductFamilyDefinitionRulesV2.InvalidDefinitionCode, 503);
        return new(new(scope.CompanyId, card.Product.Id, card.Product.Version, family.Id, family.RuleSet, family.SourceRef,
            template.Id, template.Version, ProductStockCategoryV2.StockableNonSteelMaterial, unit.Profile.UnitId,
            unit.Profile.Profile.ProfileId, unit.Profile.Profile.Version, unit.Profile.Scale, unit.Profile.IsKilogram,
            selection.EffectiveOn), []);
    }
    private static ProductStockEligibilityV2 BaseRejected(string field, string code) => new(null, [new(field, code)]);
}
