namespace GoymenERP.Modules.Product.Application.Contracts;

/// <summary>
/// Z-01 (KIM-D152/D153, V6) with the 26 Dec decision (a)+(b): the single source of truth for "can be bought / sold /
/// used as production input / produced in house" is the card's existing four product roles. The purpose profile keeps
/// only what the roles do not say: the customer-goods flag, the default purchase purpose and the suitable work centers.
/// On an active card the roles change only through this proposal/decision path (two people, written as Manual); a draft
/// card's roles change through its draft edit and pass with the card's own approval. The card never chooses an account.
/// Correction (26 Dec): "bought and sold as is" (hazır alınıp satılabilir) is its OWN profile flag, never derived from
/// Purchasable ∧ Sellable (an input that is bought and an own product that is sold carry both, yet are not trade goods);
/// it may be set only when the card is Purchasable and Sellable.
/// </summary>
public sealed record ProductPurposeRolesV1(bool? Purchasable, bool? Sellable, bool? ProductionInput, bool? ProductionOutput);

/// <summary>Default purchase purpose shown on a purchase line. <see cref="DecideOnOrder"/> never defaults silently.</summary>
public enum ProductDefaultPurchasePurposeV1 { Production = 1, Trade = 2, DecideOnOrder = 3 }

public static class ProductPurposeProfileContractsV1
{
    public const string SourceVersion = "product.purpose-profile.v2";
    public const string ProposeCommandName = "product.card.purpose-profile.propose.v1";
    public const string DecideCommandName = "product.card.purpose-profile.decide.v1";
    public const string ProposedEventType = "product.card.purpose-profile.proposed.v1";
    public const string ApprovedEventType = "product.card.purpose-profile.approved.v1";
    public const string RejectedEventType = "product.card.purpose-profile.rejected.v1";
    public const int MaximumReasonLength = 1000;
}

public static class ProductPurposeProfileCodesV1
{
    public const string InvalidRequest = "product_purpose_profile_request_invalid";
    public const string AttributeRequired = "product_purpose_profile_attribute_required";
    public const string PurchasePurposeMismatch = "product_purpose_profile_purchase_purpose_mismatch";
    public const string WorkCenterRequiresManufacturing = "product_purpose_profile_work_center_requires_manufacturing";
    public const string ResaleRequiresPurchasableAndSellable = "product_purpose_profile_resale_requires_purchasable_and_sellable";
    /// <summary>Until a work-center picker exists, only the stored list may be carried (exactly); anything else is refused.</summary>
    public const string WorkCentersNotSupported = "product_purpose_profile_work_centers_not_supported";
    public const string DerivedRole = "product_purpose_profile_role_derived";
    public const string CardIsDraft = "product_purpose_profile_card_is_draft";
    public const string NotFound = "product_purpose_profile_product_not_found";
    public const string VersionConflict = "product_purpose_profile_version_conflict";
    public const string PendingExists = "product_purpose_profile_pending_exists";
    public const string ProposalNotFound = "product_purpose_profile_proposal_not_found";
    public const string AlreadyDecided = "product_purpose_profile_already_decided";
    public const string SelfDecision = "product_purpose_profile_self_decision";
    public const string IdempotencyConflict = "product_purpose_profile_idempotency_conflict";
    public const string Unavailable = "product_purpose_profile_source_unavailable";
}

/// <summary>A company-scoped suitable work center (line/operation). Product is group-shared; work centers are not.</summary>
public sealed record ProductPurposeWorkCenterV1(Guid CompanyId, Guid WorkCenterId);

/// <summary>A proposal names all four roles explicitly (no "not evaluated" in a proposal) and the three profile values.</summary>
public sealed record ProductPurposeProfileV1(ProductPurposeRolesV1 Roles, bool BoughtForResale, bool CustomerGoodsProcessing,
    ProductDefaultPurchasePurposeV1 DefaultPurchasePurpose, IReadOnlyList<ProductPurposeWorkCenterV1> WorkCenters);

/// <summary>Purchase cost classes shared with Purchasing (ALS-D166): Production = 150, Trade = 153. No account numbers here.</summary>
public enum ProductPurchaseClassV1 { Production = 1, Trade = 2 }

