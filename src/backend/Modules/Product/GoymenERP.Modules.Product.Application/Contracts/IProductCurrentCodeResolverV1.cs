namespace GoymenERP.Modules.Product.Application.Contracts;

/// <summary>
/// B5 (KIM-D90, YOL-D54): resolves the ERP product codes an opening-count file carries to the Product cards whose CURRENT
/// code they are (one Mikro stock code may stand for several ERP cards, so the count names the card by its ERP code; the
/// Mikro code stays a comparison value). Authority is the operational selection read's (the narrow
/// <see cref="ProductPermissionManifestV1.OperationalSelectionRead"/> for the resolved company, re-measured after the read);
/// the consuming module still requires its own permission. A code no card currently carries is absent from the answer; the
/// answer never decides stock eligibility, which stays with <see cref="IProductStockEligibilityV1"/> for the returned version.
/// </summary>
public interface IProductCurrentCodeResolverV1
{
    Task<IReadOnlyList<ProductCurrentCodeV1>> ResolveAsync(IReadOnlyCollection<string> productCodes,
        CancellationToken cancellationToken = default);
}

/// <summary>The card a current code names: its id, current version (as the stock port expects it) and lifecycle.</summary>
public sealed record ProductCurrentCodeV1(string ProductCode, Guid ProductId, string ProductVersion, int Lifecycle);
