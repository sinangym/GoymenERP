using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

public sealed class ProductPurchaseEligibilityService(ICompanyContext company, ICurrentUser user,
    IErpAuthorityRevalidationService authority, IProductPurchaseRecordReader records,
    IProductPurchaseFamilyRequirementPolicyV1 familyPolicy, ProductUnitProfileAdapter units) : IProductPurchaseEligibilityV1
{
    private readonly ProductPurchaseReadFence fence = new(company, user, authority);
    private readonly ProductStockEligibilityService? unorderedBaseUnits;
    private readonly IProductFamilyDefinitionSourceV2? unorderedDefinitions;

    internal ProductPurchaseEligibilityService(ICompanyContext company, ICurrentUser user,
        IErpAuthorityRevalidationService authority, IProductPurchaseRecordReader records,
        IProductPurchaseFamilyRequirementPolicyV1 familyPolicy, ProductUnitProfileAdapter units,
        ProductPurchaseReadPurpose purpose, ProductStockEligibilityService? baseUnits = null,
        IProductFamilyDefinitionSourceV2? definitions = null) : this(company, user, authority, records, familyPolicy, units)
    {
        fence = new(company, user, authority, purpose);
        if (purpose == ProductPurchaseReadPurpose.UnorderedAcceptance)
        { unorderedBaseUnits = baseUnits; unorderedDefinitions = definitions; }
    }

    public async Task<ProductPurchaseEligibilityV1> EvaluateAsync(ProductPurchaseSelectionV1 selection,
        CancellationToken cancellationToken)
    {
        var scope = await fence.RequireScopeAsync(null, cancellationToken);
        ArgumentNullException.ThrowIfNull(selection);
        if (selection.ProductId == Guid.Empty) return new(null, [new("productId", "invalid_reference")]);
        var record = await fence.FencedAsync(() => records.ReadAsync(scope, selection.ProductId, cancellationToken),
            scope, cancellationToken);
        if (record is null) return new(null, [new("productId", "invalid_reference")]);
        ProductCardView card;
        try { card = new(ProductDraftView.FromProduct(record.RestoreProduct()), record.RestoreReferences()); }
        catch (Exception error) when (error is ArgumentException or System.Text.Json.JsonException)
        { throw new InvalidOperationException("The stored Product record could not be restored.", error); }
        var errors = ProductPurchasePreconditions.Check(card, selection);
        if (errors.Count > 0) return new(null, errors);
        var purchaseUnit = card.References.Units!.Purchase!.Value;
        if (selection.UnitId != purchaseUnit) return new(null, [new("unitId", "unsupported_purchase_unit")]);
        // B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 items 1-4; KIM-D67, KIM-D108, KIM-D125): a service
        // (HZM) card is purchasable by its code group, so the family policy is not asked; its purchase unit must be one of the
        // service trade units. It is never physically received, so the unordered acceptance surface refuses it.
        var service = ProductServiceCodeGroupV1.IsService(card.Product.GroupId);
        if (service && fence.Purpose == ProductPurchaseReadPurpose.UnorderedAcceptance)
            return new(null, [new("productId", ServiceNotReceivableCode)]);
        if (service && !ProductServiceTradeUnitsV1.UnitIds.Contains(purchaseUnit))
            return new(null, [new("references.units.purchase", "invalid_reference")]);
        if (service) return await SnapshotAsync(scope, card, selection, purchaseUnit, isService: true, cancellationToken);
        var family = await fence.FencedAsync(() => ValidateFamilyAsync(card, selection, cancellationToken), scope, cancellationToken);
        if (family is null) throw new ProductOperationException("product_family_policy_invalid", 503);
        if (family.Count > 0) return new(null, family);
        return await SnapshotAsync(scope, card, selection, purchaseUnit, isService: false, cancellationToken);
    }

    /// <summary>B2c-2: the unit profile of an HZM card's purchase unit is refused by this surface (no physical receipt).</summary>
    public const string ServiceNotReceivableCode = "service_not_receivable";

    private async Task<ProductPurchaseEligibilityV1> SnapshotAsync(ProductPurchaseReadScope scope, ProductCardView card,
        ProductPurchaseSelectionV1 selection, Guid purchaseUnit, bool isService, CancellationToken cancellationToken)
    {
        var unit = await fence.FencedAsync(() => units.ReadAsync(purchaseUnit, selection.EffectiveOn,
            requiresKilogram: false, cancellationToken), scope, cancellationToken);
        if (!unit.IsUsable) return new(null, [new("references.units.purchase", "invalid_reference")]);
        var profile = unit.Profile;
        return new(new(card.Product.Id, card.Product.Version, card.Product.Code, card.Product.Name,
            new(profile.CompanyId, profile.UnitId, profile.UnitCode, profile.Profile.ProfileId,
                profile.Profile.Version.ToString(CultureInfo.InvariantCulture)), selection.EffectiveOn, isService), []);
    }

    private async Task<IReadOnlyList<ProductFieldError>> ValidateFamilyAsync(ProductCardView card,
        ProductPurchaseSelectionV1 selection, CancellationToken token)
    {
        // Only the NOPO composition can use the existing non-steel owner. Ordered steel selection stays unchanged.
        if (unorderedBaseUnits is not null && unorderedDefinitions is not null)
        {
            var definition = await unorderedDefinitions.GetAsync(token);
            ProductFamilyDefinitionRulesV2.RequireWellFormed(definition);
            if (definition.Families.SingleOrDefault(x => x.Id == card.Product.FamilyId)?.RuleSet
                == ProductFamilyRuleSetsV2.StockableNonSteel)
            {
                var answer = await unorderedBaseUnits.EvaluateBaseUnitAsync(
                    new(selection.ProductId, selection.ExpectedProductVersion, selection.EffectiveOn), token);
                if (answer.Snapshot is null)
                {
                    if (answer.Errors.Count == 0)
                        throw new ProductOperationException(ProductFamilyDefinitionRulesV2.InvalidDefinitionCode, 503);
                    return answer.Errors;
                }
                var proof = answer.Snapshot;
                if (answer.Errors.Count != 0 || proof.ProductId != card.Product.Id || proof.ProductVersion != card.Product.Version
                    || proof.FamilyId != card.Product.FamilyId || proof.EffectiveOn != selection.EffectiveOn)
                    throw new ProductOperationException(ProductFamilyDefinitionRulesV2.InvalidDefinitionCode, 503);
                // No implicit stock/purchase conversion. CanPurchase, lifecycle and version were checked above.
                return proof.UnitId == selection.UnitId ? [] : [new("unitId", "unsupported_purchase_unit")];
            }
        }
        return await familyPolicy.ValidateAsync(card, token);
    }
}
