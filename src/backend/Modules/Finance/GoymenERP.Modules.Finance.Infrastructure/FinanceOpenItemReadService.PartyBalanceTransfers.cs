using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed partial class FinanceOpenItemReadService
{
    private sealed record HistoricalTransfer(FinancePartyBalanceAssignmentRow Assignment, FinancePartyBalanceTransferRow Transfer);

    // One complete original position, its first native transfer and no other economic effects. Multiple/partial/chained
    // positions need a complete dated position projection; a last-transfer pointer never proves that broader history.
    private static bool TryHistoricalFirstTransfer(HistoricalRow evidence, DateOnly asOf, out Guid partyId, out Guid accountId)
    {
        var item = evidence.Row;
        partyId = item.PartyId; accountId = item.CompanyAccountId;
        if (evidence.Transfers.Count != 1 || item.Version != 2 || item.Status != FinanceOpenItemStatuses.Open
            || !FinanceExactDecimalText.Equal(item.OriginalAmountText, item.OutstandingAmountText)) return false;
        var proof = evidence.Transfers[0]; var position = proof.Assignment; var transfer = proof.Transfer;
        if (position.CompanyId != item.CompanyId || transfer.CompanyId != item.CompanyId || transfer.Id == Guid.Empty
            || position.Kind != FinanceBalanceAssignmentKinds.OpenItem || position.SourceId != item.Id
            || position.OriginalPartyId != item.PartyId || position.OriginalAccountId != item.CompanyAccountId
            || position.CurrencyId != item.CurrencyId || position.LastTransferId != transfer.Id || position.Version != 1
            || !FinanceExactDecimalText.Equal(position.AvailableAmountText, item.OriginalAmountText)
            || transfer.PredecessorPartyId != item.PartyId || transfer.PredecessorAccountId != item.CompanyAccountId
            || transfer.SuccessorPartyId == Guid.Empty || transfer.SuccessorAccountId == Guid.Empty
            || position.CurrentPartyId != transfer.SuccessorPartyId || position.CurrentAccountId != transfer.SuccessorAccountId
            || transfer.OccurredOn == default) return false;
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
                || !currencies.Any(currency => currency.CurrencyId == item.CurrencyId)
                || FinancePartyBalanceTransferPolicy.SnapshotVersion(owner, currencies, sources) != transfer.SnapshotVersion) return false;
            var selected = sources.Where(source => source.Kind == FinanceBalanceAssignmentKinds.OpenItem && source.SourceId == item.Id).ToArray();
            if (selected.Length != 1) return false;
            var selectedSource = selected[0];
            if (selectedSource.SourceVersion != 1 || selectedSource.AllocationVersion is not null || selectedSource.AssignmentVersion != 0
                || selectedSource.OriginalPartyId != item.PartyId || selectedSource.OriginalAccountId != item.CompanyAccountId
                || selectedSource.CurrentPartyId != item.PartyId || selectedSource.CurrentAccountId != item.CompanyAccountId
                || selectedSource.CurrencyId != item.CurrencyId || !FinanceExactDecimalText.Equal(selectedSource.OriginalAmount, item.OriginalAmountText)
                || !FinanceExactDecimalText.Equal(selectedSource.AvailableAmount, item.OriginalAmountText)
                || selectedSource.PositionFingerprint != FinancePartyBalanceTransferPolicy.Hash(Array.Empty<object>())) return false;
        }
        catch (JsonException) { return false; }
        catch (InvalidOperationException) { return false; }
        if (transfer.OccurredOn <= asOf) { partyId = transfer.SuccessorPartyId; accountId = transfer.SuccessorAccountId; }
        return true;
    }
}
