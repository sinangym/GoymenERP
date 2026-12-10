using System.Data.SqlTypes;
using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed partial class FinanceOpenItemReadService
{
    private sealed record HistoricalTransfer(FinancePartyBalanceAssignmentRow Assignment, FinancePartyBalanceTransferRow Transfer);

    // Replay only dated native effects whose aggregate version and every retained transfer fingerprint agree.
    // Unknown dates, same-day transfer/effect ordering, credits and cancellation remain unavailable.
    private static bool TryHistoricalPositions(HistoricalRow evidence, DateOnly asOf, AmountDisclosure disclosure,
        out IReadOnlyList<FinanceOpenItemHistoricalPositionV1> historical, out int transferCount)
    {
        historical = []; transferCount = 0;
        var item = evidence.Row;
        if (!FinanceExactDecimalText.TryParsePositive(item.OriginalAmountText, out var total)) return false;
        var assignments = evidence.Transfers.Select(value => value.Assignment).DistinctBy(value => value.CurrentAccountId).ToArray();
        if (assignments.Any(position => position.CompanyId != item.CompanyId
            || position.Kind != FinanceBalanceAssignmentKinds.OpenItem || position.SourceId != item.Id
            || position.OriginalPartyId != item.PartyId || position.OriginalAccountId != item.CompanyAccountId
            || position.CurrencyId != item.CurrencyId || position.CurrentAccountId == item.CompanyAccountId)) return false;
        var facts = new List<(FinancePartyBalanceTransferRow Transfer, FinanceBalanceTransferSourceFact Source)>();
        foreach (var transfer in evidence.Transfers.Select(value => value.Transfer).DistinctBy(value => value.Id))
        {
            if (!TryHistoricalTransferSource(item, transfer, out var source)) return false;
            if (source is not null) facts.Add((transfer, source));
        }
        if (facts.Count == 0 || facts.Select(value => value.Source.SourceVersion).Distinct().Count() != facts.Count) return false;
        var allocations = evidence.ReceiptAllocations.Concat(evidence.PaymentAllocations)
            .Concat(evidence.EndorsementAllocations).ToArray();
        if (allocations.Select(value => value.Id).Distinct().Count() != allocations.Length
            || allocations.Any(value => value.EconomicDate is null || value.EconomicDate < item.EconomicDate
                || value.ReleaseCancellationId is not null
                || value.Status == FinanceAllocationStatuses.Released && (value.ReleaseEconomicDate is null
                    || value.ReleaseEconomicDate < value.EconomicDate)
                || value.PartyId.HasValue != value.AccountId.HasValue
                || value.PartyId == Guid.Empty || value.AccountId == Guid.Empty)) return false;
        // Recorded version order cannot be inferred from a business date shared with another effect.
        if (facts.Any(fact => allocations.Any(value => value.EconomicDate == fact.Transfer.OccurredOn
            || value.ReleaseEconomicDate == fact.Transfer.OccurredOn))) return false;
        var orderedTransfers = facts.OrderBy(value => value.Source.SourceVersion).ToArray();
        if (orderedTransfers.Any(value => value.Transfer.OccurredOn < item.EconomicDate)
            || orderedTransfers.Zip(orderedTransfers.Skip(1)).Any(pair => pair.First.Transfer.OccurredOn > pair.Second.Transfer.OccurredOn)) return false;
        var positions = new Dictionary<Guid, FinancePartyBalanceAssignmentRow>();
        var events = allocations.Select(value => (Date: value.EconomicDate!.Value, Allocation: value, Release: false))
            .Concat(allocations.Where(value => value.Status == FinanceAllocationStatuses.Released)
                .Select(value => (Date: value.ReleaseEconomicDate!.Value, Allocation: value, Release: true)))
            .OrderBy(value => value.Date).ThenBy(value => value.Release).ThenBy(value => value.Allocation.Id).ToArray();
        var eventIndex = 0;
        long version = 1;
        IReadOnlyList<FinanceOpenItemHistoricalPositionV1> captured = Capture();
        foreach (var (transfer, source) in orderedTransfers)
        {
            while (eventIndex < events.Length && events[eventIndex].Date < transfer.OccurredOn)
                if (!ApplyAllocation(events[eventIndex++])) return false;
            if (source.SourceVersion != version || source.CurrentPartyId != transfer.PredecessorPartyId
                || source.CurrentAccountId != transfer.PredecessorAccountId || transfer.SuccessorAccountId == source.CurrentAccountId
                || !FinanceExactDecimalText.TryParsePositive(source.AvailableAmount, out var transferred)) return false;
            positions.TryGetValue(source.CurrentAccountId, out var from);
            if (source.AssignmentVersion != (from?.Version ?? 0)) return false;
            var orderedPositions = positions.Values.OrderBy(value => new SqlGuid(value.CurrentAccountId)).ToArray();
            var fingerprint = FinancePartyBalanceTransferPolicy.Hash(orderedPositions.Select(value => new
            { value.CurrentPartyId, value.CurrentAccountId, value.AvailableAmountText, value.LastTransferId, value.Version }));
            if (source.PositionFingerprint != fingerprint || !Available(source.CurrentPartyId, source.CurrentAccountId, out var available)
                || available.CompareTo(transferred) != 0) return false;
            if (from is not null)
            {
                from.AvailableAmountText = transferred.Subtract(transferred).Text;
                from.LastTransferId = transfer.Id; from.Version = checked(from.Version + 1);
            }
            if (transfer.SuccessorAccountId != item.CompanyAccountId)
            {
                if (!positions.TryGetValue(transfer.SuccessorAccountId, out var to))
                {
                    to = new FinancePartyBalanceAssignmentRow { CurrentAccountId = transfer.SuccessorAccountId,
                        CurrentPartyId = transfer.SuccessorPartyId, AvailableAmountText = transferred.Text,
                        LastTransferId = transfer.Id, Version = 1 };
                    positions.Add(to.CurrentAccountId, to);
                }
                else
                {
                    if (to.CurrentPartyId != transfer.SuccessorPartyId
                        || !FinanceExactDecimalText.TryParseNonNegative(to.AvailableAmountText, out var amount)) return false;
                    to.AvailableAmountText = amount.Add(transferred).Text; to.LastTransferId = transfer.Id;
                    to.Version = checked(to.Version + 1);
                }
            }
            else if (transfer.SuccessorPartyId != item.PartyId) return false;
            version++; transferCount++;
            if (transfer.OccurredOn <= asOf) captured = Capture();
        }
        while (eventIndex < events.Length) if (!ApplyAllocation(events[eventIndex++])) return false;
        if (version != item.Version || !FinanceExactDecimalText.Equal(total.Text, item.OutstandingAmountText)
            || positions.Count != assignments.Length || !Available(item.PartyId, item.CompanyAccountId, out _)) return false;
        if (!assignments.All(actual => positions.TryGetValue(actual.CurrentAccountId, out var expected)
            && actual.CurrentPartyId == expected.CurrentPartyId && actual.Version == expected.Version
            && actual.LastTransferId == expected.LastTransferId
            && FinanceExactDecimalText.Equal(actual.AvailableAmountText, expected.AvailableAmountText))) return false;
        historical = captured;
        return true;

        bool Available(Guid party, Guid account, out FinanceExactDecimalText amount)
        {
            FinanceExactDecimalText.TryParseNonNegative("0", out amount);
            if (account != item.CompanyAccountId)
                return positions.TryGetValue(account, out var position) && position.CurrentPartyId == party
                    && FinanceExactDecimalText.TryParseNonNegative(position.AvailableAmountText, out amount);
            if (party != item.PartyId) return false;
            FinanceExactDecimalText.TryParseNonNegative("0", out var assigned);
            foreach (var position in positions.Values)
            {
                if (!FinanceExactDecimalText.TryParseNonNegative(position.AvailableAmountText, out var value)) return false;
                assigned = assigned.Add(value);
            }
            if (assigned.CompareTo(total) > 0) return false;
            amount = total.Subtract(assigned); return true;
        }
        bool ApplyAllocation((DateOnly Date, HistoricalAllocation Allocation, bool Release) effect)
        {
            var allocation = effect.Allocation;
            if (!allocation.SourceRecorded || allocation.CompanyId != item.CompanyId || allocation.CurrencyId != item.CurrencyId
                || !FinanceExactDecimalText.TryParsePositive(allocation.Amount, out var amount)) return false;
            var party = allocation.PartyId ?? item.PartyId; var account = allocation.AccountId ?? item.CompanyAccountId;
            if (!Available(party, account, out var available) || !effect.Release && available.CompareTo(amount) < 0) return false;
            if (positions.TryGetValue(account, out var position))
            {
                position.AvailableAmountText = (effect.Release ? available.Add(amount) : available.Subtract(amount)).Text;
                position.Version = checked(position.Version + 1);
            }
            total = effect.Release ? total.Add(amount) : total.Subtract(amount);
            version++;
            if (effect.Date <= asOf) captured = Capture();
            return true;
        }
        IReadOnlyList<FinanceOpenItemHistoricalPositionV1> Capture()
        {
            var answer = new List<FinanceOpenItemHistoricalPositionV1>();
            if (Available(item.PartyId, item.CompanyAccountId, out var original) && !original.IsZero)
                answer.Add(new(item.PartyId, item.CompanyAccountId, Amount(disclosure, original.Text, item.CurrencyId)));
            foreach (var position in positions.Values.OrderBy(value => new SqlGuid(value.CurrentAccountId)))
                if (FinanceExactDecimalText.TryParsePositive(position.AvailableAmountText, out var value))
                    answer.Add(new(position.CurrentPartyId, position.CurrentAccountId, Amount(disclosure, value.Text, item.CurrencyId)));
            return answer;
        }
    }

    private static bool TryHistoricalTransferSource(FinanceOpenItemRow item, FinancePartyBalanceTransferRow transfer,
        out FinanceBalanceTransferSourceFact? source)
    {
        source = null;
        if (transfer.CompanyId != item.CompanyId || transfer.Id == Guid.Empty
            || transfer.SuccessorPartyId == Guid.Empty || transfer.SuccessorAccountId == Guid.Empty || transfer.OccurredOn == default) return false;
        try
        {
            var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            var owner = JsonSerializer.Deserialize<FinancePartyBalanceTransferOwnerProofV1>(transfer.OwnerProofJson, json);
            var sources = JsonSerializer.Deserialize<FinanceBalanceTransferSourceFact[]>(transfer.AssignmentSnapshotJson, json);
            var currencies = JsonSerializer.Deserialize<FinancePartyBalanceTransferCurrencyV1[]>(transfer.CurrenciesJson, json);
            var document = JsonSerializer.Deserialize<FinancePartyBalanceTransferEvidenceV1>(transfer.EvidenceJson, json);
            if (owner is null || sources is null || currencies is null || document is null
                || sources.Any(source => source is null) || currencies.Any(currency => currency is null)
                || owner.CompanyId != item.CompanyId || owner.PredecessorPartyId != transfer.PredecessorPartyId
                || owner.PredecessorAccountId != transfer.PredecessorAccountId || owner.SuccessorPartyId != transfer.SuccessorPartyId
                || owner.SuccessorAccountId != transfer.SuccessorAccountId || !Enum.IsDefined(owner.LinkKind)
                || document.DocumentId == Guid.Empty || document.VersionNo < 1 || document.Sha256 is not { Length: 64 } hash
                || hash.Any(character => !Uri.IsHexDigit(character))
                || currencies.Select(currency => currency.CurrencyId).Distinct().Count() != currencies.Length
                || currencies.Any(currency => currency.CurrencyId == Guid.Empty || !Enum.IsDefined(currency.Side)
                    || !FinanceExactDecimalText.TryParseNonNegative(currency.Amount, out var amount)
                    || (currency.Side == PartyLedgerBalanceSide.Zero) != amount.IsZero
                    || !FinanceExactDecimalText.TryParseNonNegative(currency.OpenReceivable, out _)
                    || !FinanceExactDecimalText.TryParseNonNegative(currency.OpenPayable, out _))
                || FinancePartyBalanceTransferPolicy.SnapshotVersion(owner, currencies, sources) != transfer.SnapshotVersion) return false;
            var selected = sources.Where(source => source.Kind == FinanceBalanceAssignmentKinds.OpenItem && source.SourceId == item.Id).ToArray();
            if (selected.Length == 0) return true;
            if (selected.Length != 1) return false;
            var selectedSource = selected[0];
            if (!currencies.Any(currency => currency.CurrencyId == item.CurrencyId) || selectedSource.AllocationVersion is not null
                || selectedSource.OriginalPartyId != item.PartyId || selectedSource.OriginalAccountId != item.CompanyAccountId
                || selectedSource.CurrencyId != item.CurrencyId || !FinanceExactDecimalText.Equal(selectedSource.OriginalAmount, item.OriginalAmountText)
                || !FinanceExactDecimalText.TryParsePositive(selectedSource.AvailableAmount, out var available)
                || !FinanceExactDecimalText.TryParsePositive(item.OriginalAmountText, out var original)
                || available.CompareTo(original) > 0) return false;
            source = selectedSource;
            return true;
        }
        catch (JsonException) { return false; }
        catch (InvalidOperationException) { return false; }
    }
}
