namespace GoymenERP.Modules.Product.Application.Contracts;

/// <summary>
/// Product-owned operational read port; implementations must resolve current server
/// authority and revalidate lifecycle, roles and family-required references against
/// the real owners. A previous selection is not authorization for a Sales command.
/// No runtime implementation or permission mapping is provided by this contract.
///
/// <para><b>Error channel.</b> Which outcome arrives how is part of the contract; a
/// consumer maps channels and codes, never exception messages.</para>
///
/// <para><b>Result with <c>Errors</c></b> (and a null snapshot): the owner's answer about
/// THIS selection. Codes at this base:</para>
/// <list type="bullet">
/// <item><c>productId</c>: <c>invalid_reference</c> (empty id, missing or mismatched
/// Product), <c>lifecycle_conflict</c> (any non-Active Product, including a Draft that was
/// never selectable), <c>not_sellable</c>.</item>
/// <item><c>expectedProductVersion</c>: <c>version_conflict</c> (the stored version moved
/// on), <c>invalid_version</c>.</item>
/// <item><c>references.units.stock</c> / <c>references.units.sales</c>:
/// <c>invalid_reference</c> — the binding is missing, or the owner's Settings profile is
/// inactive, not effective on <c>EffectiveOn</c>, or (stock only) not kilogram.</item>
/// <item><c>orderUnitId</c>: <c>invalid_reference</c> (empty, or an offered unit whose profile is not usable),
/// <c>unsupported_order_unit</c>. AG-020 (KIM-D66): the card's sales unit is the default, not the only one: a stocked product is
/// also sold in its kilogram stock unit, and in the standard piece unit while its approved dimensions and kg/m table give the
/// theoretical kg of a piece. Without that figure the piece unit is unsupported; a service card has only its sales unit.</item>
/// <item>Field errors returned by the accepted family-required policy. The first one, GDC
/// band/coil (<c>ProductFamilyRequirementPolicyV2</c>), answers on
/// <c>references.attributes.{fieldId}</c> with <c>required</c>, <c>family_invalid_value</c>,
/// <c>family_precision_exceeded</c> or <c>family_not_controlled</c>, and on
/// <c>references.units.stock</c> / <c>references.units.sales</c> with <c>required</c> (a missing
/// binding) or, on sales, <c>family_unit_path_mismatch</c>
/// (<c>ProductFamilyPolicyCodesV1</c>). A card with no family is <c>familyId</c> <c>required</c>; a card of a
/// family no accepted rule set covers (outside the release, or a rule set the sales path does not accept) is
/// <c>familyId</c> <c>family_rule_set_unavailable</c>.</item>
/// </list>
/// <para>Several errors may arrive together; their order carries no precedence. Conflicts
/// are field errors: <c>version_conflict</c> and <c>lifecycle_conflict</c> are never thrown.</para>
///
/// <para><b>Exceptions</b>, which are not answers about the selection:</para>
/// <list type="bullet">
/// <item><c>ProductOperationException</c> 403 <c>product_access_denied</c>: no server scope,
/// the caller lacks the narrow operational product-selection permission for the
/// server-resolved company, or the company or actor changed during any read; it replaces
/// whatever that read produced. One code for all of them: which it was is not disclosed. A
/// permission revoked while the request is in flight is seen at the next fence: an
/// implementation measures it afresh there (the central revalidation port) rather than
/// relying on the request's cached view.</item>
/// <item><c>ProductOperationException</c> 503 <c>product_family_policy_unavailable</c> /
/// <c>product_family_policy_invalid</c>: no family policy or released definition is available at all,
/// or the policy or its data is malformed. A card whose own family is missing or uncovered is a field error
/// (above), not this exception.</item>
/// <item><c>SettingsPrerequisiteException</c>: the Settings provider's own codes pass through
/// (<c>settings_access_denied</c>, <c>settings_provider_unavailable</c>, …);
/// <c>settings_profile_invalid</c> only for malformed, foreign or self-contradictory profile
/// data.</item>
/// <item><c>InvalidOperationException</c>: a stored Product record that cannot be restored.</item>
/// <item><c>OperationCanceledException</c> on cancellation.</item>
/// </list>
/// <para><c>ProductVersionConflictException</c> (Product.Domain) is never thrown on this read
/// path: no Domain command runs, and a stale version is the <c>version_conflict</c> error.</para>
/// </summary>
public interface IProductSalesEligibilityV1
{
    Task<ProductSalesEligibilityV1> EvaluateAsync(ProductSalesSelectionV1 selection,
        CancellationToken cancellationToken);
}

public sealed record ProductSalesSelectionV1(Guid ProductId, string ExpectedProductVersion, Guid OrderUnitId,
    DateOnly EffectiveOn);

/// <summary>
/// Only the owner can produce a usable snapshot after current reference/profile
/// validation. Quantity and conversions remain the measurement provider's concern.
/// CompanyId is not Product ownership; request authority belongs to the server scope.
/// </summary>
public sealed record ProductSalesEligibilityV1(ProductSalesSnapshotV1? Snapshot,
    IReadOnlyList<ProductFieldError> Errors);

/// <summary><see cref="StockUnit"/> is null exactly for a service (HZM) card, which has no stock unit (SINAN-CEVAP
/// 2026-12-09 on Issue #1189, comment 7560369948; KIM-D108): a consumer records no stock effect for such a line and
/// never treats the missing binding as kilogram. Every other card carries its kilogram stock unit as before.</summary>
public sealed record ProductSalesSnapshotV1(Guid ProductId, string ProductVersion, string Code,
    string Name, ProductSalesUnitProfileV1? StockUnit, ProductSalesUnitProfileV1 SalesUnit,
    ProductSalesUnitProfileV1 OrderUnit, DateOnly EffectiveOn);

/// <summary>Reference to the Settings-owned profile; not a copied unit catalogue.</summary>
public sealed record ProductSalesUnitProfileV1(Guid CompanyId, Guid UnitId, Guid ProfileId, string Version);
