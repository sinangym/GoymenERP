using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

// Peşin müşteri kuralı, Adım 1.
// The account's working terms ("çalışma şekli"): NotSelected, Credit (Vadeli) or Cash (Peşin). It is kept apart from the
// credit limit, per company account (cari hesap) and one value for every currency. It moves no money.
//
// - No default: an account without an approved record is NotSelected (never Credit).
// - Authority: a holder of finance.credit-limits.approve decides it in ONE step (as FNS-D27a (1) for the limit); a holder of
//   only finance.credit-limits.propose proposes, and an approver other than the proposer approves or rejects the proposal.
//   No mandatory second approval and no new permission name.
// - Versioned and audited: every approved record takes the next account revision (unique per account) and its audit event
//   names who, when, the reason and the source (direct, proposal or the credit limit opening file).
// - A credit limit is written (set directly, proposed, approved, or applied from the opening file) only while the account
//   is Credit; it is checked again at approval. Removing a limit is always allowed ("no limit" is never more permissive).
// - Credit → Cash is refused while the account has a live (approved, set) limit or a pending limit proposal; the limit is
//   removed and the proposal decided first. A limit write and a change to Cash racing each other: only one wins (the limit
//   write bumps the effective working terms record's fence under its concurrency token).

/// <summary>The working terms as the HTTP contract names them.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PartyWorkingTerms>))]
public enum PartyWorkingTerms { NotSelected, Credit, Cash }

[JsonConverter(typeof(JsonStringEnumConverter<PartyWorkingTermsStatus>))]
public enum PartyWorkingTermsStatus { Proposed, Approved, Rejected, Superseded }

/// <summary>Where an approved record came from: an approver's one step, an approved proposal, or the opening file.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PartyWorkingTermsSource>))]
public enum PartyWorkingTermsSource { Direct, Proposal, OpeningBatch }

/// <summary>The closed refusal codes the working terms rule adds (working terms commands and the limit writes).</summary>
public static class PartyWorkingTermsCodesV1
{
    /// <summary>The requested working terms is not Credit or Cash (NotSelected is not a choice).</summary>
    public const string TermsInvalid = "working_terms_invalid";

    /// <summary>The account already has these working terms.</summary>
    public const string Unchanged = "working_terms_unchanged";

    /// <summary>A working terms proposal is already pending for the account.</summary>
    public const string ProposalPending = "working_terms_proposal_pending";

    public const string ProposalNotFound = "working_terms_proposal_not_found";
    public const string NotProposed = "working_terms_not_proposed";

    /// <summary>The account's working terms moved since the proposal was made; it can only be rejected.</summary>
    public const string RevisionStale = "working_terms_revision_stale";

    /// <summary>Credit → Cash refused: the account has a live (approved, set) credit limit. Remove it first.</summary>
    public const string CashHasCreditLimit = "working_terms_cash_has_credit_limit";

    /// <summary>Credit → Cash refused: a credit limit proposal is pending for the account. Decide it first.</summary>
    public const string CashHasLimitProposal = "working_terms_cash_has_limit_proposal";

    /// <summary>A credit limit write on an account whose working terms are not selected.</summary>
    public const string LimitWorkingTermsNotSelected = "credit_limit_working_terms_not_selected";

    /// <summary>A credit limit write on a Cash (Peşin) account: a cash customer gets no limit.</summary>
    public const string LimitWorkingTermsCash = "credit_limit_working_terms_cash";
}

// ExpectedRevision is the ACCOUNT's working terms revision: "0" before the first approved record.
public sealed record PartyWorkingTermsSetRequest(Guid PartyId, Guid CompanyAccountId, PartyWorkingTerms Terms, string Reason,
    string ExpectedRevision);

public sealed record PartyWorkingTermsProposeRequest(Guid PartyId, Guid CompanyAccountId, PartyWorkingTerms Terms, string Reason,
    string ExpectedRevision);

public sealed record PartyWorkingTermsApproveRequest(Guid ProposalId, string ExpectedVersion);

public sealed record PartyWorkingTermsRejectRequest(Guid ProposalId, string ExpectedVersion, string Reason);

// One record of an account's working terms history. No actor id is disclosed.
public sealed record PartyWorkingTermsRecordView(
    Guid Id,
    Guid CompanyId,
    Guid PartyId,
    Guid CompanyAccountId,
    PartyWorkingTerms Terms,
    PartyWorkingTermsStatus Status,
    PartyWorkingTermsSource Source,
    string Reason,
    string? Revision,
    string? RejectionReason,
    DateTimeOffset ProposedAtUtc,
    DateTimeOffset? DecidedAtUtc,
    DateTimeOffset? SupersededAtUtc,
    string Version);

// The account's working terms (NotSelected while nothing was approved), its effective record, its pending proposal (shown
// only to a caller who may propose or approve), the revision the next change must name and whether the pending proposal is
// the caller's own.
public sealed record PartyWorkingTermsAccountView(
    Guid CompanyId,
    Guid PartyId,
    Guid CompanyAccountId,
    PartyWorkingTerms Terms,
    PartyWorkingTermsRecordView? Effective,
    PartyWorkingTermsRecordView? Pending,
    string Revision,
    bool IsOwnPending);

public sealed record PartyWorkingTermsCommandResult(CommandOutcome Outcome, PartyWorkingTermsRecordView? Resource,
    bool IsReplay, string OriginalCorrelationId, IReadOnlyList<ValidationIssue> Issues);

// Every command checks fresh company/action authority, including a replay. The approve/reject bodies are the credit limit
// master's (PartyCreditLimitApprovalBody, PartyCreditLimitRejectionBody): the same shape.
public interface IFinancePartyWorkingTermsMaster
{
    // finance.credit-limits.approve: approved at once (one step).
    Task<PartyWorkingTermsCommandResult> SetAsync(FinanceContext context, CommandMetadata metadata,
        PartyWorkingTermsSetRequest request, CancellationToken cancellationToken);

    // finance.credit-limits.propose: nothing changes until an approver other than the proposer approves.
    Task<PartyWorkingTermsCommandResult> ProposeAsync(FinanceContext context, CommandMetadata metadata,
        PartyWorkingTermsProposeRequest request, CancellationToken cancellationToken);

    Task<PartyWorkingTermsCommandResult> ApproveAsync(FinanceContext context, CommandMetadata metadata,
        PartyWorkingTermsApproveRequest request, CancellationToken cancellationToken);

    Task<PartyWorkingTermsCommandResult> RejectAsync(FinanceContext context, CommandMetadata metadata,
        PartyWorkingTermsRejectRequest request, CancellationToken cancellationToken);

    // Under finance.credit-limits.read; the (party, account) pair must be an account of the company the caller can see.
    Task<ReadResult<PartyWorkingTermsAccountView>> GetAccountAsync(FinanceContext context, Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken);
}
