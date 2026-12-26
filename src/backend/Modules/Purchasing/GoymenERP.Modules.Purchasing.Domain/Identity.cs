namespace GoymenERP.Modules.Purchasing.Domain;

internal static class Identity
{
    public static Guid Require(Guid value, string parameterName) =>
        value == Guid.Empty ? throw new ArgumentException("Kimlik boş olamaz.", parameterName) : value;
}

/// <summary>The caller's expected version is not the current one; the record changed underneath it.</summary>
public sealed class PurchasingVersionConflictException(long expected, long current)
    : Exception("Satınalma kaydının sürümü değişti.")
{
    public long ExpectedVersion { get; } = expected;
    public long CurrentVersion { get; } = current;
}

/// <summary>
/// A purchasing rule refused the operation. <see cref="Code"/> is stable and machine-readable so
/// a test or a later application layer can tell WHICH rule held, never only that some rule did.
/// Nothing is partly applied when this is thrown.
/// </summary>
public sealed class PurchasingRuleException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}

/// <summary>The stable refusal codes of the Purchasing domain.</summary>
public static class PurchasingRuleCodes
{
    /// <summary>
    /// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4 "Mal kabul atlansın"): a service (HZM) order line
    /// has no goods receipt and no stock entry; it is closed by the incoming invoice.
    /// </summary>
    public const string ServiceLineNotReceivable = "purchasing_service_line_not_receivable";

    /// <summary>
    /// B2c-2: a service line is in a service unit (kg; saat as a service measure; sefer, adet as whole counts — SINAN-CEVAP 7568477609);
    /// a service measure is used only on a service line. Uygulama ayrıntısı (geri alınabilir): a service line is not broken down
    /// into technical slices (a technical slice is a steel breakdown of a goods line).
    /// </summary>
    public const string ServiceLineUnitInvalid = "purchasing_service_line_unit_invalid";

    /// <summary>B2c-2, Uygulama ayrıntısı (geri alınabilir): a service line has no technical breakdown.</summary>
    public const string ServiceLineNotBreakable = "purchasing_service_line_not_breakable";

    /// <summary>AK-3 (SAT-D437): a theoretical kg/piece snapshot is not positive, too fine or without its source version.</summary>
    public const string TheoreticalKilogramsInvalid = "purchasing_theoretical_kilograms_invalid";

    /// <summary>AK-3 (SAT-D437, fail-closed): a piece line has no theoretical kg source, so the order is not approved.</summary>
    public const string TheoreticalKilogramsMissing = "purchasing_theoretical_kilograms_missing";

    /// <summary>AK-3 (SAT-D437): a snapshot is only recorded on a Draft piece general line that has none yet.</summary>
    public const string TheoreticalKilogramsNotApplicable = "purchasing_theoretical_kilograms_not_applicable";

    public const string ReceiptAdjustmentReasonInvalid = "purchasing_receipt_adjustment_reason_invalid";
    public const string ReceiptAdjustmentDuplicate = "purchasing_receipt_adjustment_duplicate";
    public const string ReceiptAdjustmentInvalid = "purchasing_receipt_adjustment_invalid";
    public const string ReceiptAdjustmentExceedsAcceptance = "purchasing_receipt_adjustment_exceeds_acceptance";
    public const string ReceiptAdjustmentAcceptanceNotFound = "purchasing_receipt_adjustment_acceptance_not_found";
    public const string RequestNotDraft = "purchasing_request_not_draft";
    public const string RequestNotSubmitted = "purchasing_request_not_submitted";
    public const string RequestWithoutLines = "purchasing_request_without_lines";

    /// <summary>
    /// A1-2b (SAT-D219, SAT-D220; fail-closed): a new request line records a Sales source only when the Application layer has read it through
    /// the Sales order line reference port (A4b); without that port the request is refused with this code.
    /// </summary>
    public const string RequestSourceSalesUnavailable = "purchasing_request_source_sales_unavailable";

    /// <summary>A1-1 (ALS-D2, ALS-D16): an order is opened only for an APPROVED request.</summary>
    public const string RequestNotApproved = "purchasing_request_not_approved";

    /// <summary>A1-1 (No.161 §1): only a Submitted or Approved request is rejected.</summary>
    public const string RequestNotRejectable = "purchasing_request_not_rejectable";

    /// <summary>A1-1 (ALS-D2): the preparer or the submitter cannot approve or reject the same request (hazırlayan ≠ onaylayan).</summary>
    public const string RequestSameActor = "purchasing_request_same_actor";

    /// <summary>A1-1 (fail-closed): the request's preparer or submitter is not recorded, so maker ≠ checker cannot be measured.</summary>
    public const string RequestMakerUnknown = "purchasing_request_maker_unknown";

