using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// One posted journal of a rejected source that an accountant may name in the S9a-2 command (<c>journalId</c>).
/// <c>TotalDebit</c> is invariant decimal text in the journal's own currency. <c>AlreadyReversedOrProposed</c> marks a
/// journal the command would refuse (a reversal or a pending/approved reversal proposal already stands). <c>Kind</c> is the
/// journal kind (Original, Correction…). Journals are append-only, so there is no version to carry.
/// <para>
/// <c>CurrencyCode</c> (UX contract) is the Settings owner's code for <c>CurrencyId</c>, a label only (the id stays the
/// identity), read through the existing <c>ISettingsMoneyCandidateReader</c> port; null when the owner's candidate list does
/// not name that currency. An unreadable or malformed candidate list fails the read closed (503), never a guessed code.
/// </para>
/// </summary>
public sealed record AccountingFinanceRejectionReversalCandidateV1(Guid JournalId, string Kind, Guid PeriodId, DateOnly TransactionDate,
    DateOnly AccountingDate, Guid CurrencyId, string TotalDebit, string PostingPurpose, bool AlreadyReversedOrProposed,
    string? CurrencyCode = null);

public sealed record AccountingFinanceRejectionReversalCandidatesV1(Guid CompanyId, Guid EventId,
    IReadOnlyList<AccountingFinanceRejectionReversalCandidateV1> Items);

public sealed partial class AccountingFinanceRejectionServiceV1
{
    /// <summary>Read-only: the choice list for a rejection in review (UX request); the system still picks nothing.</summary>
    public async Task<AccountingApiResult<AccountingFinanceRejectionReversalCandidatesV1>> ListCandidatesAsync(Guid eventId,
        CancellationToken cancellationToken = default)
    {
        if (eventId == Guid.Empty) return new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid);
        if (!Capture(out var companyId, out var actor, out var actorText)) return Denied<AccountingFinanceRejectionReversalCandidatesV1>();
        var permission = ErpPermissions.AccountingJournalsRead;
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken))
            return Denied<AccountingFinanceRejectionReversalCandidatesV1>();
        AccountingFinanceRejectionReversalCandidatesV1? candidates;
        try { candidates = await store.ListFinanceRejectionReversalCandidatesAsync(eventId, cancellationToken); }
        catch (AccountingStoreException) { return new(AccountingApiStatus.Unavailable, null, false, null); }
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken))
            return Denied<AccountingFinanceRejectionReversalCandidatesV1>();
        if (candidates is null) return new(AccountingApiStatus.NotFound, null, false, null);
        if (candidates.CompanyId != companyId) return Denied<AccountingFinanceRejectionReversalCandidatesV1>();
        return new(AccountingApiStatus.Ok, candidates, false, null);
    }
}
