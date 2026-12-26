using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>
/// KIM-D69/KIM-D130: the bar, angle, rebar, hollow section and structural profile families, added to the first release. Registry data only: it names no
/// product, code group, weight or default. Grades are KIM-D120/KIM-D123, the painted tube's one standard colour KIM-D122, the profile sizes the
/// KIM-D123 ranges in the standard steps. NPU is the section the weight table and the dimension row call UPN.
/// </summary>
public static class ProductLongProductDefinitionV1
{
    public const string SourceRef = "KIM-D69+KIM-D130";
    public const string LongGrades = "gdc-long-grades";
    public const string RebarGrades = "gdc-rebar-grades";
    public const string TubeGrades = "gdc-tube-grades";
    public const string TubeFinishes = "gdc-tube-finishes";

    public static readonly Guid FlatBarFamilyId = Guid.Parse("868b2b27-053f-49fe-80a8-20aa7624e35b");
    public static readonly Guid SquareBarFamilyId = Guid.Parse("5a12197b-b696-4b14-95ba-741efec9b5a9");
    public static readonly Guid EqualAngleFamilyId = Guid.Parse("29bc7b5c-c55a-49f3-a8c5-37c33c1a8275");
    public static readonly Guid UnequalAngleFamilyId = Guid.Parse("5e8eef0d-d256-475d-bb73-fdcf31cd39a7");
    public static readonly Guid RebarFamilyId = Guid.Parse("72f8a69f-e963-4c27-92b0-d1c577dc7d2d");
    public static readonly Guid RoundTubeFamilyId = Guid.Parse("85f76105-32ec-4a83-a503-b274a6b0c3b2");
    public static readonly Guid SquareHollowFamilyId = Guid.Parse("639e5b94-eadb-4ea9-ab93-930cee54a98b");
    public static readonly Guid RectangularHollowFamilyId = Guid.Parse("0dad0624-f927-4ce5-ad84-34ed36300ed8");
    public static readonly Guid HeaFamilyId = Guid.Parse("808d2fbd-0ea1-4d67-99b0-414b79d4753e");
    public static readonly Guid HebFamilyId = Guid.Parse("bf961047-8368-4314-9266-5f9c0f56499d");
    public static readonly Guid IpeFamilyId = Guid.Parse("19803d29-b966-453e-916e-48f0fc7f79a1");
    public static readonly Guid NpuFamilyId = Guid.Parse("8c36638a-7d78-48e5-a3bc-8a0e673590dd");
    public static readonly Guid NpiFamilyId = Guid.Parse("1210a156-2dc9-426e-bb52-c3dc1a5b804f");

    private static readonly Guid FlatBarTemplateId = Guid.Parse("08f2fc44-b8d6-4ecc-a68f-969182a2e23f");
    private static readonly Guid SquareBarTemplateId = Guid.Parse("c92e9e5c-69d3-47f2-afc6-b28275760756");
    private static readonly Guid EqualAngleTemplateId = Guid.Parse("944b8541-75d9-4985-b5f4-5c75481b48b0");
    private static readonly Guid UnequalAngleTemplateId = Guid.Parse("b835f963-0083-4039-9cc6-610e336a9d7f");
    private static readonly Guid RebarTemplateId = Guid.Parse("f5957aab-c03c-4bed-ab1b-600fd7a46a7e");
    private static readonly Guid RoundTubeTemplateId = Guid.Parse("f7ba3789-6093-4e01-af21-c691d05a896c");
    private static readonly Guid SquareHollowTemplateId = Guid.Parse("b8ad8ae4-8f85-4364-b6c0-6a3b265c8e4e");
    private static readonly Guid RectangularHollowTemplateId = Guid.Parse("58325145-76f6-4232-8eb2-6eb008185e12");
    private static readonly Guid HeaTemplateId = Guid.Parse("16dc674d-356e-4be1-a097-cc764b1a81cd");
    private static readonly Guid HebTemplateId = Guid.Parse("88b1f339-85cd-41d2-8fbe-292190865421");
    private static readonly Guid IpeTemplateId = Guid.Parse("bbd8de08-bc05-422f-9b49-7cc1024fae90");
    private static readonly Guid NpuTemplateId = Guid.Parse("89d10498-3c48-410c-ab85-8c0a8c299d56");
    private static readonly Guid NpiTemplateId = Guid.Parse("7d5969c0-ee0d-451f-aa87-6c98f9a78f49");

    private static readonly string[] WideFlangeSizes = ["100", "120", "140", "160", "180", "200", "220", "240", "260", "280", "300", "320", "340", "360", "400"];
    private static readonly string[] IpeSizes = ["80", "100", "120", "140", "160", "180", "200", "220", "240", "270", "300", "330", "360", "400"];
    private static readonly string[] ChannelAndBeamSizes = ["80", "100", "120", "140", "160", "180", "200", "220", "240", "260", "280", "300"];

    private static readonly (string Series, Guid Family, Guid Template, string[] Sizes)[] Profiles =
    [
        ("HEA", HeaFamilyId, HeaTemplateId, WideFlangeSizes), ("HEB", HebFamilyId, HebTemplateId, WideFlangeSizes), ("IPE", IpeFamilyId, IpeTemplateId, IpeSizes),
        ("NPU", NpuFamilyId, NpuTemplateId, ChannelAndBeamSizes), ("NPI", NpiFamilyId, NpiTemplateId, ChannelAndBeamSizes),
    ];