    /// <summary>A2a-5a (ALS-D3, Fable F-015): the order's preparer cannot approve the same order (hazırlayan ≠ onaylayan).</summary>
    public const string OrderSameActor = "purchasing_order_same_actor";

    /// <summary>A2a-5a (fail-closed): the order's preparer is not recorded, so maker ≠ checker cannot be measured and no one approves it.</summary>
    public const string OrderMakerUnknown = "purchasing_order_maker_unknown";

    /// <summary>A1-1 (No.161 §1): a rejection needs a reason.</summary>
    public const string RequestRejectionReasonRequired = "purchasing_request_rejection_reason_required";

    /// <summary>A1-1: a rejection reason longer than the stored bound is refused, never cut.</summary>
    public const string RequestRejectionReasonTooLong = "purchasing_request_rejection_reason_too_long";

    /// <summary>A1-1 (No.161 §1): a request with an APPROVED bound order cannot be rejected; the order is cancelled first.</summary>
    public const string RequestHasApprovedOrder = "purchasing_request_has_approved_order";

    /// <summary>A1-1b (ALS-D46): only a Submitted request (no decision yet) is withdrawn.</summary>
    public const string RequestNotWithdrawable = "purchasing_request_not_withdrawable";

    /// <summary>A1-1b (ALS-D46, ALS-D47): only the request's preparer (creator) or submitter withdraws it.</summary>
    public const string RequestNotPreparer = "purchasing_request_not_preparer";

    /// <summary>A1-1b (ALS-D46): a withdrawal needs a reason.</summary>
    public const string RequestWithdrawalReasonRequired = "purchasing_request_withdrawal_reason_required";

    /// <summary>A1-1b: a withdrawal reason longer than the stored bound is refused, never cut.</summary>
    public const string RequestWithdrawalReasonTooLong = "purchasing_request_withdrawal_reason_too_long";

    public const string OrderNotDraft = "purchasing_order_not_draft";

    /// <summary>KLN-D130: the order carries a rejection mark; it is neither approved nor rejected again until its preparer changes or resubmits it.</summary>
    public const string OrderRejected = "purchasing_order_rejected";

    /// <summary>KLN-D130: a resubmission needs a rejection mark to clear.</summary>
    public const string OrderNotRejected = "purchasing_order_not_rejected";

    /// <summary>KLN-D130 (the ALS-D47 maker rule): only the order's recorded preparer resubmits it.</summary>
    public const string OrderNotPreparer = "purchasing_order_not_preparer";

    /// <summary>KLN-D130: a rejection needs a reason.</summary>
    public const string OrderRejectionReasonRequired = "purchasing_order_rejection_reason_required";

    /// <summary>KLN-D130: a rejection reason longer than the stored bound is refused, never cut.</summary>
    public const string OrderRejectionReasonTooLong = "purchasing_order_rejection_reason_too_long";

    /// <summary>AG-031 (ALS-D140/D141): line decisions. The kind is chosen on a service/expense line only, and a department line names its department.</summary>
    public const string LineApprovalKindInvalid = "purchasing_line_approval_kind_invalid";
    public const string LineApprovalKindRequired = "purchasing_line_approval_kind_required";
    public const string LineApprovalLimitMissing = "purchasing_line_approval_limit_missing";
    public const string LineApprovalAmountUnknown = "purchasing_line_approval_amount_unknown";
    public const string LineApprovalStepMismatch = "purchasing_line_approval_step_mismatch";
    public const string LineApprovalSameActor = "purchasing_line_approval_same_actor";
    public const string LineAlreadyDecided = "purchasing_line_already_decided";

    /// <summary>AG-031: a service line that was approved before or has an acceptance is not refused by a line decision.</summary>
    public const string LineServiceStarted = "purchasing_line_service_started";

    public const string OrderNotApproved = "purchasing_order_not_approved";
    public const string OrderWithoutLines = "purchasing_order_without_lines";

    /// <summary>A1-3 (No.161 §2): only an APPROVED order's unaccepted remainder is cancelled (a Draft or an already cancelled order is not).</summary>
    public const string OrderNotCancellable = "purchasing_order_not_cancellable";

    /// <summary>A1-3 (fail-closed): every line is fully accepted; a cancellation that would cancel nothing is not recorded.</summary>
    public const string OrderNothingToCancel = "purchasing_order_nothing_to_cancel";

    /// <summary>A bulk receipt of the order waits for an approval: the remainder is not cancelled and no line is closed until it is decided.</summary>
    public const string OrderReceiptPending = "purchasing_order_receipt_pending";

    /// <summary>A1-3 (No.161 §2): a cancellation needs a reason.</summary>
    public const string OrderCancellationReasonRequired = "purchasing_order_cancellation_reason_required";

