namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// The problem codes the draft routes answer beside <see cref="SalesDraftFieldCodesV1"/> and the
/// domain's <c>SalesRuleCodes</c> (#257 "HTTP result and recovery pin"; card decisions 2–4 of
/// #66). Every new code is a contract delta, marked as such in the module README.
/// </summary>
public static class SalesDraftProblemCodesV1
{
    /// <summary>400: the Idempotency-Key header is missing, repeated, blank, non-canonical, over 128 characters or malformed.</summary>
    public const string CommandMetadataInvalid = "command_metadata_invalid";

    /// <summary>
    /// 503 (MOD-03 → Sales): the Settings line tax port is not composed or cannot answer (<c>settings_provider_unavailable</c>)
    /// while the command needs it (an explicit buyer situation, a line tax change, a re-resolution) — never a guessed tax.
    /// </summary>
    public const string TaxProviderUnavailable = "sales_tax_provider_unavailable";

    /// <summary>400: the list cursor is malformed, another company's or another ordering's (#257).</summary>
    public const string InvalidCursor = "invalid_cursor";

    /// <summary>409: the customer account is not the party's, not this company's, or not active (#257 "company/account state").</summary>
    public const string AccountState = "account_state";

    /// <summary>409: the Product owner answers a stale product version (#262 mapping); a terminal refusal, replayed under the same key (ADR-011 §7).</summary>
    public const string VersionConflict = "version_conflict";

    /// <summary>409: the same key with another content or another actor (ADR-011 §3; #257).</summary>
    public const string SameKeyPayloadMismatch = "same_key_payload_mismatch";

    /// <summary>409: another write took the key, the draft id or the document number first; the same request may be retried.</summary>
    public const string ConcurrentChange = "concurrent_change";

    /// <summary>
    /// 422 (MOD-07): the order needs more pages than one synchronously rendered PDF may have (the PDF component's technical
    /// page bound). Nothing is cut and a retry gives the same answer; the order itself is valid.
    /// </summary>
    public const string OrderPdfTooLarge = "sales_order_pdf_too_large";

    /// <summary>
    /// 409 (SAT-D165, EK23; K3-REVIEW-B round 2): the customer rejected the current approved revision and the revision the
    /// customer last accepted names another customer or currency than the order's header — the accepted revision cannot be
    /// printed under its own header here, and the rejected one is never printed (the watermark option was not chosen). No PDF
    /// until the customer/currency revision is resolved (a new revision approved and accepted, or the order cancelled).
    /// </summary>
    public const string OrderPdfCustomerRevisionPending = "sales_order_pdf_customer_revision_pending";

    /// <summary>422: the currency has no approved money profile, or the profile is not in effect on the business date.</summary>
    public const string UnsupportedCurrency = "unsupported_currency";

    /// <summary>
    /// RETIRED by K3 (Sinan 5748258299): commercial fields are accepted now, under the separate price-write
    /// permission. The name is kept for one release so a client that still maps it does not break; it is
    /// no longer thrown.
    /// </summary>
    public const string CommercialNotAvailable = "commercial_not_available";

    /// <summary>
    /// 403 (K3): a line carries a unit price, a price unit or a discount and the actor does not hold the
    /// separate price-write permission. Authority is decided before anything is read or recorded
    /// (ADR-011 §5): nothing is stored, nothing is replayed, and the draft's create permission alone
    /// never confers it. The field errors name every commercial field the request carried.
    /// </summary>
    public const string PriceWriteForbidden = "price_write_forbidden";

    /// <summary>
    /// 422 (AT-018): the named price list version no longer prices this line's product in this unit on the draft's business
    /// date (not found, another company's, ended, another version active) — field <c>lines[i].priceReference</c>. Not recorded.
    /// </summary>
    public const string PriceReferenceUnavailable = "price_reference_unavailable";

    /// <summary>422 (AT-018): the list's currency is not the draft's; nothing is converted — field <c>lines[i].priceReference</c>.</summary>
    public const string PriceReferenceCurrencyMismatch = "price_reference_currency_mismatch";

