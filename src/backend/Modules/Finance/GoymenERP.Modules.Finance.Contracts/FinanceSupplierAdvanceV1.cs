using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// AG-043 / FNS-D144: the names of the supplier advance commands. Registered, never granted here (grant/role is a human
/// gate); linking an advance to its order and deciding the offset are separate names, so the preparer and the deciding
/// accountant stay two people.
/// </summary>
public static class FinanceSupplierAdvancePermissionsV1
{
    public const string Link = "finance.supplier-advances.link";
    public const string ApproveOffset = "finance.supplier-advance-offsets.approve";
}

/// <summary>AG-043 problem codes; each is a stated refusal.</summary>
public static class FinanceSupplierAdvanceCodesV1
{
    public const string RequestInvalid = "supplier_advance_request_invalid";
    public const string PaymentNotFound = "supplier_advance_payment_not_found";
    public const string PaymentNotSupplierPayment = "supplier_advance_payment_not_supplier_payment";
    public const string PaymentReversed = "supplier_advance_payment_reversed";
    public const string AlreadyLinked = "supplier_advance_already_linked";
    public const string OrderNotFound = "supplier_advance_order_not_found";
    public const string OrderMismatch = "supplier_advance_order_mismatch";
    public const string OrderNotOpen = "supplier_advance_order_not_open";

    /// <summary>The order is a draft or not yet approved by Purchasing; an advance is linked only to an approved order.</summary>
    public const string OrderNotApproved = "supplier_advance_order_not_approved";
    public const string OrderUnavailable = "supplier_advance_order_unavailable";
    public const string ProposalNotFound = "supplier_advance_offset_not_found";
    public const string NotPending = "supplier_advance_offset_not_pending";
    public const string VersionConflict = "supplier_advance_offset_version_conflict";
    public const string AmountExceedsProposal = "supplier_advance_offset_amount_exceeds_proposal";

    /// <summary>The advance or the item no longer has the amount at the decision (refund, other allocation, reversal).</summary>
    public const string Stale = "supplier_advance_offset_stale";
    public const string DeciderIsPreparer = "supplier_advance_offset_decider_is_preparer";

    /// <summary>
    /// ASSUMPTION-AG043-REFUND-1: the supplier account has unallocated incoming money, which counts as the advance paid back;
    /// the offset waits until that money is allocated (e.g. to a customer invoice of a dual-role account) or reversed.
    /// </summary>
    public const string RefundPending = "supplier_advance_offset_refund_pending";

    /// <summary>
    /// A foreign-currency invoice item: its realized exchange difference is not yet measured by this slice, so the offset is
    /// refused rather than stored unmeasured (OPEN: foreign-currency advance offset).
    /// </summary>
    public const string ForeignCurrencyOpen = "supplier_advance_offset_foreign_currency_open";
    public const string Unavailable = "supplier_advance_unavailable";

    /// <summary>
    /// FNS-D253: an advance linked to an order has a pending offset proposal; it is allocated by hand only after that
    /// proposal is decided (approved or rejected), so the same advance is never used twice.
    /// </summary>
    public const string LinkedOffsetPending = "supplier_advance_linked_offset_pending";

    /// <summary>
    /// FNS-D253: an advance linked to an order that is still open goes only to that order's invoices — never
    /// to older debt. Way out: the order's next invoice proposes its offset, or the advance is free once the order is closed,
    /// cancelled or fully invoiced.
    /// </summary>
    public const string LinkedToOpenOrder = "supplier_advance_linked_to_open_order";

    /// <summary>
    /// FNS-D253: the invoice belongs to other orders only, so the advance would pay another order's debt. (An invoice that also
    /// names the advance's own order is measured by that order's share, <see cref="ExceedsOrderShare"/>.)
    /// </summary>
    public const string InvoiceHasOtherOrders = "supplier_advance_invoice_has_other_orders";

    /// <summary>
    /// FNS-D277 / kural: the amount is more than the advance's order certainly still owes on this invoice (another order's part, an
    /// amount only divided by ratio, money paid without an order or its returned goods). A smaller amount may pass.
    /// </summary>
    public const string ExceedsOrderShare = "supplier_advance_exceeds_order_share";

    /// <summary>
    /// FNS-D277: the amount would pass, but goods of this invoice were returned and which order they came from cannot be proven,
    /// so their value is held back from every order until Purchasing binds the return or it is cancelled.
    /// </summary>
    public const string ReturnShareUnproven = "supplier_advance_return_share_unproven";

    /// <summary>FNS-D277: the orders' parts of the invoice cannot be read now; nothing is allocated, the same request may be sent again.</summary>
    public const string OrderShareUnavailable = "supplier_advance_order_share_unavailable";
}

/// <summary>
/// AG-043: Purchasing's answer about one purchase order, read by Finance when an advance is linked to it. Owned by
/// Purchasing (Oturum A implements it); Finance composes a missing port as unavailable. The order's amount is not part of
/// it: the advance limit is Q-27, still open, and no limit is applied.
/// </summary>
public interface IFinancePurchaseOrderReadPortV1
{
    Task<FinancePurchaseOrderReadResultV1> ReadAsync(Guid companyId, Guid purchaseOrderId, CancellationToken cancellationToken);
}