public static class ProductPurchaseClassesV1
{
    /// <summary>
    /// THE one derivation (port, screen, validation): ProductionInput → Production; the "bought and sold as is" flag (only
    /// valid with Purchasable ∧ Sellable) → Trade. It only says what MAY be chosen; it never picks a line's purpose by itself.
    /// </summary>
    public static IReadOnlyList<ProductPurchaseClassV1> Allowed(ProductPurposeRolesV1 roles, bool boughtForResale)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var classes = new List<ProductPurchaseClassV1>(2);
        if (roles.ProductionInput == true) classes.Add(ProductPurchaseClassV1.Production);
        if (boughtForResale && roles.Purchasable == true && roles.Sellable == true) classes.Add(ProductPurchaseClassV1.Trade);
        return classes;
    }

    /// <summary>
    /// V5.7 (26 Dec user instruction): the operator does not choose the purpose or the account; the line's class comes from
    /// the card. One allowed class is that class; with both allowed, the card's stored default (Production or Trade) decides.
    /// Null = the card cannot decide (no allowed class, or both allowed with no default / "decide on order"): it is never
    /// guessed and the storekeeper does not choose; the goods are received and the line stays "Muhasebe değerlendirecek"
    /// (ALS-D177, Purchasing's own rule; closes the former OPEN-Z01-DEFAULT-CLASS).
    /// </summary>
    public static ProductPurchaseClassV1? Default(IReadOnlyList<ProductPurchaseClassV1> allowed, ProductDefaultPurchasePurposeV1? purpose)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        if (allowed.Count == 1) return allowed[0];
        if (allowed.Count == 0) return null;
        return purpose switch
        {
            ProductDefaultPurchasePurposeV1.Production => ProductPurchaseClassV1.Production,
            ProductDefaultPurchasePurposeV1.Trade => ProductPurchaseClassV1.Trade,
            _ => null,
        };
    }
}

public sealed record ProductPurposeRefusalV1(int StatusCode, string Code);

public static class ProductPurposeProfileRulesV1
{
    /// <summary>The first refusal of a proposal's own content, or null when it is coherent (stored-state checks are the owner's).</summary>
    public static ProductPurposeRefusalV1? Validate(ProductPurposeProfileV1? profile)
    {
        if (profile?.Roles is not { } roles || profile.WorkCenters is null || !Enum.IsDefined(profile.DefaultPurchasePurpose)
            || roles.Purchasable is null || roles.Sellable is null || roles.ProductionInput is null || roles.ProductionOutput is null
            || profile.WorkCenters.Any(x => x is null || x.CompanyId == Guid.Empty || x.WorkCenterId == Guid.Empty))
            return new(400, ProductPurposeProfileCodesV1.InvalidRequest);
        if (roles is { Purchasable: false, Sellable: false, ProductionInput: false, ProductionOutput: false } && !profile.CustomerGoodsProcessing
            && !profile.BoughtForResale)
            return new(422, ProductPurposeProfileCodesV1.AttributeRequired);
        if (profile.BoughtForResale && (roles.Purchasable != true || roles.Sellable != true))
            return new(422, ProductPurposeProfileCodesV1.ResaleRequiresPurchasableAndSellable);
        var allowed = ProductPurchaseClassesV1.Allowed(roles, profile.BoughtForResale);
        if (profile.DefaultPurchasePurpose == ProductDefaultPurchasePurposeV1.Production && !allowed.Contains(ProductPurchaseClassV1.Production)
            || profile.DefaultPurchasePurpose == ProductDefaultPurchasePurposeV1.Trade && !allowed.Contains(ProductPurchaseClassV1.Trade))
            return new(422, ProductPurposeProfileCodesV1.PurchasePurposeMismatch);
        if (profile.WorkCenters.Count > 0 && roles.ProductionOutput != true && !profile.CustomerGoodsProcessing)
            return new(422, ProductPurposeProfileCodesV1.WorkCenterRequiresManufacturing);
        return null;
    }
}

public enum ProductPurposeProposalStatusV1 { Pending = 1, Approved = 2, Rejected = 3 }
public enum ProductPurposeDecisionKindV1 { Approve = 1, Reject = 2 }

