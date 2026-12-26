namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>One change of the purpose class of goods, as Inventory sent it. A row never changes; an undo is a change of its own.</summary>
internal sealed class AccountingStockClassTransferRow : IAccountingTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid ChangeId { get; set; }
    public required string SourceHash { get; set; }
    public required string SourceJson { get; set; }
    public DateTimeOffset SourceOccurredAtUtc { get; set; }
    public required string SourceCorrelationId { get; set; }
    public DateTimeOffset ReceivedAtUtc { get; set; }
}
