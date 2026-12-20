using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// FNS-D201 (E-41): DBS (doğrudan borçlandırma) line tracking, both directions (FNS-D3). Registration only: no role, seed
/// or grant (human gate). A DBS line and its assignments move no money: a bank's DBS payment is recorded by the existing
/// receipt or bank payment command and only then settles an assignment (DEC-FIN-008: until the bank pays, DBS is not cash).
/// </summary>
public static class FinanceDbsPermissionsV1
{
    public const string Read = "finance.dbs.read";
    public const string Propose = "finance.dbs.propose";
    public const string Approve = "finance.dbs.approve";
}

/// <summary>FNS-D3: a customer pays us through its bank (collection) or our bank pays a supplier for us (payment).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceDbsDirectionV1>))]
public enum FinanceDbsDirectionV1
{
    Collection = 1,
    Payment = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter<FinanceDbsLineStatusV1>))]
public enum FinanceDbsLineStatusV1
{
    Active = 1,
    Closed = 2,
}

/// <summary>A limit proposal opens a line, changes its limit or closes it; another user approves (SINAN-CEVAP #1189 7872288211).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceDbsProposalKindV1>))]
public enum FinanceDbsProposalKindV1
{
    Open = 1,
    ChangeLimit = 2,
    Close = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter<FinanceDbsProposalStatusV1>))]
public enum FinanceDbsProposalStatusV1
{
    Proposed = 1,
    Approved = 2,
    Rejected = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter<FinanceDbsAssignmentStatusV1>))]
public enum FinanceDbsAssignmentStatusV1
{
    Open = 1,
    Settled = 2,
    Cancelled = 3,
}

public static class FinanceDbsCodesV1
{
    public const string RequestInvalid = "finance_dbs_request_invalid";
    public const string BankNotAvailable = "finance_dbs_bank_not_available";
    public const string CounterpartyRequired = "finance_dbs_counterparty_required";
    public const string LineExists = "finance_dbs_line_exists";
    public const string LineNotFound = "finance_dbs_line_not_found";
    public const string LineNotActive = "finance_dbs_line_not_active";
    public const string AlreadyPending = "finance_dbs_proposal_already_pending";
    public const string ProposalNotFound = "finance_dbs_proposal_not_found";
    public const string NotPending = "finance_dbs_proposal_not_pending";
    public const string ApproverIsProposer = "finance_approver_is_proposer";
    public const string LineHasOpenAssignments = "finance_dbs_line_has_open_assignments";
    public const string ItemNotFound = "finance_dbs_item_not_found";
    public const string ItemNotOpen = "finance_dbs_item_not_open";
    public const string ItemDirectionMismatch = "finance_dbs_item_direction_mismatch";
    public const string ItemAccountMismatch = "finance_dbs_item_account_mismatch";
    public const string ItemCurrencyMismatch = "finance_dbs_item_currency_mismatch";
    public const string ItemAlreadyAssigned = "finance_dbs_item_already_assigned";
    public const string AmountExceedsOutstanding = "finance_dbs_amount_exceeds_outstanding";
    public const string DueBeforeItem = "finance_dbs_due_before_item";
    public const string AssignmentNotFound = "finance_dbs_assignment_not_found";
    public const string AssignmentNotOpen = "finance_dbs_assignment_not_open";
    public const string AllocationNotFound = "finance_dbs_allocation_not_found";
    public const string AllocationMismatch = "finance_dbs_allocation_mismatch";
    /// <summary>Review B (#1470) P1: an allocation recorded before the assignment is not the bank's DBS payment.</summary>
    public const string AllocationBeforeAssignment = "finance_dbs_allocation_before_assignment";
    /// <summary>Review A/B (#1470): only a bank receipt or bank payment settles; a cash movement never does.</summary>
    public const string AllocationNotBank = "finance_dbs_allocation_not_bank";
    public const string VersionConflict = "version_conflict";
    public const string Unavailable = "finance_dbs_unavailable";
}

