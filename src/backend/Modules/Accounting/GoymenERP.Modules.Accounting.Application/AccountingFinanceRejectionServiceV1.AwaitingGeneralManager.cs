using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// FNS-D238 (S26b): one reversal proposal the Accounting Manager approved and that waits for the General Manager.
/// <c>Kind</c> names the source of the step (<see cref="AccountingJournalReversalAwaitingGeneralManagerKindsV1"/>; S26c adds
/// normal drafts, general reversals and the virman journal). <c>TotalDebit</c> is the step's recorded total debit (the fact the rule compared), invariant decimal text in
/// the journal's own currency (<c>CurrencyId</c>). <c>CanDecide</c> answers for the caller: false when the caller is the
/// Finance rejecter or recorder, the proposer or the Accounting Manager who approved first
/// (<see cref="AccountingGeneralManagerApprovalPolicyV1.MayDecide"/>); it is a hint, the decision command checks again.
/// <para>
/// <c>CurrencyCode</c> (UX contract) is the Settings owner's code for <c>CurrencyId</c>, a label only (the id stays the identity),
/// resolved exactly like <see cref="AccountingFinanceRejectionReversalCandidateV1.CurrencyCode"/>: through the existing
/// <c>ISettingsMoneyCandidateReader</c> port, null when the owner's candidate list does not name that currency; an unreadable or
/// malformed candidate list fails the read closed (503), never a guessed code.
/// </para>
/// <para>
/// S9p lockout (fixed codes, <see cref="AccountingJournalReversalDecisionEligibilityV1"/>): <c>CannotDecideReason</c> is the
/// caller's <c>excluded_actor:&lt;qualifier&gt;</c> when <c>CanDecide</c> is false (null otherwise); <c>LockoutReason</c> is
/// <c>no_eligible_approver</c> when no company-wide holder of <c>accounting.journal.gm-approve</c> is left after the exclusions,
/// null when one is or when the holders cannot be read. No name or other person's id is published.
/// </para>
/// </summary>
public sealed record AccountingJournalReversalAwaitingGeneralManagerItemV1(string Kind, Guid ProposalId, int Version,
    DateOnly AccountingDate, DateOnly TransactionDate, string TotalDebit, Guid CurrencyId, string? Reason, Guid ProposedBy,
    Guid ManagerApprovedBy, DateTimeOffset ManagerApprovedAtUtc, Guid? FinanceRejectionEventId, bool CanDecide,
    string? CurrencyCode = null, string? CannotDecideReason = null, string? LockoutReason = null)
{
    /// <summary>Server-side only: the people the decision excludes, for the lockout code.</summary>
    [JsonIgnore] public AccountingJournalReversalDecidersV1? Deciders { get; init; }
}

public sealed record AccountingJournalReversalAwaitingGeneralManagerListV1(Guid CompanyId,
    IReadOnlyList<AccountingJournalReversalAwaitingGeneralManagerItemV1> Items);

public static class AccountingJournalReversalAwaitingGeneralManagerKindsV1
{
    /// <summary>A journal reversal proposal linked to a Finance rejection (S9a/S26b).</summary>
    public const string FinanceRejectionReversal = "FinanceRejectionReversal";

    /// <summary>S26c: a journal reversal proposal no Finance rejection names (FNS-D136).</summary>
    public const string GeneralReversal = "GeneralReversal";

    /// <summary>
    /// S26c: a manual normal journal draft (no Finance source behind it) the Accounting Manager approved (<c>ProposalId</c> is
    /// the draft id, <c>ProposedBy</c> its preparer, <c>Reason</c> null: a draft has none). Finance source drafts other than the
    /// virman journal never wait for the General Manager. Decided at <c>/normal-journal-drafts/{id}/general-manager-*</c>.
    /// </summary>
    public const string NormalJournalDraft = "NormalJournalDraft";

    /// <summary>S26c: the virman journal: a normal draft of a recorded Finance cash transfer (posting purpose finance.cash-transfer).</summary>
    public const string CashTransferJournal = "CashTransferJournal";
}

public sealed partial class AccountingFinanceRejectionServiceV1
{
    /// <summary>
    /// Read-only (FNS-D238): the company's reversal proposals waiting for the General Manager, oldest manager approval first.
    /// Needs <c>accounting.journal.gm-approve</c> company-wide (the permission of the decision itself; no new permission).
    /// </summary>
    public async Task<AccountingApiResult<AccountingJournalReversalAwaitingGeneralManagerListV1>> ListAwaitingGeneralManagerAsync(
        CancellationToken cancellationToken = default)
    {
        if (!Capture(out var companyId, out var actor, out var actorText)) return Denied<AccountingJournalReversalAwaitingGeneralManagerListV1>();
        var permission = AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove;
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken))
            return Denied<AccountingJournalReversalAwaitingGeneralManagerListV1>();
        AccountingJournalReversalAwaitingGeneralManagerListV1 list;
        try { list = await store.ListAwaitingGeneralManagerAsync(actor, cancellationToken); }
        catch (AccountingStoreException) { return new(AccountingApiStatus.Unavailable, null, false, null); }
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken))
            return Denied<AccountingJournalReversalAwaitingGeneralManagerListV1>();
        if (list.CompanyId != companyId) return Denied<AccountingJournalReversalAwaitingGeneralManagerListV1>();
        if (list.Items.Count > 0 && holders is not null)
        {
            // S9p lockout: one read of who holds the decision permission company-wide; only a yes/no per item leaves.
            var companyWide = await holders.CompanyWideHoldersAsync(companyId, permission, cancellationToken);
            if (!await Allowed(permission, companyId, actor, actorText, cancellationToken))
                return Denied<AccountingJournalReversalAwaitingGeneralManagerListV1>();
            list = list with { Items = [.. list.Items.Select(item => item.Deciders is { } people
                ? item with { LockoutReason = AccountingJournalReversalDecisionEligibilityV1.Lockout(companyWide, people) } : item)] };
        }
        return new(AccountingApiStatus.Ok, list, false, null);
    }
}
