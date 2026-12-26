namespace GoymenERP.Modules.Sales.Domain;

internal static class Identity
{
    public static Guid Require(Guid value, string parameterName) =>
        value == Guid.Empty ? throw new ArgumentException("Kimlik boş olamaz.", parameterName) : value;
}

/// <summary>
/// The caller's expected version is not the current one: the record changed underneath it
/// (the Purchasing / Logistics / Manufacturing / Product pattern). Nothing is applied.
/// <see cref="Code"/> is <see cref="SalesRuleCodes.VersionConflict"/>.
/// </summary>
public sealed class SalesVersionConflictException(long expected, long current)
    : Exception("Satış taslağının sürümü değişti.")
{
    public string Code => SalesRuleCodes.VersionConflict;

    public long ExpectedVersion { get; } = expected;

    public long CurrentVersion { get; } = current;
}

/// <summary>
/// A sales rule refused the operation. <see cref="Code"/> is stable and machine-readable so a
/// test or a later application layer can tell WHICH rule held, never only that some rule did.
/// Nothing is partly applied when this is thrown. Caller errors (empty identity, null, an
/// undefined enum value, a non-positive quantity where a positive one is required) stay
/// <see cref="ArgumentException"/>s.
/// </summary>
public sealed class SalesRuleException(string code, string message, Guid? lineId = null) : InvalidOperationException(message)
{
    public string Code { get; } = code;

    /// <summary>The client line id a per-line refusal is about (K3 Head B: the commercial revision names the line); null for a draft-level rule.</summary>
    public Guid? LineId { get; } = lineId;
}

/// <summary>The stable refusal codes of the Sales domain. All prefixed <c>sales_</c>.</summary>
public static class SalesRuleCodes
{
    /// <summary>Raised as <see cref="SalesVersionConflictException"/>, not as a rule refusal.</summary>
    public const string VersionConflict = "sales_version_conflict";

    public const string DraftNotDraft = "sales_draft_not_draft";
    public const string DraftWithoutLines = "sales_draft_without_lines";

    /// <summary>The internal approval transition is not allowed from the draft's current approval state (SALES-A1; also: lines of a submitted or approved draft do not change).</summary>
    public const string StateConflict = "sales_state_conflict";

    /// <summary>A rejection reason longer than the technical bound; refused, never cut.</summary>
    public const string ApprovalReasonTooLong = "sales_approval_reason_too_long";
    public const string TooManyLines = "sales_too_many_lines";
    public const string DuplicateLineId = "sales_duplicate_line_id";
    public const string NoteTooLong = "sales_note_too_long";

    /// <summary>A snapshot names another company than the draft's (server-resolved) company.</summary>
    public const string SnapshotCompanyMismatch = "sales_snapshot_company_mismatch";

    /// <summary>The product or money snapshot was taken for another date than the draft's business date.</summary>
    public const string SnapshotDateMismatch = "sales_snapshot_date_mismatch";

    /// <summary>The money snapshot was answered for another operation than the sales draft's (<c>sales.order-draft.v1</c>).</summary>
    public const string SnapshotOperationMismatch = "sales_snapshot_operation_mismatch";

    /// <summary>The selected order unit is not the unit the Product owner's snapshot binds as the order unit.</summary>
    public const string ProductUnitMismatch = "sales_product_unit_mismatch";

    /// <summary>The order unit profile is inactive or not effective on the draft's business date (the Settings port's validity obligation; CARİ #306 P2-2).</summary>
    public const string UnitProfileNotInEffect = "sales_unit_profile_not_in_effect";

    /// <summary>The money profile is inactive or not effective on the draft's business date (CARİ #306 P3-R1).</summary>
    public const string MoneyProfileNotInEffect = "sales_money_profile_not_in_effect";

    /// <summary>The order unit's dimension is neither kilogram nor a count dimension; Sales invents no unit for it (Ö2; only kilogram is approved in Settings today).</summary>
    public const string UnitUnsupported = "sales_unit_unsupported";

    /// <summary>The quantity's dimension (kilogram / piece) is not the order unit profile's dimension, or two quantities of different units met.</summary>
    public const string UnitMismatch = "sales_unit_mismatch";

    /// <summary>A quantity arithmetic would go below zero (a plan larger than what it plans).</summary>
    public const string QuantityBelowZero = "sales_quantity_below_zero";

    /// <summary>More decimals than the applied scale (min(profile, Ö2's 3)); refused, never rounded.</summary>
    public const string QuantityScaleExceeded = "sales_quantity_scale_exceeded";

    /// <summary>A unit price needs its price unit and a price unit needs a price (#257).</summary>
    public const string PriceUnitPairing = "sales_price_unit_pairing";

    // K3 (Sinan 5748258299): manual price and discount before a price list. Mathematical validity only —
    // no minimum price, margin floor or maximum discount is a rule here (none exists; none is invented).
    /// <summary>The unit price text carries more decimals than the approved money profile's scale; nothing is rounded.</summary>
    public const string PriceScaleExceeded = "sales_price_scale_exceeded";
    /// <summary>The price unit is none of the product owner's three unit bindings (stock, sales, order).</summary>
    public const string PriceUnitUnsupported = "sales_price_unit_unsupported";

    /// <summary>
    /// SAT-D541 guard: an order line's price unit must be its order
    /// unit — a price in another unit is refused openly instead of leaving the line without an amount (PriceUnitNotOrderUnit).
    /// </summary>
    public const string PriceUnitNotOrderUnit = "sales_price_unit_not_order_unit";

    /// <summary>YOL-D259: the old order number is blank or too long.</summary>
    public const string LegacyOrderNoInvalid = "sales_legacy_order_no_invalid";

    /// <summary>YOL-D259: a line of an order carried over from the old system has no, a too long or a repeated old line number.</summary>
    public const string LegacyLineNoInvalid = "sales_legacy_line_no_invalid";

