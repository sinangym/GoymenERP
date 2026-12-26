using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// D list finding: the customer names of one list page (quotes, requests, invoices, customer returns), read from the Cari owner's
/// authorized presentation (<see cref="ISalesPartyDisplaySourceV1"/>, the order list's source) in batches of at most
/// <see cref="MaximumBatchSize"/> distinct parties. The names are information beside the page, never part of it:
/// <list type="bullet">
/// <item>a party the owner does not present is simply absent — that row shows the
/// party identity, every other row keeps its name;</item>
/// <item>a batch whose owner fails or is unavailable loses only that batch's names;</item>
/// <item>an owner that is not composed or denies the caller, or answers a party it was not asked, a repeat or a blank name, gives
/// <c>null</c> (no names at all) — the list itself is never refused for a name (unlike the order list).</item>
/// </list>
/// The caller fences its own authority after the read (a lost permission stays its 401/403).
/// </summary>
public static class SalesListPartyDisplays
{
    /// <summary>The most distinct parties one batch asks (the Cari batch bound the order list uses).</summary>
    public const int MaximumBatchSize = 100;

    public static async Task<IReadOnlyList<SalesPartyDisplayV1>?> ReadAsync(ISalesPartyDisplaySourceV1? source, Guid companyId,
        string actorId, IEnumerable<Guid> partyIds, CancellationToken cancellationToken)
    {
        var ids = partyIds.Distinct().ToArray();
        if (source is null || ids.Length < 1 || ids.Any(id => id == Guid.Empty) || companyId == Guid.Empty
            || string.IsNullOrWhiteSpace(actorId))
        {
            return null;
        }

        var names = new List<SalesPartyDisplayV1>(ids.Length);
        foreach (var batch in ids.Chunk(MaximumBatchSize))
        {
            SalesPartyDisplayBatchAnswerV1? answer;
            try
            {
                answer = await source.GetAuthorizedBatchAsync(new SalesPartyDisplayBatchRequestV1(companyId, actorId, batch), cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                continue;
            }

            if (answer is { Outcome: SalesPartyDisplayBatchOutcomeV1.Denied })
            {
                return null;
            }

            if (answer is not { Outcome: SalesPartyDisplayBatchOutcomeV1.Success, Items: { } items })
            {
                continue;
            }

            var requested = batch.ToHashSet();
            var seen = new HashSet<Guid>();
            foreach (var item in items)
            {
                if (item is null || !requested.Contains(item.PartyId) || !seen.Add(item.PartyId)
                    || string.IsNullOrWhiteSpace(item.Code) || string.IsNullOrWhiteSpace(item.LegalName)
                    || item.TradeName is not null && string.IsNullOrWhiteSpace(item.TradeName))
                {
                    return null;
                }
            }

            names.AddRange(items);
        }

        return names.Count == 0 ? null : [.. names.OrderBy(item => item.PartyId)];
    }
}
