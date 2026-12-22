using GoymenERP.Modules.Accounting.Domain.Posting;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// AG-078: at approval the source is read again and the draft must still total its exact amount. A draft prepared before that rule
/// existed, or whose source changed, posts nothing. An unreadable or withdrawn source refuses the approval; a source without an exact
/// amount and a draft that did not come through the public source route are not constrained here.
/// </summary>
internal static class NormalJournalDraftApprovalSourceV1
{
    /// <summary>Only a draft made through the public source route names a source that can be read again.</summary>
    internal static bool Applies(NormalJournalDraftRecordV1 draft) => draft.Request.Consumer == NormalJournalDraftPublicServiceV1.Consumer;

    /// <summary>Null when the approval may continue; otherwise its refusal.</summary>
    internal static async Task<AccountingApiResult<NormalJournalDraftViewV1>?> RefuseAsync(
        INormalJournalDraftServerSourceProviderV1 sources, NormalJournalDraftRecordV1 draft, CancellationToken cancellationToken)
    {
        var source = await sources.ResolveAsync(draft.CompanyId, draft.Request.Source.SourceId, cancellationToken);
        if (source is null)
        {
            return new(AccountingApiStatus.Unavailable, null, false, null);
        }

        if (source.ExactSourceAmount is null && source.ExactSourceLines is null)
        {
            return null;
        }

        var total = 0m;
        if (source.ExactSourceAmount is { } exact && !NormalJournalDraftSourcePreparationV1.TryExactAmount(exact, out total))
        {
            return new(AccountingApiStatus.Unavailable, null, false, null);
        }

        var lines = draft.Request.Lines;
        var matches = source.CurrencyId == draft.Request.CurrencyId
            && (source.ExactSourceAmount is null || Totals(PostingSide.Debit) && Totals(PostingSide.Credit))
            && (source.ExactSourceLines is not { } expected || NormalJournalExactSourceAmountsV1.Matches(expected, lines));
        return matches
            ? null
            : new(AccountingApiStatus.Unprocessable, null, false, NormalJournalDraftPreparationCodesV1.SourceAmountMismatch);

        bool Totals(PostingSide side) =>
            NormalJournalExactSourceAmountsV1.TotalMatches(lines.Where(line => line.Side == side).Select(line => line.Amount ?? 0m), total);
    }
}