    /// <summary>A1-3: a cancellation reason longer than the stored bound is refused, never cut.</summary>
    public const string OrderCancellationReasonTooLong = "purchasing_order_cancellation_reason_too_long";

    /// <summary>A1-3: the order's remainder was cancelled; no acceptance share or breakdown is added to it.</summary>
    public const string OrderCancelled = "purchasing_order_cancelled";

    /// <summary>ALC-SC33 (FNS-D79): an order exchange rate is a positive number within the Settings rate bounds; a wider one is refused, never rounded.</summary>
    public const string OrderExchangeRateInvalid = "purchasing_order_exchange_rate_invalid";

    /// <summary>ALC-SC33 (FNS-D79): an order without a currency, or one in the functional currency, carries no exchange rate.</summary>
    public const string OrderExchangeRateNotApplicable = "purchasing_order_exchange_rate_not_applicable";

    /// <summary>ALC-SC33 (FNS-D80): the rate is locked at approval; a later change needs a revision with re-approval (ALS-D9).</summary>
    public const string OrderExchangeRateLocked = "purchasing_order_exchange_rate_locked";

    /// <summary>ALC-SC33 (FNS-D80): a foreign-currency order without a rate in the functional currency is not approved.</summary>
    public const string OrderExchangeRateRequired = "purchasing_order_exchange_rate_required";

    /// <summary>ALC-SC33 (FNS-D91): a rate-change reason longer than the stored bound is refused, never cut.</summary>
    public const string OrderExchangeRateReasonTooLong = "purchasing_order_exchange_rate_reason_too_long";

    /// <summary>A3 API-30 (ALS-D33): a delivery schedule is recorded on a general line; a technical line's quantity is counted in its general line's schedule.</summary>
    public const string ScheduleOnTechnicalLine = "purchasing_schedule_on_technical_line";

    /// <summary>API-11 (ALS-D10/D12): only an APPROVED order's line is closed or reopened (a Draft order's is not).</summary>
    public const string LineNotClosable = "purchasing_line_not_closable";

    /// <summary>API-11: a technical slice is closed or reopened with its general line, never alone.</summary>
    public const string LineClosureOnTechnicalLine = "purchasing_line_closure_on_technical_line";

    /// <summary>API-11 (fail-closed): the line is fully accepted; a closure that would close nothing is not recorded.</summary>
    public const string LineNothingToClose = "purchasing_line_nothing_to_close";

    /// <summary>API-11: the line is already closed; a second closure is refused.</summary>
    public const string LineAlreadyClosed = "purchasing_line_already_closed";

    /// <summary>API-11 (ALS-D12): a closure needs a reason.</summary>
    public const string LineClosureReasonRequired = "purchasing_line_closure_reason_required";

    /// <summary>API-11: a closure reason longer than the stored bound is refused, never cut.</summary>
    public const string LineClosureReasonTooLong = "purchasing_line_closure_reason_too_long";

    /// <summary>API-11 reopening (ALS-D10): only a closed line is reopened.</summary>
    public const string LineNotClosed = "purchasing_line_not_closed";

    /// <summary>API-11 reopening: a reopening needs a reason.</summary>
    public const string LineReopenReasonRequired = "purchasing_line_reopen_reason_required";

    /// <summary>API-11 reopening: a reopening reason longer than the stored bound is refused, never cut.</summary>
    public const string LineReopenReasonTooLong = "purchasing_line_reopen_reason_too_long";

    /// <summary>A3 API-30: a delivery schedule has at least one slice (a schedule is replaced as a whole, never emptied).</summary>
    public const string ScheduleEmpty = "purchasing_schedule_empty";

    /// <summary>A3 API-30: a line's schedule holds at most <see cref="Orders.PurchaseOrder.MaximumScheduleSlices"/> slices.</summary>
    public const string ScheduleTooManySlices = "purchasing_schedule_too_many_slices";

    /// <summary>A3 API-30: the same slice id twice in one schedule.</summary>
    public const string ScheduleDuplicateSliceId = "purchasing_schedule_duplicate_slice_id";

    /// <summary>A3 API-30: every delivery slice carries a quantity above zero.</summary>
    public const string ScheduleSliceNotPositive = "purchasing_schedule_slice_not_positive";

    /// <summary>A3 API-30 (plan API-30 "toplam = satır miktarı"): the slices together equal the line's ordered quantity exactly.</summary>
    public const string ScheduleTotalMismatch = "purchasing_schedule_total_mismatch";

    /// <summary>A3 API-30, ALS-D81 (Sinan #66 6816723313 madde 3): after a partial acceptance only the remaining quantity's termin
    /// changes; a new schedule that moves, re-dates, renames or shrinks below the received part a slice the acceptance covers is refused.</summary>
    public const string ScheduleReceivedPortionLocked = "purchasing_schedule_received_portion_locked";

