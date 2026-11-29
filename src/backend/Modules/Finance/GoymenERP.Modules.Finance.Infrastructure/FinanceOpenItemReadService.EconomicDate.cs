using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed partial class FinanceOpenItemReadService
{
    private sealed record HistoricalRow(FinanceOpenItemRow Row, List<HistoricalCredit> Credits,
        List<HistoricalAllocation> ReceiptAllocations, List<HistoricalAllocation> PaymentAllocations);
    private sealed record HistoricalAllocation(Guid Id, Guid CompanyId, Guid CurrencyId, string Amount,
        int Status, long Version, DateOnly? EconomicDate, DateOnly? ReleaseEconomicDate, bool SourceRecorded);
    private sealed record HistoricalCredit(Guid Id, Guid CompanyId, Guid InvoiceId, string InvoiceVersion, Guid PartyId,
        Guid CompanyAccountId, Guid CurrencyId, string SourceKind, DateOnly BusinessDate, string ReducedAmount);

    private static bool TryHistoricalView(HistoricalRow evidence, DateOnly asOf, AmountDisclosure disclosure,
        FinanceOpenItemViewV1 current, out FinanceOpenItemViewV1 historical)
    {
        historical = null!;
        var row = evidence.Row;
        if (row.EconomicDate is null || row.EconomicDate == default(DateOnly) || row.EconomicDate > asOf
            || row.Status is not (FinanceOpenItemStatuses.Open or FinanceOpenItemStatuses.Closed)
            || evidence.Credits.Select(credit => credit.Id).Distinct().Count() != evidence.Credits.Count
            || !FinanceExactDecimalText.TryParsePositive(row.OriginalAmountText, out var original)) return false;
        FinanceExactDecimalText.TryParseNonNegative("0", out var all);
        FinanceExactDecimalText.TryParseNonNegative("0", out var throughDate);
        foreach (var credit in evidence.Credits)
        {
            if (credit.Id == Guid.Empty || credit.CompanyId != row.CompanyId || credit.InvoiceId != row.SourceId
                || credit.InvoiceVersion != row.SourceVersion || credit.PartyId != row.PartyId
                || credit.CompanyAccountId != row.CompanyAccountId || credit.CurrencyId != row.CurrencyId
                || credit.SourceKind != FinanceCustomerReturnCreditRules.SourceKind || credit.BusinessDate == default
                || row.Direction != FinanceOpenItemDirectionCodes.Receivable
                || !FinanceExactDecimalText.TryParsePositive(credit.ReducedAmount, out var reduced)) return false;
            all = all.Add(reduced);
            if (credit.BusinessDate <= asOf) throughDate = throughDate.Add(reduced);
        }
        FinanceExactDecimalText.TryParseNonNegative("0", out var restored);
        FinanceExactDecimalText.TryParseNonNegative("0", out var restoredThroughDate);
        var releasedCount = 0;
        var allocations = evidence.ReceiptAllocations.Concat(evidence.PaymentAllocations).ToArray();
        if ((evidence.ReceiptAllocations.Count != 0 && row.Direction != FinanceOpenItemDirectionCodes.Receivable)
            || (evidence.PaymentAllocations.Count != 0 && row.Direction != FinanceOpenItemDirectionCodes.Payable)
            || allocations.Select(value => value.Id).Distinct().Count() != allocations.Length) return false;
        foreach (var allocation in allocations)
        {
            if (allocation.Id == Guid.Empty || allocation.CompanyId != row.CompanyId || allocation.CurrencyId != row.CurrencyId
                || !allocation.SourceRecorded || allocation.EconomicDate is null || allocation.EconomicDate == default(DateOnly)
                || !FinanceExactDecimalText.TryParsePositive(allocation.Amount, out var amount)) return false;
            if (allocation.Status == FinanceAllocationStatuses.Active)
            {
                if (allocation.Version != 1 || allocation.ReleaseEconomicDate is not null) return false;
            }
            else if (allocation.Status == FinanceAllocationStatuses.Released)
            {
                if (allocation.Version != 2 || allocation.ReleaseEconomicDate is null || allocation.ReleaseEconomicDate == default(DateOnly)
                    || allocation.ReleaseEconomicDate < allocation.EconomicDate) return false;
                releasedCount++;
                restored = restored.Add(amount);
                if (allocation.ReleaseEconomicDate <= asOf) restoredThroughDate = restoredThroughDate.Add(amount);
            }
            else return false;
            all = all.Add(amount);
            if (allocation.EconomicDate <= asOf) throughDate = throughDate.Add(amount);
        }
        if (row.Version != 1L + evidence.Credits.Count + allocations.Length + releasedCount
            || restored.CompareTo(all) > 0 || restoredThroughDate.CompareTo(throughDate) > 0) return false;
        var effectiveNow = all.Subtract(restored);
        var effectiveThen = throughDate.Subtract(restoredThroughDate);
        if (effectiveNow.CompareTo(original) > 0 || effectiveThen.CompareTo(original) > 0) return false;
        var remainingNow = original.Subtract(effectiveNow);
        if (!FinanceExactDecimalText.Equal(remainingNow.Text, row.OutstandingAmountText)
            || row.Status != (remainingNow.IsZero ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open)) return false;
        // Unknown legacy dates, automatic releases without a verified own date, cancellation and beneficiary
        // transfers cannot pass this complete version/remaining proof, even when their current net effect is zero.
        var remainingThen = original.Subtract(effectiveThen);
        historical = current with
        {
            Status = disclosure == AmountDisclosure.Visible
                ? remainingThen.IsZero ? FinanceOpenItemStatusV1.Closed : FinanceOpenItemStatusV1.Open : null,
            OutstandingAmount = Amount(disclosure, remainingThen.Text, row.CurrencyId),
        };
        return true;
    }
}
