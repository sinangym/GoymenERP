namespace GoymenERP.Modules.Product.Application.Contracts;

/// <summary>
/// Z-01 bulk mapping + capacity report (V6 2.3; 26 Dec decision): one list of every card that can be produced in house
/// (ProductionOutput role true; draft and active, never inactive), its suitable work centers, its default purchase purpose
/// and what is still unmapped. The list only reads: a bulk change is one ordinary proposal (op 8) per card and one ordinary
/// decision (op 9) per proposal, exactly the card panel's path. Accounts (Accounting) and quantities (Inventory/H reading)
/// are other modules' reads; this list never says "zero" for them.
/// </summary>
public static class ProductPurposeMappingContractsV1
{
    public const string SourceVersion = "product.purpose-mapping.v1";
    public const int DefaultPageSize = 50;
    public const int MaximumPageSize = 100;
}

public static class ProductPurposeMappingFieldsV1
{
    public const string DefaultPurchasePurpose = "defaultPurchasePurpose";
    public const string WorkCenters = "workCenters";
}

public static class ProductPurposeMappingRulesV1
{
    /// <summary>What a producible card still lacks, in a stable order; empty means mapped (accounts are read elsewhere).</summary>
    public static IReadOnlyList<string> Missing(ProductDefaultPurchasePurposeV1? defaultPurchasePurpose, int workCenterCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(workCenterCount);
        var missing = new List<string>(2);
        if (defaultPurchasePurpose is null) missing.Add(ProductPurposeMappingFieldsV1.DefaultPurchasePurpose);
        if (workCenterCount == 0) missing.Add(ProductPurposeMappingFieldsV1.WorkCenters);
        return missing;
    }
}

/// <summary>
/// D P2 (26 Dec): the row carries the pending proposal's FULL content (roles, resale flag, purpose, work centers, reason,
/// proposer), exactly the card panel's view, so a bulk approver sees what is approved. A proposal is immutable: a changed
/// one is a new proposal id, and an approval of a stale proposal (card or profile moved since) is refused 409.
/// </summary>
public sealed record ProductPurposeMappingRowV1(Guid ProductId, string Code, string Name, string ProductVersion, bool IsDraft,
    ProductPurposeRolesV1 Roles, string ProfileVersion, bool? BoughtForResale, bool? CustomerGoodsProcessing,
    ProductDefaultPurchasePurposeV1? DefaultPurchasePurpose, IReadOnlyList<ProductPurposeWorkCenterV1> WorkCenters,
    IReadOnlyList<ProductPurchaseClassV1> AllowedClasses, ProductPurposeProposalViewV1? Pending, IReadOnlyList<string> Missing);

/// <summary>Ordered by card code (ordinal); <c>NextAfter</c> is the last code of the page when more rows exist.</summary>
public sealed record ProductPurposeMappingPageV1(Guid CompanyId, IReadOnlyList<ProductPurposeMappingRowV1> Items, string? NextAfter,
    string SourceVersion);

public interface IProductPurposeMappingReadServiceV1
{
    Task<ProductPurposeMappingPageV1> ListProducibleAsync(string? after, int limit, CancellationToken cancellationToken = default);
}
