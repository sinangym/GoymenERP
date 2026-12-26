using System.Globalization;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>
/// AG-043 (FNS-D144): Finance's purchase order question, answered from Purchasing's own read. Only an approved order that can still
/// be invoiced is Open; an order nobody approved is NotApproved; FullyInvoiced frees its advance (FNS-D253). A failed read is Unavailable, never NotFound.
/// </summary>
public sealed class PurchaseOrderFinanceReadPort(IPurchaseOrderAdvanceReadPortV1 orders) : IFinancePurchaseOrderReadPortV1
{
    public async Task<FinancePurchaseOrderReadResultV1> ReadAsync(Guid companyId, Guid purchaseOrderId, CancellationToken cancellationToken)
    {
        PurchaseOrderAdvanceAnswerV1 answer;
        try
        {
            answer = await orders.ReadAsync(companyId, purchaseOrderId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Unavailable;
        }

        if (answer.Outcome == PurchaseOrderAdvanceOutcomeV1.NotFound)
        {
            return new(FinancePurchaseOrderReadOutcomeV1.NotFound, null);
        }

        if (answer.Outcome != PurchaseOrderAdvanceOutcomeV1.Found || answer.Order is not { } order
            || order.CompanyId != companyId || order.OrderId != purchaseOrderId)
        {
            return Unavailable;
        }

        FinancePurchaseOrderStateV1? state = order.State switch
        {
            PurchaseOrderAdvanceStateV1.Open => FinancePurchaseOrderStateV1.Open,
            PurchaseOrderAdvanceStateV1.FullyInvoiced => FinancePurchaseOrderStateV1.FullyInvoiced,
            PurchaseOrderAdvanceStateV1.NotApproved => FinancePurchaseOrderStateV1.NotApproved,
            PurchaseOrderAdvanceStateV1.NothingToInvoice => FinancePurchaseOrderStateV1.Closed,
            PurchaseOrderAdvanceStateV1.Cancelled => FinancePurchaseOrderStateV1.Cancelled,
            _ => null,
        };
        return state is not { } known ? Unavailable
            : new(FinancePurchaseOrderReadOutcomeV1.Found, new(order.CompanyId, order.OrderId,
                order.Version.ToString(CultureInfo.InvariantCulture), order.DocumentNumber, order.SupplierPartyId, order.CompanyAccountId,
                order.CurrencyId, known,
                // FNS-D253: only an open order has an amount still to be invoiced; null means unknown, never zero.
                known == FinancePurchaseOrderStateV1.Open ? order.UninvoicedAmount?.ToString("0.############################", CultureInfo.InvariantCulture) : null));
    }

    private static FinancePurchaseOrderReadResultV1 Unavailable { get; } = new(FinancePurchaseOrderReadOutcomeV1.Unavailable, null);
}
