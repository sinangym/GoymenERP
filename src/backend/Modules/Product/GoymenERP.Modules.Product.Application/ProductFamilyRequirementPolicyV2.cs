using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Application;

/// <summary>
/// The accepted GDC band/coil rule set (Business #265 5722701085, Sinan Ö1/Ö2) over the released
/// family definition (PRD-FAM-1, #66 5739827887). A card passes only when all of these hold:
/// <list type="bullet">
/// <item>its family is one of the released families and the card is bound to that family's template
/// version;</item>
/// <item>every required, applicable field is present: nominal thickness and width &gt; 0 mm with at
/// most three decimals (Ö2; a fourth decimal is refused, never rounded), an approved steel grade and
/// an approved coating type. Kaplamasız is a valid, stated coating; a missing coating is not
/// "uncoated";</item>
/// <item>no supplied value is a candidate in a field that does not take candidates, belongs to a
/// field that does not apply (a colour without the painted coating), names another parent, or is not
/// a template field;</item>
/// <item>the sales unit is the stock unit: the first path is kg→kg with no conversion (whether the
/// stock unit is kilogram is Settings' answer, checked by the eligibility read). A cut sheet or long
/// product card may instead name the standard piece unit for sales (KIM-D94, KIM-D128): the card keeps its
/// kilogram stock, and an ORDER in pieces still needs an approved kg per piece, which the sales read asks.</item>
/// </list>
/// Lifecycle, the sellable role, the Settings profiles and the authority fences are the eligibility
/// read's; a positive result needs all of them together.
/// <para>
/// Fail-closed: a card with no family is the field error <c>familyId</c> <c>required</c>, and a card of a
/// family the release does not hold, or whose rule set is not an accepted operational one, is
/// <c>familyId</c> <c>family_rule_set_unavailable</c> — never "no errors", but an answer about THIS card,
/// so a list or batch reading many cards keeps the others' answers. No released definition at all is 503
/// <c>product_family_policy_unavailable</c>; a malformed release is 503 <c>product_family_policy_invalid</c>.
/// </para>
/// </summary>
public sealed class ProductFamilyRequirementPolicyV2(IProductFamilyDefinitionSourceV2 source, Guid? pieceUnitId = null)
    : IProductFamilyRequirementPolicyV1
{
    public async Task<IReadOnlyList<ProductFieldError>> ValidateAsync(ProductCardView card,
        CancellationToken cancellationToken)
    {
        var (errors, ruleSet) = await ProductFamilyRequiredReferencesV2.ReadAsync(source, card, cancellationToken);
        var references = card.References;

        // kg→kg needs both bindings: a missing one is not a pass (SİPARİŞ #300 P3-1).
        var units = references.Units;
        var stock = units?.Stock is Guid stockId && stockId != Guid.Empty ? stockId : (Guid?)null;
        var sales = units?.Sales is Guid salesId && salesId != Guid.Empty ? salesId : (Guid?)null;
        if (stock is null)
        {
            errors.Add(new("references.units.stock", ProductFamilyPolicyCodesV1.Required));
        }

        if (sales is null)
        {
            errors.Add(new("references.units.sales", ProductFamilyPolicyCodesV1.Required));
        }
        else if (stock is not null && stock != sales && !(sales == pieceUnitId && SoldByThePiece(ruleSet)))
        {
            errors.Add(new("references.units.sales", ProductFamilyPolicyCodesV1.UnitPathMismatch));
        }

        return errors;
    }

    private static bool SoldByThePiece(string? ruleSet) =>
        ruleSet is not null && (ruleSet == ProductFamilyRuleSetsV2.GdcCutSheetPlate || ProductFamilyShapesV2.Of(ruleSet) is not null);
}