/// <summary>
/// Opens a line (kind Open: every line field, no expected version), changes its limit (ChangeLimit: the new limit and the
/// line's expected version) or closes it (Close: the expected version). The limit is exact positive decimal text in the
/// line's currency, as the bank gives it; no rate or haircut is applied (OPEN-010).
/// </summary>
public sealed record ProposeFinanceDbsLineV1(
    Guid ProposalId,
    FinanceDbsProposalKindV1 Kind,
    Guid LineId,
    string? LineExpectedVersion,
    FinanceDbsDirectionV1? Direction,
    Guid? BankPartyId,
    Guid? BankCompanyAccountId,
    Guid? CounterpartyPartyId,
    Guid? CounterpartyCompanyAccountId,
    Guid? CurrencyId,
    string? LimitAmount,
    string Reason);

public sealed record DecideFinanceDbsProposalV1(string ExpectedVersion, string? Reason);

/// <summary>
/// Registers one open item's amount on a line (DBS'ye yansıtma) with the bank's due date. Collection: a receivable of the
/// line's customer account; Payment: a payable (of the line's supplier account when the line names one). It reduces the
/// line's remaining limit; above the limit the assignment is still recorded and the result says so (SINAN-CEVAP #1189
/// 7872288211: warn, never block).
/// </summary>
public sealed record AssignFinanceDbsV1(Guid AssignmentId, Guid LineId, Guid OpenItemId, string OpenItemExpectedVersion,
    string Amount, DateOnly DueDate, string? Reference);

/// <summary>
/// Settles an open assignment by the allocation that recorded the bank's DBS payment on the same open item for the same
/// amount, made after the assignment and from a bank movement (Collection: a bank receipt's allocation; Payment: a bank
/// payment's allocation). No money is recorded here. If that allocation is later released, the assignment counts as used
/// again until the bank's payment is allocated anew.
/// </summary>
public sealed record SettleFinanceDbsAssignmentV1(string ExpectedVersion, Guid AllocationId);

public sealed record CancelFinanceDbsAssignmentV1(string ExpectedVersion, string Reason);

public sealed record FinanceDbsLineViewV1(
    Guid Id,
    Guid CompanyId,
    FinanceDbsDirectionV1 Direction,
    Guid BankPartyId,
    Guid BankCompanyAccountId,
    Guid? CounterpartyPartyId,
    Guid? CounterpartyCompanyAccountId,
    Guid CurrencyId,
    string LimitAmount,
    string UsedAmount,
    string RemainingAmount,
    bool ExceedsLimit,
    int OpenAssignmentCount,
    DateOnly? NextDueDate,
    FinanceDbsLineStatusV1 Status,
    string Version);

public sealed record FinanceDbsProposalViewV1(
    Guid Id,
    Guid CompanyId,
    Guid LineId,
    FinanceDbsProposalKindV1 Kind,
    FinanceDbsDirectionV1 Direction,
    Guid BankPartyId,
    Guid BankCompanyAccountId,
    Guid? CounterpartyPartyId,
    Guid? CounterpartyCompanyAccountId,
    Guid CurrencyId,
    string? LimitAmount,
    string? LineExpectedVersion,
    string Reason,
    FinanceDbsProposalStatusV1 Status,
    bool IsOwnProposal,
    DateTimeOffset ProposedAtUtc,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionReason,
    string Version);

public sealed record FinanceDbsAssignmentViewV1(
    Guid Id,
    Guid CompanyId,
    Guid LineId,
    Guid OpenItemId,
    string Amount,
    DateOnly DueDate,
    string? Reference,
    FinanceDbsAssignmentStatusV1 Status,
    Guid? SettlementAllocationId,
    string? CancelReason,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ClosedAtUtc,
    string Version);

public sealed record FinanceDbsCommandResultV1(
    CommandOutcome Outcome,
    string? Code,
    FinanceDbsProposalViewV1? Proposal = null,
    FinanceDbsLineViewV1? Line = null,
    FinanceDbsAssignmentViewV1? Assignment = null,
    bool Replayed = false,
    string? OriginalCorrelationId = null);

/// <summary>The lines (with their usage) and the pending proposals; or one line with its assignments.</summary>
/// <remarks>DBS-2: <see cref="Currencies"/> is the bank-credit money candidate list the proposal is checked against (the code is a
/// label, never an identity); <see cref="PartyDisplays"/> is the Cari owner's presentation of the listed banks and counterparties, a
/// party Cari does not answer being absent.</remarks>
public sealed record FinanceDbsWorkspaceV1(IReadOnlyList<FinanceDbsLineViewV1> Lines,
    IReadOnlyList<FinanceDbsProposalViewV1> PendingProposals, IReadOnlyList<FinanceDbsCurrencyV1> Currencies,
    IReadOnlyList<FinanceDbsPartyDisplayV1> PartyDisplays);