    /// <summary>503 (AT-018): the Product price-list owner is not composed in this host; never an assumed "no price".</summary>
    public const string PriceListProviderUnavailable = "price_list_provider_unavailable";

    /// <summary>
    /// 422 (SAT-D71): the order's business date precedes the SERVER's business day (Europe/Istanbul) — at a draft create and at
    /// a quote conversion alike; today or a later date is accepted. Field <c>businessDate</c>. Not recorded: nothing is read or
    /// written, and the same key may be retried with a valid date. An unresolvable zone is 503, never a UTC guess.
    /// </summary>
    public const string BusinessDateBeforeBusinessDay = "sales_business_date_before_business_day";

    /// <summary>422 (contract delta, card decision 3): an owner reference without an owner port is refused, never stored unvalidated.</summary>
    public const string OwnerReferenceUnavailable = "owner_reference_unavailable";

    /// <summary>
    /// 422 (SALES-A2a): a delivery address or contact reference the Cari owner does not list for the draft's party
    /// and account (unknown, or not active). A reference at a stale owner version is the terminal 409
    /// <see cref="VersionConflict"/> instead (ADR-011 §7).
    /// </summary>
    public const string OwnerReferenceInvalid = "owner_reference_invalid";

    /// <summary>
    /// 503 (SAT-D176, EK25): the Product owner's item type of a subcontract service order's line cannot be read (the reader is not
    /// composed or answers an outage); the line is never assumed a service.
    /// </summary>
    public const string ProductItemTypeUnavailable = "product_item_type_unavailable";

    /// <summary>
    /// 503 (SAT-D175, EK25): whether a production plan or a customer-goods allocation is linked to a subcontract service order
    /// cannot be read (no Production port is composed yet, or it answers "unreadable"); its customer is not changed (fail-closed).
    /// </summary>
    public const string SubcontractBindingUnavailable = "subcontract_binding_unavailable";

    /// <summary>503: the Product eligibility runtime is not composed, or answers an outage.</summary>
    public const string ProductEligibilityUnavailable = "product_eligibility_unavailable";

    /// <summary>503: the Cari account owner cannot answer.</summary>
    public const string CounterpartyProviderUnavailable = "counterparty_provider_unavailable";

    /// <summary>503 (MOD-08): the Identity user directory cannot answer, or answered a malformed value. Code-less on the wire.</summary>
    public const string IdentityProviderUnavailable = "identity_provider_unavailable";

    /// <summary>503: an owner answered a malformed value (another company, another unit, an empty identity).</summary>
    public const string ReferenceProviderInvalid = "reference_provider_invalid";

    /// <summary>
    /// 503 (AT-024): the delivery owner (Logistics) is not composed or cannot answer the order's recorded deliveries; the
    /// delivered and remaining quantities are then not shown, never assumed zero. Code-less on the wire.
    /// </summary>
    public const string DeliveryProviderUnavailable = "delivery_provider_unavailable";

    /// <summary>
    /// 503 (DEC-SAL-005): the Logistics loading owner is not composed, cannot answer, or answers a malformed value; the
    /// Sales detail then shows no loading quantity, never an assumed zero. Code-less on the wire.
    /// </summary>
    public const string LoadingProviderUnavailable = "loading_provider_unavailable";

    /// <summary>
    /// 503 (SAT-D8 / API-10): the Logistics customer-return owner is not composed or cannot answer the order's approved
    /// returns; the Sales order then shows no returned quantity, never an assumed zero. Code-less on the wire.
    /// </summary>
    public const string CustomerReturnProviderUnavailable = "customer_return_provider_unavailable";

    /// <summary>
    /// 503 (DEC-SAL-005): an impact owner that exists on main (Inventory allocations, Logistics loading) is not composed or
    /// cannot answer at the cancel command; the order is not cancelled on an unread impact. Code-less on the wire.
    /// </summary>
    public const string CancellationImpactUnavailable = "cancellation_impact_unavailable";

    /// <summary>
    /// 409 (DEC-SAL-005, contract delta): an owner records an effect of the order (an active allocation, a loading-instruction
    /// line) — the fail-closed reading refuses the cancellation; the field errors name each blocking source. Terminal for the
    /// key (recorded, replayed): after the owner's record is resolved the user reads the preview again and cancels with a new key.
    /// </summary>
    public const string CancellationBlocked = "sales_cancellation_blocked";

