namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// Soru 11 (SAT-D43): a line without a
/// unit price is never sent for approval. The submit command enforces it (proje kuralı option (b)); the rule is ON in every service
/// instance and nothing in production can turn it off — there is no setting, no option and no public member for it. The only way off
/// is <see cref="WithPricelessSubmissionForSyntheticTestFixtures"/>, which is <c>internal</c>: only the test assemblies named in
/// <c>InternalsVisibleTo</c> can call it, for their pre-Soru-11 synthetic fixtures whose orders carry no price. Moving the rule into the
/// domain is on the post-go-live list.
/// </summary>
public sealed partial class SalesDraftService
{
    private bool pricelessSubmissionAllowedForTestFixtures;

    /// <summary>True when this instance enforces Soru 11 (always, outside the test fixtures).</summary>
    public bool RequiresLinePricesOnSubmission => !pricelessSubmissionAllowedForTestFixtures;

    /// <summary>TEST FIXTURES ONLY (internal; see the type remarks): lets a synthetic fixture send a priceless order for approval.</summary>
    internal SalesDraftService WithPricelessSubmissionForSyntheticTestFixtures()
    {
        pricelessSubmissionAllowedForTestFixtures = true;
        return this;
    }
}
