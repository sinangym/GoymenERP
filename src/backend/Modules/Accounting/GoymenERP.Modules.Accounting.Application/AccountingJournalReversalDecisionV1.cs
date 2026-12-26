using System.Text.Json.Serialization;
using GoymenERP.Modules.Accounting.Domain;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>Purpose-only approval disclosure; no general journal or amount read permission is granted.</summary>
public interface IAccountingJournalReversalDecisionReadV1
{
    Task<AccountingApiResult<AccountingJournalReversalDecisionDetailV1>> ReadDecisionAsync(Guid proposalId,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken = default);
}
/// <summary>
/// The decision preview. S9p lockout (<see cref="AccountingJournalReversalDecisionEligibilityV1"/>): for a pending
/// Finance-rejection reversal <c>CanDecide</c> is false for a caller its exclusions name, with that caller's fixed
/// <c>excluded_actor:&lt;qualifier&gt;</c> in <c>CannotDecideReason</c>; <c>LockoutReason</c> is <c>no_eligible_approver</c> when
/// no company-wide holder of the approval permission is left after the exclusions (null when one is or the holders are unknown).
/// Hints only; the decision checks again. Outside the digests.
/// </summary>
public sealed record AccountingJournalReversalDecisionDetailV1(AccountingJournalReversalProposalViewV1 Proposal,
    string SourceFactsDigest, string PreviewDigest, bool CanDecide = true, string? CannotDecideReason = null,
    string? LockoutReason = null)
{
    [JsonIgnore] public Guid? CancellationSourceActorId { get; init; }
    [JsonIgnore] public bool CancellationSourceActorProofEstablished { get; init; }
    /// <summary>Onaylarım: the Finance-rejection reversal's excluded people (<see cref="AccountingJournalReversalDecisionEligibilityV1.FinancePeople"/>); null when the proposal has no Finance link.</summary>
    [JsonIgnore] public IReadOnlyList<Guid>? FinanceExcludedPeople { get; init; }
    /// <summary>True when the store could not establish the Finance link (several or malformed rows): Onaylarım refuses.</summary>
    [JsonIgnore] public bool FinanceExcludedPeopleUnestablished { get; init; }
}
public sealed record AccountingJournalReversalApprovalReceiptV1(Guid CompanyId, Guid ProposalId, Guid SourceJournalId,
    Guid ReversalJournalId, Guid PeriodId, string CommandName, string IdempotencyKeyHash, string PayloadHash,
    Guid ActorId, int ExpectedVersion, int ResultVersion, string OriginalCorrelationId, DateTimeOffset ApprovedAtUtc,
    string SourceFactsDigest, string OriginalResultDigest)
{
    [JsonIgnore] public Guid? CancellationSourceActorId { get; init; }
    [JsonIgnore] public bool CancellationSourceActorProofEstablished { get; init; }
    /// <summary>Onaylarım: the Finance-rejection reversal's excluded people (<see cref="AccountingJournalReversalDecisionEligibilityV1.FinancePeople"/>); null when the proposal has no Finance link.</summary>
    [JsonIgnore] public IReadOnlyList<Guid>? FinanceExcludedPeople { get; init; }
    /// <summary>True when the store could not establish the Finance link (several or malformed rows): Onaylarım refuses.</summary>
    [JsonIgnore] public bool FinanceExcludedPeopleUnestablished { get; init; }
}
/// <summary>
/// S26b: the Accounting Manager's approval that stored <c>AwaitingGeneralManager</c> (no journal; one waiting General Manager
/// step). The receipt binds the recorded approval command to the waiting step's manager; Onaylarım accepts it as a saved
/// decision whose next step is the General Manager's.
/// </summary>
public sealed record AccountingJournalReversalWaitingReceiptV1(Guid CompanyId, Guid ProposalId, Guid SourceJournalId,
    Guid PeriodId, string CommandName, string IdempotencyKeyHash, string PayloadHash, Guid ActorId, int ExpectedVersion,
    int ResultVersion, string OriginalCorrelationId, DateTimeOffset ManagerApprovedAtUtc, string SourceFactsDigest,
    string OriginalResultDigest)
{
    [JsonIgnore] public Guid? CancellationSourceActorId { get; init; }
    [JsonIgnore] public bool CancellationSourceActorProofEstablished { get; init; }
    /// <summary>Onaylarım: the Finance-rejection reversal's excluded people (<see cref="AccountingJournalReversalDecisionEligibilityV1.FinancePeople"/>); null when the proposal has no Finance link.</summary>
    [JsonIgnore] public IReadOnlyList<Guid>? FinanceExcludedPeople { get; init; }
    /// <summary>True when the store could not establish the Finance link (several or malformed rows): Onaylarım refuses.</summary>
    [JsonIgnore] public bool FinanceExcludedPeopleUnestablished { get; init; }
}
/// <summary>S26b: the single waiting General Manager step of a status-4 proposal (who approved first and when).</summary>
public sealed record AccountingJournalReversalWaitingStepV1(Guid ManagerApprovedBy, DateTimeOffset ManagerApprovedAtUtc);
public sealed record AccountingJournalReversalDecisionSourceV1(AccountingJournalReversalProposalV1 Proposal,
    bool SourceJournalExists, bool ReversalJournalBound, string? ReversalCorrelationId, Guid? CancellationSourceActorId)
{
    /// <summary>Set only for an <c>AwaitingGeneralManager</c> proposal with exactly one waiting step.</summary>
    public AccountingJournalReversalWaitingStepV1? WaitingStep { get; init; }

    /// <summary>S9p lockout: set only for a Finance-rejection reversal (its excluded people; never published).</summary>
    public AccountingJournalReversalDecidersV1? FinanceDeciders { get; init; }

    /// <summary>
    /// Set when the proposal's Finance link cannot be established for Onaylarım: several linked rows, or a linked row whose
    /// company, proposal, status or person columns break the schema's rules. The native screen keeps its own reading.
    /// </summary>
    public bool FinanceDecidersUnestablished { get; init; }
}
public interface IAccountingJournalReversalDecisionStoreV1
{
    Task<AccountingJournalReversalDecisionSourceV1?> ReadJournalReversalDecisionAsync(Guid proposalId,
        Func<CancellationToken, Task> freshFence, CancellationToken cancellationToken = default);
}
