using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;

namespace GoymenERP.Product.UnitTests;

/// <summary>KIM-D69, KIM-D120, KIM-D122, KIM-D123, KIM-D130: the shapes and the released data of the long product families.</summary>
public sealed class ProductLongProductDefinitionTests
{
    [Theory]
    [InlineData(ProductLongProductRuleSetsV2.FlatBar, "", "thickness=5;width=30;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.FlatBar, "", "thickness=30;width=30;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.FlatBar, "thickness", "thickness=30.001;width=30;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.EqualAngle, "", "thickness=5;width=50;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.EqualAngle, "thickness", "thickness=50;width=50;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.UnequalAngle, "", "thickness=6;width=60;height=40;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.UnequalAngle, "thickness", "thickness=40;width=60;height=40;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.UnequalAngle, "height", "thickness=6;width=60;height=60;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.RoundTube, "", "outer-diameter=20;wall-thickness=10;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.RoundTube, "wall-thickness", "outer-diameter=20;wall-thickness=10.001;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.SquareHollow, "", "width=40;height=40;wall-thickness=2;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.SquareHollow, "height", "width=60;height=40;wall-thickness=2;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.RectangularHollow, "", "width=60;height=40;wall-thickness=2;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.RectangularHollow, "height", "width=40;height=40;wall-thickness=2;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.RectangularHollow, "wall-thickness", "width=60;height=40;wall-thickness=20.5;length=6000")]
    [InlineData(ProductLongProductRuleSetsV2.RoundTube, "", "outer-diameter=20;wall-thickness=15")] // The missing length is its own error.
    public void The_measures_of_a_shape_fit_each_other_or_name_the_wrong_field(string ruleSet, string broken, string measures) =>
        Assert.Equal(broken, string.Join(',', ProductFamilyShapesV2.Of(ruleSet)!.BrokenRoles(measures.Split(';').Select(item => item.Split('='))
            .ToDictionary(item => item[0], item => decimal.Parse(item[1], System.Globalization.CultureInfo.InvariantCulture)))));

    [Fact]
    public void Every_long_shape_requires_a_length_and_a_grade_and_only_hollow_sections_have_a_finish()
    {
        Assert.All(ProductFamilyShapesV2.LongProducts, shape =>
        {
            Assert.Contains(ProductTemplateFieldRolesV2.Length, shape.MeasureRoles);
            Assert.Contains(ProductTemplateFieldRolesV2.Quality, shape.ReferenceRoles);
        });
        Assert.Equal([ProductLongProductRuleSetsV2.RectangularHollow, ProductLongProductRuleSetsV2.RoundTube, ProductLongProductRuleSetsV2.SquareHollow],
            ProductFamilyShapesV2.LongProducts.Where(shape => shape.ReferenceRoles.Contains(ProductTemplateFieldRolesV2.Coating)).Select(shape => shape.RuleSet).Order(StringComparer.Ordinal));
        Assert.Null(ProductFamilyShapesV2.Of(ProductFamilyRuleSetsV2.GdcBandCoil));
    }

    [Fact]
    public void The_added_families_have_their_own_template_and_only_the_decided_values()
    {
        var added = ProductLongProductDefinitionV1.Additions();
        Assert.Equal(["equal-angle", "erw-rectangular-hollow", "erw-round-tube", "erw-square-hollow", "flat-bar", "hea-profile", "heb-profile", "ipe-profile", "npi-profile", "npu-profile", "rebar-straight", "square-bar", "unequal-angle"],
            added.Families.Select(family => family.Code).Order(StringComparer.Ordinal));
        var first = ProductInitialTechnicalDefinitionV1.Definition();
        var ids = added.Families.Select(family => family.Id).Concat(added.Templates.Select(template => template.Id))
            .Concat(first.Families.Select(family => family.Id)).Concat(first.Templates.Select(template => template.Id)).ToArray();
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.All(added.Families, family =>
        {
            var template = Assert.Single(added.Templates, item => item.FamilyIds.Contains(family.Id));
            var shape = ProductFamilyShapesV2.Of(family.RuleSet)!;
            Assert.Equal(shape.MeasureRoles.Concat(shape.ReferenceRoles), template.Fields.Select(field => field.Role!));
            Assert.All(template.Fields, field => Assert.True(field.Required && !field.AllowsCandidate));
        });
        Assert.Equal(["gdc-long-grades:S235JR", "gdc-long-grades:S275JR", "gdc-long-grades:S355J2+N", "gdc-rebar-grades:B500C",
            "gdc-tube-finishes:primer", "gdc-tube-finishes:uncoated", "gdc-tube-grades:S235JRH"],
            added.Entries.Where(entry => !entry.Dictionary.EndsWith("-sizes", StringComparison.Ordinal)).Select(entry => $"{entry.Dictionary}:{entry.Code}").Order(StringComparer.Ordinal));
        Assert.Equal(added.Entries.Count, added.Entries.Select(entry => (entry.Dictionary, entry.Code)).Distinct().Count());
        Assert.All(added.Entries, entry => Assert.Equal((ProductDefinitionEntryStatusV2.Approved, null), (entry.Status, entry.MassGm2)));
        // KIM-D123: HEA/HEB 100-400, IPE 80-400, NPU/NPI 80-300, each series in its own standard steps.
        Assert.Equal([("gdc-hea-sizes", 15, "100", "400"), ("gdc-heb-sizes", 15, "100", "400"), ("gdc-ipe-sizes", 14, "80", "400"), ("gdc-npi-sizes", 12, "80", "300"), ("gdc-npu-sizes", 12, "80", "300")],
            added.Entries.Where(entry => entry.Dictionary.EndsWith("-sizes", StringComparison.Ordinal)).GroupBy(entry => entry.Dictionary).OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => (group.Key, group.Count(), group.First().Code, group.Last().Code)));
        Assert.DoesNotContain(added.Entries, entry => entry is { Dictionary: "gdc-ipe-sizes", Code: "260" });
        Assert.All(added.Families.Where(family => family.RuleSet == ProductLongProductRuleSetsV2.StructuralProfile), family =>
            Assert.Equal(ProductLongProductDefinitionV1.SizesOf(family.Tip), Assert.Single(added.Templates, item => item.FamilyIds.Contains(family.Id)).Fields.Single(field => field.Key == "section-size").Dictionary));
        // The registry columns: ASCII codes, bounded lengths.
        Assert.All(added.Families, family => Assert.True(family.Code.All(char.IsAscii) && family.RuleSet.Length <= 64 && family.Tip.Length <= 64));
        Assert.All(added.Templates.SelectMany(template => template.Fields), field => Assert.True(field.Role!.Length <= 32 && field.Key.Length <= 64));
    }
}
