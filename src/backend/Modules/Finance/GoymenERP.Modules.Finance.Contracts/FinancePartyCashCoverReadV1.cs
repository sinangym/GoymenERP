namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>One Sales invoice the consumer intends to cover with the customer's collected money, and how much of it.</summary>
public sealed record FinanceCashUseInvoiceV1(Guid SalesInvoiceId, string UsedAmountText);

/// <summary>
/// The cash-cover read of one customer account in one currency on one day: the server-resolved company, the account, the
/// currency, the day the overdue rule is measured against and the invoices whose use the consumer wants excluded.
/// </summary>
public sealed record FinancePartyCashCoverRequestV1(Guid CompanyId, Guid PartyId, Guid CompanyAccountId, Guid CurrencyId, DateOnly AsOf,
    IReadOnlyList<FinanceCashUseInvoiceV1> CashUseInvoices);

/// <summary>
/// Per requested invoice: what was excluded from the overdue debt, what is already allocated to it, whether Finance knows it, and
/// <see cref="ReturnedAmountText"/>: the part of its items a FINALIZED customer return credit
/// reduced (the credit's applied part; its advance part is in the cover's collected money instead — counted once, S41), and
/// (S10 offset fix) <see cref="OffsetAmountText"/>: the part of its items closed by APPROVED party offsets (cari mahsup) whose
/// reversal is not approved — the invoice was paid without the collection, so its shipment's cash use is free again.
/// </summary>
public sealed record FinanceCashUseInvoiceCoverV1(Guid SalesInvoiceId, string ExcludedFromOverdueText, string AllocatedAmountText, bool InvoiceKnown,
    string ReturnedAmountText = "0", string OffsetAmountText = "0");

/// <summary>
/// The Finance-owned answer; every amount is exact invariant decimal text in <see cref="CurrencyId"/>.
/// <see cref="HasFinanceActivity"/> is false when Finance holds no record of the account in this company (no open item,
/// receipt, money event, instrument, outgoing payment or balance assignment): every amount is then "0". It is "no collection",
/// not "could not read"; whether the account really belongs to the party is the consumer's own party read to prove.
/// (FNS-D270) <see cref="ReservedRefundsText"/>: customer refund requests not yet recorded (Draft or
/// Approved) — money already promised back, so closed to cash shipments as well; a cancelled or rejected request releases it.
/// </summary>
public sealed record FinancePartyCashCoverV1(Guid CompanyId, Guid PartyId, Guid CompanyAccountId, Guid CurrencyId, DateOnly AsOf,
    string CollectedAvailableText, string PendingCashAmountText, string OverdueDebtText, string NoDueDateDebtText,
    IReadOnlyList<FinanceCashUseInvoiceCoverV1> CashUseInvoices, bool HasFinanceActivity, string SourceVersion,
    string ReservedRefundsText = "0");

/// <summary>
/// Finance-owned read port (no authority, no write). Null ONLY when the account's Finance records name another party (party
/// ↔ account mismatch) or the request's company is empty or not the server-resolved one. An account without Finance records
/// (another company's account included: this company sees none of its rows) answers zeros with
/// <see cref="FinancePartyCashCoverV1.HasFinanceActivity"/> false. Other invalid input throws <see cref="ArgumentException"/>;
/// a read failure throws (fail-closed).
/// </summary>
public interface IFinancePartyCashCoverReadV1
{
    Task<FinancePartyCashCoverV1?> ReadAsync(FinancePartyCashCoverRequestV1 request, CancellationToken ct);
}