    public const string DuplicateLineId = "purchasing_duplicate_line_id";
    public const string LineNotFound = "purchasing_line_not_found";
    public const string TechnicalLineNotBreakable = "purchasing_technical_line_not_breakable";
    public const string SliceExceedsRemaining = "purchasing_slice_exceeds_remaining";
    public const string DuplicateAcceptanceId = "purchasing_duplicate_acceptance_id";
    public const string AcceptanceExceedsRemaining = "purchasing_acceptance_exceeds_remaining";
    public const string UnitMismatch = "purchasing_unit_mismatch";
    public const string QuantityBelowZero = "purchasing_quantity_below_zero";

    /// <summary>PUR-4a: a line bound to a request line on an order that was not opened for a request.</summary>
    public const string SourceLineWithoutRequest = "purchasing_source_line_without_request";

    /// <summary>PUR-4a: the same request line bound twice in one order.</summary>
    public const string DuplicateSourceLine = "purchasing_duplicate_source_line";

    /// <summary>PUR-4a (store, at approval): the approved shares of a request line across orders would exceed its need (Sinan 5738113623 §1).</summary>
    public const string RequestLineOverSourced = "purchasing_request_line_over_sourced";

    /// <summary>A2a-1 (TEK-01, ALS-D5): a priced line needs the order's currency (the Settings money profile it was verified against).</summary>
    public const string PriceCurrencyRequired = "purchasing_price_currency_required";

    /// <summary>ALS-D172: a new order line has a price, zero included, or says that its price comes later.</summary>
    public const string PriceRequired = "purchasing_price_required";

    /// <summary>ALS-D172: a line cannot carry a price and say that the price comes later.</summary>
    public const string PriceLaterWithPrice = "purchasing_price_later_with_price";

    /// <summary>
    /// A2a-1: a unit price is never negative. Sinan (#66 6704170096): an explicit 0 is a price — its line amount is 0 — and stays
    /// apart from no price ("fiyat bekliyor", ALS-D18).
    /// </summary>
    public const string PriceNegative = "purchasing_price_negative";

    /// <summary>A2a-1 (Ö2): the unit price or the discount amount carries more decimals than the money profile allows; refused, never rounded.</summary>
    public const string PriceScaleExceeded = "purchasing_price_scale_exceeded";

    /// <summary>
    /// A2a-1 (ALS-D51, ALS-D58, ALS-D60): the price unit is not the line's entry unit and no unit conversion is published (the
    /// Product conversion port is deferred), so the line amount cannot be computed; fail-closed, never a guessed factor.
    /// </summary>
    public const string PriceUnitConversionUnavailable = "purchasing_price_unit_conversion_unavailable";

    /// <summary>A2a-1 (ALS-D5): a discount is a percent OR an amount, never both.</summary>
    public const string DiscountKindConflict = "purchasing_discount_kind_conflict";

    /// <summary>A2a-1: a discount percent is 0..100 with at most <see cref="Orders.PurchaseOrderLinePrice.PercentScale"/> decimals.</summary>
    public const string DiscountPercentOutOfRange = "purchasing_discount_percent_out_of_range";

    /// <summary>A2a-1: a discount amount is never negative and never above the unit price (the net never goes below zero).</summary>
    public const string DiscountExceedsPrice = "purchasing_discount_exceeds_price";

    /// <summary>A2a-2 (ALS-D38): a maturity surcharge (vade farkı) is a percent OR an amount, never both.</summary>
    public const string DeferralKindConflict = "purchasing_deferral_kind_conflict";

    /// <summary>A2a-2 (ALS-D75): a maturity surcharge is never entered on a 0 price (Sinan, EK13).</summary>
    public const string DeferralOnZeroPrice = "purchasing_deferral_on_zero_price";

    /// <summary>A2a-2: a maturity surcharge percent is 0..100 with at most <see cref="Orders.PurchaseOrderLinePrice.PercentScale"/> decimals (the Sales bound).</summary>
    public const string DeferralPercentOutOfRange = "purchasing_deferral_percent_out_of_range";

    /// <summary>A2a-2: a maturity surcharge amount is never negative.</summary>
    public const string DeferralAmountNegative = "purchasing_deferral_amount_negative";

    /// <summary>A2a-1: the price, quantity and discount cannot be computed exactly within System.Decimal or the stored columns.</summary>
    public const string PriceOutOfRange = "purchasing_price_out_of_range";

    /// <summary>
    /// A line-level guard fired although the aggregate had already checked the same bound. The
    /// aggregate is the single authority for every share bound; this code marks the second,
    /// defensive check so a test can tell the two apart.
    /// </summary>
    public const string InternalInvariant = "purchasing_internal_invariant";
}
