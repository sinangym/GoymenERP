namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// FNS-D277: what a finalised invoice asks to be paid for each order it bills, so that an advance paid for one order closes only that
/// order's part of the invoice. Facts only; whether and how much an advance closes is Finance's rule. Purchasing does not reference Finance.
/// </summary>
public interface IPurchaseInvoiceOrderShareReadPortV1
{
    /// <summary>One invoice of the caller's company; another company's invoice is NotFound.</summary>
    Task<PurchaseInvoiceOrderShareAnswerV1> ReadAsync(Guid companyId, Guid invoiceId, CancellationToken cancellationToken = default);
}

/// <summary><see cref="NotFinal"/>: not finalised, or closed without a debt. <see cref="Unavailable"/>: the stored invoice cannot be read.</summary>
public enum PurchaseInvoiceOrderShareOutcomeV1 { Found = 1, NotFound = 2, NotFinal = 3, Unavailable = 4 }

/// <summary><see cref="PurchaseOrderId"/>: the order the user sees; a service order bound to a mixed order is counted in its parent.
/// <see cref="ReturnedAmount"/>: the payable value of the returns proved to be this order's, waiting and accepted by Finance alike; it may exceed
/// <see cref="PayAmount"/>, and an order without a proved share may have one.</summary>
public sealed record PurchaseInvoiceOrderShareV1(Guid PurchaseOrderId, decimal PayAmount, decimal ReturnedAmount = 0m);

/// <summary>
/// <see cref="Orders"/> plus <see cref="Unassigned"/> is <see cref="Payable"/> exactly, in the invoice's currency. Only proved parts name an order; no part is
/// divided by a ratio of amounts. Unassigned: freight and other additional costs, goods or services accepted without an order, a line of several
/// orders whose prices differ or whose matched quantities are not the whole line, and the kuruş left by rounding. The amounts are what the invoice asked for, not what is open.
/// </summary>
public sealed record PurchaseInvoiceOrderShareAnswerV1(PurchaseInvoiceOrderShareOutcomeV1 Outcome, Guid InvoiceId, long InvoiceVersion = 0,
    Guid AdmissionId = default, Guid CurrencyId = default, decimal Payable = 0m, IReadOnlyList<PurchaseInvoiceOrderShareV1>? Orders = null, decimal Unassigned = 0m)
{
    /// <summary>
    /// The part of the same returns that is not proved to be one order's. All <c>ReturnedAmount</c>s and this are together what
    /// <see cref="IPurchaseSupplierReturnPendingReadPortV1"/> holds back plus the return invoices Finance has accepted; a cancelled return
    /// invoice counts in neither. While an amount is open the largest candidate counts; when it cannot be known the whole answer is Unavailable.
    /// </summary>
    public decimal UnprovenReturnedAmount { get; init; }

    /// <summary>The return invoices in those amounts, drafts and accepted ones included.</summary>
    public IReadOnlyList<Guid> ReturnInvoiceIds { get; init; } = [];
}
