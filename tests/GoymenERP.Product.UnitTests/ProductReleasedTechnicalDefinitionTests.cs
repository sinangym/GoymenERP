using System.Text.Json;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Product.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Product.UnitTests;

/// <summary>KIM-D69, KIM-D70, KIM-D94, KIM-D120..KIM-D123, KIM-D130: the whole released definition, its migration and the rules cards of the new families meet.</summary>
public sealed class ProductReleasedTechnicalDefinitionTests
{
    private static readonly Guid Kilogram = Guid.Parse("71000000-0000-4000-8000-000000000001");
    private static readonly ProductFamilyDefinitionV2 Released = ProductReleasedTechnicalDefinitionV1.Definition();

    /// <summary>"width=60;height=40;steel-grade=S235JRH": a measure role gets its "-mm" key, everything else is a text value.</summary>
    internal static Dictionary<string, JsonElement> Attributes(string values) => values.Split(';').Select(item => item.Split('=')).ToDictionary(
        item => decimal.TryParse(item[1], System.Globalization.CultureInfo.InvariantCulture, out _) && item[0] != "section-size" ? item[0] + "-mm" : item[0],
        item => decimal.TryParse(item[1], System.Globalization.CultureInfo.InvariantCulture, out var number) && item[0] != "section-size"
            ? JsonSerializer.SerializeToElement(number) : JsonSerializer.SerializeToElement(item[1]), StringComparer.Ordinal);

    internal static ProductFamilyV2 Family(string code) => Released.Families.Single(family => family.Code == code);

    internal static ProductReferences References(string code, string values, Guid? stock = null, Guid? sales = null, Guid? purchase = null)
    {
        var template = ProductFamilyDefinitionRulesV2.TemplateOf(Released, Family(code).Id)!;
        return new(template.Id, template.Version, Attributes(values), new(stock ?? Kilogram, purchase, sales ?? Kilogram));
    }

    private static IEnumerable<(string, string)> Errors(string code, string values) =>
        ProductFamilyDefinitionRulesV2.ValidateAttributes(Released, ProductFamilyDefinitionRulesV2.TemplateOf(Released, Family(code).Id)!, Attributes(values), true)
            .Select(error => (error.Field.Replace("references.attributes.", ""), error.Code));

    [Theory]
    [InlineData("flat-bar", "thickness=5;width=30;length=6000;steel-grade=S235JR")]
    [InlineData("square-bar", "width=20;length=6000;steel-grade=S275JR")]
    [InlineData("equal-angle", "thickness=5;width=50;length=6000;steel-grade=S235JR")]
    [InlineData("unequal-angle", "thickness=6;width=60;height=40;length=6000;steel-grade=S235JR")]
    [InlineData("rebar-straight", "outer-diameter=12;length=12000;steel-grade=B500C")]
    [InlineData("erw-round-tube", "outer-diameter=60.3;wall-thickness=3;length=6000;steel-grade=S235JRH;coating=primer")]
    [InlineData("erw-square-hollow", "width=40;height=40;wall-thickness=2;length=6000;steel-grade=S235JRH;coating=uncoated")]
    [InlineData("erw-rectangular-hollow", "width=60;height=40;wall-thickness=2;length=6000;steel-grade=S235JRH;coating=uncoated")]
    [InlineData("hea-profile", "section-size=100;length=12000;steel-grade=S355J2+N")]
    [InlineData("npu-profile", "section-size=80;length=6000;steel-grade=S235JR")]
    [InlineData("hr-coil", "thickness=3;width=1250;steel-grade=S355JR;coating=uncoated")]
    [InlineData("hr-cut-sheet-plate", "thickness=3;width=1250;length=2500;steel-grade=DD11;coating=uncoated")]
    [InlineData("cr-coil", "thickness=1;width=1250;steel-grade=DC01;coating=uncoated")]
    [InlineData("cr-slit-coil", "thickness=1;width=120;steel-grade=DX51D;coating=Z40")]
    [InlineData("cr-cut-sheet", "thickness=0.5;width=1000;length=2000;steel-grade=DX51D;coating=painted-z100;colour=RAL9002")]
    public void One_complete_card_of_every_group_is_accepted(string code, string values) => Assert.Empty(Errors(code, values));

