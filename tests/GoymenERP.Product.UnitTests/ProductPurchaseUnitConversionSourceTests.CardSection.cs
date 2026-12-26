using System.Text.Json;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using static GoymenERP.Product.UnitTests.ProductSalesEligibilityServiceTests;

namespace GoymenERP.Product.UnitTests;

/// <summary>
/// AG-020: a kg/m row weighs a card only when it describes the same section: kind, series, size and every measure. SENTETIK; the kg/m
/// values (4.2 and 5 kg/m) are made up and name no real section.
/// </summary>
public sealed partial class ProductPurchaseUnitConversionSourceTests
{
    private const string Bar = "steel-grade=S235JR", HollowEnd = "steel-grade=S235JRH;coating=uncoated";

    /// <summary>One card per released family: its attributes, the measures of a row equal to it, its section kinds and its series.</summary>
    private static readonly (string Family, string Attributes, Measures Row, string[] Kinds, string? Series)[] Cards =
    [
        ("hr-coil", "thickness=3;width=1250;steel-grade=S235JR;coating=uncoated", new(T: 3m, W: 1250m), ["Coil"], null),
        ("cr-coil", "thickness=0.5;width=1000;steel-grade=DC01;coating=uncoated", new(T: 0.5m, W: 1000m), ["Coil"], null),
        ("hr-slit-coil", "thickness=3;width=120;steel-grade=S235JR;coating=uncoated", new(T: 3m, W: 120m), ["Coil"], null),
        ("cr-slit-coil", "thickness=0.5;width=100;steel-grade=DC01;coating=uncoated", new(T: 0.5m, W: 100m), ["Coil"], null),
        ("hr-cut-sheet-plate", "thickness=5;width=40;length=6000;steel-grade=S235JR;coating=uncoated", new(T: 5m, W: 40m, L: 6000m), ["Sheet", "ChequeredSheet", "PerforatedSheet", "CorrugatedSheet"], null),
        ("cr-cut-sheet", "thickness=0.5;width=1000;length=2000;steel-grade=DC01;coating=uncoated", new(T: 0.5m, W: 1000m, L: 2000m), ["Sheet", "ChequeredSheet", "PerforatedSheet", "CorrugatedSheet"], null),
        ("flat-bar", "thickness=5;width=40;length=6000;" + Bar, new(T: 5m, W: 40m), ["FlatBar", "NarrowFlatBar"], null),
        ("square-bar", "width=20;length=6000;" + Bar, new(W: 20m), ["SquareBar"], null),
        ("equal-angle", "thickness=5;width=40;length=6000;" + Bar, new(T: 5m, W: 40m), ["EqualAngle"], null),
        ("unequal-angle", "thickness=6;width=60;height=40;length=6000;" + Bar, new(T: 6m, W: 60m, H: 40m), ["UnequalAngle"], null),
        ("rebar-straight", "outer-diameter=12;length=6000;steel-grade=B500C", new(D: 12m), ["Rebar"], null),
        ("erw-round-tube", "outer-diameter=60;wall-thickness=3;length=6000;" + HollowEnd, new(D: 60m, Wall: 3m), ["RoundTube", "ErwTube", "PaintedErwTube"], null),
        ("erw-square-hollow", "width=40;height=40;wall-thickness=2;length=6000;" + HollowEnd, new(W: 40m, H: 40m, Wall: 2m), ["Profile", "ErwProfile", "PaintedErwProfile"], null),
        ("erw-rectangular-hollow", "width=60;height=40;wall-thickness=2;length=6000;" + HollowEnd, new(W: 60m, H: 40m, Wall: 2m), ["Profile", "ErwProfile", "PaintedErwProfile"], null),
        ("hea-profile", "section-size=200;length=6000;" + Bar, new(Size: "200"), ["StructuralProfile"], "HEA"),
        ("heb-profile", "section-size=200;length=6000;" + Bar, new(Size: "200"), ["StructuralProfile"], "HEB"),
        ("ipe-profile", "section-size=200;length=6000;" + Bar, new(Size: "200"), ["StructuralProfile"], "IPE"),
        ("npu-profile", "section-size=200;length=6000;" + Bar, new(Size: "200"), ["StructuralProfile"], "UPN"),
        ("npi-profile", "section-size=200;length=6000;" + Bar, new(Size: "200"), ["StructuralProfile"], "NPI"),
    ];

    private sealed record Measures(decimal? T = null, decimal? W = null, decimal? L = null, decimal? H = null, decimal? D = null, decimal? Wall = null, string? Size = null);

