namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// Peşin sevk ödeme kapısı, decision 1A: the risk check's information-only reason codes. They
/// never change the check's <c>result</c>, the calculator's decision or a recorded warning; they only tell the screen what the
/// result means for this customer.
/// </summary>
public static class SalesDraftRiskNoticeCodesV1
{
    /// <summary>
    /// The customer's Finance working terms are cash: a credit limit is not how this customer is judged; the payment is
    /// checked at the shipment by the payment gate. Only for <c>Cash</c>: credit, not selected and unreadable terms add nothing.
    /// </summary>
    public const string CashPaymentCheckedAtShipment = "cash_payment_checked_at_shipment";
}