    /// <summary>SAT-D556: a line's certificate request is one of the four shared codes (MaterialCertificateRequestsV1), exactly.</summary>
    public const string CertificateRequestUnknown = "sales_certificate_request_unknown";
    /// <summary>The discount percent is outside 0..100 (a percentage, not a threshold).</summary>
    public const string DiscountOutOfRange = "sales_discount_out_of_range";
    /// <summary>A discount without a unit price: a percentage of nothing (ASSUMPTION-SALESP-1).</summary>
    public const string DiscountWithoutPrice = "sales_discount_without_price";
    // AT-018 / AT-021 (user decision 2026-09-30): the list-price reference and the visible adjustments.
    /// <summary>A discount is a percent OR an amount, never both; a surcharge likewise.</summary>
    public const string AdjustmentKindConflict = "sales_adjustment_kind_conflict";
    /// <summary>An amount (discount or surcharge) carries more decimals than the money profile's scale; nothing is rounded.</summary>
    public const string AdjustmentScaleExceeded = "sales_adjustment_scale_exceeded";
    /// <summary>A surcharge percent outside 0..100.</summary>
    public const string SurchargeOutOfRange = "sales_surcharge_out_of_range";
    /// <summary>A surcharge, a discount amount or a reference without a unit price.</summary>
    public const string AdjustmentWithoutPrice = "sales_adjustment_without_price";
    /// <summary>A discount amount larger than the unit price: a net below zero.</summary>
    public const string DiscountExceedsPrice = "sales_discount_exceeds_price";
    /// <summary>The reference is in another price unit than the line's price.</summary>
    public const string PriceReferenceMismatch = "sales_price_reference_mismatch";
    /// <summary>The line quantity no longer belongs to the immutable referenced price tier.</summary>
    public const string PriceReferenceQuantityMismatch = "sales_price_reference_quantity_mismatch";
    /// <summary>The unit price cannot be represented exactly by the deterministic decimal calculator.</summary>
    public const string PriceValueUnrepresentable = "sales_price_value_unrepresentable";
    public const string DiscountPercentUnrepresentable = "sales_discount_percent_unrepresentable";
    public const string DiscountAmountUnrepresentable = "sales_discount_amount_unrepresentable";
    public const string SurchargePercentUnrepresentable = "sales_surcharge_percent_unrepresentable";
    public const string SurchargeAmountUnrepresentable = "sales_surcharge_amount_unrepresentable";
    /// <summary>All inputs are representable, but their exact intermediate arithmetic exceeds decimal.</summary>
    public const string PriceCalculationOverflow = "sales_price_calculation_overflow";
    /// <summary>
    /// AT-021: the net price is below the reference's floor. No approver for an exception is decided, so it is refused
    /// (fail-closed), never passed silently (ASSUMPTION-PRL-5).
    /// </summary>
    public const string PriceBelowFloor = "sales_price_below_floor";
    /// <summary>A below-floor commercial snapshot exists but its separate exception is not approved.</summary>
    public const string PriceFloorExceptionPending = "sales_price_floor_exception_pending";
    /// <summary>The exception command must name every current below-floor line exactly once.</summary>
    public const string PriceFloorExceptionLinesMismatch = "sales_price_floor_exception_lines_mismatch";
    /// <summary>The actor who requested the current exception cannot approve it.</summary>
    public const string PriceFloorExceptionSameActor = "sales_price_floor_exception_same_actor";
    /// <summary>An exception approval reason is required.</summary>
    public const string PriceFloorExceptionReasonRequired = "sales_price_floor_exception_reason_required";
    /// <summary>
    /// SAT-D2 / API-12: a line's positive discount exceeds the limit of the actor who set it (or no limit is defined for
    /// them, or the line was never checked) and is not approved by another person yet.
    /// </summary>
    public const string DiscountExceptionPending = "sales_discount_exception_pending";
    /// <summary>The discount exception command must name every current over-limit discount line exactly once.</summary>
    public const string DiscountExceptionLinesMismatch = "sales_discount_exception_lines_mismatch";
    /// <summary>The actor who set the over-limit discount cannot approve it (hazırlayan ≠ onaylayan).</summary>
    public const string DiscountExceptionSameActor = "sales_discount_exception_same_actor";
    /// <summary>A discount exception approval reason is required.</summary>
    public const string DiscountExceptionReasonRequired = "sales_discount_exception_reason_required";
    /// <summary>A commercial revision must name every current line exactly once and no other line.</summary>
    public const string RevisionLinesMismatch = "sales_revision_lines_mismatch";
    /// <summary>A commercial revision that changes no value is refused: an approval is never discarded for nothing (ASSUMPTION-SALESP-5).</summary>
    public const string RevisionNoChange = "sales_revision_no_change";
    /// <summary>
    /// DEC-SAL-002 quantity revision: the change carries its reason (the task's "gerekçe ile"); a blank reason is refused,
    /// never defaulted. The price revision keeps its own shape (no reason member), unchanged.
    /// </summary>
    public const string RevisionReasonRequired = "sales_revision_reason_required";
    /// <summary>A revision reason over the technical bound (the note's) is refused, never cut.</summary>
    public const string RevisionReasonTooLong = "sales_revision_reason_too_long";

    /// <summary>
    /// API-04 (fail-closed, NEEDS-SINAN): the customer or the currency of an order with a PRICED line is not changed — the
    /// prices were set (and, for a list reference, resolved by the SAT-D9 tier chain) for the old customer and currency, and
    /// no decision says whether they carry over or are restated.
    /// </summary>
    public const string HeaderRevisionPricedLines = "sales_header_revision_priced_lines";

