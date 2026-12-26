using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed partial class FinanceOpenItemReadService
{
    private sealed record HistoricalRow(FinanceOpenItemRow Row, List<HistoricalCredit> Credits,
        List<HistoricalAllocation> ReceiptAllocations, List<HistoricalAllocation> PaymentAllocations,
        List<HistoricalAllocation> EndorsementAllocations, List<HistoricalCancellation> Cancellations, List<HistoricalTransfer> Transfers,
        List<HistoricalOffset> Offsets, List<HistoricalCardCharge> CardCharges);
    /// <summary>
    /// KK-1b: a supplier invoice paid by the company card lowered this payable once on its day (one version step); a cancelled
    /// one restored it from its own cancellation day (one more step).
    /// </summary>
    private sealed record HistoricalCardCharge(Guid Id, Guid CompanyId, Guid CurrencyId, string Amount, DateOnly SpentOn, int Status,
        DateOnly? CancelledOn);
    /// <summary>
    /// FX-F: an approved party offset touching this item (either leg); dated by its own occurred-on day. FX-F3: the
    /// occurred-on day of its approved reversal, if any, which restored the amount from that day.
    /// </summary>
    private sealed record HistoricalOffset(Guid Id, Guid CompanyId, Guid PartyId, Guid AccountId, Guid CurrencyId,
        Guid ReceivableOpenItemId, Guid PayableOpenItemId, string Amount, DateOnly OccurredOn, DateOnly? ReversedOn = null);
    private sealed record HistoricalCancellation(FinanceInvoiceCancellationRow Row, Guid OpenItemId, string ReversedAmount);
    private sealed record HistoricalAllocation(Guid Id, Guid CompanyId, Guid CurrencyId, string Amount,
        int Status, long Version, DateOnly? EconomicDate, DateOnly? ReleaseEconomicDate, Guid? ReleaseCancellationId, Guid? PartyId, Guid? AccountId, bool SourceRecorded);
    private sealed record HistoricalCredit(Guid Id, Guid CompanyId, Guid InvoiceId, string InvoiceVersion, Guid PartyId,
        Guid CompanyAccountId, Guid CurrencyId, string SourceKind, DateOnly BusinessDate, string ReducedAmount);

    private static bool TryHistoricalView(HistoricalRow evidence, DateOnly asOf, AmountDisclosure disclosure,
        FinanceOpenItemViewV1 current, out FinanceOpenItemViewV1 historical, bool includePositions = false)
    {
        historical = null!;
        var row = evidence.Row;
        if (row.EconomicDate is null || row.EconomicDate == default(DateOnly) || row.EconomicDate > asOf
            || row.Status is not (FinanceOpenItemStatuses.Open or FinanceOpenItemStatuses.Closed or FinanceOpenItemStatuses.Cancelled)
            || evidence.Cancellations.Count > 1
            || evidence.Credits.Select(credit => credit.Id).Distinct().Count() != evidence.Credits.Count
            || !FinanceExactDecimalText.TryParsePositive(row.OriginalAmountText, out var original)) return false;
        var partyId = row.PartyId;
        var accountId = row.CompanyAccountId;
        var transferCount = 0;
        IReadOnlyList<FinanceOpenItemHistoricalPositionV1>? positions = null;
        if (evidence.Transfers.Count != 0)
        {
            // Credit/cancellation ownership across a transfer is not yet proven by this bounded replay cohort.
            if (evidence.Credits.Count != 0 || evidence.Cancellations.Count != 0
                || !TryHistoricalPositions(evidence, asOf, disclosure, out positions, out transferCount)) return false;
            if (!includePositions && positions.Count > 1) return false;
            if (positions.Count == 1) { partyId = positions[0].PartyId; accountId = positions[0].CompanyAccountId; }
        }
        FinanceExactDecimalText.TryParseNonNegative("0", out var all);
        FinanceExactDecimalText.TryParseNonNegative("0", out var throughDate);
        foreach (var credit in evidence.Credits)
        {
            if (credit.Id == Guid.Empty || credit.CompanyId != row.CompanyId || credit.InvoiceId != row.SourceId
                || credit.InvoiceVersion != row.SourceVersion || credit.PartyId != row.PartyId
                || credit.CompanyAccountId != row.CompanyAccountId || credit.CurrencyId != row.CurrencyId
                || credit.BusinessDate == default
                // AG-080: a customer return credit reduces receivables, a supplier return credit payables.
                || !(credit.SourceKind == FinanceCustomerReturnCreditRules.SourceKind
                        && row.Direction == FinanceOpenItemDirectionCodes.Receivable
                    || credit.SourceKind == FinanceCustomerReturnCreditRules.SupplierSourceKind
                        && row.Direction == FinanceOpenItemDirectionCodes.Payable)
                || !FinanceExactDecimalText.TryParsePositive(credit.ReducedAmount, out var reduced)) return false;
            all = all.Add(reduced);
            if (credit.BusinessDate <= asOf) throughDate = throughDate.Add(reduced);
        }
        FinanceExactDecimalText.TryParseNonNegative("0", out var restored);
        FinanceExactDecimalText.TryParseNonNegative("0", out var restoredThroughDate);
        var cancellation = evidence.Cancellations.SingleOrDefault();
        if (cancellation is not null && !ValidHistoricalCancellation(cancellation, row)) return false;
        var releasedCount = 0;
        var allocations = evidence.ReceiptAllocations.Concat(evidence.PaymentAllocations)
            .Concat(evidence.EndorsementAllocations).ToArray();
        if ((evidence.ReceiptAllocations.Count + evidence.EndorsementAllocations.Count != 0
                && row.Direction != FinanceOpenItemDirectionCodes.Receivable)
            || (evidence.PaymentAllocations.Count != 0 && row.Direction != FinanceOpenItemDirectionCodes.Payable)
            || allocations.Select(value => value.Id).Distinct().Count() != allocations.Length) return false;
        foreach (var allocation in allocations)
        {
            if (allocation.Id == Guid.Empty || allocation.CompanyId != row.CompanyId || allocation.CurrencyId != row.CurrencyId
                || !allocation.SourceRecorded || allocation.EconomicDate is null || allocation.EconomicDate == default(DateOnly)
                || !FinanceExactDecimalText.TryParsePositive(allocation.Amount, out var amount)) return false;
            if (allocation.Status == FinanceAllocationStatuses.Active)
            {
                if (allocation.Version != 1 || allocation.ReleaseEconomicDate is not null || allocation.ReleaseCancellationId is not null) return false;
            }
            else if (allocation.Status == FinanceAllocationStatuses.Released)
            {
                if (allocation.Version != 2 || allocation.ReleaseEconomicDate is null || allocation.ReleaseEconomicDate == default(DateOnly)
                    || allocation.ReleaseEconomicDate < allocation.EconomicDate) return false;
                if (allocation.ReleaseCancellationId is { } cancellationId)
                {
                    if (cancellation is null || cancellationId != cancellation.Row.Id
                        || allocation.ReleaseEconomicDate != cancellation.Row.EconomicDate
                        || cancellation.Row.PayloadHash != FinanceInvoiceOpenItemCancellationService.PayloadHash(
                            new FinanceInvoiceOpenItemCancellationV1(cancellation.Row.Id,
                                row.Direction == FinanceOpenItemDirectionCodes.Receivable ? FinanceInvoiceProducerV1.Sales : FinanceInvoiceProducerV1.Purchasing,
                                row.SourceId, row.SourceVersion, cancellation.Row.Reason, true, cancellation.Row.EconomicDate))) return false;
                }
                else releasedCount++;
                restored = restored.Add(amount);
                if (allocation.ReleaseEconomicDate <= asOf) restoredThroughDate = restoredThroughDate.Add(amount);
            }
            else return false;
            all = all.Add(amount);
            if (allocation.EconomicDate <= asOf) throughDate = throughDate.Add(amount);
        }
        // FX-F: each approved offset lowered the item once and stepped its version once. An offset history together with a
        // cancellation or a balance transfer is not part of this bounded replay: the offset refuses a transferred item, and
        // the cancellation and the balance transfer refuse an item with a proposed or approved offset (both orders).
        if (evidence.Offsets.Count != 0 && (cancellation is not null || evidence.Transfers.Count != 0)) return false;
        if (evidence.Offsets.Select(offset => offset.Id).Distinct().Count() != evidence.Offsets.Count) return false;
        var reversedOffsets = 0;
        foreach (var offset in evidence.Offsets)
        {
            var leg = row.Direction == FinanceOpenItemDirectionCodes.Receivable ? offset.ReceivableOpenItemId : offset.PayableOpenItemId;
            if (offset.Id == Guid.Empty || offset.CompanyId != row.CompanyId || leg != row.Id || offset.PartyId != row.PartyId
                || offset.AccountId != row.CompanyAccountId || offset.CurrencyId != row.CurrencyId
                || offset.OccurredOn == default || offset.OccurredOn < row.EconomicDate
                || !FinanceExactDecimalText.TryParsePositive(offset.Amount, out var offsetAmount)) return false;
            all = all.Add(offsetAmount);
            if (offset.OccurredOn <= asOf) throughDate = throughDate.Add(offsetAmount);
            // FX-F3: an approved reversal stepped the version once more and restored the amount from its own day.
            if (offset.ReversedOn is { } reversedOn)
            {
                if (reversedOn == default || reversedOn < offset.OccurredOn) return false;
                reversedOffsets++;
                restored = restored.Add(offsetAmount);
                if (reversedOn <= asOf) restoredThroughDate = restoredThroughDate.Add(offsetAmount);
            }
        }
        // KK-1b: card payments of a payable; like an offset, not replayed together with a cancellation or a balance transfer
        // (both refuse an item that carries a card payment, and the card payment refuses a transferred item).
        if (evidence.CardCharges.Count != 0 && (row.Direction != FinanceOpenItemDirectionCodes.Payable || cancellation is not null
                || evidence.Transfers.Count != 0)) return false;
        if (evidence.CardCharges.Select(charge => charge.Id).Distinct().Count() != evidence.CardCharges.Count) return false;
        var cancelledCharges = 0;
        foreach (var charge in evidence.CardCharges)
        {
            if (charge.Id == Guid.Empty || charge.CompanyId != row.CompanyId || charge.CurrencyId != row.CurrencyId
                || charge.SpentOn == default || charge.SpentOn < row.EconomicDate
                || !FinanceExactDecimalText.TryParsePositive(charge.Amount, out var chargeAmount)) return false;
            all = all.Add(chargeAmount);
            if (charge.SpentOn <= asOf) throughDate = throughDate.Add(chargeAmount);
            if (charge.Status == FinanceCompanyCardStates.SpendCancelled)
            {
                if (charge.CancelledOn is not { } cancelledOn || cancelledOn == default || cancelledOn < charge.SpentOn) return false;
                cancelledCharges++;
                restored = restored.Add(chargeAmount);
                if (cancelledOn <= asOf) restoredThroughDate = restoredThroughDate.Add(chargeAmount);
            }
            else if (charge.Status != FinanceCompanyCardStates.SpendRecorded || charge.CancelledOn is not null) return false;
        }
        if (row.Version != 1L + evidence.Credits.Count + allocations.Length + releasedCount + evidence.Cancellations.Count + transferCount
            + evidence.Offsets.Count + reversedOffsets + evidence.CardCharges.Count + cancelledCharges
            || restored.CompareTo(all) > 0 || restoredThroughDate.CompareTo(throughDate) > 0) return false;
        var effectiveNow = all.Subtract(restored);
        var effectiveThen = throughDate.Subtract(restoredThroughDate);
        if (effectiveNow.CompareTo(original) > 0 || effectiveThen.CompareTo(original) > 0) return false;
        if (cancellation is not null)
        {
            // Native cancellation restores its active allocations and then reverses the whole original once.
            // Its own version increment covers those automatic releases; ordinary releases have their own increment.
            if (!effectiveNow.IsZero) return false;
            effectiveNow = original;
            if (cancellation.Row.EconomicDate <= asOf)
            {
                if (!effectiveThen.IsZero) return false;
                effectiveThen = original;
            }
        }
        var remainingNow = original.Subtract(effectiveNow);
        if (!FinanceExactDecimalText.Equal(remainingNow.Text, row.OutstandingAmountText)
            || row.Status != (cancellation is not null ? FinanceOpenItemStatuses.Cancelled : remainingNow.IsZero ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open)) return false;
        // Unknown legacy dates, releases without a verified own date, and unsupported beneficiary
        // transfer histories cannot pass this complete version/remaining proof, even when their current net effect is zero.
        var remainingThen = original.Subtract(effectiveThen);
        if (positions is not null && disclosure == AmountDisclosure.Visible)
        {
            FinanceExactDecimalText.TryParseNonNegative("0", out var positionTotal);
            foreach (var position in positions)
            {
                if (position.OutstandingAmount.Money is not { } money || money.CurrencyId != row.CurrencyId
                    || !FinanceExactDecimalText.TryParseNonNegative(money.Amount, out var value)) return false;
                positionTotal = positionTotal.Add(value);
            }
            if (!FinanceExactDecimalText.Equal(positionTotal.Text, remainingThen.Text)) return false;
        }
        historical = current with
        {
            PartyId = includePositions ? row.PartyId : partyId, CompanyAccountId = includePositions ? row.CompanyAccountId : accountId,
            HistoricalPositions = includePositions && disclosure == AmountDisclosure.Visible ? positions ?? [new(row.PartyId, row.CompanyAccountId,
                Amount(disclosure, remainingThen.Text, row.CurrencyId))] : null,
            Status = disclosure == AmountDisclosure.Visible
                ? cancellation?.Row.EconomicDate <= asOf ? FinanceOpenItemStatusV1.Cancelled
                    : remainingThen.IsZero ? FinanceOpenItemStatusV1.Closed : FinanceOpenItemStatusV1.Open : null,
            OutstandingAmount = Amount(disclosure, remainingThen.Text, row.CurrencyId),
        };
        return true;
    }

    private static bool ValidHistoricalCancellation(HistoricalCancellation proof, FinanceOpenItemRow item)
    {
        var row = proof.Row;
        if (row.Id == Guid.Empty || row.CompanyId != item.CompanyId || proof.OpenItemId != item.Id
            || row.InvoiceId != item.SourceId || row.SourceKind != item.SourceKind || row.InvoiceVersion != item.SourceVersion
            || row.EconomicDate is null || row.EconomicDate == default(DateOnly)
            || !FinanceExactDecimalText.Equal(proof.ReversedAmount, item.OriginalAmountText)) return false;
        var producer = row.SourceKind switch
        {
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment => FinanceInvoiceProducerV1.Sales,
            FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment => FinanceInvoiceProducerV1.Purchasing,
            _ => (FinanceInvoiceProducerV1)0,
        };
        var native = new FinanceInvoiceOpenItemCancellationV1(row.Id, producer, row.InvoiceId, row.InvoiceVersion,
            row.Reason, EconomicDate: row.EconomicDate);
        if (FinanceInvoiceOpenItemCancellationService.Validate(native, out _).Count != 0
            || row.PayloadHash != FinanceInvoiceOpenItemCancellationService.PayloadHash(native)
                && row.PayloadHash != FinanceInvoiceOpenItemCancellationService.PayloadHash(native with { ReleaseActiveAllocations = true })) return false;
        try
        {
            var receipt = JsonSerializer.Deserialize<FinanceInvoiceOpenItemCancellationResultV1>(row.ResultJson, FinanceJson.CreateOptions());
            return receipt is { Outcome: CommandOutcome.Succeeded, IsReplay: false }
                && receipt.OriginalCorrelationId == row.CorrelationId && receipt.Issues is { Count: 0 }
                && receipt.OpenItemIds is not null && receipt.OpenItemIds.Count != 0
                && receipt.OpenItemIds.Distinct().Count() == receipt.OpenItemIds.Count && receipt.OpenItemIds.Contains(item.Id);
        }
        catch (JsonException) { return false; }
    }

}