    /// <summary>The size dictionary of one profile series: each series has its own steps, so a size of another series is not controlled.</summary>
    public static string SizesOf(string series) => $"gdc-{series.ToLowerInvariant()}-sizes";

    /// <summary>Only the added families, templates and dictionary entries. A fresh graph per call.</summary>
    public static ProductFamilyDefinitionV2 Additions()
    {
        const string rolled = "Sıcak Haddelenmiş", erw = "ERW (Boyuna Dikişli)";
        (ProductFamilyV2 Family, ProductTemplateV2 Template)[] released =
        [
            Release(FlatBarFamilyId, FlatBarTemplateId, "flat-bar", "Lama/Silme", "Hadde Profili", rolled, "Lama/Silme", ProductLongProductRuleSetsV2.FlatBar, LongGrades),
            Release(SquareBarFamilyId, SquareBarTemplateId, "square-bar", "Kare Demir", "Hadde Profili", rolled, "Kare", ProductLongProductRuleSetsV2.SquareBar, LongGrades),
            Release(EqualAngleFamilyId, EqualAngleTemplateId, "equal-angle", "Eşit Kollu Köşebent", "Hadde Profili", rolled, "Eşit Kollu Köşebent", ProductLongProductRuleSetsV2.EqualAngle, LongGrades),
            Release(UnequalAngleFamilyId, UnequalAngleTemplateId, "unequal-angle", "Farklı Kollu Köşebent", "Hadde Profili", rolled, "Farklı Kollu Köşebent", ProductLongProductRuleSetsV2.UnequalAngle, LongGrades),
            Release(RebarFamilyId, RebarTemplateId, "rebar-straight", "Nervürlü İnşaat Demiri (Düz Boy)", "İnşaat Demiri", "Nervürlü", "Düz Boy", ProductLongProductRuleSetsV2.Rebar, RebarGrades),
            Release(RoundTubeFamilyId, RoundTubeTemplateId, "erw-round-tube", "ERW Yuvarlak Boru", "Boru ve Profil", erw, "Yuvarlak Boru", ProductLongProductRuleSetsV2.RoundTube, TubeGrades),
            Release(SquareHollowFamilyId, SquareHollowTemplateId, "erw-square-hollow", "ERW Kare Kutu Profil", "Boru ve Profil", erw, "Kare Kutu Profil", ProductLongProductRuleSetsV2.SquareHollow, TubeGrades),
            Release(RectangularHollowFamilyId, RectangularHollowTemplateId, "erw-rectangular-hollow", "ERW Dikdörtgen Kutu Profil", "Boru ve Profil", erw, "Dikdörtgen Kutu Profil", ProductLongProductRuleSetsV2.RectangularHollow, TubeGrades),
            .. Profiles.Select(profile => Release(profile.Family, profile.Template, $"{profile.Series.ToLowerInvariant()}-profile", $"{profile.Series} Profil",
                "Hadde Profili", rolled, profile.Series, ProductLongProductRuleSetsV2.StructuralProfile, LongGrades, SizesOf(profile.Series))),
        ];
        return new([.. released.Select(item => item.Family)], [.. released.Select(item => item.Template)],
        [
            Approved(LongGrades, "S235JR", "S235JR", "KIM-D120+KIM-D123"),
            Approved(LongGrades, "S275JR", "S275JR", "KIM-D120+KIM-D123"),
            Approved(LongGrades, "S355J2+N", "S355J2+N", "KIM-D120+KIM-D123"),
            Approved(RebarGrades, "B500C", "B500C", "KIM-D69+KIM-D123"),
            Approved(TubeGrades, "S235JRH", "S235JRH", "KIM-D120"),
            Approved(TubeFinishes, "uncoated", "Boyasız (siyah)", "KIM-D122") with { IsExplicitNone = true },
            Approved(TubeFinishes, "primer", "Antipas/astar boyalı", "KIM-D122"),
            .. Profiles.SelectMany(profile => profile.Sizes.Select(size => Approved(SizesOf(profile.Series), size, $"{profile.Series} {size}", "KIM-D123"))),
        ]);
    }

    private static (ProductFamilyV2, ProductTemplateV2) Release(Guid familyId, Guid templateId, string code, string name, string cins,
        string tur, string tip, string ruleSet, string grades, string? sizes = null)
    {
        var shape = ProductFamilyShapesV2.Of(ruleSet)!;
        var fields = shape.MeasureRoles.Select(role => new ProductTemplateFieldV2(role + "-mm", ProductTemplateFieldKindV2.MeasureMillimetre,
                role, true, null, false, null, null, null))
            .Concat(shape.ReferenceRoles.Select(role => role switch
            {
                ProductTemplateFieldRolesV2.Quality => Reference("steel-grade", role, grades),
                ProductLongProductFieldRolesV2.SectionSize => Reference("section-size", role, sizes!),
                _ => Reference("coating", role, TubeFinishes),
            }));
        return (new(familyId, code, name, cins, tur, tip, ruleSet, SourceRef),
            new(templateId, "1", $"gdc-{code}-v1", $"GDC {name} Teknik Kartı", new HashSet<Guid> { familyId }, [.. fields], SourceRef));
    }

    private static ProductTemplateFieldV2 Reference(string key, string role, string dictionary) =>
        new(key, ProductTemplateFieldKindV2.DictionaryReference, role, true, dictionary, false, null, null, null);

    private static ProductDictionaryEntryV2 Approved(string dictionary, string code, string name, string source) =>
        new(dictionary, code, name, ProductDefinitionEntryStatusV2.Approved, source, null, null, false);
}