    [Fact]
    public void Every_released_family_names_its_section_and_no_card_of_this_file_is_missing()
    {
        var released = ProductReleasedTechnicalDefinitionV1.Definition().Families;
        Assert.Equal(released.Select(family => family.Code).Order(StringComparer.Ordinal), Cards.Select(card => card.Family).Order(StringComparer.Ordinal));
        foreach (var family in released)
        {
            var section = ProductCardSectionMatchV1.SectionOf(family);
            var card = Cards.Single(item => item.Family == family.Code);
            Assert.Equal((string.Join(',', card.Kinds), card.Series), (string.Join(',', section.Kinds), section.Series));
        }

        var steel = released.First();
        Assert.Empty(ProductCardSectionMatchV1.SectionOf(steel with { RuleSet = ProductFamilyRuleSetsV2.StockableNonSteel }).Kinds);
        Assert.Empty(ProductCardSectionMatchV1.SectionOf(steel with { RuleSet = ProductLongProductRuleSetsV2.StructuralProfile, Tip = "HEM" }).Kinds);
    }

    public static TheoryData<string> Families => [.. Cards.Select(card => card.Family)];

    /// <summary>The same numbers under every other kind and series give no figure for metre and piece; the family's own section keeps its figure.</summary>
    [Theory]
    [MemberData(nameof(Families))]
    public async Task Only_a_row_of_the_familys_own_section_gives_a_figure(string family)
    {
        var card = Cards.Single(item => item.Family == family);
        foreach (var kind in ProductDimensionSectionKindsV1.All)
        foreach (var series in kind == ProductDimensionSectionKindsV1.StructuralProfile ? ProductProfileSeriesV1.All.Cast<string?>() : [null])
        {
            var tableWeight = ProductDimensionSectionKindsV1.WeightTableKind(kind) is null ? (decimal?)null : 4.2m;
            var source = await SourceAsync(card.Family, card.Attributes, Row(card.Row, kind, series, tableWeight));
            var own = card.Kinds.Contains(kind) && series == card.Series;
            decimal? metre = !own ? null : tableWeight ?? (kind == "Coil" ? CoilKgPerMetre(card.Row) : null);
            decimal? piece = !own ? null : tableWeight is not null ? 25.2m : kind == "Sheet" ? SheetKgPerPiece(card.Row) : null;
            var answered = (Figure(source, Metre), Figure(source, SalesUnitId));
            Assert.True((metre, piece) == answered, $"{family} card, {kind} {series} row: expected {(metre, piece)}, found {answered}");
            Assert.Equal(own ? null : ProductDimensionProblemCodesV1.SectionMismatch, own ? null : source.Reason);
            // The fixed mass units need no section.
            Assert.Equal(1000m, Figure(source, Tonne));
        }
    }

    /// <summary>The two cases of the review: an HEB 200 row on an HEA 200 card, and an equal angle 40×5 row on a flat bar 40×5 card.</summary>
    [Theory]
    [InlineData("hea-profile", "StructuralProfile", "HEB", "HEA")]
    [InlineData("flat-bar", "EqualAngle", null, null)]
    public async Task A_heavier_section_of_the_same_size_never_weighs_the_card(string family, string wrongKind, string? wrongSeries, string? ownSeries)
    {
        var card = Cards.Single(item => item.Family == family);
        Assert.Null(Figure(await SourceAsync(family, card.Attributes, Row(card.Row, wrongKind, wrongSeries, 5m)), SalesUnitId));
        Assert.Equal(25.2m, Figure(await SourceAsync(family, card.Attributes, Row(card.Row, card.Kinds[0], ownSeries, 4.2m)), SalesUnitId));
    }

    /// <summary>The same kind and series but another size name, and a long product card that never stated the measure the row states.</summary>
    [Theory]
    [InlineData("hea-profile", "section-size=200;length=6000;", "220", null)]
    [InlineData("flat-bar", "width=40;length=6000;", null, 8)]
    public async Task A_row_of_another_size_or_of_a_measure_the_long_product_card_lacks_gives_no_figure(
        string family, string attributes, string? size, int? thickness)
    {
        var card = Cards.Single(item => item.Family == family);
        var row = Row(card.Row with { Size = size, T = thickness }, card.Kinds[0], card.Series, 5m);

        var source = await SourceAsync(family, attributes + Bar, row);

        Assert.Equal(((decimal?)null, (decimal?)null, ProductDimensionProblemCodesV1.SectionMismatch),
            (Figure(source, SalesUnitId), Figure(source, Metre), source.Reason));
    }

