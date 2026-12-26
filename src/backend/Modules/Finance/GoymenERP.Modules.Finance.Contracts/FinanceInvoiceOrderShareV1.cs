namespace GoymenERP.Modules.Finance.Contracts;

// FNS-D277 / kural: "önce doğrulanmış satır bağına bak; net tutar oranıyla yapılan öneriyi kesin ödeme
// olarak kabul etme". One supplier invoice may bill several orders; an advance paid for one order closes only that order's part.
// Purchasing says which part of the invoice is whose; Finance decides what an advance may close. The host maps the two.

/// <summary><see cref="NotFinal"/>: not finalised, or closed without a debt. <see cref="Unavailable"/>: the producer cannot answer.</summary>
public enum FinanceInvoiceOrderShareOutcomeV1
{
    Found = 1,
    NotFound = 2,
    NotFinal = 3,
    Unavailable = 4,
}

/// <summary>
/// The part of the invoice's payable that is certainly this order's, as exact non-negative text in the invoice's currency:
/// lines billing this order alone. What was only divided by a ratio of net amounts is never here.
/// <see cref="ReturnedAmount"/>: the payable value of its goods returned to the supplier — awaiting the return invoice or
/// already accepted by Finance — bound to the order through return → acceptance → order. A cancelled return is not in it.
/// </summary>
public sealed record FinanceInvoiceOrderShareV1(Guid PurchaseOrderId, string VerifiedAmount, string ReturnedAmount = "0");

/// <summary>
/// <see cref="Payable"/>: what the invoice asked for, not what is still open. <see cref="UnprovenReturnedAmount"/>: returned
/// goods whose order could not be proven. <see cref="ReturnInvoiceIds"/>: the return documents behind both returned amounts.
/// </summary>
public sealed record FinanceInvoiceOrderShareAnswerV1(FinanceInvoiceOrderShareOutcomeV1 Outcome, Guid InvoiceId,
    Guid CurrencyId = default, string? Payable = null, IReadOnlyList<FinanceInvoiceOrderShareV1>? Orders = null,
    string UnprovenReturnedAmount = "0", IReadOnlyList<Guid>? ReturnInvoiceIds = null)
{
    public static FinanceInvoiceOrderShareAnswerV1 Unavailable(Guid invoiceId) =>
        new(FinanceInvoiceOrderShareOutcomeV1.Unavailable, invoiceId);
}

/// <summary>Finance-owned port, composed by the host from Purchasing's read. Missing: no share is known (fail closed).</summary>
public interface IFinanceInvoiceOrderSharePortV1
{
    Task<FinanceInvoiceOrderShareAnswerV1> ReadAsync(Guid companyId, Guid invoiceId, CancellationToken cancellationToken);
}