    [Theory]
    [InlineData("hr-coil", "thickness=3;width=1250;steel-grade=DC01;coating=uncoated", "steel-grade", ProductFamilyPolicyCodesV1.NotControlled)]
    [InlineData("cr-coil", "thickness=1;width=1250;steel-grade=S235JR;coating=uncoated", "steel-grade", ProductFamilyPolicyCodesV1.NotControlled)]
    [InlineData("hr-coil", "thickness=3;width=1250;steel-grade=S235JR;coating=Z100", "coating", ProductFamilyPolicyCodesV1.NotControlled)]
    [InlineData("cr-coil", "thickness=1;width=1250;steel-grade=DC01;coating=Z100", "coating", ProductFamilyPolicyCodesV1.ParentMismatch)]
    [InlineData("cr-coil", "thickness=1;width=1250;steel-grade=DX51D;coating=painted-z100", "colour", ProductFamilyPolicyCodesV1.Required)]
    [InlineData("cr-coil", "thickness=1;width=1250;steel-grade=DX51D;coating=Z100;colour=RAL9002", "colour", ProductFamilyPolicyCodesV1.FieldNotApplicable)]
    [InlineData("ipe-profile", "section-size=260;length=6000;steel-grade=S235JR", "section-size", ProductFamilyPolicyCodesV1.NotControlled)]
    [InlineData("erw-round-tube", "outer-diameter=20;wall-thickness=11;length=6000;steel-grade=S235JRH;coating=primer", "wall-thickness-mm", ProductFamilyPolicyCodesV1.MeasuresContradict)]
    [InlineData("erw-round-tube", "outer-diameter=20;wall-thickness=2;steel-grade=S235JRH;coating=primer", "length-mm", ProductFamilyPolicyCodesV1.Required)]
    public void A_value_of_another_group_or_a_measure_that_cannot_exist_is_refused_on_its_own_field(string code, string values, string field, string error) =>
        Assert.Equal((field, error), Assert.Single(Errors(code, values)));

