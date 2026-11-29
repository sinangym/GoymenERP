using System.Data.SqlTypes;
using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed partial class FinanceOpenItemReadService
{
    private sealed record HistoricalTransfer(FinancePartyBalanceAssignmentRow Assignment, FinancePartyBalanceTransferRow Transfer);

    // Replay only complete, untouched native positions. Every before-state fingerprint, source version and
    // retained final position must agree; a last-transfer pointer alone cannot prove a chain.
    private static bool TryHistoricalTransfers(HistoricalRow evidence, DateOnly asOf, out Guid partyId, out Guid accountId, out int transferCount)
    {
        var item = evidence.Row;
        partyId = item.PartyId; accountId = item.CompanyAccountId; transferCount = 0;
        if (item.Status != FinanceOpenItemStatuses.Open
            || !FinanceExactDecimalText.Equal(item.OriginalAmountText, item.OutstandingAmountText)) return false;
        var assignments = evidence.Transfers.Select(value => value.Assignment).DistinctBy(value => value.CurrentAccountId).ToArray();
        if (assignments.Any(position => position.CompanyId != item.CompanyId
            || position.Kind != FinanceBalanceAssignmentKinds.OpenItem || position.SourceId != item.Id
            || position.OriginalPartyId != item.PartyId || position.OriginalAccountId != item.CompanyAccountId
            || position.CurrencyId != item.CurrencyId || position.CurrentAccountId == item.CompanyAccountId)) return false;
        var facts = new List<(FinancePartyBalanceTransferRow Transfer, FinanceBalanceTransferSourceFact Source)>();
        foreach (var transfer in evidence.Transfers.Select(value => value.Transfer).DistinctBy(value => value.Id))
        {
            if (!TryHistoricalTransferSource(item, transfer, out var source)) return false;
            // Account-related transfers may concern other open items; only a retained exact source belongs to this chain.
            if (source is not null) facts.Add((transfer, source));
        }
        if (facts.Count == 0 || facts.Select(value => value.Source.SourceVersion).Distinct().Count() != facts.Count) return false;
        var positions = new Dictionary<Guid, FinancePartyBalanceAssignmentRow>();
        var currentParty = item.PartyId; var currentAccount = item.CompanyAccountId;
        DateOnly? previousDate = null;
        foreach (var (transfer, source) in facts.OrderBy(value => value.Source.SourceVersion))
        {
            if (source.SourceVersion != 1L + transferCount || source.CurrentPartyId != currentParty
                || source.CurrentAccountId != currentAccount || transfer.PredecessorPartyId != currentParty
                || transfer.PredecessorAccountId != currentAccount || transfer.SuccessorAccountId == currentAccount
                || transfer.OccurredOn < item.EconomicDate || previousDate > transfer.OccurredOn) return false;
            if (!FinanceExactDecimalText.TryParsePositive(source.AvailableAmount, out var transferred)) return false;
            positions.TryGetValue(currentAccount, out var from);
            if (source.AssignmentVersion != (from?.Version ?? 0)) return false;
            var orderedPositions = positions.Values.OrderBy(value => new SqlGuid(value.CurrentAccountId)).ToArray();
            var fingerprint = FinancePartyBalanceTransferPolicy.Hash(orderedPositions.Select(value => new
            { value.CurrentPartyId, value.CurrentAccountId, value.AvailableAmountText, value.LastTransferId, value.Version }));
            if (source.PositionFingerprint != fingerprint) return false;
            if (from is not null)
            {
                if (!FinanceExactDecimalText.Equal(from.AvailableAmountText, item.OriginalAmountText)) return false;
                from.AvailableAmountText = transferred.Subtract(transferred).Text; from.LastTransferId = transfer.Id; from.Version = checked(from.Version + 1);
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
                        || !FinanceExactDecimalText.TryParseNonNegative(to.AvailableAmountText, out var amount) || !amount.IsZero) return false;
                    to.AvailableAmountText = amount.Add(transferred).Text; to.LastTransferId = transfer.Id; to.Version = checked(to.Version + 1);
                }
            }
            else if (transfer.SuccessorPartyId != item.PartyId) return false;
            currentParty = transfer.SuccessorPartyId; currentAccount = transfer.SuccessorAccountId;
            if (transfer.OccurredOn <= asOf) { partyId = currentParty; accountId = currentAccount; }
            previousDate = transfer.OccurredOn; transferCount++;
        }
        if (item.Version != 1L + transferCount || positions.Count != assignments.Length) return false;
        return assignments.All(actual => positions.TryGetValue(actual.CurrentAccountId, out var expected)
            && actual.CurrentPartyId == expected.CurrentPartyId && actual.Version == expected.Version
            && actual.LastTransferId == expected.LastTransferId
            && FinanceExactDecimalText.Equal(actual.AvailableAmountText, expected.AvailableAmountText));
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
                || !FinanceExactDecimalText.Equal(selectedSource.AvailableAmount, item.OriginalAmountText)) return false;
            source = selectedSource;
            return true;
        }
        catch (JsonException) { return false; }
        catch (InvalidOperationException) { return false; }
    }
}