    /// <summary>
    /// 409 (DEC-SAL-005, contract delta): the impact now differs from the preview the command names (its token): the order is
    /// never cancelled on a preview the user did not see. Terminal for the key; the user reads the preview again.
    /// </summary>
    public const string CancellationImpactChanged = "sales_cancellation_impact_changed";

    /// <summary>
    /// 503 (No 30): an impact owner that exists on main (Inventory allocations, Logistics loading and dispatch notes) is not
    /// composed or cannot answer at the force-close command; the order is not closed on an unread impact. Code-less on the wire.
    /// </summary>
    public const string ForceCloseImpactUnavailable = "force_close_impact_unavailable";

    /// <summary>
    /// 409 (No 30 / SAT-D12, contract delta): a BLOCKING source is present (an active allocation, open loading — a line whose
    /// instructed total exceeds its shipped total); the field errors name each blocking source. An uninvoiced approved dispatch
    /// note does not block (SAT-D12). Terminal for the key (recorded, replayed): after the owner's record is resolved in its own
    /// screen the user reads the preview again and closes with a new key.
    /// </summary>
    public const string ForceCloseBlocked = "sales_force_close_blocked";

    /// <summary>
    /// 409 (No 30, contract delta): the impact now differs from the preview the command names (its token): the order is never
    /// force-closed on a preview the user did not see. Terminal for the key; the user reads the preview again.
    /// </summary>
    public const string ForceCloseImpactChanged = "sales_force_close_impact_changed";

    /// <summary>
    /// 409 (SAT-D32, contract delta): the order is not "kapanmaya hazır" — the status read's <c>readyToClose</c>, recomputed
    /// inside the save from the same calculation, is false (an axis is incomplete, NoSource, Unreadable or PolicyUnavailable).
    /// While the source, invoicing and financial-closure owners do not exist on main this is every user closure's answer.
    /// Terminal for the key (recorded, replayed): once the order is ready the user closes with a new key.
    /// </summary>
    public const string OrderNotReadyToClose = "sales_order_not_ready_to_close";

    /// <summary>
    /// 409 (SAT-D538, "araç yoldayken çevrilmez"): a vehicle of the order is on its way — the Logistics owner answers an issued,
    /// not yet shipped loading instruction for one of its lines. Terminal for the key (recorded, replayed): once the vehicle is
    /// shipped or its instruction cancelled the user converts with a new key.
    /// </summary>
    public const string CashConversionVehicleInTransit = "sales_cash_conversion_vehicle_in_transit";

    /// <summary>
    /// 503 (SAT-D538): whether a vehicle of the order is on its way cannot be read (the Logistics owner is not composed, refused
    /// or unavailable). Never assumed "no vehicle"; not terminal — the same key may try again.
    /// </summary>
    public const string CashConversionVehicleStateUnavailable = "sales_cash_conversion_vehicle_state_unavailable";

    /// <summary>
    /// 503 (SAT-D538): the customer's working payment terms (the cash/credit
    /// answer) cannot be read. Never read as credit; not recorded, not terminal — the same key may try again.
    /// </summary>
    public const string CashConversionTermsUnavailable = "sales_cash_conversion_terms_unavailable";

    /// <summary>
    /// 409 (SAT-D538): the order is already cash — the customer's working terms are cash — so there is nothing to
    /// convert. Terminal for the key (recorded, replayed). Answered only where the terms owner is composed and answers "cash".
    /// </summary>
    public const string CashConversionAlreadyCash = "sales_cash_conversion_already_cash";

    /// <summary>
    /// 409 (SAT-D30): the line is not an over-delivery awaiting approval under the Settings tolerance (nothing shipped above the
    /// measured quantity, within or in the warn band, already covered by an approval, or a revision awaits re-approval). Terminal
    /// for the key (recorded, replayed).
    /// </summary>
    public const string OverDeliveryNotAwaitingApproval = "sales_over_delivery_not_awaiting_approval";

