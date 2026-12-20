using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Accounting.Infrastructure;

/// <summary>
/// İP-17 K1b (#1189 7884027915 item 3): the Cari of a non-invoice journal's source document, read through the Finance owner's
/// authorized contract, never its tables. The source kind is named by Accounting's own active approved package (the same
/// catalog the normal journal was drafted from). Only a recorded manual receipt (<c>finance.manual-receipt.recorded.v1</c>,
/// tahsilat) carries a party in its contract (<see cref="SourceSummary.PartyId"/>); every other kind (expense payment, cash
/// transfer, cash exchange, credit movement) or an unnamed source answers a null party, so its Cari line is queued
/// <c>counterparty_unresolved</c> and never guessed. A denied or unavailable Finance read refuses the command (fail-closed):
/// an unreadable source is never mistaken for one without a Cari.
/// </summary>
public sealed class FinanceMikroSourcePartyReaderV1(
    IApprovedNormalJournalSourceKindCatalogV1 kinds,
    IManualReceiptService receipts,
    ICompanyContext company,
    ICurrentUser user,
    ICorrelationContext correlation) : IAccountingMikroSourcePartyReaderV1
{
    public async Task<AccountingMikroSourcePartyAnswerV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> sourceIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        if (!Current(companyId, out var actor) || !correlation.IsResolved)
            return new(AccountingMikroPartyCodeOutcomeV1.Denied, []);
        var items = new List<AccountingMikroSourcePartyV1>(sourceIds.Count);
        foreach (var sourceId in sourceIds.Distinct())
        {
            if (sourceId == Guid.Empty)
            {
                items.Add(new(sourceId, null, KindNamed: false));
                continue;
            }

            var kind = await kinds.ResolveKindAsync(companyId, sourceId, cancellationToken);
            if (!Same(companyId, actor)) return new(AccountingMikroPartyCodeOutcomeV1.Denied, []);
            if (kind != NormalJournalSourceKindsV1.RecordedManualReceipt)
            {
                // A named kind without a party contract (expense payment, transfer…) or an unnamed one (K1c: kind not named).
                items.Add(new(sourceId, null, KindNamed: kind is not null, Kind: kind));
                continue;
            }

            ReadResult<SourceDetail> result;
            try
            {
                result = await receipts.DetailAuthorizedAsync(
                    new FinanceContext(companyId, actor, correlation.CorrelationId, correlation.CausationId),
                    new SourceDetailRequest(sourceId), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                return new(AccountingMikroPartyCodeOutcomeV1.Unavailable, []);
            }

            if (!Same(companyId, actor)) return new(AccountingMikroPartyCodeOutcomeV1.Denied, []);
            switch (result.Outcome)
            {
                case ReadOutcome.Found when result.Resource is { Source: { } source } && source.Id == sourceId
                    && source.CompanyId == companyId && source.PartyId != Guid.Empty:
                    items.Add(new(sourceId, source.PartyId, Kind: kind));
                    break;
                case ReadOutcome.Found:
                    return new(AccountingMikroPartyCodeOutcomeV1.Unavailable, []);
                case ReadOutcome.NotFound:
                    items.Add(new(sourceId, null, Kind: kind));
                    break;
                case ReadOutcome.Denied:
                    return new(AccountingMikroPartyCodeOutcomeV1.Denied, []);
                default:
                    return new(AccountingMikroPartyCodeOutcomeV1.Unavailable, []);
            }
        }

        return new(AccountingMikroPartyCodeOutcomeV1.Found, items);
    }

    private bool Current(Guid companyId, out string actor)
    {
        actor = user.UserId ?? string.Empty;
        return companyId != Guid.Empty && company.IsResolved && company.CompanyId == companyId && user.IsAuthenticated
            && user.CanAccessCompany(companyId) && Guid.TryParse(actor, out var id) && id != Guid.Empty;
    }

    private bool Same(Guid companyId, string actor) =>
        Current(companyId, out var current) && string.Equals(actor, current, StringComparison.Ordinal);
}
