namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>One append-only review and its original command receipt. No separate attempt queue or financial effect.
/// EF model/migration must map company+review identity, company+key and whole invoice-line/source unique binding,
/// real company invoice/revision and unordered physical-receipt composite foreign keys, plus append-only guard.</summary>
internal sealed class PurchaseUnorderedCommercialReviewRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ReviewId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid InvoiceLineId { get; set; }
    public long InvoiceVersion { get; set; }
    public Guid AcceptanceId { get; set; }
    public Guid AcceptanceLineId { get; set; }
    public long AcceptanceVersion { get; set; }
    public string KeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public string RecordJson { get; set; } = string.Empty;
    public string RecordHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}
