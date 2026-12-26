using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// Decision 1A: an order of a cash customer is not stopped or steered to a risk exception for a missing credit limit; the
/// screen says "ödeme sevkte kontrol edilir" instead. The risk check reads the same working-terms source the shipment payment
/// gate reads (<see cref="ISalesCashTermsSourceV1"/>, composed by the host) and, for <c>Cash</c> alone, adds the
/// <see cref="SalesDraftRiskNoticeCodesV1.CashPaymentCheckedAtShipment"/> reason. Not composed, failing or any other answer adds
/// nothing (the check reads as before). The read is fenced like every owner read: a lost authority stays a 401/403.
/// </summary>
public sealed partial class SalesDraftService
{
    private ISalesCashTermsSourceV1? cashTerms;

    /// <summary>Composes the working-terms read of the risk check's cash notice (null leaves it uncomposed).</summary>
    public SalesDraftService WithCashTermsNotice(ISalesCashTermsSourceV1? source)
    {
        cashTerms = source;
        return this;
    }

    private async Task<SalesDraftRiskReasonV1?> CashTermsNoticeAsync(Scope scope, string? permission, SalesOrderDraft draft,
        CancellationToken cancellationToken)
    {
        if (cashTerms is not { } source)
        {
            return null;
        }

        SalesPaymentTermsV1 terms;
        try
        {
            terms = await GuardedAsync(scope, permission, () => source.ReadAsync(scope.CompanyId, draft.Header.PartyId,
                draft.Header.CompanyAccountId, [draft.Id], cancellationToken), cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
        {
            return null;
        }

        return terms == SalesPaymentTermsV1.Cash
            ? new SalesDraftRiskReasonV1(SalesRiskComponents.Check, SalesDraftRiskNoticeCodesV1.CashPaymentCheckedAtShipment)
            : null;
    }
}