    /// <summary>
    /// 422 (SAT-D30 / SAT-D15): the line's over-delivery is in the BLOCK band — never approvable ("blok"); not recorded, the
    /// realization axis shows it as outside the tolerance.
    /// </summary>
    public const string OverDeliveryBlocked = "sales_over_delivery_blocked";

    /// <summary>
    /// 409 (SAT-D213): the delivery owner's shipped total of the line now differs from the total the command names — nothing is
    /// approved over a total the user did not see. Terminal for the key; the user reads the status again.
    /// </summary>
    public const string OverDeliveryShippedChanged = "sales_over_delivery_shipped_changed";

    /// <summary>
    /// 409 (SAT-D216, fail-closed): the delivery owner does not name who made the line's shipments, so the approver cannot be told
    /// apart from the shipper — nothing is approved. On main the Logistics owner does not name them (SAT-D209: no new Logistics
    /// connection yet), and SAT-D222 (EK41) keeps the approval closed until it does. Terminal for the key (recorded, replayed).
    /// </summary>
    public const string OverDeliveryShipperUnverified = "sales_over_delivery_shipper_unverified";

    /// <summary>409 (SAT-D216): the approver made a shipment of the line; another person approves. Terminal for the key.</summary>
    public const string OverDeliverySelfApproval = "sales_over_delivery_self_approval";

    /// <summary>
    /// 503 (SAT-D30): the Settings delivery tolerance of the order's business date is missing, refused or invalid at the command —
    /// no band is judged without it (never a default). Code-less on the wire.
    /// </summary>
    public const string OverDeliveryPolicyUnavailable = "over_delivery_policy_unavailable";

    /// <summary>
    /// 409 (SAT-D17 / SAT-D16): the line is not closable with a shortfall now. Recorded (terminal for the key, replayed) only when
    /// the owner's shipped total is at or above the measured quantity (no shortfall); nothing shipped yet is a transient condition and
    /// is NOT recorded. An order that is not Approved, awaits a revision decision or fell back to an older accepted revision is the
    /// recorded <c>state_conflict</c>, not this code.
    /// </summary>
    public const string LineClosureNotApplicable = "sales_line_closure_not_applicable";

    /// <summary>
    /// 422 (SAT-D17 / SAT-D15): the line's shortfall is in the BLOCK band — it does not close this way ("kalan sevk edilir ya da
    /// zorla kapatma uygulanır"); not recorded.
    /// </summary>
    public const string LineClosureBlocked = "sales_line_closure_blocked";

    /// <summary>
    /// 409 (SAT-D17): the delivery owner's shipped total of the line now differs from the total the command names — nothing is
    /// closed over a total the user did not see. NOT recorded: the total moved, the user reads the status again and closes with the
    /// new total under the same or a new key.
    /// </summary>
    public const string LineClosureShippedChanged = "sales_line_closure_shipped_changed";

    /// <summary>
    /// 409 (SAT-D216, fail-closed): the delivery owner does not name who made the line's shipments, so the closer cannot be told
    /// apart from the shipper — nothing is closed (SAT-D209 / SAT-D222: no new Logistics connection yet). Terminal for the key.
    /// </summary>
    public const string LineClosureShipperUnverified = "sales_line_closure_shipper_unverified";

    /// <summary>
    /// 409 (SAT-D215 / SAT-D12 / No 30): the line still has goods loaded but not shipped, or an active Inventory allocation — a
    /// closed line can no longer ship, so nothing is closed over them (ship or release them first). NOT recorded: the condition
    /// moves, and the same key may close the line afterwards.
    /// </summary>
    public const string LineClosureOpenCommitments = "sales_line_closure_open_commitments";

    /// <summary>409 (SAT-D216): the closer made a shipment of the line; another person closes. Terminal for the key.</summary>
    public const string LineClosureSelfClosure = "sales_line_closure_self_closure";

    /// <summary>
    /// 503 (SAT-D17): the Settings delivery tolerance of the order's business date is missing, refused or invalid at the command —
    /// no band is judged without it (never a default). Code-less on the wire.
    /// </summary>
    public const string LineClosurePolicyUnavailable = "line_closure_policy_unavailable";

