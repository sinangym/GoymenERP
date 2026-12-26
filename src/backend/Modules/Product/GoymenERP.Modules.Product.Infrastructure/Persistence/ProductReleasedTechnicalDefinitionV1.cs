using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>Everything the migrations release: the first five families, the long products (KIM-D130) and the cold flat products (KIM-D69).</summary>
public static class ProductReleasedTechnicalDefinitionV1
{
    public static ProductFamilyDefinitionV2 Definition()
    {
        var first = ProductInitialTechnicalDefinitionV1.Definition();
        var bars = ProductLongProductDefinitionV1.Additions();
        var cold = ProductColdFlatProductDefinitionV1.Additions();
        // The two cold coil families leave the shared coil template for their own.
        var moved = cold.Templates.SelectMany(template => template.FamilyIds).ToHashSet();
        var definition = new ProductFamilyDefinitionV2([.. first.Families, .. bars.Families, .. cold.Families],
            [.. first.Templates.Select(template => template with { FamilyIds = template.FamilyIds.Where(id => !moved.Contains(id)).ToHashSet() }), .. bars.Templates, .. cold.Templates],
            [.. first.Entries, .. bars.Entries, .. cold.Entries]);
        ProductFamilyDefinitionRulesV2.RequireWellFormed(definition);
        return definition;
    }
}
