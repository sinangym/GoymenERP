namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// AG-080 / R6: what Finance must hold back from a purchase invoice because its goods went back and the return invoice is not yet
/// accepted. Purchasing answers from its own records; Finance reads it again at payment approval and at final posting.
/// </summary>
public interface IPurchaseSupplierReturnPendingReadPortV1
{
    /// <summary>One answer per asked invoice, in the asked order. Throws when the records cannot be read: the caller then pays nothing.</summary>
    Task<IReadOnlyList<PurchaseSupplierReturnPendingV1>> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds, CancellationToken cancellationToken = default);
}

public static class PurchaseSupplierReturnPendingStatesV1
{
    /// <summary>No billed goods wait for a return invoice: nothing is held back.</summary>
    public const string None = "None";

    /// <summary><c>PendingPayable</c> is the amount to hold back, the largest candidate while the amount is open; the rest is payable.</summary>
    public const string Amount = "Amount";

    /// <summary>Goods are waiting and a price candidate cannot be read at all, so no amount bounds them.</summary>
    public const string AmountUnavailable = "AmountUnavailable";
}

/// <summary>A null <see cref="PendingPayable"/> is never zero: only <see cref="State"/> None means that nothing waits.</summary>
public sealed record PurchaseSupplierReturnPendingV1(Guid InvoiceId, string State, decimal? PendingPayable, Guid? CurrencyId, long? InvoiceVersion,
    IReadOnlyList<PurchaseSupplierReturnPendingReturnV1> Returns);

/// <summary>
/// One recorded physical return whose billed share waits. <see cref="ReturnInvoiceId"/> is the document that already holds it, if any.
/// <see cref="SharedWithOtherInvoices"/>: the receipt was billed by several invoices and none is chosen yet, so all of them wait.
/// </summary>
public sealed record PurchaseSupplierReturnPendingReturnV1(Guid SupplierReturnId, Guid SupplierReturnLineId, Guid GoodsAcceptanceId,
    decimal QuantityKg, Guid? ReturnInvoiceId, bool SharedWithOtherInvoices);
