using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// AG-078 (K-06): publication of an already recorded party money fact — a customer receipt, a party payment, a cheque /
/// note step or an approved offset — on the Finance outbox (<see cref="FinanceFinancialMovementEventsV1.SourceName"/>).
/// It is written in the same save as the fact it names, once per fact (the outbox key is company, event type, source id
/// and source version), and a reversal or rejection publishes its own counter event; nothing is updated or deleted.
/// It carries no account code, no debit / credit side and no journal instruction: Accounting owns its approved mapping.
/// The subscription that consumes these types ships in the same delivery as its consumer, never on its own (a published
/// type without a subscriber is passed over by the dispatcher and is not replayed later).
/// </summary>
public static class FinancePartyMovementEventsV1
{
    public const string PartyReceiptRecorded = "finance.party-receipt.recorded.v1";
    public const string PartyReceiptReversed = "finance.party-receipt.reversed.v1";
    public const string PartyPaymentRecorded = "finance.party-payment.recorded.v1";
    public const string PartyPaymentReversed = "finance.party-payment.reversed.v1";

    /// <summary>
    /// One step of a received cheque / note (receipt into the portfolio, to the bank for collection, collected, bounced,
    /// protested, returned, endorsed, endorsement settled). A collection's receipt source is not published separately.
    /// </summary>
    public const string CustomerInstrumentMoved = "finance.customer-instrument.moved.v1";

    /// <summary>One step of an own (given) cheque / note: issued, paid, returned, cancelled.</summary>
    public const string GivenInstrumentMoved = "finance.given-instrument.moved.v1";

    /// <summary>FX-F (FNS-D157): an approved party offset (cari mahsup); no money moves, two open items close.</summary>
    public const string PartyOffsetApproved = "finance.party-offset.approved.v1";

    /// <summary>FX-F3: the approved reversal of an approved offset; it restores both open items.</summary>
    public const string PartyOffsetReversalApproved = "finance.party-offset.reversal-approved.v1";
    public const int SchemaVersion = 1;

    /// <summary>The source kinds a party movement event names.</summary>
    public const string ReceiptSourceKind = "receipt";
    public const string PaymentSourceKind = "payment";
    public const string CustomerInstrumentSourceKind = "customer-instrument";
    public const string GivenInstrumentSourceKind = "given-instrument";
    public const string OffsetSourceKind = "party-offset";
    public const string OffsetReversalSourceKind = "party-offset-reversal";
}

/// <summary>Where the TL equivalent of a party movement stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinancePartyMovementTlStateV1>))]
public enum FinancePartyMovementTlStateV1
{
    /// <summary>The movement is in TRY: the TL equivalent is the amount itself.</summary>
    NotApplicable = 1,

    /// <summary>
    /// A foreign-currency movement whose voucher TL rate has no decided rule yet (the FNS-D158/D160 rate is decided for
    /// the exchange difference only). No figure is given and none is guessed; Accounting shows the movement as waiting.
    /// </summary>
    Pending = 2,
}

/// <summary>The TL equivalent of a party movement; <see cref="Amount"/> is present only when it is known.</summary>
public sealed record FinancePartyMovementTlEquivalentV1(FinancePartyMovementTlStateV1 State, string? Amount);

/// <summary>
/// A cheque / note step: the instrument kind, the status it left (null for the first step) and the one it took, its due
/// day, the receipt source a collection created and, for an endorsement, the supplier account it went to.
/// </summary>
public sealed record FinancePartyMovementInstrumentV1(
    string Kind,
    string? FromStatus,
    string ToStatus,
    DateOnly DueOn,
    Guid? CollectionSourceId,
    Guid? EndorseePartyId,
    Guid? EndorseeCompanyAccountId);

/// <summary>
/// An offset's two open items and the realized exchange difference facts (FX-C) the decision recorded, named by id only;
/// their figures stay in Finance's own fact rows and are not repeated here.
/// </summary>
public sealed record FinancePartyMovementOffsetV1(
    Guid ReceivableOpenItemId,
    Guid PayableOpenItemId,
    IReadOnlyList<Guid> RealizedExchangeDifferenceIds);

/// <summary>The bank or cash account the money moved through.</summary>
public sealed record FinancePartyMovementTreasuryV1(FinanceTreasuryAccountKindV1 Kind, Guid AccountId);

/// <summary>DEC-FIN-014: the POS facts of a customer POS collection; the party is credited with the gross amount.</summary>
public sealed record FinancePartyMovementPosV1(string CommissionAmount, string BankNetAmount, PosCommissionBearer Bearer);

