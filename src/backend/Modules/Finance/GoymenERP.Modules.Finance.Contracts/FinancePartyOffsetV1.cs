using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// FX-F (FNS-D157, FNS-D156, FNS-D144): a party's receivable open item closed against the same party account's payable
/// open item by an approved offset (cari mahsup). Registration only: no role, seed or grant (human gate). The preparer
/// never approves; approving and rejecting are the approver's.
/// </summary>
public static class FinancePartyOffsetPermissionsV1
{
    public const string Propose = "finance.party-offsets.propose";
    public const string Approve = "finance.party-offsets.approve";
}

/// <summary>FX-F problem codes; each is a stated refusal with a field.</summary>
public static class FinancePartyOffsetCodesV1
{
    public const string RequestInvalid = "finance_party_offset_request_invalid";
    public const string ItemNotFound = "finance_party_offset_item_not_found";
    public const string ItemNotOpen = "finance_party_offset_item_not_open";
    public const string SidesInvalid = "finance_party_offset_sides_invalid";
    public const string AccountMismatch = "finance_party_offset_account_mismatch";
    public const string CurrencyMismatch = "finance_party_offset_currency_mismatch";
    /// <summary>No Settings rate source is composed: the lira and a foreign offset's exchange difference cannot be named.</summary>
    public const string RateSourceUnavailable = "finance_party_offset_rate_source_unavailable";
    public const string AmountExceedsOutstanding = "finance_party_offset_amount_exceeds_outstanding";
    public const string ItemTransferred = "finance_party_offset_item_transferred";
    public const string BeforeItem = "finance_party_offset_before_item";
    public const string AlreadyPending = "finance_party_offset_already_pending";
    public const string NotFound = "finance_party_offset_not_found";
    public const string NotPending = "finance_party_offset_not_pending";
    public const string ApproverIsProposer = "finance_approver_is_proposer";
    public const string VersionConflict = "version_conflict";
    public const string Unavailable = "finance_party_offset_unavailable";
    /// <summary>The balance transfer refusal for an open item an offset is proposed for or has partly closed.</summary>
    public const string TransferHasOffset = "finance_balance_transfer_item_has_party_offset";
    /// <summary>The invoice cancellation refusal for an item an offset is proposed for or closed.</summary>
    public const string OpenItemHasOffset = "finance_open_item_has_party_offset";
    /// <summary>FX-F3: only an approved offset is reversed.</summary>
    public const string NotApproved = "finance_party_offset_not_approved";
    /// <summary>FX-F3: the offset already has a proposed or approved reversal.</summary>
    public const string AlreadyReversed = "finance_party_offset_already_reversed";
    /// <summary>FX-F3: a reversal is dated on or after its offset.</summary>
    public const string ReversalBeforeOffset = "finance_party_offset_reversal_before_offset";
    public const string ReversalNotFound = "finance_party_offset_reversal_not_found";
}

[JsonConverter(typeof(JsonStringEnumConverter<FinancePartyOffsetStatusV1>))]
public enum FinancePartyOffsetStatusV1
{
    Proposed = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>
/// The proposal. The amount is exact positive decimal text in the items' currency. The two expected versions are the
/// open items' versions the proposer saw, so an item that changed since then is a version conflict.
/// </summary>
public sealed record ProposeFinancePartyOffsetV1(
    Guid OffsetId,
    Guid ReceivableOpenItemId,
    string ReceivableExpectedVersion,
    Guid PayableOpenItemId,
    string PayableExpectedVersion,
    string Amount,
    DateOnly OccurredOn,
    string Reason);

/// <summary>Approve or reject one proposed offset at the version the approver saw; a rejection states its reason.</summary>
public sealed record DecideFinancePartyOffsetV1(string ExpectedVersion, string? Reason);

public sealed record FinancePartyOffsetViewV1(
    Guid Id,
    Guid CompanyId,
    Guid PartyId,
    Guid CompanyAccountId,
    Guid CurrencyId,
    Guid ReceivableOpenItemId,
    Guid PayableOpenItemId,
    string Amount,
    DateOnly OccurredOn,
    string Reason,
    FinancePartyOffsetStatusV1 Status,
    string ProposedBy,
    DateTimeOffset ProposedAtUtc,
    string? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionReason,
    string Version);

/// <summary>
/// FX-F3: the proposal to reverse one approved offset (ters kayıt). The offset row never changes; approval by someone other
/// than the proposer restores both open items' outstanding by the offset amount and reverses each leg's realized exchange
/// difference, dated by this occurred-on day. No money event is produced.
/// </summary>
public sealed record ProposeFinancePartyOffsetReversalV1(
    Guid ReversalId,
    string OffsetExpectedVersion,
    DateOnly OccurredOn,
    string Reason);

public sealed record FinancePartyOffsetReversalViewV1(
    Guid Id,
    Guid CompanyId,
    Guid OffsetId,
    DateOnly OccurredOn,
    string Reason,
    FinancePartyOffsetStatusV1 Status,
    string ProposedBy,
    DateTimeOffset ProposedAtUtc,
    string? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionReason,
    string Version);

/// <summary>An offset command's result; a reversal command also carries the reversal it stored or decided.</summary>
public sealed record FinancePartyOffsetCommandResultV1(
    CommandOutcome Outcome,
    FinancePartyOffsetViewV1? Resource,
    string? Code,
    bool Replayed = false,
    string? OriginalCorrelationId = null,
    FinancePartyOffsetReversalViewV1? Reversal = null);

public sealed record FinancePartyOffsetPageV1(IReadOnlyList<FinancePartyOffsetViewV1> Items);

/// <summary>One offset with its reversals (any status), the pending offsets, or (FX-F3) the pending reversals.</summary>
public sealed record FinancePartyOffsetReadResultV1(ReadOutcome Outcome, FinancePartyOffsetViewV1? Offset,
    FinancePartyOffsetPageV1? Pending, IReadOnlyList<FinancePartyOffsetReversalViewV1>? Reversals = null);

public interface IFinancePartyOffsetServiceV1
{
    Task<FinancePartyOffsetCommandResultV1> ProposeAsync(FinanceContext context, CommandMetadata metadata,
        ProposeFinancePartyOffsetV1 request, CancellationToken cancellationToken);

    Task<FinancePartyOffsetCommandResultV1> ApproveAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, DecideFinancePartyOffsetV1 request, CancellationToken cancellationToken);

    Task<FinancePartyOffsetCommandResultV1> RejectAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, DecideFinancePartyOffsetV1 request, CancellationToken cancellationToken);

    Task<FinancePartyOffsetReadResultV1> GetAuthorizedAsync(FinanceContext context, Guid offsetId,
        CancellationToken cancellationToken);

    Task<FinancePartyOffsetReadResultV1> PendingAuthorizedAsync(FinanceContext context,
        CancellationToken cancellationToken);

    Task<FinancePartyOffsetCommandResultV1> ProposeReversalAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, ProposeFinancePartyOffsetReversalV1 request, CancellationToken cancellationToken);

    Task<FinancePartyOffsetCommandResultV1> ApproveReversalAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, Guid reversalId, DecideFinancePartyOffsetV1 request, CancellationToken cancellationToken);

    Task<FinancePartyOffsetCommandResultV1> RejectReversalAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, Guid reversalId, DecideFinancePartyOffsetV1 request, CancellationToken cancellationToken);

    Task<FinancePartyOffsetReadResultV1> PendingReversalsAuthorizedAsync(FinanceContext context,
        CancellationToken cancellationToken);
}
