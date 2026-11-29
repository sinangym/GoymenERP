using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed partial class FinanceOpenItemReadService
{
    private sealed record HistoricalRow(FinanceOpenItemRow Row, List<HistoricalCredit> Credits);
    private sealed record HistoricalCredit(Guid Id, Guid CompanyId, Guid InvoiceId, string InvoiceVersion, Guid PartyId,
        Guid CompanyAccountId, Guid CurrencyId, string SourceKind, DateOnly BusinessDate, string ReducedAmount);

    private static bool TryHistoricalView(HistoricalRow evidence, DateOnly asOf, AmountDisclosure disclosure,
        FinanceOpenItemViewV1 current, out FinanceOpenItemViewV1 historical)
    {
        historical = null!;
        var row = evidence.Row;
        if (row.EconomicDate is null || row.EconomicDate == default(DateOnly) || row.EconomicDate > asOf
            || row.Version != 1L + evidence.Credits.Count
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
        if (all.CompareTo(original) > 0) return false;
        var remainingNow = original.Subtract(all);
        if (!FinanceExactDecimalText.Equal(remainingNow.Text, row.OutstandingAmountText)
            || row.Status != (remainingNow.IsZero ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open)) return false;
        // Allocations, releases, cancellations and beneficiary transfers change the native open-item version. Without
        // their own economic-date facts they cannot pass the complete version/remaining proof above, even if net zero.
        var remainingThen = original.Subtract(throughDate);
        historical = current with
        {
            Status = disclosure == AmountDisclosure.Visible
                ? remainingThen.IsZero ? FinanceOpenItemStatusV1.Closed : FinanceOpenItemStatusV1.Open : null,
            OutstandingAmount = Amount(disclosure, remainingThen.Text, row.CurrencyId),
        };
        return true;
    }
}
