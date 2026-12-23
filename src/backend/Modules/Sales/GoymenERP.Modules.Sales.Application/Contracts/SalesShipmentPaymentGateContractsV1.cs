using System.Data.Common;

namespace GoymenERP.Modules.Sales.Application.Contracts;

// Peşin sevk ödeme kapısı (Sinan's approved card, relayed by Orchestration 22 Dec 2026; YOL-D84 / S41). A cash ("peşin") customer
// ships without the credit limit: the vehicle's (loading instruction's) VAT-inclusive value must be covered by realized
// collections, once. Sales owns the rule and the amounts; Logistics owns the vehicle, the quantities and the shipment record;
// Finance owns the collections, overdue debt and working terms. The participant runs INSIDE the Logistics shipment transaction,
// before the sales order line lock and the stock (lock order: customer account -> order line), so the read, the decision and the
// one-time use record are serialized per customer account. No amount, balance or limit crosses to Logistics (SAT-D162).
// THROW 52655 guards the use ledger's forward-fix Down.

/// <summary>The customer's working terms as the gate applies them. The default is <see cref="Unavailable"/> (fail-closed).</summary>
public enum SalesPaymentTermsV1
{
    /// <summary>The terms could not be read: the shipment stops, never treated as credit.</summary>
    Unavailable = 0,

    /// <summary>Credit ("vadeli"): today's risk gate applies unchanged; the participant only takes the customer lock.</summary>
    Credit = 1,

    /// <summary>Cash ("peşin"): the customer's terms, or the order was turned to cash (credit -> cash only).</summary>
    Cash = 2,

    /// <summary>No working terms chosen yet: the shipment stops until an authorized user chooses them.</summary>
    NotSelected = 3,
}

/// <summary>The gate result. The default is <see cref="Hold"/> (fail-closed).</summary>
public enum SalesShipmentPaymentResultV1
{
    /// <summary>The shipment stops (see the hold reason). Not terminal for Logistics: the same request may be retried later.</summary>
    Hold = 0,

    /// <summary>Credit terms: the payment gate does not apply; the risk gate decides as today.</summary>
    NotApplicable = 1,

    /// <summary>Cash terms and the vehicle's value is covered (or was already covered by this vehicle's earlier line).</summary>
    Covered = 2,

    /// <summary>Covered, and a weighing difference within the approval band and the Settings cap became the customer's debt.</summary>
    CoveredWithWeighingDebt = 3,
}

/// <summary>Why a cash shipment is held (each has its own Turkish screen text).</summary>
public enum SalesShipmentPaymentHoldReasonV1
{
    /// <summary>A working-terms, collection, price or Settings source could not be read ("okunamadı").</summary>
    SourceUnavailable = 1,

    /// <summary>The customer's working terms are not chosen ("çalışma şekli seçilmemiş").</summary>
    TermsNotSelected = 2,

    /// <summary>The usable collections do not cover the vehicle's VAT-inclusive value.</summary>
    CashNotCovered = 3,

    /// <summary>Not covered, and a cash receipt awaiting approval exists ("Kasa tahsilatı onay bekliyor"); it is never counted.</summary>
    CashReceiptPendingApproval = 4,

    /// <summary>An earlier weighing difference of this customer is still open: no new cash shipment and no second difference.</summary>
    OpenWeighingDifference = 5,

    /// <summary>The vehicle's total weighing difference is above the Settings cap (10 000 TL at start).</summary>
    WeighingDifferenceOverLimit = 6,

    /// <summary>A line's weighed quantity is above the order line's approval band (the over-delivery rule decides first).</summary>
    WeighingOverApprovalBand = 7,

    /// <summary>The customer has no Finance activity at all ("tahsilat yok").</summary>
    NoCollection = 8,
}

/// <summary>
/// One active line of the vehicle (loading instruction). Quantities are lossless decimal text in the line's unit; a piece line's
/// quantities are pieces and its kg is informative only (the price unit is the piece). Cancelled shipments are not in
/// <see cref="ShippedQuantity"/>.
/// </summary>
public sealed record SalesShipmentPaymentGateLineV1(
    Guid InstructionLineId,
    Guid SalesOrderId,
    Guid SalesOrderLineId,
    Guid UnitId,
    string PlannedQuantity,
    string? LoadedQuantity,
    string? LoadedKg,
    string? ShippedQuantity,
    string? ShippedKg);

/// <summary>
/// The definite shipment being recorded and the whole vehicle. At the vehicle's first definite line every line counts (loaded if
/// weighed, else planned); a later line of the same vehicle never asks for the same value again.
/// </summary>
public sealed record SalesShipmentPaymentStageRequestV1(
    Guid CompanyId,
    Guid PartyId,
    Guid CompanyAccountId,
    Guid LoadingInstructionId,
    Guid ShipmentId,
    Guid InstructionLineId,
    string ShipmentQuantity,
    string? ShipmentKg,
    IReadOnlyList<SalesShipmentPaymentGateLineV1> Lines);

/// <summary>The gate answer. <see cref="RiskExceptionAllowed"/> is true only for <see cref="SalesPaymentTermsV1.Credit"/>.</summary>
public sealed record SalesShipmentPaymentGateReadV1(
    Guid LoadingInstructionId,
    Guid ShipmentId,
    SalesPaymentTermsV1 Terms,
    SalesShipmentPaymentResultV1 Result,
    SalesShipmentPaymentHoldReasonV1? HoldReason,
    bool RiskExceptionAllowed,
    bool Replayed,
    string ContractVersion);

/// <summary>A definite shipment's cancellation: Sales resolves the account from the recorded use.</summary>
public sealed record SalesShipmentPaymentReverseRequestV1(Guid CompanyId, Guid ShipmentId);

