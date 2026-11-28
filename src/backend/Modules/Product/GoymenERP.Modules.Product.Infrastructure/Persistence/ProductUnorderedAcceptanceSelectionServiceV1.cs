using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>Same native purchase algorithms and output allowlist; only the explicitly approved consumer authority differs.
/// The purpose is chosen inside Product composition, never from a client argument or a supplied permission string.</summary>
public sealed class ProductUnorderedAcceptanceSelectionServiceV1 : IProductUnorderedAcceptanceSelectionV1
{
    private readonly ProductPurchaseEligibilityService eligibility;
    private readonly ProductPurchaseCandidateService candidates;
    public ProductUnorderedAcceptanceSelectionServiceV1(ICompanyContext company, ICurrentUser user,
        IErpAuthorityRevalidationService authority, IProductPurchaseRecordReader records, IProductPurchaseCandidateReader window,
        IProductPurchaseFamilyRequirementPolicyV1 familyPolicy, ProductUnitProfileAdapter units)
    {
        eligibility = new(company, user, authority, records, familyPolicy, units, ProductPurchaseReadPurpose.UnorderedAcceptance);
        candidates = new(company, user, authority, window, eligibility, ProductPurchaseReadPurpose.UnorderedAcceptance);
    }
    public Task<ProductPurchaseCandidatesV1> SearchAsync(ProductPurchaseCandidateQueryV1 query, CancellationToken token) => candidates.SearchAsync(query, token);
    public Task<ProductPurchaseEligibilityV1> EvaluateAsync(ProductPurchaseSelectionV1 selection, CancellationToken token) => eligibility.EvaluateAsync(selection, token);
}
