namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

internal enum AccountingProductionCostFactKind
{
    Material = 1,
    Output = 2,
}

/// <summary>One production cost event of Inventory as it came. A row never changes; a later revision is a new row.</summary>
internal sealed class AccountingProductionCostFactRow : IAccountingTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public AccountingProductionCostFactKind Kind { get; set; }
    public Guid OrderId { get; set; }

    /// <summary>The stock movement, or the close generation.</summary>
    public Guid SubjectId { get; set; }
    public long Revision { get; set; }
    public required string SourceHash { get; set; }
    public required string SourceJson { get; set; }
    public DateTimeOffset SourceOccurredAtUtc { get; set; }
    public required string SourceCorrelationId { get; set; }
    public DateTimeOffset ReceivedAtUtc { get; set; }
}