[JsonConverter(typeof(JsonStringEnumConverter<FinancePurchaseOrderReadOutcomeV1>))]
public enum FinancePurchaseOrderReadOutcomeV1 { Found = 1, NotFound = 2, Unavailable = 3 }

[JsonConverter(typeof(JsonStringEnumConverter<FinancePurchaseOrderStateV1>))]
/// <summary>
/// Open = approved and open; NotApproved = draft or waiting for its approval (G, Purchasing port). FullyInvoiced (FNS-D253):
/// nothing is left to receive and the whole accepted net quantity is on finalized invoices — no new advance is linked, a
/// linked advance's rest is free to allocate by hand, a pending offset proposal is still decided as before.
/// </summary>
public enum FinancePurchaseOrderStateV1 { Open = 1, Closed = 2, Cancelled = 3, NotApproved = 4, FullyInvoiced = 5 }

/// <summary>
/// One purchase order as Purchasing answers it. <see cref="UninvoicedAmountText"/> (FNS-D253, G): the amount still payable
/// for what is not yet on a finalized invoice — net + VAT − withholding, in the order's currency, canonical decimal text,
/// ≥ 0; null when unknown (a price or tax rate missing, or any state but Open). Null is never zero or unlimited.
/// </summary>
public sealed record FinancePurchaseOrderV1(Guid CompanyId, Guid PurchaseOrderId, string Version, string OrderNumber,
    Guid PartyId, Guid CompanyAccountId, Guid CurrencyId, FinancePurchaseOrderStateV1 State,
    string? UninvoicedAmountText = null);

public sealed record FinancePurchaseOrderReadResultV1(FinancePurchaseOrderReadOutcomeV1 Outcome, FinancePurchaseOrderV1? Order);

/// <summary>Link a supplier payment (draft, approved or recorded) to the purchase order it is paid in advance for.</summary>
public sealed record LinkFinanceSupplierAdvanceV1(Guid PaymentId, Guid PurchaseOrderId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ProformaDocumentId = null);

/// <summary>Approve (amount at most the proposed one; null = the proposed amount) or reject (reason required).</summary>
public sealed record DecideFinanceSupplierAdvanceOffsetV1(string ExpectedVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Amount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason = null);

public sealed record FinanceSupplierAdvanceLinkViewV1(Guid CompanyId, Guid PaymentId, Guid PurchaseOrderId,
    string PurchaseOrderVersion, Guid? ProformaDocumentId, Guid PartyId, Guid CompanyAccountId, Guid CurrencyId,
    string LinkedBy, DateTimeOffset LinkedAtUtc, string Version);

[JsonConverter(typeof(JsonStringEnumConverter<FinanceSupplierAdvanceOffsetStatusV1>))]
public enum FinanceSupplierAdvanceOffsetStatusV1 { Pending = 1, Approved = 2, Rejected = 3 }

public sealed record FinanceSupplierAdvanceOffsetViewV1(Guid Id, Guid CompanyId, Guid PaymentId, Guid OpenItemId,
    Guid InvoiceId, Guid PurchaseOrderId, Guid PartyId, Guid CompanyAccountId, Guid CurrencyId, string ProposedAmount,
    FinanceSupplierAdvanceOffsetStatusV1 Status, string? ApprovedAmount, Guid? AllocationId, string ProposedBy,
    DateTimeOffset ProposedAtUtc, string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? DecisionReason, string Version);

public sealed record FinanceSupplierAdvanceCommandResultV1(CommandOutcome Outcome,
    FinanceSupplierAdvanceLinkViewV1? Link, FinanceSupplierAdvanceOffsetViewV1? Offset, string? Code, bool Replayed,
    string? CorrelationId);

public sealed record FinanceSupplierAdvanceOffsetPageV1(IReadOnlyList<FinanceSupplierAdvanceOffsetViewV1> Items);

public interface IFinanceSupplierAdvanceServiceV1
{
    Task<FinanceSupplierAdvanceCommandResultV1> LinkAsync(FinanceContext context, CommandMetadata metadata,
        LinkFinanceSupplierAdvanceV1 request, CancellationToken cancellationToken);

    Task<FinanceSupplierAdvanceCommandResultV1> ApproveOffsetAsync(FinanceContext context, CommandMetadata metadata,
        Guid proposalId, DecideFinanceSupplierAdvanceOffsetV1 request, CancellationToken cancellationToken);

    Task<FinanceSupplierAdvanceCommandResultV1> RejectOffsetAsync(FinanceContext context, CommandMetadata metadata,
        Guid proposalId, DecideFinanceSupplierAdvanceOffsetV1 request, CancellationToken cancellationToken);

    Task<(ReadOutcome Outcome, FinanceSupplierAdvanceOffsetPageV1? Page)> PendingOffsetsAuthorizedAsync(FinanceContext context,
        CancellationToken cancellationToken);
}
