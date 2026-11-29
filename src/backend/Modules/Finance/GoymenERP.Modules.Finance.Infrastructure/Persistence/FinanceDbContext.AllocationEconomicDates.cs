namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

public sealed partial class FinanceDbContext
{
    internal const string AllocationEconomicDatesCheck =
        "([EconomicDate] IS NULL OR [EconomicDate] > '0001-01-01')"
        + " AND ([ReleaseEconomicDate] IS NULL OR ([ReleaseEconomicDate] > '0001-01-01' AND [Status] = 2))";

    private static void GuardAllocationEconomicDates(IFinanceTenantRow row)
    {
        var dates = row switch
        {
            FinanceAllocationRow value => (value.EconomicDate, value.ReleaseEconomicDate, value.Status),
            FinancePaymentAllocationRow value => (value.EconomicDate, value.ReleaseEconomicDate, value.Status),
            _ => ((DateOnly?)null, (DateOnly?)null, FinanceAllocationStatuses.Active),
        };
        if (dates.Item1 == default(DateOnly) || dates.Item2 == default(DateOnly)
            || (dates.Item2 is not null && dates.Item3 != FinanceAllocationStatuses.Released))
            throw new InvalidOperationException("Mahsup ekonomik tarihi geÃ§erli olmalÄ±; Ã§Ã¶zme tarihi yalnÄ±z gerÃ§ek serbest bÄ±rakmayla kaydedilir.");
    }
}