/// <summary>
/// The card's current four roles (null = not evaluated), which of them are family-derived (never changed by hand), the
/// profile values (null/empty = never set; no default), the one derived class list and the one pending proposal.
/// </summary>
public sealed record ProductPurposeProfileViewV1(Guid CompanyId, Guid ProductId, string ProductVersion, bool IsDraft,
    ProductPurposeRolesV1 Roles, IReadOnlyList<string> DerivedRoles, string ProfileVersion, bool? BoughtForResale, bool? CustomerGoodsProcessing,
    ProductDefaultPurchasePurposeV1? DefaultPurchasePurpose, IReadOnlyList<ProductPurposeWorkCenterV1> WorkCenters,
    IReadOnlyList<ProductPurchaseClassV1> AllowedClasses, DateTimeOffset? UpdatedAtUtc, ProductPurposeProposalViewV1? Pending,
    string SourceVersion);

public sealed record ProductPurposeProposalViewV1(Guid ProposalId, ProductPurposeProposalStatusV1 Status,
    string ExpectedProfileVersion, ProductPurposeProfileV1 Profile, Guid ProposedBy, Guid ProposedInCompanyId, string Reason,
    DateTimeOffset ProposedAtUtc, Guid? DecidedBy, string? DecisionReason, DateTimeOffset? DecidedAtUtc);

public sealed record ProposeProductPurposeProfileV1(Guid ProposalId, string ExpectedProductVersion, string ExpectedProfileVersion,
    ProductPurposeRolesV1 Roles, bool BoughtForResale, bool CustomerGoodsProcessing, ProductDefaultPurchasePurposeV1 DefaultPurchasePurpose,
    IReadOnlyList<ProductPurposeWorkCenterV1> WorkCenters, string Reason);

public sealed record DecideProductPurposeProfileV1(ProductPurposeDecisionKindV1 Decision, string Reason);

public sealed record ProductPurposeProfileCommandMetadataV1(Guid CompanyId, string ActorId, string CorrelationId,
    string? CausationId, string IdempotencyKey, string SourceChannel, string? ClientIpAddress = null, string? UserAgent = null);

public sealed record ProductPurposeProfileMutationV1(ProductPurposeProfileViewV1 Profile, bool IsReplay, string OriginalCorrelationId);

public interface IProductPurposeProfileServiceV1
{
    Task<ProductPurposeProfileViewV1> GetAsync(Guid productId, CancellationToken cancellationToken = default);
    Task<ProductPurposeProfileMutationV1> ProposeAsync(Guid productId, ProposeProductPurposeProfileV1 request,
        ProductPurposeProfileCommandMetadataV1 metadata, CancellationToken cancellationToken = default);
    Task<ProductPurposeProfileMutationV1> DecideAsync(Guid productId, Guid proposalId, DecideProductPurposeProfileV1 request,
        ProductPurposeProfileCommandMetadataV1 metadata, CancellationToken cancellationToken = default);
}

/// <summary>Purchasing (ALS-D166) reads the card purpose in bulk. Missing card = not in the answer; null purpose = not set.</summary>
public enum ProductPurchasePurposeReadOutcomeV1 { Found = 1, Unavailable = 2 }
/// <param name="DefaultClass">V5.7: the class the line takes from the card (<see cref="ProductPurchaseClassesV1.Default"/>), ONLY when the card has
/// an approved purpose profile; without one it is null (no silent default), whatever <c>AllowedClasses</c> says.</param>
public sealed record ProductPurchasePurposeItemV1(Guid ProductId, string ProductVersion, ProductDefaultPurchasePurposeV1? Purpose,
    IReadOnlyList<ProductPurchaseClassV1> AllowedClasses, ProductPurchaseClassV1? DefaultClass);
public sealed record ProductPurchasePurposeReadV1(ProductPurchasePurposeReadOutcomeV1 Outcome, IReadOnlyList<ProductPurchasePurposeItemV1> Products);
public interface IProductPurchasePurposeReadPortV1
{
    Task<ProductPurchasePurposeReadV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);
}

public sealed class ProductPurposeProfileException(int statusCode, string code, bool isReplay = false,
    string? originalCorrelationId = null) : Exception(code)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public bool IsReplay { get; } = isReplay;
    public string? OriginalCorrelationId { get; } = originalCorrelationId;
}