/// <summary>The reversal answer: whether a use was reversed (a credit shipment has none) and whether it was already reversed.</summary>
public sealed record SalesShipmentPaymentReverseV1(Guid ShipmentId, bool HadUse, bool Replayed, string ContractVersion);

/// <summary>The command facts the participant audits under (the Logistics command's own actor, permission and correlation).</summary>
public sealed record SalesShipmentPaymentMetadataV1(
    string ActorId,
    string PermissionCode,
    IReadOnlyList<string> RoleCodes,
    string CorrelationId,
    string? CausationId,
    string IdempotencyKey,
    string SourceChannel);

/// <summary>
/// The Sales participant enlisted in the Logistics shipment transaction. It never commits and never opens its own transaction.
/// <see cref="StageAsync"/> is idempotent per <c>ShipmentId</c>: a second call returns the first decision and writes nothing.
/// A hold writes nothing. <see cref="ReverseAsync"/> appends one reversal per shipment and is idempotent too.
/// </summary>
public interface ISalesShipmentPaymentParticipantV1 : IAsyncDisposable
{
    Task<SalesShipmentPaymentGateReadV1> StageAsync(SalesShipmentPaymentStageRequestV1 request, SalesShipmentPaymentMetadataV1 metadata,
        CancellationToken cancellationToken = default);

    Task<SalesShipmentPaymentReverseV1> ReverseAsync(SalesShipmentPaymentReverseRequestV1 request, SalesShipmentPaymentMetadataV1 metadata,
        CancellationToken cancellationToken = default);
}

/// <summary>Enlists the participant on the host's open shipment connection and transaction (the Inventory participant pattern).</summary>
public interface ISalesShipmentPaymentParticipantFactoryV1
{
    Task<ISalesShipmentPaymentParticipantV1> EnlistAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
        CancellationToken cancellationToken = default);
}

/// <summary>The stable identifiers of the payment gate contract.</summary>
public static class SalesShipmentPaymentGateContractV1
{
    public const string Version = "sales.shipment-payment-gate.v1";

    /// <summary>The account lock resource taken first, before any order line lock (customer account -> order line).</summary>
    public static string AccountLockResource(Guid companyId, Guid companyAccountId) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"goymen:sales-cash-account:{companyId:N}:{companyAccountId:N}");
}

/// <summary>The problem codes Logistics answers for a hold (409, not recorded as terminal under the key).</summary>
public static class SalesShipmentPaymentProblemCodesV1
{
    public const string SourceUnavailable = "sales_shipment_payment_source_unavailable";
    public const string TermsNotSelected = "sales_shipment_payment_terms_not_selected";
    public const string CashNotCovered = "sales_shipment_payment_cash_not_covered";
    public const string CashReceiptPendingApproval = "sales_shipment_payment_cash_receipt_pending_approval";
    public const string OpenWeighingDifference = "sales_shipment_payment_open_weighing_difference";
    public const string WeighingDifferenceOverLimit = "sales_shipment_payment_weighing_difference_over_limit";
    public const string WeighingOverApprovalBand = "sales_shipment_payment_weighing_over_approval_band";
    public const string NoCollection = "sales_shipment_payment_no_collection";
}

/// <summary>
/// The gate's working-terms source (host adapter over Finance's IFinancePartyWorkingTermsReadV1 and the order's credit -> cash
/// choice). Not registered = the payment gate is not composed yet (see the participant). An exception = Unavailable.
/// </summary>
public interface ISalesCashTermsSourceV1
{
    Task<SalesPaymentTermsV1> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, IReadOnlyList<Guid> orderIds,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The Settings cap of a vehicle's total weighing difference (VAT inclusive, the company's TRY; 10 000 at start). Null or an
/// exception = unreadable: a positive difference then holds.
/// </summary>
public interface ISalesCashWeighingCapSourceV1
{
    Task<GoymenERP.Modules.Sales.Domain.Drafts.SalesRiskAmount?> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>A finalized invoice that carries cash shipments and the active use amount Sales attributes to it.</summary>
public sealed record SalesCashUseInvoiceV1(Guid SalesInvoiceId, decimal UsedAmount);

/// <summary>What the gate asks the customer-finance owner (host adapter over Finance's IFinancePartyCashCoverReadV1).</summary>
public sealed record SalesCashCoverRequestV1(Guid CompanyId, Guid PartyId, Guid CompanyAccountId, Guid CurrencyId, DateOnly AsOf,
    IReadOnlyList<SalesCashUseInvoiceV1> CashUseInvoices);

/// <summary>One cash-use invoice's cover: the collection allocated to it, and whether Finance knows it.</summary>
public sealed record SalesCashInvoiceCoverV1(Guid SalesInvoiceId, decimal AllocatedAmount, bool InvoiceKnown);

/// <summary>
/// The owner's answer in the request currency: realized unallocated collections (approved; pending cash excluded), the pending
/// cash amount (information only), the overdue debt with the cash-use invoices already excluded up to their use, the per-invoice
/// cover, and whether the account has any Finance activity.
/// </summary>
public sealed record SalesCashCoverV1(decimal CollectedAvailable, decimal PendingCash, decimal OverdueDebt,
    IReadOnlyList<SalesCashInvoiceCoverV1> CashUseInvoices, bool HasFinanceActivity);

/// <summary>Null = the account is not this customer's; an exception = unreadable. Both hold the cash shipment.</summary>
public interface ISalesCashCoverSourceV1
{
    Task<SalesCashCoverV1?> ReadAsync(SalesCashCoverRequestV1 request, CancellationToken cancellationToken = default);
}