    /// <summary>A cut sheet or coil card is weighed by density from the row: a row of another thickness, width or length is another product.</summary>
    [Fact]
    public async Task A_flat_row_that_contradicts_the_card_gives_no_figure_and_a_card_without_measures_keeps_its_row()
    {
        const string sheet = "hr-cut-sheet-plate", coil = "hr-coil";
        var own = Cards.Single(card => card.Family == sheet);
        foreach (var other in new[] { own.Row with { T = 6m }, own.Row with { W = 50m }, own.Row with { L = 5000m } })
        {
            var source = await SourceAsync(sheet, own.Attributes, Row(other, "Sheet", null, null));
            Assert.Equal(((decimal?)null, ProductDimensionProblemCodesV1.SectionMismatch), (Figure(source, SalesUnitId), source.Reason));
        }

        Assert.Null(Figure(await SourceAsync(coil, "thickness=3;width=1250", Row(new(T: 4m, W: 1250m), "Coil", null, null)), Metre));
        // The first five families may be active without measures (URN-D25; ProductDraftOperation.cs:164-172): the row is then the only statement, as before.
        Assert.Equal(CoilKgPerMetre(new(T: 4m, W: 1250m)), Figure(await SourceAsync(coil, "", Row(new(T: 4m, W: 1250m), "Coil", null, null)), Metre));
    }

    [Fact]
    public async Task A_family_that_the_definition_cannot_name_gives_no_figure_and_a_card_without_a_family_keeps_its_row()
    {
        var card = Cards.Single(item => item.Family == "flat-bar");
        var row = Row(card.Row, "FlatBar", null, 4.2m);
        var world = CardWorld(card.Family, card.Attributes, row);
        Assert.Null(Figure((await new ProductPurchaseUnitConversionService(world.Company, world.User, world.Record, world.Dimension, world.Semantics,
            new(world.Profiles, world.Company), world.Policy).ReadAsync(ProductId, On)).Source!, SalesUnitId));
        world.Record.Value = world.Record.Value with { FamilyId = Guid.NewGuid() };
        Assert.Null(Figure((await world.Service().ReadAsync(ProductId, On)).Source!, SalesUnitId));
        world.Record.Value = world.Record.Value with { FamilyId = null };
        world.Dimension.Value = row with { LengthMm = 6000m };
        Assert.Equal(25.2m, Figure((await world.Service().ReadAsync(ProductId, On)).Source!, SalesUnitId));
    }

    private static async Task<ProductPurchaseUnitConversionSourceV1> SourceAsync(string family, string attributes, ProductDimensionReadV1 row) =>
        (await CardWorld(family, attributes, row).Service().ReadAsync(ProductId, On)).Source!;

    private static World CardWorld(string family, string attributes, ProductDimensionReadV1 row)
    {
        var world = new World { Definitions = new Release() };
        var references = attributes.Length == 0 ? world.Record.Value.RestoreReferences()
            : ProductReleasedTechnicalDefinitionTests.References(family, attributes, StockUnitId, SalesUnitId) with { Units = world.Record.Value.RestoreReferences().Units };
        world.Record.Value = world.Record.Value with { FamilyId = ProductReleasedTechnicalDefinitionTests.Family(family).Id,
            ReferencesJson = JsonSerializer.Serialize(references, new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        world.Dimension.Value = row;
        return world;
    }

    private static ProductDimensionReadV1 Row(Measures row, string kind, string? series, decimal? kgPerMetre) =>
        new(ProductDimensionOutcomeV1.Found, kind, row.T, row.W, row.L, row.H, row.D, row.Wall, kgPerMetre, 9,
            kgPerMetre is null ? null : "SENTETIK-table", kgPerMetre is null ? null : 11, series, row.Size);

    private static decimal? Figure(ProductPurchaseUnitConversionSourceV1 source, Guid unit) => source.Units.Single(item => item.UnitId == unit).KgPerUnit;

    // Independent arithmetic of the fixture policy: 7.85 g/cm³, three decimals away from zero.
    private static decimal SheetKgPerPiece(Measures row) => decimal.Round(row.T!.Value * row.W!.Value * row.L!.Value * 7.85m / 1_000_000m, 3, MidpointRounding.AwayFromZero);

    private static decimal CoilKgPerMetre(Measures row) => decimal.Round(row.T!.Value * row.W!.Value * 7.85m / 1000m, 3, MidpointRounding.AwayFromZero);
}
