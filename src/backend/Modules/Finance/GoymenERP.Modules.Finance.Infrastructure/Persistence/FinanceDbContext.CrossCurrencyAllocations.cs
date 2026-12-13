using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

public sealed partial class FinanceDbContext
{
    /// <summary>
    /// FX-D (FNS-D159): the open item side of a cross-currency allocation is set as one unit (its currency differs from
    /// the source's, a positive amount, the rate used and its day) or not at all.
    /// </summary>
    internal const string AllocationCrossCurrencyCheck =
        "([ItemCurrencyId] IS NULL AND [ItemAmountText] IS NULL AND [ExchangeRateText] IS NULL AND [RateDay] IS NULL) OR "
        + "([ItemCurrencyId] IS NOT NULL AND [ItemCurrencyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ItemCurrencyId] <> [CurrencyId] AND [ItemAmountText] IS NOT NULL AND LEN([ItemAmountText]) > 0 "
        + "AND [ExchangeRateText] IS NOT NULL AND LEN([ExchangeRateText]) > 0 "
        + "AND [RateDay] IS NOT NULL)";

    /// <summary>A release never rewrites the open item side, its rate or its rate day.</summary>
    private static bool CrossCurrencySideUnchanged(EntityEntry<IFinanceTenantRow> entry) =>
        !entry.Property("ItemCurrencyId").IsModified && !entry.Property("ItemAmountText").IsModified
        && !entry.Property("ExchangeRateText").IsModified && !entry.Property("RateDay").IsModified;

    private static void ConfigureCrossCurrencyAllocation<TRow>(EntityTypeBuilder<TRow> entity)
        where TRow : class
    {
        entity.Property<string?>("ItemAmountText").HasColumnType("varchar(64)").IsUnicode(false);
        entity.Property<string?>("ExchangeRateText").HasColumnType("varchar(64)").IsUnicode(false);
        entity.Property<DateOnly?>("RateDay").HasColumnType("date");
    }
}