    /// <summary>
    /// SAT-D152 (EK21): the customer of an order converted from a quote is never changed — for another customer the order is
    /// cancelled and a new quote or order is opened (the quote-to-order trail stays intact). The currency follows SAT-D128.
    /// </summary>
    public const string HeaderRevisionQuoteCustomer = "sales_header_revision_quote_customer";

    /// <summary>SAT-D30: an over-delivery approval names a line that is not on the order.</summary>
    public const string OverDeliveryLineUnknown = "sales_over_delivery_line_unknown";

    /// <summary>
    /// SAT-D216 (EK37): the person the delivery owner names as having made a shipment of the line does not approve the line's
    /// over-delivery ("sevki yapan kişi kendi işlemini onaylayamaz; başkası onaylar").
    /// </summary>
    public const string OverDeliverySelfApproval = "sales_over_delivery_self_approval";

    /// <summary>SAT-D17: a line closure names a line that is not on the order.</summary>
    public const string LineClosureLineUnknown = "sales_line_closure_line_unknown";

    /// <summary>SAT-D216 (EK37): the person who made a shipment of the line does not close it ("başkası kapatır").</summary>
    public const string LineClosureSelfClosure = "sales_line_closure_self_closure";

    /// <summary>SAT-D252: a source plan names a line that is not an active line of the order.</summary>
    public const string SourcePlanLineUnknown = "sales_source_plan_line_unknown";

    /// <summary>SAT-D252 / SAT-D255 (fail-closed): the line's order unit is not the kilogram; the allocation is not converted.</summary>
    public const string SourcePlanUnitUnsupported = "sales_source_plan_unit_unsupported";

    /// <summary>SAT-D252: the plan parts of a line do not add up to the line quantity.</summary>
    public const string SourcePlanSumMismatch = "sales_source_plan_sum_mismatch";

    /// <summary>SAT-D253 (3): the line is fully delivered; its plan no longer changes.</summary>
    public const string SourcePlanLineLocked = "sales_source_plan_line_locked";

    /// <summary>SAT-D123 (EK18): an order is not approved without due terms; they are entered (or changed) by a header revision.</summary>
    public const string DueTermsRequired = "sales_due_terms_required";

    /// <summary>DEC-SAL-003: a delivery-schedule update must name every current line exactly once and no other line.</summary>
    public const string ScheduleLinesMismatch = "sales_schedule_lines_mismatch";
    /// <summary>
    /// DEC-SAL-003 dates-only scope: a delivery-schedule update names each line's CURRENT slices exactly (same ids,
    /// none added or removed); the quantities are not re-split. Re-splitting is not in the decision's text and is not
    /// invented here.
    /// </summary>
    public const string ScheduleSlicesMismatch = "sales_schedule_slices_mismatch";
    /// <summary>A delivery-schedule update that changes no date is refused: no empty audited change is recorded.</summary>
    public const string ScheduleNoChange = "sales_schedule_no_change";

    /// <summary>
    /// DEC-SAL-005 / AT-007: a cancellation carries its reason (the master report's "silme yok … sebep ile"); a blank
    /// reason is refused, never defaulted.
    /// </summary>
    public const string CancellationReasonRequired = "sales_cancellation_reason_required";
    /// <summary>A cancellation reason over the technical bound (the note's) is refused, never cut.</summary>
    public const string CancellationReasonTooLong = "sales_cancellation_reason_too_long";

    /// <summary>No 30 ("Zorla kapatma … gerekçe zorunlu, audit"): a blank force-close reason is refused, never defaulted.</summary>
    public const string ForceCloseReasonRequired = "sales_force_close_reason_required";
    /// <summary>A force-close reason over the technical bound (the note's) is refused, never cut.</summary>
    public const string ForceCloseReasonTooLong = "sales_force_close_reason_too_long";

    /// <summary>SAT-D538: a credit order converted to cash carries its reason; a blank reason is refused, never defaulted.</summary>
    public const string CashConversionReasonRequired = "sales_cash_conversion_reason_required";
    /// <summary>SAT-D538: a cash-conversion reason over the technical bound (the note's) is refused, never cut.</summary>
    public const string CashConversionReasonTooLong = "sales_cash_conversion_reason_too_long";
    /// <summary>SAT-D538 ("geri dönüş yok"): an order already converted to cash is not converted again and never back.</summary>
    public const string CashConversionAlreadyRecorded = "sales_cash_conversion_already_recorded";

    // Partial delivery (user decision 2026-09-30): the undelivered remainder of a partly delivered line is cancelled or its
    // quantity revised, with approval; the delivered and loaded part is kept.
    /// <summary>The line has no recorded shipment yet: it is not partly delivered, so its remainder is not this command's (a revision is).</summary>
    public const string RemainderNotStarted = "sales_remainder_not_started";
    /// <summary>Nothing of the line is left beyond what the delivery owner has loaded: there is no remainder to cancel.</summary>
    public const string RemainderNone = "sales_remainder_none";
    /// <summary>The new quantity is below what the delivery owner has loaded (loaded ≥ shipped ≥ delivered): never reduced below it.</summary>
    public const string RemainderBelowFloor = "sales_remainder_below_floor";