    /// <summary>
    /// 422 (SAT-D252): a line's plan parts (locked + stock + production + purchasing + subcontract) do not add up to the line
    /// quantity; the field is <c>lines[i]</c>. Not recorded: the user corrects the parts and saves again.
    /// </summary>
    public const string SourcePlanSumMismatch = "sales_source_plan_sum_mismatch";

    /// <summary>
    /// 422 (SAT-D252, fail-closed): the line's order unit is not the kilogram — the unit conversion of the plan parts is not
    /// decided (NEEDS-SINAN), so no plan is saved for it. Not recorded.
    /// </summary>
    public const string SourcePlanUnitUnsupported = "sales_source_plan_unit_unsupported";

    /// <summary>
    /// 409 (SAT-D253): the line is fully delivered (the delivery owner's shipped total reaches the line quantity) — its plan no
    /// longer changes. Terminal for the key (recorded, replayed).
    /// </summary>
    public const string SourcePlanLineLocked = "sales_source_plan_line_locked";

    /// <summary>
    /// 409 (SAT-D254): an open production or purchasing document is linked to a planned line and the request does not confirm
    /// the warning (<c>confirmLinkedSupply</c>). Not recorded: the user confirms and saves again under the same key.
    /// </summary>
    public const string SourcePlanLinkedSupplyUnconfirmed = "sales_source_plan_linked_supply_unconfirmed";

    /// <summary>
    /// 503 (SAT-D255): the Inventory allocation owner is not composed or cannot answer — the stock part is derived from it and is
    /// never entered, so no plan is saved on an unread allocation. Code-less on the wire.
    /// </summary>
    public const string SourcePlanAllocationUnavailable = "source_plan_allocation_unavailable";

    /// <summary>
    /// 503 (SAT-D254): a production or purchasing link owner cannot answer; the plan is not saved over an unread link.
    /// Code-less on the wire.
    /// </summary>
    public const string SourcePlanLinkedSupplyUnavailable = "source_plan_linked_supply_unavailable";

    /// <summary>
    /// 409 (DEC-SAL-002 quantity revision, contract delta): an owner records a link to the order's lines (an active allocation,
    /// a loading-instruction line) that a changed quantity would leave inconsistent — the fail-closed reading refuses the
    /// revision, exactly like the cancellation; the field errors name each blocking source. Terminal for the key (recorded,
    /// replayed): after the owner's record is resolved in its own screen the user revises again with a new key.
    /// </summary>
    public const string RevisionBlocked = "sales_revision_blocked";

    /// <summary>
    /// 503 (DEC-SAL-002 quantity revision): an owner that can link a record to the order (Inventory allocations, Logistics
    /// loading) is not composed or cannot answer; the quantity is not changed on an unread owner. Code-less on the wire.
    /// </summary>
    public const string RevisionImpactUnavailable = "revision_impact_unavailable";

    /// <summary>
    /// 409 (SAT-D437, AK-4): an internal approval needs the theoretical kilograms per unit of a non-kilogram (piece) line from the
    /// Product owner, and the owner gives none — the card has no kilogram source for the unit, its sources conflict, it is not
    /// found or the read is unavailable. Fail-closed: the approval is refused whole, nothing is recorded under the key (the card
    /// can be completed and the same key retried) and kilogram lines are not affected. Each field <c>lines[i].orderUnitId</c>
    /// carries the owner's reason (<c>product_kg_per_unit_*</c>, or <see cref="KilogramsPerUnitUnavailable"/> itself).
    /// </summary>
    public const string KilogramsPerUnitUnavailable = "sales_kg_per_unit_unavailable";

    /// <summary>
    /// Field code under 409 <see cref="KilogramsPerUnitUnavailable"/> (SAT-D541 (a), ASSUMPTION-SATD541-1): a piece line priced per
    /// kilogram has no kg/piece source on the product card (the owner answered "no value"), so its estimated amount cannot exist — the
    /// order is neither sent for approval nor approved; never counted as zero.
    /// </summary>
    public const string KilogramPriceNeedsKilogramsPerUnit = "sales_kg_price_needs_kg_per_unit";

