namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// S10: what the customer's cash shipments still hold on one account in one currency, as the shipment
/// owner (Sales) records it. <see cref="HeldAmountText"/> is exact invariant decimal text; each invoice carries the use the
/// owner attributes to it (<see cref="FinanceCashUseInvoiceV1.UsedAmountText"/>).
/// </summary>
public sealed record FinanceCustomerCashUseV1(Guid CompanyId, Guid PartyId, Guid CompanyAccountId, Guid CurrencyId,
    string HeldAmountText, IReadOnlyList<FinanceCashUseInvoiceV1> CashUseInvoices);

/// <summary>
/// S10: Finance-owned port the host composes from the shipment owner's cash-use read. <see cref="LockResource"/> names the
/// customer-account application lock the shipment payment gate takes first: a customer refund takes the same lock in its own
/// transaction before it reads, so a refund and a shipment on the same customer money are measured one after the other. Null
/// from <see cref="ReadAsync"/> or an exception = unavailable (the refund is refused, fail-closed). Not composed = no check.
/// </summary>
public interface IFinanceCustomerCashUsePortV1
{
    string LockResource(Guid companyId, Guid companyAccountId);

    Task<FinanceCustomerCashUseV1?> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId,
        CancellationToken cancellationToken);
}

/// <summary>
/// S10 / FNS-D270: the stable problem codes of the customer refund cap (manual payment draft save, approval, record).
/// Tren notu: Finance's passive-gate branch defines the same class and values; the merge keeps ONE.
/// </summary>
public static class FinanceCustomerRefundProblemCodesV1
{
    /// <summary>409: the refund is above the customer's refundable money (by even 0.01).</summary>
    public const string ExceedsRefundable = "finance_customer_refund_exceeds_shipment_cash_use";

    /// <summary>503: the shipment cash use or Finance's own figure could not be read, or the lock was not granted.</summary>
    public const string CashUseUnavailable = "finance_customer_refund_cash_use_unavailable";
}