    /// <summary>SAT-D553: a remainder change would raise a line beyond the quantity its discount/floor approval was given for.</summary>
    public const string RemainderExceedsExceptionScope = "sales_remainder_exceeds_exception_scope";
    /// <summary>
    /// SAT-D104 (EK13): a quantity revision may not take a line below what the delivery owner (Logistics) has already SHIPPED
    /// for it; refused on that line.
    /// </summary>
    public const string RevisionBelowShipped = "sales_revision_below_shipped";
    /// <summary>
    /// SAT-D112 (EK14): a decrease may not take a line below its LOADED total (shipped + waiting on the vehicle, Logistics'
    /// cumulative loaded): a load already on the vehicle above the new quantity would otherwise only be stopped by Logistics'
    /// shipment-time cap (the safety net). Refused on that line, at the revision and again at the re-approval's submission and
    /// approval.
    /// </summary>
    public const string RevisionBelowLoaded = "sales_revision_below_loaded";
    /// <summary>
    /// B2c-3 (the invariant of SINAN-CEVAP #1189 7592231410 items 2 and 4): a quantity revision or a line revision may not take a
    /// service (HZM) line below what active invoices hold of it, nor remove a service line active invoices hold — the
    /// <see cref="RevisionBelowShipped"/> pattern for a line that is invoiced without a dispatch note. Refused on that line.
    /// </summary>
    public const string RevisionBelowInvoiced = "sales_revision_below_invoiced";
    /// <summary>The revised quantity equals the current one: an approval is not asked for nothing.</summary>
    public const string RemainderNoChange = "sales_remainder_no_change";
    /// <summary>The command names a line the order does not have.</summary>
    public const string RemainderLineUnknown = "sales_remainder_line_unknown";

    // API-20 / API-21 (plan §3.2, S-01): the sales request and its approval (delegation No 160, 161).
    /// <summary>A sales request is stored only with at least one line (1–500, the draft's bound).</summary>
    public const string RequestWithoutLines = "sales_request_without_lines";
    /// <summary>
    /// No 161 (SINAN_KARARLARI_2026-10-27 §1 for the same transition): a rejection carries its reason; a blank reason is
    /// refused, never defaulted.
    /// </summary>
    public const string RequestRejectionReasonRequired = "sales_request_rejection_reason_required";
    /// <summary>A rejection reason over the technical bound (the note's) is refused, never cut.</summary>
    public const string RequestRejectionReasonTooLong = "sales_request_rejection_reason_too_long";

    /// <summary>
    /// No 161 (fail-closed): a request with ANY order that is not cancelled — converted from a quote covering it, whatever its
    /// approval state, force-closed included — cannot be rejected; the order is cancelled first. The wire value keeps its
    /// first name (<c>…_has_approved_order</c>) so clients that decode it do not break; SAT-D23 confirms that a never-approved
    /// (pending) order blocks as well.
    /// </summary>
    public const string RequestHasApprovedOrder = "sales_request_has_approved_order";

    // API-22 / API-23 / API-24 (plan §3.2, S-01): the sales quote (delegation No 162, 163).
    /// <summary>A sales quote is stored only with at least one line (1–500, the draft's bound).</summary>
    public const string QuoteWithoutLines = "sales_quote_without_lines";
    /// <summary>A validity date before the quote's own business date is not a date range; refused (no default validity is chosen).</summary>
    public const string QuoteValidUntilBeforeDate = "sales_quote_valid_until_before_date";
    /// <summary>A quote names the same request twice, or more requests than the technical bound.</summary>
    public const string QuoteRequestsInvalid = "sales_quote_requests_invalid";
    /// <summary>
    /// A loss carries its reason: SAT-D25's entry of the Settings list, and the free-text explanation when that entry asks for
    /// one (the list's own flag); a blank explanation where one is required is refused, never defaulted.
    /// </summary>
    public const string QuoteLossReasonRequired = "sales_quote_loss_reason_required";
    /// <summary>A loss explanation over the technical bound (the note's) is refused, never cut.</summary>
    public const string QuoteLossReasonTooLong = "sales_quote_loss_reason_too_long";
    /// <summary>No 160: an order is not opened from a quote while any request it covers is not approved (default-deny).</summary>
    public const string QuoteRequestNotApproved = "sales_quote_request_not_approved";
    /// <summary>
    /// SAT-D24: the quote's validity date precedes the SERVER's business day (Europe/Istanbul, SAT-D10 — never a client date)
    /// and its current revision carries no recorded expired-quote approval (SAT-D44); the conversion is refused.
    /// </summary>
    public const string QuoteExpired = "sales_quote_expired";
    /// <summary>SAT-D24: an expired-quote approval is asked for a quote that is not expired on the server's business day.</summary>
    public const string QuoteNotExpired = "sales_quote_not_expired";
    /// <summary>SAT-D24: the quote's current revision already carries an expired-quote approval (one per revision).</summary>
    public const string QuoteExpiryAlreadyApproved = "sales_quote_expiry_already_approved";

    public const string TooManySlices = "sales_too_many_slices";
    public const string DuplicateSliceId = "sales_duplicate_slice_id";
    public const string SliceUnitMismatch = "sales_slice_unit_mismatch";

    /// <summary>The delivery slices of a line add up to more than the line; a shortfall is "unplanned", never "delivered".</summary>
    public const string SlicesExceedQuantity = "sales_slices_exceed_quantity";

    // ---- MOD-03 → Sales: the order's tax (SAT-D93/D97/D140/D147/D158) -----------------------------------------------------

    /// <summary>SAT-D140/D158: the buyer situation code is malformed (shape only; the Settings list decides membership).</summary>
    public const string TaxBuyerSituationInvalid = "sales_tax_buyer_situation_invalid";

    /// <summary>SAT-D158: the buyer situation is not in the Settings buyer situation list in force on the order's business date.</summary>
    public const string TaxBuyerSituationUnknown = "sales_tax_buyer_situation_unknown";

    /// <summary>SAT-D147: the exemption code is malformed (shape only).</summary>
    public const string TaxExemptionCodeInvalid = "sales_tax_exemption_code_invalid";

    /// <summary>SAT-D147 / SAT-D93: the exemption code is not in the Settings exemption list in force on the order's business date.</summary>
    public const string TaxExemptionCodeUnknown = "sales_tax_exemption_code_unknown";

    /// <summary>SAT-D147: an exemption code is chosen only for a situation whose effect is "KDV %0 with an exemption code".</summary>
    public const string TaxExemptionCodeNotApplicable = "sales_tax_exemption_code_not_applicable";