    /// <summary>
    /// 409 (SAT-D373, SINAN-CEVAP 34.20; STK-S16): the allocation owner holds at least one ACTIVE future supply allocation
    /// ("ileri tarihli tahsis") against a line of the order, so no header revision of it is accepted — customer, currency, due
    /// terms, sales owner or delivery references alike. The field <c>futureSupplyAllocations</c> carries the same code. Not
    /// recorded (the owner moves): after the allocation is released in its own screen the user revises again. Temporary: it is
    /// removed in a separate change once the SAT-S8 transfer rule is merged. An owner that cannot answer stays
    /// <see cref="RevisionImpactUnavailable"/> (503, fail-closed).
    /// </summary>
    public const string RevisionFutureAllocationPresent = "sales_revision_future_allocation_present";

    /// <summary>
    /// 503 (API-04): the Identity user directory (the sales owner's display and eligibility, SAT-D27) is not composed, cannot
    /// answer, or cannot confirm the person within one bounded search. The sales owner is not changed on an unverified person.
    /// </summary>
    public const string SalesOwnerUnavailable = "sales_owner_provider_unavailable";

    /// <summary>
    /// 409 (partial delivery remainder change, contract delta): the change would reduce a line below what an ACTIVE Inventory
    /// allocation still reserves for it (kg: the active kilograms above new quantity − shipped; a count line: any active
    /// allocation, kilograms and pieces are never compared). Sales releases nothing: the user releases or resizes the allocation in
    /// Inventory first. Terminal for the key (recorded, replayed); field errors name the blocking source.
    /// </summary>
    public const string RemainderBlocked = "sales_remainder_blocked";

    /// <summary>
    /// 503 (partial delivery remainder change): the delivery owner (Logistics' loading read) or the allocation owner is not
    /// composed or cannot answer; no remainder is changed on an unread floor. Code-less on the wire.
    /// </summary>
    public const string RemainderFloorUnavailable = "remainder_floor_unavailable";

    /// <summary>
    /// 503 (SAT-D2 / API-12): a line carries a positive discount and the limit that applies to the actor cannot be read — the
    /// Settings Sales policy source is not composed, not served for the company or malformed, or the actor's limit groups
    /// cannot be read. No discount is accepted on an unread limit and none is guessed. Code-less on the wire.
    /// </summary>
    public const string DiscountLimitUnavailable = "sales_discount_limit_unavailable";

    /// <summary>503: the Sales permission name is not registered in the central catalogue yet (setup, not a refusal).</summary>
    public const string PermissionUnregistered = "permission_unregistered";

    /// <summary>
    /// 409 (SALES-A1, contract delta): the internal-approval transition is not allowed from the draft's
    /// current approval state (e.g. approving a draft that was never submitted); a terminal refusal,
    /// recorded and replayed under the same key (ADR-011 §7). The field is <c>approvalState</c>.
    /// </summary>
    public const string StateConflict = "sales_state_conflict";

    /// <summary>422 (SALES-A1, contract delta): the rejection reason is longer than the technical bound; refused, never cut.</summary>
    public const string ApprovalReasonTooLong = "sales_approval_reason_too_long";
}

/// <summary>
/// A draft route's refusal: the HTTP status, the problem code and the field errors, exactly as the
/// route answers them (<see cref="SalesDraftProblem"/>). <see cref="IsReplay"/> marks a recorded
/// terminal refusal answered again under the same key (ADR-011 §7) with its first correlation.
/// </summary>
public sealed class SalesDraftServiceException(int status, string code,
    IReadOnlyList<SalesDraftFieldError>? errors = null, bool isReplay = false, string? originalCorrelationId = null, Exception? innerException = null)
    : Exception($"{status} {code}", innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyList<SalesDraftFieldError> Errors { get; } = errors ?? [];
    public bool IsReplay { get; } = isReplay;
    public string? OriginalCorrelationId { get; } = originalCorrelationId;
}

