using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// UX-04: the central adapter that adds Cari's current party presentation to a Finance list answer. It reads only the
/// party ids the authorized Finance answer already carries, through Cari's company-scoped batch read (bounded batches;
/// Cari re-checks the company and company-wide <c>counterparty.parties.read</c>). Anything Cari does not answer
/// (denied, unavailable, a missing, foreign or inactive party) leaves the display null: the list itself never fails or
/// changes because of it, and no fallback name is invented.
/// </summary>
public sealed class FinancePartyDisplayHost(ICounterpartyPartyDisplayBatchReadServiceV1 source)
{
    internal const int BatchSize = 100;

    public async Task<IReadOnlyDictionary<Guid, PartyDisplayView>> ReadAsync(Guid companyId, string actorId,
        IEnumerable<Guid> partyIds, CancellationToken cancellationToken)
    {
        var found = new Dictionary<Guid, PartyDisplayView>();
        Guid[] ids = [.. partyIds.Where(id => id != Guid.Empty).Distinct().Order()];
        foreach (var chunk in ids.Chunk(BatchSize))
        {
            CounterpartyPartyDisplayBatchReadAnswerV1? answer;
            try
            {
                answer = await source.ReadAuthorizedAsync(
                    new CounterpartyPartyDisplayBatchReadRequestV1(companyId, actorId, chunk), cancellationToken);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // Cari answers its own failures as Unavailable; anything else that escapes still leaves the list answering,
                // with no display (review A/B P3: the guarantee is the host's own, not only Cari's).
                return new Dictionary<Guid, PartyDisplayView>();
            }

            if (answer is not { Outcome: CounterpartyPartyDisplayBatchReadOutcomeV1.Found, Items: { } items })
                return new Dictionary<Guid, PartyDisplayView>();
            foreach (var item in items.Where(item => chunk.Contains(item.PartyId)))
                found[item.PartyId] = new PartyDisplayView(item.Code, item.LegalName, item.TradeName);
        }

        return found;
    }
}
