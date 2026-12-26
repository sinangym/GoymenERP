using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>
/// KIM-D69/KIM-D120/KIM-D121: the flat products of the second release. Galvanized and painted are not families but the finish of a cold rolled card;
/// the one new family is the cold rolled cut sheet. The two cold coil families move from the shared template to their own, so that a hot card offers
/// only hot grades and a cold card only cold grades. A coated finish names DX51D as its grade; the painted finish adds its colour. Registry data only.
/// </summary>
public static class ProductColdFlatProductDefinitionV1
{
    public const string SourceRef = "KIM-D69+KIM-D120+KIM-D121";
    public const string HotGrades = "gdc-steel-grades";
    public const string ColdGrades = "gdc-cold-grades";
    public const string ColdFinishes = "gdc-cold-finishes";
    public const string Colours = "gdc-ral-colours";
    public const string Painted = "painted-z100";
    public const string ColourField = "colour";

    public static readonly Guid CutSheetFamilyId = Guid.Parse("4d125879-ca35-4006-9d75-9c98ff44dc2a");
    public static readonly Guid CoilTemplateId = Guid.Parse("66a05180-443f-438b-afd2-cbefe2493deb");
    public static readonly Guid CutSheetTemplateId = Guid.Parse("a3b3df92-4ea7-4d38-bac4-0b2fb02e4c00");

    /// <summary>Only the added family, templates and dictionary entries; <see cref="CoilTemplateId"/> serves the two released cold coil families.</summary>
    public static ProductFamilyDefinitionV2 Additions() => new(
        [new(CutSheetFamilyId, "cr-cut-sheet", "Soğuk Haddelenmiş Kesilmiş Sac", "Sac", "Soğuk Haddelenmiş", "Kesilmiş Sac", ProductFamilyRuleSetsV2.GdcCutSheetPlate, SourceRef)],
        [
            new(CoilTemplateId, "1", "gdc-cold-flat-coil-v1", "GDC Soğuk, Galvanizli ve Boyalı Rulo ve Dilinmiş Bant Teknik Kartı",
                new HashSet<Guid> { ProductInitialTechnicalDefinitionV1.ColdRolledCoilFamilyId, ProductInitialTechnicalDefinitionV1.ColdRolledSlitCoilFamilyId },
                Fields(ProductTemplateFieldRolesV2.Thickness, ProductTemplateFieldRolesV2.Width), SourceRef),
            new(CutSheetTemplateId, "1", "gdc-cold-cut-sheet-v1", "GDC Soğuk, Galvanizli ve Boyalı Kesilmiş Sac Teknik Kartı", new HashSet<Guid> { CutSheetFamilyId },
                Fields(ProductTemplateFieldRolesV2.Thickness, ProductTemplateFieldRolesV2.Width, ProductTemplateFieldRolesV2.Length), SourceRef),
        ],
        [
            .. new[] { "S275JR", "S355JR", "S355J2+N", "DD11", "DD12" }.Select(grade => Approved(HotGrades, grade, grade)),
            .. new[] { "DC01", "DC03", "DC04", "DX51D" }.Select(grade => Approved(ColdGrades, grade, grade)),
            Approved(ColdFinishes, "uncoated", "Kaplamasız") with { IsExplicitNone = true },
            .. new[] { "Z40", "Z50", "Z60", "Z100", "Z140", "Z275" }.Select(coating => Approved(ColdFinishes, coating, $"Galvanizli {coating}") with { ParentCode = "DX51D" }),
            Approved(ColdFinishes, Painted, "Boyalı (Z100 altlık)") with { ParentCode = "DX51D" },
            .. new[] { "9002", "9006", "9010", "3009", "5010", "7016", "8017" }.Select(ral => Approved(Colours, $"RAL{ral}", $"RAL {ral}")),
        ]);

    private static IReadOnlyList<ProductTemplateFieldV2> Fields(params string[] measures) =>
    [
        .. measures.Select(role => new ProductTemplateFieldV2(role + "-mm", ProductTemplateFieldKindV2.MeasureMillimetre, role, true, null, false, null, null, null)),
        new("steel-grade", ProductTemplateFieldKindV2.DictionaryReference, ProductTemplateFieldRolesV2.Quality, true, ColdGrades, false, null, null, null),
        new("coating", ProductTemplateFieldKindV2.DictionaryReference, ProductTemplateFieldRolesV2.Coating, true, ColdFinishes, false, null, null, "steel-grade"),
        new(ColourField, ProductTemplateFieldKindV2.DictionaryReference, null, true, Colours, false, "coating", Painted, null),
    ];

    private static ProductDictionaryEntryV2 Approved(string dictionary, string code, string name) =>
        new(dictionary, code, name, ProductDefinitionEntryStatusV2.Approved, SourceRef, null, null, false);
}