    /// <summary>SAT-D147: the buyer's document number and date are given together (and the number is at most 64 characters).</summary>
    public const string TaxBuyerDocumentIncomplete = "sales_tax_buyer_document_incomplete";

    /// <summary>SAT-D147: a buyer document is given only for a situation that requires one.</summary>
    public const string TaxBuyerDocumentNotApplicable = "sales_tax_buyer_document_not_applicable";

    /// <summary>SAT-D139: the item type of a line's tax override is not one of the Settings item types.</summary>
    public const string TaxItemTypeUnknown = "sales_tax_item_type_unknown";

    /// <summary>SAT-D97: a line's tax override needs a reason.</summary>
    public const string TaxOverrideReasonRequired = "sales_tax_override_reason_required";

    /// <summary>SAT-D97: the reason of a line's tax override is at most 4000 characters.</summary>
    public const string TaxOverrideReasonTooLong = "sales_tax_override_reason_too_long";

    /// <summary>SAT-D181: the picked VAT rate is not an entry of the Settings VAT rate list in force (or no list is entered).</summary>
    public const string TaxVatRateUnknown = "sales_tax_vat_rate_unknown";

    /// <summary>SAT-D181 (EK26) / SAT-D93 / SAT-D147: a picked VAT rate of 0 needs an exemption code from the exemption list.</summary>
    public const string TaxExemptionCodeRequired = "sales_tax_exemption_code_required";

    /// <summary>SAT-D181: the picked withholding ratio is not an entry of the Settings withholding ratio list in force (or none entered).</summary>
    public const string TaxWithholdingRatioUnknown = "sales_tax_withholding_ratio_unknown";

    /// <summary>SAT-D147/D181: a withholding ratio is picked only for a line that carries VAT (never KDV %0 or an exempt default).</summary>
    public const string TaxWithholdingNotApplicable = "sales_tax_withholding_not_applicable";

    /// <summary>
    /// SAT-D175/D176 (EK25): a subcontract service ("fason hizmet") order carries ONLY lines whose product's item type is service
    /// (SAT-D149); a goods line is sold on a separate, normal order. Also the answer when the item type cannot be confirmed.
    /// </summary>
    public const string SubcontractLineNotService = "sales_subcontract_line_not_service";

    /// <summary>
    /// SAT-D195 (EK29): a subcontract service line never uses the price list (no list reference, no floor exception); its price is
    /// typed per kilogram and approved by the order's internal approval.
    /// </summary>
    public const string SubcontractPriceListNotUsed = "sales_subcontract_price_list_not_used";

    /// <summary>
    /// SAT-D167 (EK24): a line with any shipment — a dispatch note, a loading instruction or a stock allocation (or a recorded
    /// remainder change) — is neither removed nor given another product.
    /// </summary>
    public const string LineRevisionLineShipped = "sales_line_revision_line_shipped";

    /// <summary>SAT-D167: a product change names a line added in the same revision, and each added line replaces at most one line.</summary>
    public const string LineReplacementInvalid = "sales_line_replacement_invalid";

    /// <summary>SAT-D219 (EK38): a line with an open linked purchase order or production order is neither removed nor given another product.</summary>
    public const string LineRevisionLineLinked = "sales_line_revision_line_linked";

    /// <summary>SAT-D211: a quantity, price or header revision waits while the customer-rejected revision's removed lines are to be reinstated.</summary>
    public const string RevisionReinstatementPending = "sales_revision_reinstatement_pending";

    /// <summary>SAT-D167: a product change must name another product (the same product's quantity or price has its own revision).</summary>
    public const string LineReplacementSameProduct = "sales_line_replacement_same_product";

    /// <summary>SAT-D167: a line revision keeps at least one active line on the order (a wrong order is cancelled, DEC-SAL-005).</summary>
    public const string LineRevisionNoLinesLeft = "sales_line_revision_no_lines_left";

    /// <summary>SAT-D201 (EK31): a subcontract service order is not submitted while a service line has no per-kg price entered.</summary>
    public const string SubcontractPriceRequired = "sales_subcontract_price_required";

    /// <summary>Soru 11: a line without a unit price is never sent for approval; the refusal names the line.</summary>
    public const string LinePriceRequired = "sales_line_price_required";

    /// <summary>SAT-D195 (EK29): a subcontract service is sold per kilogram — its order unit and its price unit are kilograms.</summary>
    public const string SubcontractUnitNotKilogram = "sales_subcontract_unit_not_kilogram";

    /// <summary>
    /// SAT-D175 (EK25): the customer of a subcontract service order does not change while a production plan or a customer-goods
    /// allocation is linked to it — or while that cannot be read (fail-closed).
    /// </summary>
    public const string SubcontractCustomerLocked = "sales_subcontract_customer_locked";

    /// <summary>A line's tax snapshot names another product than the line (a stale or crossed resolution; internal).</summary>
    public const string TaxSnapshotMismatch = "sales_tax_snapshot_mismatch";

    /// <summary>API-32: an invoice draft needs at least one shipment share.</summary>
    public const string InvoiceWithoutLines = "sales_invoice_without_lines";

    /// <summary>API-32 (AT-055, SAT-D94): one shipment share is on an invoice at most once.</summary>
    public const string InvoiceShareDuplicated = "sales_invoice_share_duplicated";

    /// <summary>
    /// B2c-3 (SINAN-CEVAP #1189 7567469098 item 2, 7592231410): one service (HZM) order line is on one invoice at most once (one
    /// invoice line per service order line; another quantity of it is another invoice).
    /// </summary>
    public const string InvoiceServiceLineDuplicated = "sales_invoice_service_line_duplicated";

    /// <summary>
    /// B2c-3 (SINAN-CEVAP 7592231410): the active invoices would take more of a service line than its ordered − cancelled − closed
    /// quantity (the same cap as the B2c-2 purchasing service line).
    /// </summary>
    public const string InvoiceServiceLineOverInvoiced = "sales_invoice_service_line_over_invoiced";

