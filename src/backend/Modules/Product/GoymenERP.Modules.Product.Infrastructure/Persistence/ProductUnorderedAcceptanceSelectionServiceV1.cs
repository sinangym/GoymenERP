using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>Same native purchase algorithms and output allowlist; only the explicitly approved consumer authority differs.
/// The purpose is chosen inside Product composition, never from a client argument or a supplied permission string.</summary>
public sealed class ProductUnorderedAcceptanceSelectionServiceV1 : IProductUnorderedAcceptanceSelectionV1
{
    private readonly ProductPurchaseEligibilityService eligibility;
    private readonly ProductPurchaseCandidateService candidates;
    private readonly ProductStockEligibilityService? baseEligibility;
    public ProductUnorderedAcceptanceSelectionServiceV1(ICompanyContext company, ICurrentUser user,
        IErpAuthorityRevalidationService authority, IProductPurchaseRecordReader records, IProductPurchaseCandidateReader window,
        IProductPurchaseFamilyRequirementPolicyV1 familyPolicy, ProductUnitProfileAdapter units,
        IProductSalesRecordReader? stockRecords = null, IProductFamilyRequirementPolicyV1? stockPolicy = null,
        IProductFamilyDefinitionSourceV2? stockDefinitions = null)
    {
        if (stockRecords is not null && stockPolicy is not null && stockDefinitions is not null)
            baseEligibility = new(company, user, authority, stockRecords, stockPolicy, units, stockDefinitions, ProductPurchaseReadPurpose.UnorderedAcceptance);
        eligibility = new(company, user, authority, records, familyPolicy, units, ProductPurchaseReadPurpose.UnorderedAcceptance,
            baseEligibility, stockDefinitions);
        candidates = new(company, user, authority, window, eligibility, ProductPurchaseReadPurpose.UnorderedAcceptance);
    }
    public Task<ProductStockEligibilityV2> EvaluateBaseUnitAsync(ProductStockSelectionV1 selection, CancellationToken token) =>
        baseEligibility?.EvaluateBaseUnitAsync(selection, token)
            ?? throw new ProductOperationException("product_family_policy_unavailable", 503);
    public Task<ProductPurchaseCandidatesV1> SearchAsync(ProductPurchaseCandidateQueryV1 query, CancellationToken token) => candidates.SearchAsync(query, token);
    public Task<ProductPurchaseEligibilityV1> EvaluateAsync(ProductPurchaseSelectionV1 selection, CancellationToken token) => eligibility.EvaluateAsync(selection, token);
}
