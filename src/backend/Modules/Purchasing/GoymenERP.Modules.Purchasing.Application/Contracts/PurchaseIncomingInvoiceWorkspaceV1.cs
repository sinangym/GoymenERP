namespace GoymenERP.Modules.Purchasing.Application.Contracts;

public sealed record PurchaseIncomingInvoicePageV1(int PageIndex, bool HasNext, IReadOnlyList<PurchaseIncomingInvoiceViewV1> Items);
public sealed record PurchaseInvoiceReceiptCandidateV1(Guid PurchaseOrderId, string? PurchaseOrderNumber, Guid PurchaseOrderLineId,
    int OrderLineNo, Guid AcceptanceId, DateTimeOffset AcceptedAtUtc, Guid ProductId, Guid UnitId, string AvailableQuantity,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Guid? ServiceTypeId = null,
    // Why this receipt cannot be chosen although goods of it have no invoice; the quantity is then the most that may be missing one.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? BlockedCode = null);
public sealed record PurchaseInvoiceReceiptCandidatePageV1(Guid InvoiceId, Guid InvoiceLineId, string InvoiceVersion,
    int PageIndex, bool HasNext, IReadOnlyList<PurchaseInvoiceReceiptCandidateV1> Items);
public sealed record PurchaseInvoiceAdditionalCostCandidateV1(Guid CostId, Guid PurchaseOrderId, string? PurchaseOrderNumber,
    string Description, Guid? ExpenseTypeId, string? ExpenseTypeName, DateOnly BusinessDate, string NetAmount, string AvailableNetAmount, string VatPercent);
public sealed record PurchaseInvoiceAdditionalCostCandidatePageV1(Guid InvoiceId, Guid InvoiceLineId, string InvoiceVersion,
    Guid CurrencyId, int PageIndex, bool HasNext, IReadOnlyList<PurchaseInvoiceAdditionalCostCandidateV1> Items);

/// <summary>
/// ALS-D157: a recorded return this invoice may be closed with. <see cref="OpenQuantity"/>: what of it no invoice has used yet, in the
/// invoice line's unit. <see cref="BlockedCode"/>: why it cannot be chosen; the quantity is then what went back.
/// </summary>
public sealed record PurchaseInvoiceClosureOptionV1(Guid PurchaseOrderId, string? PurchaseOrderNumber, int OrderLineNo, Guid GoodsAcceptanceId,
    DateTimeOffset AcceptedAtUtc, Guid SupplierReturnId, DateTimeOffset ReturnedAtUtc, Guid ProductId, Guid UnitId, string OpenQuantity,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? BlockedCode = null);
public sealed record PurchaseInvoiceClosureOptionPageV1(Guid InvoiceId, string InvoiceVersion, int PageIndex, bool HasNext,
    IReadOnlyList<PurchaseInvoiceClosureOptionV1> Items);

/// <summary>API-50/51: company-scoped navigation and advisory receipt choices. Match commands re-read under owner locks.</summary>
public interface IPurchaseIncomingInvoiceWorkspaceV1
{
    Task<PurchaseIncomingInvoicePageV1> ListAsync(string? officialNumber, int pageIndex, CancellationToken cancellationToken = default);

    /// <summary>YOL-D259: the finalised invoices Finance has not taken yet; each is offered again by its own retry command.</summary>
    Task<PurchaseIncomingInvoicePageV1> ListFinancePendingAsync(int pageIndex, CancellationToken cancellationToken = default)
        => throw new PurchasingServiceException(503, "service_unavailable");

    Task<PurchaseInvoiceReceiptCandidatePageV1> CandidatesAsync(Guid invoiceId, Guid invoiceLineId, int pageIndex,
        CancellationToken cancellationToken = default);
    Task<PurchaseInvoiceAdditionalCostCandidatePageV1> AdditionalCostCandidatesAsync(Guid invoiceId, Guid invoiceLineId, int pageIndex,
        CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "service_unavailable");
    Task<PurchaseInvoiceClosureOptionPageV1> ClosureOptionsAsync(Guid invoiceId, int pageIndex, CancellationToken cancellationToken = default) =>
        throw new PurchasingServiceException(503, "service_unavailable");
}