    /// <summary>API-32 (SAT-D101, SAT-D129): every instalment of the invoice needs its due date ("vade eksik" waits).</summary>
    public const string InvoiceDueDateMissing = "sales_invoice_due_date_missing";

    /// <summary>API-32 (SAT-D135/D147/D148): a line's tax has no usable source — the invoice waits, nothing is 0.</summary>
    public const string InvoiceTaxUnavailable = "sales_invoice_tax_unavailable";

    /// <summary>API-32 (SAT-D11): a line has no price or is priced in another unit than its order unit.</summary>
    public const string InvoiceLineUnpriced = "sales_invoice_line_unpriced";

    /// <summary>API-32: an exact invoice amount cannot be held (never a rounded amount).</summary>
    public const string InvoiceAmountOutOfRange = "sales_invoice_amount_out_of_range";

    /// <summary>API-33 (SAT-D88/D204): the person who prepared or submitted an invoice does not approve or reject it.</summary>
    public const string InvoiceSelfApproval = "sales_invoice_self_approval";

    /// <summary>API-35 (SAT-D89): the official document's customer or currency is not the approved invoice's.</summary>
    public const string InvoiceMatchMismatch = "sales_invoice_match_mismatch";

    /// <summary>API-35 (SAT-D106/D229): the TL difference exceeds the tolerance and no explicit approval was given.</summary>
    public const string InvoiceMatchDifferenceNotApproved = "sales_invoice_match_difference_not_approved";

    /// <summary>API-35 (SAT-D106): an approved difference carries a reason.</summary>
    public const string InvoiceMatchDifferenceReasonRequired = "sales_invoice_match_difference_reason_required";

    /// <summary>API-35: an approval was asked although the difference is within the tolerance.</summary>
    public const string InvoiceMatchDifferenceNotApplicable = "sales_invoice_match_difference_not_applicable";

    /// <summary>API-36: an invoice is finalised only after its official document match is recorded (SAT-D89/D229).</summary>
    public const string InvoiceMatchRequired = "sales_invoice_match_required";

    /// <summary>API-36 (SAT-D229): the recorded match carries a difference; which amount Finance opens is undecided, so it fails closed.</summary>
    public const string InvoiceMatchDifferenceOpen = "sales_invoice_match_difference_open";
    public const string InvoiceMatchSourceProofRequired = "sales_invoice_match_source_proof_required";

    /// <summary>API-36 (SAT-D227, SAT-D233): the TL split of the instalments leaves the last instalment negative or zero, or has no TL total.</summary>
    public const string InvoiceInstalmentFunctionalInvalid = "sales_invoice_instalment_functional_invalid";

    /// <summary>API-07 (SAT-D153/D159): the person who requested a single-shipment risk exception does not approve or reject it.</summary>
    public const string RiskExceptionSelfDecision = "sales_risk_exception_self_decision";

    /// <summary>SAT-D475 / SAT-D216: the shipper who opened an over-delivery request never decides it.</summary>
    public const string ApprovalRequestSelfDecision = "sales_approval_request_self_decision";

    /// <summary>SAT-D475 / SAT-D476: a rejection of an approval request carries its reason.</summary>
    public const string ApprovalRequestReasonRequired = "sales_approval_request_reason_required";

    /// <summary>SAT-D475 / SAT-D476: a reason or note longer than its bound is refused, never cut.</summary>
    public const string ApprovalRequestTextTooLong = "sales_approval_request_text_too_long";

    /// <summary>SAT-D476: the request kind cannot take this decision (a quote request is approved by the quote's own approval).</summary>
    public const string ApprovalRequestKindMismatch = "sales_approval_request_kind_mismatch";

    /// <summary>API-07 (SAT-D154, DEC-FIN-009): a risk exception request, and its rejection, carry a reason (the audit names it).</summary>
    public const string RiskExceptionReasonRequired = "sales_risk_exception_reason_required";

    /// <summary>API-07: a risk exception reason longer than the bound is refused, never cut.</summary>
    public const string RiskExceptionReasonTooLong = "sales_risk_exception_reason_too_long";

    /// <summary>API-07 (SAT-D154/D161): an exception is requested only for an approved, open (not cancelled or closed) order.</summary>
    public const string RiskExceptionOrderNotEligible = "sales_risk_exception_order_not_eligible";

    /// <summary>API-07 (SAT-D154): the same shipment already has a pending, or a today-valid, exception.</summary>
    public const string RiskExceptionDuplicate = "sales_risk_exception_duplicate";

    /// <summary>API-07 (EK56 SAT-D284): the order's risk is within its credit limit, so no exception is needed; nothing is recorded.</summary>
    public const string RiskExceptionWithinLimit = "sales_risk_exception_within_limit";
    public const string RiskExceptionCashCustomer = "sales_risk_exception_cash_customer";

    /// <summary>API-07 (EK56 SAT-D286): only the requester withdraws their own pending exception; another actor's request is not opened.</summary>
    public const string RiskExceptionNotRequester = "sales_risk_exception_not_requester";

    /// <summary>API-40 (SAT-D288 (2)): a customer return is recorded only against a finalised original sales invoice.</summary>
    public const string CustomerReturnInvoiceNotFinalized = "sales_customer_return_invoice_not_finalized";

    /// <summary>API-40 (SAT-D288 (3)): the shipment link is not a shipment of the original invoice, or a line is of another shipment.</summary>
    public const string CustomerReturnShipmentNotOnInvoice = "sales_customer_return_shipment_not_on_invoice";

    /// <summary>API-40: a return line names a line that is not on the original invoice, or names the same line twice.</summary>
    public const string CustomerReturnLineNotOnInvoice = "sales_customer_return_line_not_on_invoice";

