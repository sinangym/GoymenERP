namespace GoymenERP.Modules.Product.Application.Contracts;

/// <summary>
/// Current purchase eligibility under the server company and fresh operational-selection.read.
/// Active + Purchasable, exact version, the stored purchase unit, accepted family policy and
/// Settings effective profile are all required. This is neither master authorization nor a conversion.
/// A service (HZM) card (B2c-2) asks no family policy: its purchase unit must be one of ton, sefer, saat or adet
/// (references.units.purchase invalid_reference otherwise) and its snapshot says IsService; a stored stock unit or family on
/// it is refused (references.units.stock / familyId invalid_reference). The unordered acceptance surface refuses it
/// (productId service_not_receivable): a service is never physically received.
/// Errors are selection refusals: productId invalid_reference/lifecycle_conflict/not_purchasable;
/// expectedProductVersion invalid_version/version_conflict; unitId invalid_reference/unsupported_purchase_unit;
/// references.units.purchase invalid_reference; accepted family policy errors pass through unchanged (including
/// familyId required for a card with no family and familyId family_rule_set_unavailable for a family no accepted
/// rule set covers).
/// No snapshot accompanies errors. Exceptions are not selection answers: ProductOperationException
/// 403 product_access_denied (including revoked/changed scope), 503 family definition/runtime unavailable or malformed;
/// SettingsPrerequisiteException retains the owner's code (including unavailable/invalid profiles).
/// Corrupt stored data is InvalidOperationException; cancellation propagates. Consumers must map
/// these channels, never messages, and re-evaluate at command time after replay lookup.
/// </summary>
public interface IProductPurchaseEligibilityV1
{
    Task<ProductPurchaseEligibilityV1> EvaluateAsync(ProductPurchaseSelectionV1 selection,
        CancellationToken cancellationToken);
}

public sealed record ProductPurchaseSelectionV1(Guid ProductId, string ExpectedProductVersion, Guid UnitId,
    DateOnly EffectiveOn);
public sealed record ProductPurchaseEligibilityV1(ProductPurchaseSnapshotV1? Snapshot,
    IReadOnlyList<ProductFieldError> Errors);
/// <summary>
/// <see cref="IsService"/> (B2c-2; SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4 "Mal kabul atlansın"): the
/// card is a service (HZM) card — no stock unit and no family; its purchase unit is one of ton, sefer, saat or adet. A purchase of
/// it has no goods receipt and no stock entry. False for every stockable card (the default keeps older callers unchanged).
/// </summary>
public sealed record ProductPurchaseSnapshotV1(Guid ProductId, string ProductVersion, string Code, string Name,
    ProductPurchaseUnitProfileV1 PurchaseUnit, DateOnly EffectiveOn, bool IsService = false);
/// <summary>Company is profile/authority scope, not ownership of the global Product master.</summary>
public sealed record ProductPurchaseUnitProfileV1(Guid CompanyId, Guid UnitId, string Code, Guid ProfileId,
    string ProfileVersion);
