using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

// P2-f1c (SINAN-CEVAP 7568133617 items 1 and 2):
//
//  1. An endorsed instrument stays in the customer's documentary risk until Finance marks it paid (SettleEndorsement,
//     P2-f1a). The endorsed instruments whose due date has passed and that are not settled are COLLECTED IN A LIST, so
//     Finance can mark them paid in bulk. The bulk request is only a carrier: every instrument is settled by its own
//     idempotent, version-checked, audited status change (the P2-f1a SettleEndorsement step), never by one bulk event,
//     and the answer reports each instrument's own outcome.
//  2. The endorsement is an allocatable source like a collection (a receipt): its face value, in its own currency, is
//     distributed to the customer's open invoice items with the F-03 arithmetic, and closes them. When the endorsed
//     instrument comes back unpaid (Bounced / Protested), every active allocation of it is reversed in the same save as
//     the dishonour (the allocation is Released with its own date and reason; nothing is deleted).

/// <summary>
/// The overdue endorsed instruments' scope: the as-of day (an instrument is overdue when its due date is before it) and,
/// optionally, the endorsee supplier account (both ids or neither).
/// </summary>
public sealed record CustomerInstrumentOverdueEndorsementRequest(DateOnly AsOf, Guid? EndorseePartyId,
    Guid? EndorseeCompanyAccountId);

/// <summary>
/// Endorsed, not settled instruments due before <paramref name="AsOf"/>, oldest due date first. <paramref name="WindowFull"/>
/// says the bounded window was filled, so more may exist (settle these and read again).
/// </summary>
public sealed record CustomerInstrumentOverdueEndorsementPage(
    Guid CompanyId,
    DateOnly AsOf,
    IReadOnlyList<CustomerInstrumentView> Items,
    bool WindowFull);

/// <summary>
/// One instrument of a bulk settlement, with the version the reader saw. FNS-D276: each item carries the document that
/// verifies the endorsee's collection of THAT instrument (required; a missing one is the item's own refusal).
/// </summary>
public sealed record CustomerInstrumentSettlementItem(Guid InstrumentId, string ExpectedVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CustomerInstrumentSettlementEvidence? Evidence = null);

/// <summary>
/// Mark endorsed instruments paid (SettleEndorsement) in bulk, all on one business date. Each item is its own status
/// change under a key derived from the request's Idempotency-Key and the instrument, so a repeated request replays
/// every item it already settled.
/// </summary>
public sealed record CustomerInstrumentBulkSettleRequest(
    DateOnly OccurredOn,
    IReadOnlyList<CustomerInstrumentSettlementItem> Items,
    string? Note);

/// <summary>One item's own command answer (the single status change's outcome, resource, replay and issues).</summary>
public sealed record CustomerInstrumentBulkSettleItemResult(
    Guid InstrumentId,
    CommandOutcome Outcome,
    CustomerInstrumentView? Resource,
    bool IsReplay,
    string OriginalCorrelationId,
    IReadOnlyList<ValidationIssue> Issues);

/// <summary>
/// <see cref="CommandOutcome.Succeeded"/>: every item was attempted and carries its own outcome (per-item, not
/// all-or-nothing). Any other outcome refused the request as a whole before any item (no item result).
/// <paramref name="IsReplay"/> is true only when every item replayed the same original request.
/// </summary>
public sealed record CustomerInstrumentBulkSettleResult(
    CommandOutcome Outcome,
    Guid CompanyId,
    IReadOnlyList<CustomerInstrumentBulkSettleItemResult> Items,
    bool IsReplay,
    string OriginalCorrelationId,
    IReadOnlyList<ValidationIssue> Issues);

/// <summary>
/// Allocate part of an endorsed instrument's face value to one open RECEIVABLE item (F-03). The instrument must be Endorsed
/// or EndorsementSettled; <paramref name="EconomicDate"/> is on or after the endorsement date.
/// <list type="bullet">
/// <item>P2-f1d (SINAN-CEVAP 7578572430 item 1): a TRY / foreign pair is allocated like a cross-currency receipt (FX-D): the
/// caller names the FOREIGN side's amount and its currency in <paramref name="AmountCurrencyId"/>; the TRY side is that amount
/// at the endorsement day's TCMB forex selling rate. A same-currency allocation names no currency (or its own).</item>
/// <item>P2-f1d (item 2): after a party balance transfer moved the endorsement's unallocated credit, the beneficiary
/// account that holds it allocates it (<paramref name="AllocationPartyId"/> and <paramref name="AllocationAccountId"/>, both or
/// neither), like a transferred receipt.</item>
/// </list>
/// The optional fields are left out of the request's idempotency hash when null, so an earlier request replays as before.
/// </summary>
public sealed record CreateCustomerInstrumentAllocationRequest(
    Guid AllocationId,
    Guid InstrumentId,
    string ExpectedInstrumentVersion,
    Guid OpenItemId,
    string ExpectedOpenItemVersion,
    string Amount,
    string Reason,
    DateOnly EconomicDate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AmountCurrencyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AllocationPartyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AllocationAccountId = null);

