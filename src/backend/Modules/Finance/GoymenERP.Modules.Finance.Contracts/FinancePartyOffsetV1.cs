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
    /// <summary>
    /// Foreign-currency offsets wait for the decision whether an offset realizes an exchange difference
    /// (NEEDS-SINAN on Issue #1189); only Turkish lira items are offset until then.
    /// </summary>
    public const string ForeignCurrencyPending = "finance_party_offset_foreign_currency_pending";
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

public sealed record FinancePartyOffsetCommandResultV1(
    CommandOutcome Outcome,
    FinancePartyOffsetViewV1? Resource,
    string? Code,
    bool Replayed = false,
    string? OriginalCorrelationId = null);

public sealed record FinancePartyOffsetPageV1(IReadOnlyList<FinancePartyOffsetViewV1> Items);

public sealed record FinancePartyOffsetReadResultV1(ReadOutcome Outcome, FinancePartyOffsetViewV1? Offset,
    FinancePartyOffsetPageV1? Pending);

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
}
