using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// FNS-D166: what an outgoing payment made by cheque / note or by endorsement is for, chosen on the request (required on a
/// new one). A manual bank or cash payment keeps its own <see cref="ManualBankPaymentPurpose"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceOutgoingPurposeV1>))]
public enum FinanceOutgoingPurposeV1
{
    SupplierPayment = 1,
    SupplierAdvance = 2,
    CustomerAdvanceRefund = 3,
}

/// <summary>FNS-D166 request field codes (422).</summary>
public static class FinanceOutgoingPurposeCodesV1
{
    public const string Required = "finance_outgoing_purpose_required";
    public const string Invalid = "finance_outgoing_purpose_invalid";
}

/// <summary>
/// FNS-D150/D166 (schema locked with Accounting, 23 December 2026): what a party money fact is for, as Finance knows it.
/// Absent on events written before it. Accounting picks the accounts (customer advance 340, supplier advance 159).
/// </summary>
/// <summary>
/// P2-3: an instrument given or endorsed as a supplier advance has no order link and
/// no offset path yet, so its journal waits with this reason instead of booking 159. A reader that does not know a value
/// holds the movement too.
/// </summary>
public static class FinanceAdvanceHoldsV1
{
    public const string InstrumentAdvanceNoOrderPath = "instrument-advance-no-order-path";
}

public static class FinancePartyMovementPurposesV1
{
    public const string CustomerReceipt = "customer-receipt";
    public const string CustomerAdvanceRefund = "customer-advance-refund";
    public const string SupplierPayment = "supplier-payment";
    public const string SupplierAdvance = "supplier-advance";

    /// <summary>
    /// FNS-D263: incoming money marked as a supplier paying an advance back. AdvanceAmount is the part taken out of 159; when
    /// it is less than the receipt, nobody has said what the rest is for.
    /// </summary>
    public const string SupplierAdvanceRefund = "supplier-advance-refund";

    /// <summary>
    /// FNS-D312: incoming money marked as a supplier paying for returned goods. ReturnRefundAmount is the part that closes the
    /// return's receivable; no advance moves, and nobody has said what the rest is for.
    /// </summary>
    public const string SupplierReturnRefund = "supplier-return-refund";

    /// <summary>
    /// FNS-D263: a receipt nobody marked, part of which (ReviewAmount) may be a refund of an open supplier advance. It has its
    /// own purpose so that a consumer that does not know the review amount waits instead of posting a certain customer advance.
    /// </summary>
    public const string ReceiptUnderReview = "receipt-under-review";

    /// <summary>An outgoing payment whose purpose was never chosen: Accounting holds it ("ödeme amacı bekliyor").</summary>
    public const string Unspecified = "unspecified";
}

/// <summary>Which side of a party offset is an advance; null = neither (receivable × payable, today's offset).</summary>
public static class FinancePartyOffsetAdvanceSidesV1
{
    public const string Receivable = "receivable";
    public const string Payable = "payable";

    /// <summary>Both sides are advances (159 × 340): no applied event; Accounting holds the offset.</summary>
    public const string Both = "both";
}

/// <summary>The advance allocation events: an advance's part bound to an invoice item, or that bond released.</summary>
public static class FinanceAdvanceAllocationEventsV1
{
    public const string Applied = "finance.advance-allocation.applied.v1";
    public const string Released = "finance.advance-allocation.released.v1";

    /// <summary>Schema only: the command that sets a purpose later is post-go-live.</summary>
    public const string PurposeSet = "finance.party-payment.purpose-set.v1";
    public const int SchemaVersion = 1;

    public const string PaymentSource = "payment";
    public const string ReceiptSource = "receipt";
    public const string OpeningAdvanceSource = "opening-advance";
    public const string GivenInstrumentSource = "given-instrument";
    public const string CustomerInstrumentSource = "customer-instrument";

    /// <summary>Direction: Accounting's supplier advance (159).</summary>
    public const string SupplierAdvance = "supplier-advance";

    /// <summary>Direction: Accounting's customer advance (340).</summary>
    public const string CustomerAdvance = "customer-advance";

    /// <summary>
    /// FNS-D263, agreed with Accounting: NOT an advance. The source is a receipt marked as a supplier's advance refund, and
    /// the money is what it brought beyond that refund, bound to a customer invoice (or released from it). Accounting held
    /// that rest when the receipt was recorded; it never entered the customer advance, so this closes no 340.
    /// </summary>
    public const string AdvanceRefundExcess = "advance-refund-excess";

    /// <summary>
    /// FNS-D312, agreed with Accounting: NOT an advance, and not <see cref="AdvanceRefundExcess"/>. The source is a receipt
    /// marked as a supplier paying for returned goods, and the money is what it brought beyond that return's receivable, bound
    /// to a customer invoice (or released from it).
    /// </summary>
    public const string ReturnRefundExcess = "return-refund-excess";
}

/// <summary>The money fact an advance came from: its kind, owner record id and the version the fact names.</summary>
public sealed record FinanceAdvanceSourceV1(string Kind, Guid Id, string Version);

/// <summary>
/// An advance's part (only what its AdvanceAmount put in the advance account) bound to an invoice item — or, with
/// <see cref="ReleasesAllocationId"/>, that bond released. Written in the same save as the allocation or its release. A bond
/// made in the recording save of the money writes none (its AdvanceAmount already excludes it). EventId is deterministic: a
/// repeated event is the same event. <see cref="TlEquivalent"/> is the advance's recorded TL (its own rate), Pending when
/// unknown. <see cref="RecordedBy"/> is the deciding user's id, never empty.
/// </summary>
public sealed record FinanceAdvanceAllocationEventV1(
    Guid EventId,
    Guid CompanyId,
    Guid AllocationId,
    string AllocationVersion,
    FinanceAdvanceSourceV1 Source,
    string Direction,
    Guid OpenItemId,
    Guid? InvoiceId,
    Guid PartyId,
    Guid CompanyAccountId,
    MoneyText Money,
    FinancePartyMovementTlEquivalentV1 TlEquivalent,
    DateOnly EconomicDay,
    DateTimeOffset RecordedAtUtc,
    string RecordedBy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ReleasesAllocationId = null);

/// <summary>An unspecified outgoing payment's purpose chosen later. Schema only; no command writes it in this slice.</summary>
public sealed record FinancePartyPaymentPurposeSetEventV1(
    Guid EventId,
    Guid CompanyId,
    FinanceAdvanceSourceV1 Source,
    string Purpose,
    string? AdvanceAmount,
    DateOnly EconomicDay,
    DateTimeOffset RecordedAtUtc,
    string RecordedBy);
