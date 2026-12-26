using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Application;

/// <summary>The measure roles of the long product shapes (KIM-D130); thickness, width and length keep their existing roles.</summary>
public static class ProductLongProductFieldRolesV2
{
    public const string Height = "height";
    public const string OuterDiameter = "outer-diameter";
    public const string WallThickness = "wall-thickness";
    /// <summary>The standard size designation of a structural profile (e.g. 200 of an HEA 200): a controlled value, not a measure.</summary>
    public const string SectionSize = "section-size";
}

/// <summary>The rule sets of the long product families (KIM-D69, KIM-D130). The names are an implementation detail of KIM-D69.</summary>
public static class ProductLongProductRuleSetsV2
{
    public const string FlatBar = "gdc-flat-bar";
    public const string SquareBar = "gdc-square-bar";
    public const string EqualAngle = "gdc-equal-angle";
    public const string UnequalAngle = "gdc-unequal-angle";
    public const string Rebar = "gdc-rebar";
    public const string RoundTube = "gdc-round-tube";
    public const string SquareHollow = "gdc-square-hollow";
    public const string RectangularHollow = "gdc-rectangular-hollow";
    public const string StructuralProfile = "gdc-structural-profile";
}

/// <summary>One geometric relation of a card's measures; <see cref="Role"/> names the field the refusal is shown on.</summary>
public sealed record ProductFamilyFitV2(string Role, Func<IReadOnlyDictionary<string, decimal>, bool> Holds);

/// <summary>
/// What one rule set requires: its measure roles, its controlled roles and the relations between the measures. Every listed role
/// occurs exactly once in the template, required and unconditional.
/// </summary>
public sealed record ProductFamilyShapeV2(string RuleSet, IReadOnlyList<string> MeasureRoles, IReadOnlyList<string> ReferenceRoles,
    IReadOnlyList<ProductFamilyFitV2> Fits)
{
    /// <summary>The relations <paramref name="measures"/> breaks. A relation with a missing measure is not judged: the missing field is already an error.</summary>
    public IReadOnlyList<string> BrokenRoles(IReadOnlyDictionary<string, decimal> measures)
    {
        ArgumentNullException.ThrowIfNull(measures);
        return MeasureRoles.All(measures.ContainsKey) ? [.. Fits.Where(fit => !fit.Holds(measures)).Select(fit => fit.Role).Distinct(StringComparer.Ordinal)] : [];
    }
}

/// <summary>
/// KIM-D130: the shape of every long product rule set. The length is always required (S16: a standard length, or the card's own special
/// length, KIM-D119). Bars, angles, profiles and rebar have no coating field (KIM-D69); a tube's finish (black or painted) is one.
/// </summary>
public static class ProductFamilyShapesV2
{
    private const string Thickness = ProductTemplateFieldRolesV2.Thickness;
    private const string Width = ProductTemplateFieldRolesV2.Width;
    private const string Length = ProductTemplateFieldRolesV2.Length;
    private const string Height = ProductLongProductFieldRolesV2.Height;
    private const string Diameter = ProductLongProductFieldRolesV2.OuterDiameter;
    private const string Wall = ProductLongProductFieldRolesV2.WallThickness;
    private static readonly string[] Quality = [ProductTemplateFieldRolesV2.Quality];
    private static readonly string[] QualityAndFinish = [ProductTemplateFieldRolesV2.Quality, ProductTemplateFieldRolesV2.Coating];

    private static readonly ProductFamilyFitV2 ThicknessBelowWidth = new(Thickness, m => m[Thickness] < m[Width]);
    private static readonly ProductFamilyFitV2 ThicknessBelowHeight = new(Thickness, m => m[Thickness] < m[Height]);
    private static readonly ProductFamilyFitV2 WallInWidth = new(Wall, m => 2m * m[Wall] <= m[Width]);
    private static readonly ProductFamilyFitV2 WallInHeight = new(Wall, m => 2m * m[Wall] <= m[Height]);

    public static IReadOnlyList<ProductFamilyShapeV2> LongProducts { get; } =
    [
        new(ProductLongProductRuleSetsV2.FlatBar, [Thickness, Width, Length], Quality, [new(Thickness, m => m[Thickness] <= m[Width])]),
        new(ProductLongProductRuleSetsV2.SquareBar, [Width, Length], Quality, []),
        new(ProductLongProductRuleSetsV2.EqualAngle, [Thickness, Width, Length], Quality, [ThicknessBelowWidth]),
        // Two equal legs are an equal angle: the same steel must not get a second card in another family.
        new(ProductLongProductRuleSetsV2.UnequalAngle, [Thickness, Width, Height, Length], Quality,
            [ThicknessBelowWidth, ThicknessBelowHeight, new(Height, m => m[Width] != m[Height])]),
        new(ProductLongProductRuleSetsV2.Rebar, [Diameter, Length], Quality, []),
        new(ProductLongProductRuleSetsV2.RoundTube, [Diameter, Wall, Length], QualityAndFinish, [new(Wall, m => 2m * m[Wall] <= m[Diameter])]),
        new(ProductLongProductRuleSetsV2.SquareHollow, [Width, Height, Wall, Length], QualityAndFinish,
            [WallInWidth, WallInHeight, new(Height, m => m[Width] == m[Height])]),
        new(ProductLongProductRuleSetsV2.RectangularHollow, [Width, Height, Wall, Length], QualityAndFinish,
            [WallInWidth, WallInHeight, new(Height, m => m[Width] != m[Height])]),
        new(ProductLongProductRuleSetsV2.StructuralProfile, [Length],
            [ProductLongProductFieldRolesV2.SectionSize, ProductTemplateFieldRolesV2.Quality], []),
    ];

    public static ProductFamilyShapeV2? Of(string ruleSet) =>
        LongProducts.SingleOrDefault(shape => string.Equals(shape.RuleSet, ruleSet, StringComparison.Ordinal));
}
