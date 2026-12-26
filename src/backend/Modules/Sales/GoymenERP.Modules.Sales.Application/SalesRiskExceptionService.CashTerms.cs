using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// Decision 1A: a cash customer's shipment is released by its collection at the payment gate; a
/// credit exception cannot release it, so a NEW exception request for a cash customer is refused
/// (<see cref="SalesRiskExceptionProblemCodesV1.CashCustomer"/>, not recorded). The terms are the payment gate's own source
/// (<see cref="ISalesCashTermsSourceV1"/>, host composed). Not composed, failing, unreadable, not selected or credit terms keep
/// today's behaviour. Existing requests and approvals are untouched records.
/// </summary>
public sealed partial class SalesRiskExceptionService
{
    private ISalesCashTermsSourceV1? cashTerms;

    /// <summary>Composes the cash-customer refusal of a new request (null leaves today's behaviour).</summary>
    public SalesRiskExceptionService WithCashTermsRefusal(ISalesCashTermsSourceV1? source)
    {
        cashTerms = source;
        return this;
    }

    private async Task<bool> IsCashCustomerAsync(SalesOrderDraft order, CancellationToken cancellationToken)
    {
        if (cashTerms is not { } source)
        {
            return false;
        }

        try
        {
            return await source.ReadAsync(order.CompanyId, order.Header.PartyId, order.Header.CompanyAccountId, [order.Id],
                cancellationToken) == SalesPaymentTermsV1.Cash;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Unreadable terms are never guessed as cash: today's behaviour (the request goes on to the risk read).
            return false;
        }
    }
}
