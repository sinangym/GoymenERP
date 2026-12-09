using System.Globalization;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FX-C (FNS-D158): builds the realized exchange difference fact of an allocation event; the allocation service adds it
/// to the same unit of work, so it is saved (or not) with the allocation in its one SaveChanges. No money moves: the
/// allocation already changed the receipt / payment and the open item; this is only their TL measurement.
/// <list type="bullet">
/// <item>Only an open item in a currency other than TRY gets a fact; a TRY item has no exchange difference.</item>
/// <item>The settlement day is the receipt's or payment's business date ("ödeme günü", FNS-D158); its rate is the TCMB
/// forex selling rate of that day from the Settings rate record (FNS-D160), never another day's.</item>
/// <item>A missing invoice rate is <c>BaseUnknown</c>; a missing settlement rate is <c>RateUnavailable</c>
/// (ASSUMPTION-FIN-FX-RATE-MISSING, NEEDS-SINAN Issue #1189): the allocation is not refused.</item>
/// <item>A release adds a reversing fact with the recorded fact's figures; nothing is updated or deleted.</item>
/// </list>
/// Without a composed rate source (no Settings rate record in the host) nothing is recorded.
/// </summary>
internal static class FinanceRealizedExchangeDifferences
{
    public static async Task<FinanceRealizedExchangeDifferenceRow?> RecordAsync(IFinanceTryRateSourceV1? rates,
        int sourceKind, Guid companyId, Guid allocationId, FinanceOpenItemRow openItem, Guid partyId, Guid accountId,
        string amountText, DateOnly settlementDay, DateOnly? economicDate, string actor, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (rates is null || openItem.CurrencyId == rates.TryCurrencyId)
        {
            return null;
        }

        var row = new FinanceRealizedExchangeDifferenceRow
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            SourceKind = sourceKind,
            AllocationId = allocationId,
            EventKind = FinanceRealizedExchangeDifferenceEvents.Recorded,
            OpenItemId = openItem.Id,
            PartyId = partyId,
            CompanyAccountId = accountId,
            CurrencyId = openItem.CurrencyId,
            AmountText = amountText,
            SettlementDay = settlementDay,
            EconomicDate = economicDate,
            CreatedBy = actor,
            CreatedAtUtc = now,
        };

        if (openItem.ExchangeRateText is not { } invoiceRateText)
        {
            row.State = FinanceRealizedExchangeDifferenceStates.BaseUnknown;
            return row;
        }

        row.InvoiceRateText = invoiceRateText;
        var settlementRate = await RateAsync(rates, settlementDay, openItem.CurrencyId, cancellationToken);
        var direction = openItem.Direction == FinanceOpenItemDirectionCodes.Payable
            ? FinanceOpenItemDirectionV1.Payable
            : FinanceOpenItemDirectionV1.Receivable;
        var figures = settlementRate is { } rate && TryDecimal(amountText, out var amount)
            && TryDecimal(invoiceRateText, out var invoiceRate)
            ? RealizedExchangeDifferenceCalculatorV1.Calculate(direction, amount, invoiceRate, rate)
            : null;
        if (settlementRate is null || figures is not { } value)
        {
            // A rate that was found but whose product does not fit is recorded as not calculated too, never guessed.
            row.State = FinanceRealizedExchangeDifferenceStates.RateUnavailable;
            return row;
        }

        row.State = FinanceRealizedExchangeDifferenceStates.Calculated;
        row.SettlementRateText = settlementRate.Value.ToString(CultureInfo.InvariantCulture);
        row.BaseTryText = Try(value.BaseTry);
        row.SettledTryText = Try(value.SettledTry);
        row.Effect = value.SignedEffect switch
        {
            > 0m => FinanceRealizedExchangeDifferenceEffects.Gain,
            < 0m => FinanceRealizedExchangeDifferenceEffects.Loss,
            _ => FinanceRealizedExchangeDifferenceEffects.Zero,
        };
        row.DifferenceText = Try(Math.Abs(value.SignedEffect));
        return row;
    }

    /// <summary>The reversing fact of an allocation's recorded fact, or null when the allocation has none.</summary>
    public static async Task<FinanceRealizedExchangeDifferenceRow?> ReverseAsync(FinanceDbContext dbContext,
        int sourceKind, Guid allocationId, DateOnly? economicDate, string actor, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var recorded = await dbContext.RealizedExchangeDifferences.AsNoTracking()
            .SingleOrDefaultAsync(x => x.SourceKind == sourceKind && x.AllocationId == allocationId
                && x.EventKind == FinanceRealizedExchangeDifferenceEvents.Recorded, cancellationToken);
        if (recorded is null)
        {
            return null;
        }

        return new FinanceRealizedExchangeDifferenceRow
        {
            Id = Guid.NewGuid(),
            CompanyId = recorded.CompanyId,
            SourceKind = recorded.SourceKind,
            AllocationId = recorded.AllocationId,
            EventKind = FinanceRealizedExchangeDifferenceEvents.Reversed,
            ReversesId = recorded.Id,
            OpenItemId = recorded.OpenItemId,
            PartyId = recorded.PartyId,
            CompanyAccountId = recorded.CompanyAccountId,
            CurrencyId = recorded.CurrencyId,
            AmountText = recorded.AmountText,
            State = recorded.State,
            InvoiceRateText = recorded.InvoiceRateText,
            SettlementDay = recorded.SettlementDay,
            SettlementRateText = recorded.SettlementRateText,
            BaseTryText = recorded.BaseTryText,
            SettledTryText = recorded.SettledTryText,
            Effect = recorded.Effect,
            DifferenceText = recorded.DifferenceText,
            EconomicDate = economicDate,
            CreatedBy = actor,
            CreatedAtUtc = now,
        };
    }

    private static async Task<decimal?> RateAsync(IFinanceTryRateSourceV1 rates, DateOnly day, Guid currency,
        CancellationToken cancellationToken)
    {
        try
        {
            var answer = await rates.ReadAsync(day, currency, cancellationToken);
            return answer is { Outcome: FinanceTryRateOutcomeV1.Resolved, SellingRate: { } rate } && rate > 0m ? rate : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool TryDecimal(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    private static string Try(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
