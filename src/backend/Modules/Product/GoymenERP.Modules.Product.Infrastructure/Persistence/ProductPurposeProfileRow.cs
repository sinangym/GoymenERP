namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>Z-01: append-only global card extension. Each change is a new version; the previous value is the previous row.</summary>
public sealed class ProductPurposeProfileRow
{
    public Guid ProductId { get; set; }
    public long Version { get; set; }
    public long RecordedProductVersion { get; set; }
    public Guid ProposalId { get; set; }
    public bool BoughtForResale { get; set; }
    public bool CustomerGoodsProcessing { get; set; }
    public int DefaultPurchasePurpose { get; set; }
    public Guid OriginCompanyId { get; set; }
    public Guid ActorId { get; set; }
    public string AuthorityRevision { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public string CorrelationId { get; set; } = null!;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>Z-01: suitable company work centers frozen with one profile version. No cross-module foreign key.</summary>
public sealed class ProductPurposeWorkCenterRow
{
    public Guid ProductId { get; set; }
    public long Version { get; set; }
    public Guid CompanyId { get; set; }
    public Guid WorkCenterId { get; set; }
}

/// <summary>Z-01: one person's proposal; another person decides it. Approval writes the next profile version.</summary>
public sealed class ProductPurposeProposalRow
{
    public Guid ProposalId { get; set; }
    public Guid ProductId { get; set; }
    public long ExpectedProfileVersion { get; set; }
    /// <summary>The card version the proposal was made against; a decision on a moved card is stale.</summary>
    public long RecordedProductVersion { get; set; }
    public bool Purchasable { get; set; }
    public bool Sellable { get; set; }
    public bool ProductionInput { get; set; }
    public bool ProductionOutput { get; set; }
    public bool BoughtForResale { get; set; }
    public bool CustomerGoodsProcessing { get; set; }
    public int DefaultPurchasePurpose { get; set; }
    public byte Status { get; set; }
    public Guid ProposedInCompanyId { get; set; }
    public Guid ProposedBy { get; set; }
    public string ProposalAuthorityRevision { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public string ProposalCorrelationId { get; set; } = null!;
    public DateTimeOffset ProposedAtUtc { get; set; }
    public Guid? DecidedInCompanyId { get; set; }
    public Guid? DecidedBy { get; set; }
    public string? DecisionAuthorityRevision { get; set; }
    public string? DecisionReason { get; set; }
    public string? DecisionCorrelationId { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
}

public sealed class ProductPurposeProposalWorkCenterRow
{
    public Guid ProposalId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid WorkCenterId { get; set; }
}

public static class ProductPurposeProposalStatus
{
    public const byte Pending = 1;
    public const byte Approved = 2;
    public const byte Rejected = 3;
}