    [Fact]
    public void The_release_keeps_the_hot_cards_template_and_serves_every_family_once()
    {
        Assert.Equal(19, Released.Families.Count);
        Assert.Equal(["hr-coil", "hr-slit-coil"], Released.Templates.Single(template => template.Id == ProductInitialTechnicalDefinitionV1.TemplateId).FamilyIds
            .Select(id => Released.Families.Single(family => family.Id == id).Code).Order(StringComparer.Ordinal));
        Assert.Equal(["Z100", "Z140", "Z275", "Z40", "Z50", "Z60", "painted-z100", "uncoated"], Released.Entries
            .Where(entry => entry.Dictionary == ProductColdFlatProductDefinitionV1.ColdFinishes).Select(entry => entry.Code).Order(StringComparer.Ordinal));
        Assert.Equal(["RAL3009", "RAL5010", "RAL7016", "RAL8017", "RAL9002", "RAL9006", "RAL9010"], Released.Entries
            .Where(entry => entry.Dictionary == ProductColdFlatProductDefinitionV1.Colours).Select(entry => entry.Code).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("erw-round-tube", "outer-diameter=60.3;wall-thickness=3;length=6000;steel-grade=S235JRH;coating=primer", true)]
    [InlineData("cr-cut-sheet", "thickness=1;width=1000;length=2000;steel-grade=DC01;coating=uncoated", true)]
    [InlineData("cr-coil", "thickness=1;width=1000;steel-grade=DC01;coating=uncoated", false)]
    public async Task Only_a_cut_sheet_or_a_long_product_may_be_sold_by_the_standard_piece_over_a_kilogram_stock(string code, string values, bool allowed)
    {
        async Task<IReadOnlyList<ProductFieldError>> Validate(Guid sales) => await new ProductFamilyRequirementPolicyV2(new Source(), SettingsUnitIdentitiesV1.Piece)
            .ValidateAsync(new(ProductDraftView.FromProduct(ProductSalesEligibilityServiceTests.StoredProduct().RestoreProduct()) with { FamilyId = Family(code).Id },
                References(code, values, sales: sales)), default);

        var piece = await Validate(SettingsUnitIdentitiesV1.Piece);
        if (allowed) Assert.Empty(piece);
        else Assert.Equal(ProductFamilyPolicyCodesV1.UnitPathMismatch, Assert.Single(piece).Code);
        // Any other sales unit stays closed for every family.
        Assert.Equal(("references.units.sales", ProductFamilyPolicyCodesV1.UnitPathMismatch), (await Validate(Guid.NewGuid())).Select(error => (error.Field, error.Code)).Single());
    }

    [Fact]
    public void Another_length_or_colour_is_another_card_and_a_turned_section_is_the_same_one()
    {
        string? Key(string code, string values) => ProductTechnicalDuplicateKeyV1.Of(Family(code).Id, References(code, values), Released);
        const string box = "wall-thickness=2;steel-grade=S235JRH;coating=uncoated;";
        Assert.NotNull(Key("erw-rectangular-hollow", box + "width=60;height=40;length=6000"));
        Assert.Equal(Key("erw-rectangular-hollow", box + "width=60;height=40;length=6000"), Key("erw-rectangular-hollow", box + "width=40;height=60;length=6000.0"));
        Assert.NotEqual(Key("erw-rectangular-hollow", box + "width=60;height=40;length=6000"), Key("erw-rectangular-hollow", box + "width=60;height=40;length=4000"));
        Assert.NotEqual(Key("hea-profile", "section-size=100;length=6000;steel-grade=S235JR"), Key("hea-profile", "section-size=120;length=6000;steel-grade=S235JR"));
        const string painted = "thickness=0.5;width=1000;length=2000;steel-grade=DX51D;coating=painted-z100";
        Assert.NotEqual(Key("cr-cut-sheet", painted + ";colour=RAL9002"), Key("cr-cut-sheet", painted + ";colour=RAL7016"));
        Assert.Null(Key("cr-cut-sheet", painted));
        Assert.NotEqual(Key("hr-cut-sheet-plate", "thickness=3;width=1000;length=2000;steel-grade=S235JR;coating=uncoated"),
            Key("hr-cut-sheet-plate", "thickness=3;width=1000;length=6000;steel-grade=S235JR;coating=uncoated"));
    }

    [Fact]
    public void The_release_migration_writes_exactly_the_added_rows_without_model_drift_and_its_Down_refuses_first_with_52629()
    {
        using var context = new ProductDbContext(new DbContextOptionsBuilder<ProductDbContext>().UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;",
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "product")).Options);
        Assert.Equal(ReleaseLongAndColdFlatProductDefinitions.MigrationId, context.Database.GetMigrations().SkipLast(1).Last());
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new ReleaseLongAndColdFlatProductDefinitions();
        var up = Assert.IsType<SqlOperation>(Assert.Single(migration.UpOperations)).Sql;
        var down = Assert.IsType<SqlOperation>(Assert.Single(migration.DownOperations)).Sql;
        static string Q(string? value, string prefix = "") => value is null ? "NULL" : $"{prefix}'{value}'";
        ProductFamilyDefinitionV2[] added = [ProductLongProductDefinitionV1.Additions(), ProductColdFlatProductDefinitionV1.Additions()];
        string[] rows =
        [
            .. added.SelectMany(part => part.Families).Select(row => $"('{row.Id}', {Q(row.Code)}, {Q(row.Name, "N")}, {Q(row.Cins, "N")}, {Q(row.Tur, "N")}, {Q(row.Tip, "N")}, {Q(row.RuleSet)}, {Q(row.SourceRef)})"),
            .. added.SelectMany(part => part.Templates).Select(row => $"('{row.Id}', {row.Version}, {Q(row.Code)}, {Q(row.Name, "N")}, {Q(row.SourceRef)})"),
            .. added.SelectMany(part => part.Templates).SelectMany(row => row.FamilyIds.Select(family => $"('{row.Id}', {row.Version}, '{family}')")),
            .. added.SelectMany(part => part.Templates).SelectMany(row => row.Fields.Select((field, index) => $"('{row.Id}', {row.Version}, {Q(field.Key)}, {index + 1}, {(int)field.Kind}, {Q(field.Role)}, {(field.Required ? 1 : 0)}, {Q(field.Dictionary)}, {(field.AllowsCandidate ? 1 : 0)}, {Q(field.AppliesWhenField)}, {Q(field.AppliesWhenCode, "N")}, {Q(field.ParentField)})")),
            .. added.SelectMany(part => part.Entries).Select(row => $"({Q(row.Dictionary)}, {Q(row.Code, "N")}, {Q(row.DisplayName, "N")}, {(int)row.Status}, {Q(row.SourceRef)}, {Q(row.ParentCode, "N")}, {(row.IsExplicitNone ? 1 : 0)})"),
        ];
        Assert.Equal(rows, up.Split('\n').Select(line => line.Trim().TrimEnd(',', ';')).Where(line => line.StartsWith("('", StringComparison.Ordinal)));
        Assert.All(rows, row => Assert.Contains(row, down, StringComparison.Ordinal));
        Assert.Equal(3, down.Split("THROW 52629").Length - 1);
        Assert.True(down.LastIndexOf("THROW 52629", StringComparison.Ordinal) < down.IndexOf("DELETE", StringComparison.Ordinal));
    }

    private sealed class Source : IProductFamilyDefinitionSourceV2
    {
        public Task<ProductFamilyDefinitionV2> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Released);
    }
}