/// <summary>
/// One recorded party money fact. <see cref="SourceId"/> / <see cref="SourceVersion"/> name the exact owner record (a
/// reversal names its own counter record and, in <see cref="ReversesSourceId"/> / <see cref="ReversesSourceVersion"/>,
/// the original at the version it was reversed from). <see cref="EconomicDay"/> is the fact's business day (a reversal's
/// is its own day). <see cref="Profile"/> is the owner's payment profile; an offset has none and carries null.
/// <see cref="Treasury"/> is null for a step that moves
/// no money through a bank or cash account (a cheque taken into the portfolio, an endorsement, a bounce).
/// </summary>
public sealed record FinancePartyMovementEventV1(
    Guid EventId,
    Guid CompanyId,
    string SourceKind,
    Guid SourceId,
    string SourceVersion,
    Guid PartyId,
    Guid CompanyAccountId,
    FinancePartyMovementTreasuryV1? Treasury,
    MoneyText Money,
    FinancePartyMovementTlEquivalentV1 TlEquivalent,
    DateOnly EconomicDay,
    DateTimeOffset RecordedAtUtc,
    string RecordedBy,
    ProfileReference? Profile,
    Guid? ReversesSourceId,
    string? ReversesSourceVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinancePartyMovementPosV1? Pos = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinancePartyMovementInstrumentV1? Instrument = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinancePartyMovementOffsetV1? Offset = null,
    // FNS-D237 (#1441): the people of a counter event, user ids only. ReversesRecordedBy recorded (made effective) the original;
    // ReversesPreparedBy prepared/proposed it when that was someone else; PreparedBy prepared/proposed this reversal;
    // RecordedBy (above) decided/recorded it. Absent on every other event and on events written before these fields.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReversesRecordedBy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReversesPreparedBy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PreparedBy = null,
    // FNS-D237 ("dokunan onaylayamaz"): everyone else who saved the original's draft successfully — neither its preparer nor
    // its recorder — in id order; absent when nobody else touched it.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ReversesRevisedBy = null,
    // FNS-D150/D166 (schema locked with Accounting, 23 December 2026): FinancePartyMovementPurposesV1; the part of the money
    // in the advance account at the end of its recording save ("0" none, null unknown; a customer advance refund: the part
    // taken out of 340; an instrument's return / cancellation: the part leaving 159); on party-offset.approved.v1 only,
    // which side is an advance (FinancePartyOffsetAdvanceSidesV1). Absent on events written before them.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Purpose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AdvanceAmount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AdvanceSide = null,
    // P2-3 (proje kuralı, interim (b)): why Accounting holds this movement's advance part instead of booking it
    // (FinanceAdvanceHoldsV1). Absent when nothing is held.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AdvanceHold = null,
    // FNS-D263, on party-receipt.recorded.v1 only: the part of an unmarked receipt that may be a refund of an open supplier
    // advance (not a certain refund, not a certain customer advance), measured in the recording save; absent when none.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReviewAmount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? RefundsAdvanceId = null,
    // FNS-D312, on party-receipt.recorded.v1 with purpose supplier-return-refund only: the supplier return receivable the money
    // pays, the part that pays it (0 < part <= the receipt, in the receipt's currency) and what came beyond it, "0" when none
    // (the two add up to the receipt; nobody has said what the rest is for). The advance account is not touched (AdvanceAmount "0").
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? RefundsReturnId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReturnRefundAmount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReturnRefundExcessAmount = null);

/// <summary>One published party movement event, by its type and the exact source it names.</summary>
public sealed record FinancePartyMovementTlRequestV1(string EventType, Guid SourceId, string SourceVersion);

public enum FinancePartyMovementTlReadOutcomeV1 { Unavailable, Denied, NotFound, Found }

public sealed record FinancePartyMovementTlReadResultV1(FinancePartyMovementTlReadOutcomeV1 Outcome,
    FinancePartyMovementTlEquivalentV1? TlEquivalent);

/// <summary>
/// AG-078 (c): the current TL equivalent of a published party movement, so a consumer holding a <c>Pending</c> event can
/// complete it later without a second event. It reads the event's own money (never a second copy) and applies the one
/// TL rule of <see cref="FinancePartyMovementEventV1.TlEquivalent"/>; while that rule is open for a foreign currency it
/// answers <c>Pending</c>. The company comes from the context; the amount authority is checked before and after the read.
/// </summary>
public interface IFinancePartyMovementTlReadPortV1
{
    Task<FinancePartyMovementTlReadResultV1> ReadAsync(FinanceContext context, FinancePartyMovementTlRequestV1 request,
        CancellationToken cancellationToken);
}
