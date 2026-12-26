using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// FNS-D283: the foreign-currency amount (VAT included) of the company's shipments of one day that no active invoice carries yet; their
/// invoice will take that day's rate, while an existing invoice keeps the rate it stored (SAT-D172). Read only and without an authority of
/// its own: the asking service measured its own permission. Every doubt is null ("not counted"), never a smaller amount.
/// </summary>
public sealed class SalesRateDayOpenAmountSourceV1(ICompanyContext companyContext, ISalesOrderDraftStore orders, ISalesInvoiceStore invoices,
    ISalesInvoiceableShipmentReadPortV1? shipments = null) : IExchangeRateOpenAmountSourceV1
{
    /// <summary>A technical bound of one read: with more posted shares than this the amount is not known.</summary>
    private const int MaximumShares = 10_000;

    public string Module => ExchangeRateOpenAmountModulesV1.Sales;

    public async Task<IReadOnlyList<ExchangeRateOpenAmountV1>?> ReadAsync(Guid companyId, DateOnly rateDay, CancellationToken cancellationToken)
    {
        if (shipments is null || !companyContext.IsResolved || companyContext.CompanyId != companyId)
        {
            return null;
        }

        try
        {
            var answer = await shipments.ReadInvoiceableShipmentsAsync(new SalesInvoiceableShipmentQueryV1(null, MaximumShares), cancellationToken);
            if (answer is not { Outcome: SalesDispatchReadOutcomeV1.Found, HasMore: false, Shares: not null } || answer.CompanyId != companyId)
            {
                return null;
            }

            var shares = answer.Shares.Where(share => SalesBusinessDay.DateOf(share.ShippedAtUtc) == rateDay).ToArray();
            var invoiced = await invoices.FindInvoicedShipmentsAsync([.. shares.Select(share => share.ShipmentId)], cancellationToken);
            var amounts = new Dictionary<Guid, decimal>();
            foreach (var group in shares.Where(share => !invoiced.Contains(share.ShipmentId)).GroupBy(share => share.SalesOrderId))
            {
                var order = await orders.FindDraftAsync(group.Key, cancellationToken);
                if (order is null || order.CompanyId != companyId
                    || group.Any(share => order.Lines.SingleOrDefault(line => line.Id == share.SalesOrderLineId)?.OrderUnit.UnitId != share.UnitId)
                    || SalesDraftService.PayableOf(order, group.GroupBy(share => share.SalesOrderLineId)
                        .ToDictionary(line => line.Key, line => line.Sum(share => share.Quantity))) is not { } payable)
                {
                    return null;
                }

                if (payable.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira)
                {
                    amounts[payable.CurrencyId] = amounts.GetValueOrDefault(payable.CurrencyId) + payable.Amount;
                }
            }

            return [.. amounts.Select(entry => new ExchangeRateOpenAmountV1(entry.Key, entry.Value))];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