    /// <summary>
    /// SAT-D541 (a): a piece line invoiced per kilogram is returned on the kg weighed in the warehouse for the returned goods; until
    /// that weighing is read (the Logistics port, E) the return of such a line waits — never pieces × the kg price, never the
    /// shipment's kg ÷ pieces.
    /// </summary>
    public const string CustomerReturnWeighingMissing = "sales_customer_return_weighing_missing";

    /// <summary>API-40: a return quantity is not a positive number of the original line's precision.</summary>
    public const string CustomerReturnQuantityInvalid = "sales_customer_return_quantity_invalid";

    /// <summary>API-40 (SAT-D293 (3)): the return quantity exceeds the original line's remaining returnable quantity (finalised returns, SAT-D292 (6)).</summary>
    public const string CustomerReturnQuantityExceeded = "sales_customer_return_quantity_exceeded";

    /// <summary>API-40 (SAT-D290 (3), SAT-D88/D204): the preparer or the submitter of a return does not approve it.</summary>
    public const string CustomerReturnSelfApproval = "sales_customer_return_self_approval";
    /// <summary>KT-16: closing an approved return after Finance's refusal needs a reason; a blank one is refused, never defaulted.</summary>
    public const string CustomerReturnFinanceClosureReasonRequired = "sales_customer_return_finance_closure_reason_required";
    /// <summary>KT-16: Finance holds no permanent refusal of this return version (temporary, accepted, none or another version).</summary>
    public const string CustomerReturnFinanceRefusalNotPermanent = "sales_customer_return_finance_refusal_not_permanent";

    /// <summary>
    /// API-40 (SAT-D293 (4)): a return without a shipment link exceeds the line's SAT-D99 invoiced-not-shipped balance; it is refused
    /// and the balance never goes negative (link it to a shipment or correct the quantity).
    /// </summary>
    public const string CustomerReturnUnshippedBalanceExceeded = "sales_customer_return_unshipped_balance_exceeded";

    /// <summary>API-40 (SAT-D292 (2), (6)): another return of the same line was finalised meanwhile, so the approved amounts are no longer the calculator's.</summary>
    public const string CustomerReturnAmountsChanged = "sales_customer_return_amounts_changed";

    /// <summary>API-40: an exact proportional amount cannot be held by System.Decimal (nothing is computed).</summary>
    public const string CustomerReturnAmountOutOfRange = "sales_customer_return_amount_out_of_range";

    /// <summary>API-40: the customer's return document number is empty or longer than the bound (refused, never cut).</summary>
    public const string CustomerReturnDocumentInvalid = "sales_customer_return_document_invalid";

    /// <summary>
    /// API-40 (AGENTS.md "Fiziksel/ticari/finansal olay bir kez kaydedilir"): the customer's return document number is already
    /// recorded for the same customer. Fail-closed implementation detail; whether a customer may reuse a number is not decided.
    /// </summary>
    public const string CustomerReturnDocumentDuplicate = "sales_customer_return_document_duplicate";

    /// <summary>API-40: a return carries no lines, too many lines or a line twice.</summary>
    public const string CustomerReturnLinesInvalid = "sales_customer_return_lines_invalid";

    /// <summary>S-11 (SAT-D28): the contract's validity window is not ordered (the last day precedes the first).</summary>
    public const string ContractValidityInvalid = "sales_contract_validity_invalid";

    /// <summary>
    /// S-11 (NS-13): the payment plan has no installment or too many, an amount is not positive or does not fit the money
    /// profile's scale, or the due dates are not in order.
    /// </summary>
    public const string ContractInstallmentsInvalid = "sales_contract_installments_invalid";

    /// <summary>
    /// S-11 (NS-13): a discount rule has no label, a duplicate label of its kind, a rate outside (0, 100] or too many decimals,
    /// or the contract carries more than one total discount or too many rules.
    /// </summary>
    public const string ContractDiscountInvalid = "sales_contract_discount_invalid";

    /// <summary>S-11 (SAT-D28): the clauses exceed their bound (never cut).</summary>
    public const string ContractClausesTooLong = "sales_contract_clauses_too_long";

    /// <summary>S-11 (NS-13): the contract's creator tried to approve or reject its own discount (maker≠checker).</summary>
    public const string ContractSelfDecision = "sales_contract_self_decision";

    /// <summary>AG-079 (SAT-D524): a bağlantı or allocation quantity is not positive or carries more decimals than its unit allows.</summary>
    public const string ContractCommitmentQuantityInvalid = "sales_contract_commitment_quantity_invalid";

    /// <summary>
    /// AG-079 / AG-108 (SAT-D524, K-04): the bind or revision would take the bound total above the bağlantı quantity; the excess
    /// needs a separate commercial revision (no tolerance is applied).
    /// </summary>
    public const string ContractCommitmentExceeded = "sales_contract_commitment_exceeded";

    /// <summary>AG-079: the order is not of the contract's customer (party and company account).</summary>
    public const string ContractCommitmentCustomerMismatch = "sales_contract_commitment_customer_mismatch";

    /// <summary>AG-079: the order line is already bound to this bağlantı; a changed quantity is a revision of that allocation.</summary>
    public const string ContractCommitmentLineAlreadyBound = "sales_contract_commitment_line_already_bound";

    /// <summary>AG-079: the contract already carries a bağlantı quantity (a change is a separate commercial revision).</summary>
    public const string ContractCommitmentAlreadyRecorded = "sales_contract_commitment_already_recorded";

    /// <summary>AG-079: the contract carries no bağlantı quantity yet.</summary>
    public const string ContractCommitmentMissing = "sales_contract_commitment_missing";

    /// <summary>
    /// R7: a product determination INCREASE needs the commercial authority of someone other than the person
    /// determining it. It is covered by the order approval chain only when the order line's approved quantity covers the new total
    /// and the order's approver is not the actor; otherwise it is refused (the separate determination approval step is not built).
    /// </summary>
    public const string ContractAllocationNeedsIndependentApproval = "sales_contract_allocation_needs_independent_approval";

