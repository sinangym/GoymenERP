namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>AG-080: one supplier return invoice. The snapshot is the document; the other columns are what the database enforces or finds by.</summary>
internal sealed class PurchaseSupplierReturnInvoiceRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ReturnInvoiceId { get; set; }
    public Guid OriginalInvoiceId { get; set; }
    public Guid SupplierPartyId { get; set; }
    public Guid CurrencyId { get; set; }
    public int Status { get; set; }
    public long Version { get; set; }
    public decimal? PayableAmount { get; set; }
    public string? OfficialDocumentNo { get; set; }
    public Guid? Ettn { get; set; }
    public string PreparedBy { get; set; } = string.Empty;
    public string? ApprovedBy { get; set; }
    public string SnapshotJson { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>The physical return share a document bills. Released only by cancelling the document; never deleted.</summary>
internal sealed class PurchaseSupplierReturnInvoiceShareRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ReturnInvoiceId { get; set; }
    public Guid SupplierReturnId { get; set; }
    public Guid SupplierReturnLineId { get; set; }
    public Guid OriginalInvoiceId { get; set; }
    public Guid OriginalInvoiceLineId { get; set; }
    public Guid GoodsAcceptanceId { get; set; }
    public decimal Quantity { get; set; }
    public decimal QuantityKg { get; set; }
    public bool Released { get; set; }
}

internal sealed class PurchaseSupplierReturnInvoiceAttemptRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public string? SnapshotJson { get; set; }
    public string? RefusalJson { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
}
