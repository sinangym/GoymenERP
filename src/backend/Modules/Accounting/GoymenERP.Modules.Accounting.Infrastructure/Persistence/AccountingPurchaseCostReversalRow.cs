namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>What the cancellation of one purchase invoice did to the cost of goods already sold, as Inventory sent it. A row never changes.</summary>
internal sealed class AccountingPurchaseCostReversalRow : IAccountingTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid CancellationId { get; set; }

    /// <summary>Inventory's event of the invoice's own cost difference, which must not be posted any more.</summary>
    public Guid? ReversedDifferenceEventId { get; set; }
    public required string SourceHash { get; set; }
    public required string SourceJson { get; set; }
    public DateTimeOffset SourceOccurredAtUtc { get; set; }
    public required string SourceCorrelationId { get; set; }
    public DateTimeOffset ReceivedAtUtc { get; set; }
}
