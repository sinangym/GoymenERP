namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// UX: the price-free identity (code, name, current version) of a product Purchasing already names, read
/// from the Product owner under the producing Purchasing read (host adapter over Product's IProductPurchasingDocumentDisplayV1). It
/// lists nothing, grants no Product read and selects no eligibility. Not registered = no names (the read stays as before).
/// </summary>
public interface IPurchasingProductDisplayPortV1
{
    Task<PurchasingProductDisplayV1> ReadAsync(Guid companyId, Guid productId, CancellationToken cancellationToken = default);
}

public enum PurchasingProductDisplayOutcomeV1 { Available = 1, NotFound = 2, Unavailable = 3, Forbidden = 4 }

public sealed record PurchasingProductDisplayV1(PurchasingProductDisplayOutcomeV1 Outcome, Guid ProductId, string? ProductVersion,
    string? Code, string? Name);

/// <summary>Why a sourcing line carries no purchasable product version (or no code/name); null when it is purchasable today.</summary>
public static class PurchaseRequestSourcingProductReasonsV1
{
    /// <summary>The product's code and name could not be read (no owner composed, owner failing).</summary>
    public const string DisplayUnavailable = "product_display_unavailable";

    /// <summary>The Product owner refused the caller for this product's display.</summary>
    public const string DisplayForbidden = "product_display_forbidden";

    /// <summary>The product is no longer known to its owner.</summary>
    public const string NotFound = "product_not_found";

    /// <summary>The purchase eligibility owner is not composed or cannot answer: nothing is assumed purchasable.</summary>
    public const string EligibilityUnavailable = "product_eligibility_unavailable";

    /// <summary>The caller lacks the Product owner's narrow selection permission: eligibility is not shown.</summary>
    public const string SelectionDenied = "product_selection_denied";
}
