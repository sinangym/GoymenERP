using System.Text.Json;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// FNS-D283: the foreign-currency net amount (at the order's recorded price, VAT excluded) of the company's goods and service
/// acceptances of one day that no matched invoice carries yet. That day's rate is the CONTROL rate their invoice will be compared with
/// (<see cref="PurchaseIncomingInvoiceMatchSource"/>); the invoice keeps the rate the supplier wrote, so the TRY difference is a
/// difference of the control, not of the invoice. A match stored its control rate (its binding is written with it), so a matched share
/// is never counted. Read only and without an authority of
/// its own: the asking service measured its own permission. Every doubt is null ("not counted"), never a smaller amount.
/// </summary>
public sealed class PurchaseRateDayOpenAmountSource(PurchasingDbContext context, ICompanyContext company,
    IPurchaseOrderLineCostReadPortV1 prices) : IExchangeRateOpenAmountSourceV1
{
    /// <summary>A technical bound of one read: with more open acceptances than this the amount is not known.</summary>
    internal const int MaximumAcceptances = 2_000;

    public string Module => ExchangeRateOpenAmountModulesV1.Purchasing;

    public async Task<IReadOnlyList<ExchangeRateOpenAmountV1>?> ReadAsync(Guid companyId, DateOnly rateDay, CancellationToken cancellationToken)
    {
        if (!company.IsResolved || company.CompanyId == Guid.Empty || company.CompanyId != companyId)
        {
            return null;
        }

        try
        {
            var amounts = new Dictionary<Guid, decimal>();
            if (!await AddGoodsAsync(companyId, rateDay, amounts, cancellationToken)
                || !await AddServicesAsync(companyId, rateDay, amounts, cancellationToken))
            {
                return null;
            }

            return [.. amounts.Select(entry => new ExchangeRateOpenAmountV1(entry.Key, entry.Value))];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<bool> AddGoodsAsync(Guid companyId, DateOnly rateDay, Dictionary<Guid, decimal> amounts, CancellationToken token)
    {
        // The day of a receipt is the business day of its record, as the invoice match reads it (PurchaseAcceptanceSource); the range
        // only narrows the query, with a day to spare on both sides for the time zone.
        var earliest = new DateTimeOffset(rateDay.AddDays(-1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var latest = earliest.AddDays(3);
        var rows = await (from receipt in context.Acceptances.AsNoTracking()
                          join order in context.Orders.AsNoTracking() on receipt.OrderId equals order.Id
                          where receipt.RecordedAtUtc >= earliest && receipt.RecordedAtUtc < latest
                              && order.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira
                          select new
                          {
                              receipt.OrderId, receipt.LineId, receipt.RecordedAtUtc, order.CompanyId, order.CurrencyId, order.Version,
                              Open = receipt.Quantity
                                  - (context.ReceiptAdjustments.Where(row => row.AcceptanceId == receipt.AcceptanceId).Sum(row => (decimal?)row.UndoQuantity) ?? 0m)
                                  - (context.InvoiceReceiptBindings.Where(row => row.AcceptanceId == receipt.AcceptanceId).Sum(row => (decimal?)row.Quantity) ?? 0m),
                          }).Where(row => row.Open != 0m).Take(MaximumAcceptances + 1).ToListAsync(token);
        if (rows.Count > MaximumAcceptances || rows.Any(row => row.Open < 0m))
        {
            return false;
        }

        foreach (var row in rows)
        {
            if (PurchaseIncomingInvoiceMatchSource.BusinessDay(row.RecordedAtUtc) != rateDay)
            {
                continue;
            }

            var answer = await prices.GetAsync(companyId, row.OrderId, row.LineId, token);
            if (row.CurrencyId is not { } currencyId || answer.Outcome != PurchaseOrderLineCostOutcomeV1.Known || answer.Price is not { } price || row.CompanyId != companyId || answer.OrderVersion != row.Version
                || price.UnitPrice.CurrencyId != currencyId || price.PriceUnitId != price.LineUnitId)
            {
                return false;
            }

            Add(amounts, currencyId, CommercialLinePriceCalculator.ExactLineAmount(row.Open, price.UnitPrice.Amount,
                price.DiscountPercent, price.DiscountAmount, price.DeferralPercent, price.DeferralAmount));
        }

        return true;
    }

    private async Task<bool> AddServicesAsync(Guid companyId, DateOnly rateDay, Dictionary<Guid, decimal> amounts, CancellationToken token)
    {
        var rows = await (from accepted in context.ServiceAcceptances.AsNoTracking()
                          where accepted.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira
                          select new
                          {
                              accepted.AcceptanceId, accepted.OrderId, accepted.LineId, accepted.CurrencyId,
                              Open = accepted.Quantity
                                  - (context.ServiceInvoiceBindings.Where(row => row.AcceptanceId == accepted.AcceptanceId).Sum(row => (decimal?)row.Quantity) ?? 0m),
                          }).Where(row => row.Open != 0m).Take(MaximumAcceptances + 1).ToListAsync(token);
        if (rows.Count > MaximumAcceptances || rows.Any(row => row.Open < 0m))
        {
            return false;
        }

        foreach (var orderRows in rows.GroupBy(row => row.OrderId))
        {
            var orderId = orderRows.Key;
            // The acceptance day of a service lives in its order's current revision, as the invoice match reads it.
            var json = await (from order in context.ServiceOrders.AsNoTracking()
                              join revision in context.ServiceOrderRevisions.AsNoTracking() on new { order.OrderId, order.Version } equals new { revision.OrderId, revision.Version }
                              where order.OrderId == orderId
                              select revision.SnapshotJson).SingleOrDefaultAsync(token);
            if (json is null || JsonSerializer.Deserialize<PurchaseServiceOrderState>(json, PurchaseServiceOrderStoreV1.Json) is not { } state
                || state.CompanyId != companyId || state.OrderId != orderId)
            {
                return false;
            }

            foreach (var row in orderRows)
            {
                if (state.Acceptances.SingleOrDefault(item => item.AcceptanceId == row.AcceptanceId) is not { } accepted || state.Money.CurrencyId != row.CurrencyId)
                {
                    return false;
                }

                if (accepted.AcceptedOn != rateDay)
                {
                    continue;
                }

                if (state.Lines.SingleOrDefault(line => line.LineId == row.LineId)?.UnitPrice is not { } unitPrice)
                {
                    return false;
                }

                Add(amounts, row.CurrencyId, CommercialLinePriceCalculator.ExactLineAmount(row.Open, unitPrice, null, null, null, null));
            }
        }

        return true;
    }

    private static void Add(Dictionary<Guid, decimal> amounts, Guid currencyId, decimal amount) =>
        amounts[currencyId] = amounts.GetValueOrDefault(currencyId) + amount;
}
