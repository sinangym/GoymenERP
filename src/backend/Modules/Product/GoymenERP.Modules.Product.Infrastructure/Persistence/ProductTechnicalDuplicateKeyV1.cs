using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>
/// URN-D25 (Sinan 2026-11-21): the technical identity a duplicate WARNING compares — the card's family and its template's
/// measures (the length among them: another length is another card, KIM-D70), quality and coating values. For a long product
/// (KIM-D130) the same key REFUSES a second active card. Exact equality only (no similarity, no tolerance). Null when the card has no
/// family, its family has no template in the released definition, the template does not define exactly one field for each
/// role of its rule set, or the card lacks a value: such a card is never matched on technical grounds (it still gets the name rule).
/// </summary>
internal static class ProductTechnicalDuplicateKeyV1
{
    public static string? Of(Guid? familyId, ProductReferences references, ProductFamilyDefinitionV2? definition)
    {
        ArgumentNullException.ThrowIfNull(references);
        if (familyId is not Guid family || definition is null) return null;
        var template = ProductFamilyDefinitionRulesV2.TemplateOf(definition, family);
        if (template is null || references.Attributes is null) return null;
        var shape = ProductFamilyDefinitionRulesV2.ShapeOf(definition, template);
        var measureRoles = shape?.MeasureRoles.ToArray()
            ?? (template.Fields.Any(field => field.Role == ProductTemplateFieldRolesV2.Length)
                ? [ProductTemplateFieldRolesV2.Thickness, ProductTemplateFieldRolesV2.Width, ProductTemplateFieldRolesV2.Length]
                : [ProductTemplateFieldRolesV2.Thickness, ProductTemplateFieldRolesV2.Width]);
        var measures = measureRoles.ToDictionary(role => role, role => Measure(template, references, role), StringComparer.Ordinal);
        var codes = (shape?.ReferenceRoles ?? [ProductTemplateFieldRolesV2.Quality, ProductTemplateFieldRolesV2.Coating])
            .Select(role => Code(template, references, role)).ToArray();
        if (measures.Values.Any(value => value is null) || codes.Any(code => code is null)) return null;
        // 60x40 and 40x60 are the same section: the larger side is compared first.
        if (measures.TryGetValue(ProductLongProductFieldRolesV2.Height, out var height) && height > measures[ProductTemplateFieldRolesV2.Width])
            (measures[ProductTemplateFieldRolesV2.Width], measures[ProductLongProductFieldRolesV2.Height]) = (height, measures[ProductTemplateFieldRolesV2.Width]);
        // A value asked only for one finish (the colour of a painted sheet) is part of the identity while it applies.
        var conditional = template.Fields.Where(field => field.Role is null && field.AppliesWhenField is not null
            && references.Attributes.TryGetValue(field.AppliesWhenField, out var condition) && condition.ValueKind == JsonValueKind.String
            && condition.GetString() == field.AppliesWhenCode).Select(field => Text(references, field.Key)).ToArray();
        if (conditional.Any(code => code is null)) return null;
        // Canonical text: 1.50 and 1.5 are the same millimetre value; codes compare ordinally (the stored code).
        return string.Join('|', new[] { family.ToString("N", CultureInfo.InvariantCulture) }
            .Concat(measureRoles.Select(role => measures[role]!.Value.ToString("0.############################", CultureInfo.InvariantCulture)))
            .Concat(codes).Concat(conditional));
    }

    private static ProductTemplateFieldV2? Single(ProductTemplateV2 template, string role, ProductTemplateFieldKindV2 kind)
    {
        var fields = template.Fields.Where(field => string.Equals(field.Role, role, StringComparison.Ordinal)).Take(2).ToArray();
        return fields.Length == 1 && fields[0].Kind == kind ? fields[0] : null;
    }

    private static decimal? Measure(ProductTemplateV2 template, ProductReferences references, string role)
    {
        if (Single(template, role, ProductTemplateFieldKindV2.MeasureMillimetre) is not { } field
            || !references.Attributes!.TryGetValue(field.Key, out var value)
            || value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var millimetres) || millimetres <= 0m)
            return null;
        return millimetres;
    }

    private static string? Code(ProductTemplateV2 template, ProductReferences references, string role)
    {
        return Single(template, role, ProductTemplateFieldKindV2.DictionaryReference) is { } field ? Text(references, field.Key) : null;
    }

    private static string? Text(ProductReferences references, string key)
    {
        if (!references.Attributes!.TryGetValue(key, out var value) || value.ValueKind != JsonValueKind.String) return null;
        var code = value.GetString();
        return string.IsNullOrWhiteSpace(code) ? null : code;
    }
}
