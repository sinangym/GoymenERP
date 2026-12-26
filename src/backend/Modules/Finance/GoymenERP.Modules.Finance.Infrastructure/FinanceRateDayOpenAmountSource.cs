using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D283: the foreign-currency amount of the company's open item settlements of one day whose realized exchange difference still waits
/// for that day's rate; exactly the rows the completing command would complete. Receivables and payables are added as amounts, not netted.
/// Read only and without an authority of its own: the asking service measured its own permission. Every doubt is null ("not counted").
/// </summary>
public sealed class FinanceRateDayOpenAmountSource(FinanceDbContext dbContext, ICompanyContext company) : IExchangeRateOpenAmountSourceV1
{
    /// <summary>A technical bound of one read: with more waiting settlements than this the amount is not known.</summary>
    internal const int MaximumRows = 10_000;

    public string Module => ExchangeRateOpenAmountModulesV1.Finance;

    public async Task<IReadOnlyList<ExchangeRateOpenAmountV1>?> ReadAsync(Guid companyId, DateOnly rateDay, CancellationToken cancellationToken)
    {
        if (!company.IsResolved || company.CompanyId == Guid.Empty || company.CompanyId != companyId)
        {
            return null;
        }

        try
        {
            var rows = await FinanceRealizedExchangeCompletionService.PendingOf(dbContext, rateDay)
                .Select(row => new { row.CompanyId, row.CurrencyId, row.AmountText }).Take(MaximumRows + 1).ToListAsync(cancellationToken);
            return rows.Count > MaximumRows || rows.Any(row => row.CompanyId != companyId) ? null
                : [.. rows.GroupBy(row => row.CurrencyId).Select(group => new ExchangeRateOpenAmountV1(group.Key,
                    group.Sum(row => decimal.Parse(row.AmountText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture))))];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