/// <summary>One money currency a DBS line may be opened in.</summary>
public sealed record FinanceDbsCurrencyV1(Guid CurrencyId, string Code, string DisplayLabel);

/// <summary>The Cari owner's current presentation of one party (UX-04 pattern).</summary>
public sealed record FinanceDbsPartyDisplayV1(Guid PartyId, string Code, string LegalName, string? TradeName);

/// <summary>DBS-2: an open item the assign command would accept on this line now (the same rules; the command checks them again).</summary>
public sealed record FinanceDbsAssignableItemV1(Guid OpenItemId, Guid PartyId, Guid CompanyAccountId, string OutstandingAmount,
    DateOnly? DueOn, DateOnly? EconomicDate, string Version);

/// <summary>DBS-2: an allocation the settle command would accept for this assignment now (same item and amount, after the
/// assignment, from a bank movement, not used by another settlement; the command checks them again).</summary>
public sealed record FinanceDbsSettlementCandidateV1(Guid AssignmentId, Guid AllocationId, string Amount, DateTimeOffset AllocatedAtUtc);

/// <remarks>DBS-2: <see cref="AssignableItems"/> and <see cref="SettlementCandidates"/> are filled only for a caller who may propose
/// (assign and settle are that permission's commands), each capped at <see cref="FinanceDbsLineDetailLimitsV1.MaximumCandidates"/>
/// with <see cref="CandidatesTruncated"/> set when more exist. <see cref="UsingAssignmentIds"/> names the assignments that use
/// the line's limit now (open ones, and a settled one whose settling allocation was released; #1494 review B P2-1): each of
/// them may still be settled or cancelled.</remarks>
public sealed record FinanceDbsLineDetailV1(FinanceDbsLineViewV1 Line, IReadOnlyList<FinanceDbsAssignmentViewV1> Assignments,
    IReadOnlyList<FinanceDbsProposalViewV1> Proposals, IReadOnlyList<FinanceDbsAssignableItemV1> AssignableItems,
    IReadOnlyList<FinanceDbsSettlementCandidateV1> SettlementCandidates, bool CandidatesTruncated,
    IReadOnlyList<FinanceDbsPartyDisplayV1> PartyDisplays, IReadOnlyList<Guid> UsingAssignmentIds);

public static class FinanceDbsLineDetailLimitsV1
{
    /// <summary>The most candidates of each kind one detail read returns (a screen bound, not a business rule).</summary>
    public const int MaximumCandidates = 200;
}

public interface IFinanceDbsServiceV1
{
    Task<ReadResult<FinanceDbsWorkspaceV1>> WorkspaceAsync(FinanceContext context, CancellationToken cancellationToken);

    Task<ReadResult<FinanceDbsLineDetailV1>> LineAsync(FinanceContext context, Guid lineId, CancellationToken cancellationToken);

    Task<FinanceDbsCommandResultV1> ProposeAsync(FinanceContext context, CommandMetadata metadata, ProposeFinanceDbsLineV1 request,
        CancellationToken cancellationToken);

    Task<FinanceDbsCommandResultV1> ApproveAsync(FinanceContext context, CommandMetadata metadata, Guid proposalId,
        DecideFinanceDbsProposalV1 request, CancellationToken cancellationToken);

    Task<FinanceDbsCommandResultV1> RejectAsync(FinanceContext context, CommandMetadata metadata, Guid proposalId,
        DecideFinanceDbsProposalV1 request, CancellationToken cancellationToken);

    Task<FinanceDbsCommandResultV1> AssignAsync(FinanceContext context, CommandMetadata metadata, AssignFinanceDbsV1 request,
        CancellationToken cancellationToken);

    Task<FinanceDbsCommandResultV1> SettleAsync(FinanceContext context, CommandMetadata metadata, Guid assignmentId,
        SettleFinanceDbsAssignmentV1 request, CancellationToken cancellationToken);

    Task<FinanceDbsCommandResultV1> CancelAsync(FinanceContext context, CommandMetadata metadata, Guid assignmentId,
        CancelFinanceDbsAssignmentV1 request, CancellationToken cancellationToken);
}