/// <summary>Release (unallocate) one active endorsement allocation explicitly, on or after its own date.</summary>
public sealed record ReleaseCustomerInstrumentAllocationRequest(
    Guid AllocationId,
    string ExpectedAllocationVersion,
    string ExpectedOpenItemVersion,
    string Reason,
    DateOnly EconomicDate);

/// <summary>Why an endorsement allocation was released.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CustomerInstrumentAllocationReleaseKind>))]
public enum CustomerInstrumentAllocationReleaseKind
{
    /// <summary>The explicit release command.</summary>
    Command = 1,

    /// <summary>The endorsed instrument came back unpaid (Bounced / Protested): the reverse entry of item 2.</summary>
    Dishonour = 2,

    /// <summary>The invoice was cancelled with its active allocations released (SAT-D96).</summary>
    InvoiceCancellation = 3,
}

/// <summary>
/// One endorsement allocation. <see cref="Amount"/> is the instrument's side (its currency). P2-f1d: a cross-currency
/// allocation also names the open item's side (<c>ItemCurrencyId</c>, <c>ItemAmount</c>), the TCMB forex selling rate and its
/// day (the endorsement day); all four are null for a same-currency one. <c>AllocationPartyId</c> / <c>AllocationAccountId</c>
/// name the beneficiary account that allocated a transferred credit (null: the instrument's own account).
/// </summary>
public sealed record CustomerInstrumentAllocationView(
    Guid Id,
    Guid CompanyId,
    Guid InstrumentId,
    Guid OpenItemId,
    Guid CurrencyId,
    AmountView Amount,
    FinanceAllocationStatus Status,
    string Version,
    string Reason,
    DateOnly EconomicDate,
    string CreatedBy,
    DateTimeOffset CreatedAtUtc,
    CustomerInstrumentAllocationReleaseKind? ReleaseKind,
    string? ReleasedBy,
    DateTimeOffset? ReleasedAtUtc,
    string? ReleaseReason,
    DateOnly? ReleaseEconomicDate,
    Guid? ItemCurrencyId = null,
    AmountView? ItemAmount = null,
    string? ExchangeRate = null,
    DateOnly? RateDay = null,
    Guid? AllocationPartyId = null,
    Guid? AllocationAccountId = null);

public sealed record CustomerInstrumentAllocationCommandResult(
    CommandOutcome Outcome,
    CustomerInstrumentAllocationView? Resource,
    bool IsReplay,
    string OriginalCorrelationId,
    IReadOnlyList<ValidationIssue> Issues);

/// <summary>
/// One instrument's endorsement allocations (newest first) and what of its face value is still unallocated. An
/// instrument that is not (or no longer) endorsed has nothing allocatable: <paramref name="UnallocatedAmount"/> is "0".
/// Every amount follows the instrument amount grant (<c>ReadCustomerInstrumentAmount</c>), as the portfolio's face value.
/// </summary>
public sealed record CustomerInstrumentAllocationPage(
    Guid CompanyId,
    Guid InstrumentId,
    string InstrumentVersion,
    CustomerInstrumentStatus InstrumentStatus,
    Guid CurrencyId,
    AmountView OriginalAmount,
    AmountView UnallocatedAmount,
    IReadOnlyList<CustomerInstrumentAllocationView> Items);

/// <summary>The endorsement allocation boundary (the allocation permissions, as for a receipt's F-03 allocation).</summary>
public interface ICustomerInstrumentAllocationService
{
    Task<CustomerInstrumentAllocationCommandResult> CreateAsync(FinanceContext context, CommandMetadata metadata,
        CreateCustomerInstrumentAllocationRequest request, CancellationToken cancellationToken);

    Task<CustomerInstrumentAllocationCommandResult> ReleaseAsync(FinanceContext context, CommandMetadata metadata,
        ReleaseCustomerInstrumentAllocationRequest request, CancellationToken cancellationToken);

    Task<ReadResult<CustomerInstrumentAllocationPage>> ListAuthorizedAsync(FinanceContext context, Guid instrumentId,
        CancellationToken cancellationToken);
}
