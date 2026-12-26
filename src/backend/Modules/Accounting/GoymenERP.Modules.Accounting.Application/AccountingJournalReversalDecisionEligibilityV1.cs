namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// S9p lockout: why a Finance-rejection reversal cannot be decided, as fixed codes only. A caller the
/// maker/checker rules exclude reads <c>excluded_actor:&lt;qualifier&gt;</c> (which role of the record they hold, never anyone's
/// name or id); a record nobody may decide any more (every company-wide holder of the decision permission is excluded) reads
/// <see cref="NoEligibleApprover"/>. Hints only: the commands check again; nothing passes automatically or by time, and no
/// exclusion is relaxed. A refused decision of an excluded actor answers 422
/// <see cref="AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired"/> with the same <c>excluded_actor:&lt;qualifier&gt;</c>
/// as its <c>field</c>.
/// </summary>
public static class AccountingJournalReversalDecisionEligibilityV1
{
    public const string ExcludedActorPrefix = "excluded_actor:";
    public const string NoEligibleApprover = "no_eligible_approver";

    public const string Proposer = "proposer";
    public const string FirstApprover = "first_approver";
    public const string Rejecter = "rejecter";
    public const string Recorder = "recorder";
    public const string OriginalRecorder = "original_recorder";
    public const string OriginalPreparer = "original_preparer";
    public const string ReversalPreparer = "reversal_preparer";

    /// <summary>Every <c>excluded_actor:&lt;qualifier&gt;</c> code, in the order a person holding several roles is named.</summary>
    public static IReadOnlyList<string> ExcludedActorCodes { get; } =
        [.. new[] { Rejecter, Recorder, OriginalRecorder, OriginalPreparer, ReversalPreparer, FirstApprover, Proposer }
            .Select(qualifier => ExcludedActorPrefix + qualifier)];

    /// <summary>The <c>excluded_actor:&lt;qualifier&gt;</c> code of <paramref name="actor"/>, or null when the record does not exclude them.</summary>
    public static string? ExcludedAs(Guid actor, AccountingJournalReversalDecidersV1 people)
    {
        ArgumentNullException.ThrowIfNull(people);
        if (actor == Guid.Empty) return null;
        // The Finance roles first: the rejecter is also the proposal's preparer (FNS-D237) and is named as the rejecter.
        var qualifier = actor == people.RejectedBy ? Rejecter
            : actor == people.RecordedBy ? Recorder
            : actor == people.OriginalRecordedBy || actor == people.ReversesRecordedBy ? OriginalRecorder
            : actor == people.OriginalPreparedBy || actor == people.ReversesPreparedBy ? OriginalPreparer
            : actor == people.ReversalPreparedBy ? ReversalPreparer
            : actor == people.FirstApprover ? FirstApprover
            : actor == people.ProposedBy ? Proposer
            : null;
        return qualifier is null ? null : ExcludedActorPrefix + qualifier;
    }

    /// <summary>
    /// The people the Finance roles of the record exclude (rejecter, recorder, original recorder and preparer, the reversed
    /// movement's recorder and preparer, the reversal's preparer): the same roles <see cref="ExcludedAs"/> names, without the
    /// proposer and the first approver (Onaylarım lists the proposer as the preparer and the first approver is not known while
    /// the proposal is pending). Unset roles are left out; an empty id is kept so a caller can refuse a malformed record.
    /// Distinct, in no particular order; server-side only.
    /// </summary>
    public static IReadOnlyList<Guid> FinancePeople(AccountingJournalReversalDecidersV1 people)
    {
        ArgumentNullException.ThrowIfNull(people);
        return new Guid?[]
            {
                people.RejectedBy, people.RecordedBy, people.OriginalRecordedBy, people.OriginalPreparedBy,
                people.ReversesRecordedBy, people.ReversesPreparedBy, people.ReversalPreparedBy,
            }
            .Where(person => person.HasValue).Select(person => person!.Value).Distinct().ToArray();
    }

    /// <summary>
    /// <see cref="NoEligibleApprover"/> when no company-wide holder of the decision permission is left after the exclusions; null
    /// when one is, or when the holders are unknown (<paramref name="companyWideHolders"/> null: never a guessed lockout).
    /// </summary>
    public static string? Lockout(IReadOnlyCollection<Guid>? companyWideHolders, AccountingJournalReversalDecidersV1 people) =>
        companyWideHolders is null || companyWideHolders.Any(holder => holder != Guid.Empty && ExcludedAs(holder, people) is null)
            ? null : NoEligibleApprover;
}

/// <summary>The people a Finance-rejection reversal's decision excludes (FNS-D235/D237/D238); server-side only, never published.</summary>
public sealed record AccountingJournalReversalDecidersV1(Guid ProposedBy, Guid? FirstApprover, Guid RejectedBy, Guid RecordedBy,
    Guid? OriginalRecordedBy, Guid? OriginalPreparedBy, Guid? ReversesRecordedBy, Guid? ReversesPreparedBy, Guid? ReversalPreparedBy);

/// <summary>
/// The company-wide holders of one decision permission now (D11: only a company-wide grant decides), for the lockout code. The
/// host answers it from Identity's permission holder list; null is unavailable (the lockout code is then left out).
/// </summary>
public interface IAccountingDecisionHolderReadV1
{
    Task<IReadOnlyList<Guid>?> CompanyWideHoldersAsync(Guid companyId, string permission, CancellationToken cancellationToken = default);
}