    /// <summary>
    /// C9: the pending revision cannot be withdrawn by this path — it changed the header or the line set, or the
    /// order needs a customer acceptance (the restored approval would not carry one). The message names which; nothing moves.
    /// </summary>
    public const string RevisionWithdrawalUnsupported = "sales_revision_withdrawal_unsupported";

    /// <summary>C9: restoring the last approved quantity would go below what was already shipped, loaded or invoiced on a line.</summary>
    public const string RevisionWithdrawalBelowFloor = "sales_revision_withdrawal_below_floor";

    /// <summary>C9: only the person who opened the pending revision withdraws it.</summary>
    public const string RevisionWithdrawalNotPreparer = "sales_revision_withdrawal_not_preparer";

    /// <summary>AG-079: the allocation is not one of this bağlantı (or of the named order line).</summary>
    public const string ContractAllocationNotFound = "sales_contract_allocation_not_found";

    /// <summary>AG-108: a revision carries the same quantity as the current one (nothing to record).</summary>
    public const string ContractAllocationUnchanged = "sales_contract_allocation_unchanged";

    /// <summary>AG-079: the bound quantity is above the order line's quantity.</summary>
    public const string ContractAllocationAboveLine = "sales_contract_allocation_above_line";

    /// <summary>S16: a bound share never goes below the line's open shipment requests (requested − shipped).</summary>
    public const string ContractAllocationBelowOpenRequests = "sales_contract_allocation_below_open_requests";

    /// <summary>AG-109 (DEC-SAL-003, K-04): the shipment requests of a line would exceed the line's quantity (the same quantity twice).</summary>
    public const string ShipmentRequestExceedsLine = "sales_shipment_request_exceeds_line";

    /// <summary>AG-109: a shipment request quantity is not positive, over-scale, or below what was already shipped against it.</summary>
    public const string ShipmentRequestQuantityInvalid = "sales_shipment_request_quantity_invalid";

    /// <summary>
    /// R6: the line is bound to a bağlantı and its requests would exceed the product determined for it (e.g. 20 t
    /// determined, 22 t asked); the extra share needs its own product determination revision first — never used unapproved.
    /// </summary>
    public const string ShipmentRequestAboveDetermination = "sales_shipment_request_above_determination";

    /// <summary>AG-109: the shipment request is not one of the named order line.</summary>
    public const string ShipmentRequestNotFound = "sales_shipment_request_not_found";

    /// <summary>AG-109: a shipment request's address text exceeds its bound (never cut).</summary>
    public const string ShipmentRequestAddressTooLong = "sales_shipment_request_address_too_long";

    /// <summary>S-11 (NS-13): a discount rejection carries no reason.</summary>
    public const string ContractReasonRequired = "sales_contract_reason_required";

    /// <summary>S-11 (NS-13): a discount rejection reason exceeds its bound (never cut).</summary>
    public const string ContractReasonTooLong = "sales_contract_reason_too_long";

    /// <summary>
    /// KLN-D89: the delivery weighing a subcontract invoice line names was not answered consistently by the Logistics owner
    /// (no source, unreadable, or a net kg that is not a positive kilogram value); the kg ratio is not computed.
    /// </summary>
    public const string SubcontractNetKgUnavailable = "sales_subcontract_net_kg_unavailable";

    /// <summary>
    /// KLN-D89 (fail closed): a subcontract invoice line has no weighing of its own (none, or one weighing serving several order
    /// lines); no rule was chosen for it, so the kg ratio stops instead of using declared or shipment-share kilograms.
    /// </summary>
    public const string SubcontractLineNotWeighed = "sales_subcontract_line_not_weighed";

    /// <summary>
    /// SAT-D376 (fail closed): a line served by a shared delivery weighing has no readable positive theoretical kg, so the
    /// weighing's net kg is not split.
    /// </summary>
    public const string SubcontractTheoreticalKgUnavailable = "sales_subcontract_theoretical_kg_unavailable";

    /// <summary>
    /// SAT-D376/D402: a line's whole-kg share of a shared weighing would be zero or negative after rounding and the residue; such
    /// a line is never billed as zero.
    /// </summary>
    public const string SubcontractShareNotPositive = "sales_subcontract_share_not_positive";

    /// <summary>
    /// KLN-D100: the approved customer returns of a line exceed its delivered total; no correction rule covers that, so the open
    /// quantity is not computed.
    /// </summary>
    public const string OpenQuantityReturnAboveDelivered = "sales_open_quantity_return_above_delivered";

    /// <summary>
    /// A line-level guard fired although the aggregate had already checked the same bound. The
    /// aggregate is the single authority; this code marks the second, defensive check.
    /// </summary>
    public const string InternalInvariant = "sales_internal_invariant";

    /// <summary>
    /// WP13 (YOL-D11): the signed approval document is not a clean PDF/PNG/JPEG uploaded to this sales order in the context
    /// company, as the Documents owner answered it (unknown, another record's, not downloadable or another kind).
    /// </summary>
    public const string SignedApprovalDocumentInvalid = "sales_signed_approval_document_invalid";

    /// <summary>WP13 (YOL-D11): this exact document version is already the order's active signed approval.</summary>
    public const string SignedApprovalAlreadyCurrent = "sales_signed_approval_already_current";

    /// <summary>WP13 (YOL-D11): a deactivation carries no reason.</summary>
    public const string SignedApprovalReasonRequired = "sales_signed_approval_reason_required";

    /// <summary>WP13 (YOL-D11): a deactivation reason exceeds its bound (never cut).</summary>
    public const string SignedApprovalReasonTooLong = "sales_signed_approval_reason_too_long";
}