/// <summary>
/// The permission names the draft service measures (host-bound; defaults are the Sales manifest).
/// Null means "not bound": every call is refused with a 503 setup problem, never granted.
/// </summary>
public sealed record SalesDraftServiceBindings(
    string? CreatePermission = SalesPermissionManifestV1.DraftsCreate,
    string? ReadPermission = SalesPermissionManifestV1.DraftsRead,
    string? ApprovePermission = SalesPermissionManifestV1.OrdersApprove,
    string? PricePermission = SalesPermissionManifestV1.OrdersPriceWrite,
    string? PriceReadPermission = SalesPermissionManifestV1.OrdersPriceRead,
    string? DeliverySchedulePermission = SalesPermissionManifestV1.OrdersDeliveryScheduleWrite,
    string? CancelPermission = SalesPermissionManifestV1.OrdersCancel,
    string? QuantityPermission = SalesPermissionManifestV1.OrdersQuantityWrite,
    string? CustomerAcceptancePermission = SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord,
    string? PriceFloorExceptionApprovePermission = SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove,
    string? ForceClosePermission = SalesPermissionManifestV1.OrdersForceClose,
    // API-20 / API-21: the sales request names (record, read, decide).
    string? RequestWritePermission = SalesPermissionManifestV1.RequestsWrite,
    string? RequestReadPermission = SalesPermissionManifestV1.RequestsRead,
    string? RequestApprovePermission = SalesPermissionManifestV1.RequestsApprove,
    // API-22 / API-23 / API-24: the sales quote names (record/revise/lose/convert, read).
    string? QuoteWritePermission = SalesPermissionManifestV1.QuotesWrite,
    string? QuoteReadPermission = SalesPermissionManifestV1.QuotesRead,
    // SAT-D2 / API-12: the over-limit discount approval name (Müdür's persona, SAT-D37; a grant, never implied here).
    string? DiscountExceptionApprovePermission = SalesPermissionManifestV1.OrdersDiscountExceptionApprove,
    // SAT-D24 / SAT-D44: the expired-quote conversion approval name (a grant, never implied here).
    string? QuoteExpiredConversionApprovePermission = SalesPermissionManifestV1.QuotesExpiredConversionApprove,
    // API-04: the header revision's own name (customer, currency, due terms, sales owner, delivery references).
    string? HeaderPermission = SalesPermissionManifestV1.OrdersHeaderWrite,
    // SAT-D27 (1): the name a person must hold to be an order's sales owner (the sales-owner picker's eligibility, decided).
    string? SalesOwnerEligibilityPermission = SalesPermissionManifestV1.DraftsCreate,
    // API-41 / API-42: the Sales reports' own read name (a report's amount additionally needs the price read).
    string? ReportReadPermission = SalesPermissionManifestV1.ReportsRead,
    // SAT-D32 / SAT-D168: the user closure's own name (a grant, never implied here).
    string? ClosePermission = SalesPermissionManifestV1.OrdersClose,
    // SAT-D30 / SAT-D168: the approval-band over-delivery approval name (a grant, never implied here).
    string? OverDeliveryApprovePermission = SalesPermissionManifestV1.OrdersOverDeliveryApprove,
    // SAT-D17 / SAT-D168: the line closure's own name (a grant, never implied here).
    string? LineClosePermission = SalesPermissionManifestV1.OrdersLineClose,
    // SAT-D250 / SAT-D266: the margin disclosure name (a grant, never implied here; the price read does not confer it).
    string? MarginReadPermission = SalesPermissionManifestV1.OrdersMarginRead,
    // SAT-D251..D255 / API-11: the order source plan's own name (a grant, never implied here).
    string? SourcePlanPermission = SalesPermissionManifestV1.OrdersSourcePlanWrite,
    // AG-006 / ROL-D60: the "all sales records" name. A reader without it sees only the records they prepared. PROPOSED, not
    // catalogued: until ErpPermissions knows it the separation is not in force (RecordVisibilityV1.NotActivated).
    string? RecordsAllReadPermission = SalesDraftServiceBindings.ProposedRecordsAllRead,
    // SAT-D538: "siparişi düzenleyebilen kişi çevirir" — the order's header (payment terms) edit name; no name of its own.
    string? CashConversionPermission = SalesPermissionManifestV1.OrdersHeaderWrite)
{
    public const string ProposedRecordsAllRead = "sales.records.all.read";
}
