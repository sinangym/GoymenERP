namespace GoymenERP.Modules.Product.Application.Contracts;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-b (YOL-D54): resolves the old product codes an opening-data template carries to the Product
/// cards that registered them (the product import keeps each old code as a non-current code registration). Authority is
/// the operational selection read's (the narrow <see cref="ProductPermissionManifestV1.OperationalSelectionRead"/> for
/// the resolved company, re-measured after the read); the consuming module still requires its own permission. A code no
/// card registered is absent from the answer; the answer never decides stock eligibility, which stays with
/// <see cref="IProductStockEligibilityV1"/> for the returned version.
/// </summary>
public interface IProductLegacyCodeResolverV1
{
    Task<IReadOnlyList<ProductLegacyCodeV1>> ResolveAsync(IReadOnlyCollection<string> legacyCodes,
        CancellationToken cancellationToken = default);
}

/// <summary>The card an old code names: its id, current code, current version (as the stock port expects it) and lifecycle.</summary>
public sealed record ProductLegacyCodeV1(string LegacyCode, Guid ProductId, string ProductCode, string ProductVersion,
    int Lifecycle);
