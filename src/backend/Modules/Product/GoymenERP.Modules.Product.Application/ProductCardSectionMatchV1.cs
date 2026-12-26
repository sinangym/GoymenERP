using System.Text.Json;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Application;

/// <summary>
/// The "Ebat/kalınlık" section a card family stands for: the first kind is the family's own, the others are kinds recorded for the same
/// family; <see cref="Series"/> is the one standard series of a structural profile family, else null.
/// </summary>
public sealed record ProductFamilySectionV1(IReadOnlyList<string> Kinds, string? Series = null)
{
    public bool Accepts(string? sectionKind, string? series) => sectionKind is not null && Kinds.Contains(sectionKind, StringComparer.Ordinal)
        && string.Equals(Series, series, StringComparison.Ordinal);
}

/// <summary>The answer of <see cref="ProductCardSectionMatchV1.Of"/>: null <see cref="Mismatch"/> means that the row describes the card.</summary>
public sealed record ProductCardSectionMatchResultV1(string? Mismatch, ProductFamilySectionV1? Section, decimal? CardLengthMm);

/// <summary>
/// The ONE place that says whether a card and its "Ebat/kalınlık" row describe the same product. The expected section kind and series come
/// from the card's released family, never from the row. A mismatching row gives no kg/m, no density figure and no piece figure: an HEB 200
/// row must never weigh an HEA 200 card. A card without a family has nothing to compare with and keeps its row.
/// </summary>
public static class ProductCardSectionMatchV1
{
    /// <summary>The section of a rule set; an empty list (a non-steel product, an unknown rule set or series) accepts no row.</summary>
    public static ProductFamilySectionV1 SectionOf(ProductFamilyV2 family)
    {
        ArgumentNullException.ThrowIfNull(family);
        return family.RuleSet switch
        {
            ProductFamilyRuleSetsV2.GdcBandCoil => new([ProductDimensionSectionKindsV1.Coil]),
            // The patterned sheets are recorded for a cut sheet card today; they carry no kg source, so they give no figure either.
            ProductFamilyRuleSetsV2.GdcCutSheetPlate => new([ProductDimensionSectionKindsV1.Sheet, ProductDimensionSectionKindsV1.ChequeredSheet,
                ProductDimensionSectionKindsV1.PerforatedSheet, ProductDimensionSectionKindsV1.CorrugatedSheet]),
            // The released family is "Lama/Silme"; both kinds read the same flat bar rows of the weight table.
            ProductLongProductRuleSetsV2.FlatBar => new([ProductDimensionSectionKindsV1.FlatBar, ProductDimensionSectionKindsV1.NarrowFlatBar]),
            ProductLongProductRuleSetsV2.SquareBar => new([ProductDimensionSectionKindsV1.SquareBar]),
            ProductLongProductRuleSetsV2.EqualAngle => new([ProductDimensionSectionKindsV1.EqualAngle]),
            ProductLongProductRuleSetsV2.UnequalAngle => new([ProductDimensionSectionKindsV1.UnequalAngle]),
            ProductLongProductRuleSetsV2.Rebar => new([ProductDimensionSectionKindsV1.Rebar]),
            ProductLongProductRuleSetsV2.RoundTube => new([ProductDimensionSectionKindsV1.RoundTube, ProductDimensionSectionKindsV1.ErwTube,
                ProductDimensionSectionKindsV1.PaintedErwTube]),
            ProductLongProductRuleSetsV2.SquareHollow or ProductLongProductRuleSetsV2.RectangularHollow => new(
                [ProductDimensionSectionKindsV1.Profile, ProductDimensionSectionKindsV1.ErwProfile, ProductDimensionSectionKindsV1.PaintedErwProfile]),
            ProductLongProductRuleSetsV2.StructuralProfile when SeriesOf(family.Tip) is { } series =>
                new([ProductDimensionSectionKindsV1.StructuralProfile], series),
            _ => new([]),
        };
    }

    /// <summary>The weight table series of a structural family's type; the table and the row call an NPU section UPN (KLN-D87).</summary>
    private static string? SeriesOf(string tip) => tip switch
    {
        "HEA" => ProductProfileSeriesV1.Hea,
        "HEB" => ProductProfileSeriesV1.Heb,
        "IPE" => ProductProfileSeriesV1.Ipe,
        "NPI" => ProductProfileSeriesV1.Npi,
        "NPU" => ProductProfileSeriesV1.Upn,
        _ => null,
    };

    /// <summary>
    /// Compares <paramref name="row"/> with the card. A long product (KIM-D130) must state every measure and its length. A coil or sheet
    /// family, whose card may be active without measures, is refused only by a measure that the card states and the row contradicts.
    /// </summary>
    public static ProductCardSectionMatchResultV1 Of(ProductFamilyDefinitionV2? definition, Guid familyId,
        IReadOnlyDictionary<string, JsonElement>? attributes, ProductDimensionReadV1 row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var family = definition?.Families.SingleOrDefault(item => item.Id == familyId);
        // A family the released definition cannot name proves nothing about the section.
        if (family is null || ProductFamilyDefinitionRulesV2.TemplateOf(definition!, familyId) is not { } template)
            return new(ProductDimensionCardMismatchV1.OtherSection, null, null);
        var section = SectionOf(family);
        if (!section.Accepts(row.SectionKind, row.ProfileSeries)) return new(ProductDimensionCardMismatchV1.OtherSection, section, null);

        var card = ProductFamilyDefinitionRulesV2.MeasuresOf(template, attributes);
        var isLong = ProductFamilyShapesV2.Of(family.RuleSet) is not null;
        decimal? Of(string role) => card.TryGetValue(role, out var value) ? value : null;
        bool Same(decimal? measure, string role) => measure == Of(role) || (!isLong && Of(role) is null);
        var length = Of(ProductTemplateFieldRolesV2.Length);
        var size = template.Fields.SingleOrDefault(field => field.Role == ProductLongProductFieldRolesV2.SectionSize) is { } sizeField
            && attributes is not null && attributes.TryGetValue(sizeField.Key, out var code) && code.ValueKind == JsonValueKind.String
                ? code.GetString() : null;
        // The row of a tube or box section holds no length, so the card's own length completes it.
        var same = (isLong ? length is not null && (row.LengthMm is null || row.LengthMm == length)
                : Same(row.LengthMm, ProductTemplateFieldRolesV2.Length))
            && Same(row.ThicknessMm, ProductTemplateFieldRolesV2.Thickness) && Same(row.WidthMm, ProductTemplateFieldRolesV2.Width)
            && Same(row.HeightMm, ProductLongProductFieldRolesV2.Height) && Same(row.OuterDiameterMm, ProductLongProductFieldRolesV2.OuterDiameter)
            && Same(row.WallThicknessMm, ProductLongProductFieldRolesV2.WallThickness)
            && string.Equals(row.ProfileSize, size, StringComparison.Ordinal);
        return new(same ? null : ProductDimensionCardMismatchV1.OtherMeasures, section, isLong ? length : null);
    }
}
