namespace GoymenERP.Modules.Sales.Application.Contracts;

// Implementations obtain company/actor/session from authenticated server scope.
// Every call, including replay, re-reads current authorization. No runtime here.
public interface ISalesDraftService
{
    /// <summary>
    /// C9: the preparer withdraws their own pending revision of an approved order with the expected version
    /// and a reason; the last approved content comes back Approved. Default for doubles that do not implement it.
    /// </summary>
    Task<SalesOrderDraftResponse> WithdrawPendingRevisionAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Revizyon geri çekme bu serviste yok.");

    Task<SalesOrderDraftResponse> CreateDraftAsync(CreateSalesOrderDraftRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftDetailView> GetDraftDetailAsync(Guid draftId,
        CancellationToken cancellationToken = default);
    Task<SalesOrderDraftListResponse> GetDraftListAsync(SalesOrderDraftListQuery query,
        CancellationToken cancellationToken = default);

    // SALES-A1 — the internal approval axis (DEC-SAL-001/002; Business 5737989917). Each command
    // names the expected version, is keyed by its own Idempotency-Key (ADR-011) and answers the
    // draft after the transition — 200, with the replay headers when the key had answered before.
    // Submit needs the draft's create permission; approve and reject need `sales.orders.approve`.

    Task<SalesOrderDraftResponse> SubmitDraftAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftResponse> ApproveDraftAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftResponse> RecordCustomerAcceptanceAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>SAT-D115: POST …/{id}/customer-rejection — the customer rejected the current approved revision (reason required).</summary>
    Task<SalesOrderDraftResponse> RecordCustomerRejectionAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>D2 (Sinan 5749046401): the preparer withdraws their OWN not-yet-approved draft — the create name plus identity (actor == creator); anyone else's is refused; approved is a 409.</summary>
    Task<SalesOrderDraftResponse> WithdrawDraftAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<SalesOrderDraftResponse> RejectDraftAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    // K3 Head B (Sinan 5748258299) — the commercial revision under `sales.orders.price.write`: every line's
    // price, price unit and discount replaced; an APPROVED draft archives its approved revision first and
    // advances to the next one, back in preparation; and the read of the archived revisions (`sales.drafts.read`).
    Task<SalesOrderDraftResponse> ReviseCommercialAsync(Guid draftId, SalesDraftCommercialRevisionRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftResponse> ApprovePriceFloorExceptionsAsync(Guid draftId,
        SalesDraftPriceFloorExceptionApprovalRequest request, SalesCommandMetadata metadata,
        CancellationToken cancellationToken = default);
    /// <summary>SAT-D2 / API-12: another person approves every current over-limit discount with a reason (`sales.orders.discount-exception.approve`).</summary>
    Task<SalesOrderDraftResponse> ApproveDiscountExceptionsAsync(Guid draftId,
        SalesDraftDiscountExceptionApprovalRequest request, SalesCommandMetadata metadata,
        CancellationToken cancellationToken = default);
    /// <summary>AT-018 / AT-021: every line's reference, adjustments and net (price read).</summary>
    Task<SalesOrderDraftLinePricingResponse> GetDraftLinePricingAsync(Guid draftId, CancellationToken cancellationToken = default);
    /// <summary>SAT-D436 (AK-5): the order's kg prices and realization (draft read and price read); closed until its golden.</summary>
    Task<SalesOrderKilogramPricesResponse> GetDraftKilogramPricesAsync(Guid draftId, CancellationToken cancellationToken = default);
    /// <summary>
    /// WP11 (DALGA_PLANI_v2 1.12): one line's margin with the calculator's own steps and its input records (draft read, price read
    /// and the separate margin read; withheld margin is 403, never an empty trace).
    /// </summary>
    Task<SalesDraftLineMarginExplanationV1> ExplainDraftLineMarginAsync(Guid draftId, Guid lineId,
        CancellationToken cancellationToken = default);

    /// <summary>API-03 / SAT-D11: the order's line and document totals from the one backend calculator (draft read + price read).</summary>
    Task<SalesOrderDraftTotalsResponse> GetDraftTotalsAsync(Guid draftId, CancellationToken cancellationToken = default);

    /// <summary>AT-018: the Product owner's list prices for one line (price write).</summary>
    Task<SalesOrderDraftPriceReferencesResponse> GetLinePriceReferencesAsync(Guid draftId, Guid lineId,
        CancellationToken cancellationToken = default);

    Task<SalesOrderDraftRevisionsResponse> GetDraftRevisionsAsync(Guid draftId,
        CancellationToken cancellationToken = default);

    // DEC-SAL-002 / AT-023 — the quantity revision under `sales.orders.quantity.write`: every line's ordered quantity
    // replaced with a reason; an APPROVED order archives its approved revision first (with that reason) and advances to the
    // next one, back in preparation, for re-approval. Refused while an owner links a record to the order (fail-closed).
    Task<SalesOrderDraftResponse> ReviseQuantityAsync(Guid draftId, SalesDraftQuantityRevisionRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    // SAT-D167 (EK24) — the line revision under `sales.orders.quantity.write`: lines added, unshipped lines removed (passive) or
    // given another product, with a reason; an APPROVED order archives its approved revision first and advances to the next one
    // for re-approval and customer acceptance. A line with a shipment (allocation, loading instruction, dispatch) is refused.
    Task<SalesOrderDraftResponse> ReviseLinesAsync(Guid draftId, SalesDraftLineRevisionRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Satır revizyonu bu serviste yok.");

    // API-04 (DEC-SAL-002, DEC-SAL-008) — the header revision under `sales.orders.header.write`: customer account, currency,
    // due terms, sales owner and delivery references replaced with a reason; an APPROVED order archives its approved revision
    // (with its header) first and advances to the next one for re-approval. The read of the revisable header is
    // `sales.drafts.read` (due terms only with `sales.orders.price.read`). Default bodies refuse for test doubles only.
    Task<SalesOrderDraftResponse> ReviseHeaderAsync(Guid draftId, SalesDraftHeaderRevisionRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bu servis başlık revizyonunu desteklemiyor.");

    Task<SalesDraftHeaderV1> GetDraftHeaderAsync(Guid draftId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bu servis başlık okumasını desteklemiyor.");

    // DEC-SAL-003 — the delivery-schedule update under `sales.orders.delivery-schedule.write` (dates only, no
    // re-approval, audited), and the read of the schedule history (`sales.drafts.read`).
    Task<SalesOrderDraftResponse> RescheduleDeliveryAsync(Guid draftId, SalesDraftDeliveryScheduleRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftDeliverySchedulesResponse> GetDraftDeliverySchedulesAsync(Guid draftId,
        CancellationToken cancellationToken = default);

    // AT-024 — per line the delivered and remaining quantity, from the delivery owner's recorded deliveries (Logistics,
    // through ISalesOrderDeliveryReadPortV1), under the draft read; read-only, nothing is written.
    Task<SalesOrderDraftDeliveryProgressResponse> GetDraftDeliveryProgressAsync(Guid draftId,
        CancellationToken cancellationToken = default);

    // H-8 / YOL-D143 — per line the API-41 open remainder and the allocation owner's active allocation kilograms
    // (the Sevkiyat raporu's own two figures), under the draft read; read-only, nothing is written.
    Task<SalesOrderDraftShipmentStatusResponse> GetDraftShipmentStatusAsync(Guid draftId,
        CancellationToken cancellationToken = default);

    // DEC-SAL-005 — per line the current loading-instruction facts from Logistics, under the draft read. The read creates
    // nothing and adds no Logistics or Work authority; the loading owner remains the only source of these quantities.
    Task<SalesOrderDraftLoadingProgressResponse> GetDraftLoadingProgressAsync(Guid draftId,
        CancellationToken cancellationToken = default);

    // SAT-D8 / API-10 — per line the approved customer-return total from Logistics (through
    // ISalesOrderCustomerReturnReadPortV1), under the draft read; read-only, nothing is written in either module.
    Task<SalesOrderDraftCustomerReturnsResponse> GetDraftCustomerReturnsAsync(Guid draftId,
        CancellationToken cancellationToken = default);

    // DEC-SAL-001 / API-08 — the order's seven status axes under the draft read: lifecycle, internal approval and customer
    // acceptance from the aggregate; realization from the Logistics shipped totals judged with the Settings SAT-D5 tolerance
    // (fail-closed "PolicyUnavailable" / "Unreadable"); source, invoicing and financial closure "NoSource". Read-only.
    Task<SalesOrderDraftStatusResponse> GetDraftStatusAsync(Guid draftId, CancellationToken cancellationToken = default);

    // MOD-01 / API-06 — the read-only customer risk check under the draft read: DEC-FIN-007 gross risk (open receivables from the
    // customer-finance owner + shipped-not-invoiced "NoSource" until S5 + the approved-unshipped remainder of the customer's open
    // orders) against the credit limit; any part whose owner cannot answer makes the result "Unavailable" (fail-closed).
    Task<SalesOrderDraftRiskCheckResponse> GetDraftRiskCheckAsync(Guid draftId, CancellationToken cancellationToken = default);

    // F-018 / plan S1 (FNS-D27(3)) — the limit warnings recorded on the order at submit / approve, under the draft read
    // (ASSUMPTION-SAT-RISK-3); outcome and category only, never an amount. Read-only.
    Task<SalesOrderDraftRiskWarningsResponse> GetDraftRiskWarningsAsync(Guid draftId, CancellationToken cancellationToken = default);

    // DEC-SAL-005 / AT-007 — the impact preview and the cancellation of an approved order under `sales.orders.cancel`
    // (owners read through their ports; fail-closed: any recorded effect or an unreadable owner refuses), and the read of the
    // recorded cancellation (`sales.drafts.read`).
    Task<SalesOrderDraftCancellationImpactResponse> GetCancellationImpactAsync(Guid draftId,
        CancellationToken cancellationToken = default);
    Task<SalesOrderDraftResponse> CancelDraftAsync(Guid draftId, SalesDraftCancelRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftCancellationResponse> GetDraftCancellationAsync(Guid draftId,
        CancellationToken cancellationToken = default);

    // No 30 / SAT-D12 — the force-close preview and the force-closure of an approved order under `sales.orders.force-close`
    // (the cancellation's owners and ports; an active allocation, open loading or an unreadable owner refuses; an uninvoiced
    // dispatch note is a warning), and the read of the recorded closure with its closed remainders (`sales.drafts.read`).
    Task<SalesOrderDraftForceCloseImpactResponse> GetForceCloseImpactAsync(Guid draftId,
        CancellationToken cancellationToken = default);
    Task<SalesOrderDraftResponse> ForceCloseDraftAsync(Guid draftId, SalesDraftForceCloseRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftForceClosureResponse> GetDraftForceClosureAsync(Guid draftId,
        CancellationToken cancellationToken = default);

    // SAT-D32 / SAT-D168 / SAT-D215 — the user closure of a "kapanmaya hazır" order under `sales.orders.close` (no reason; the
    // status read's readiness recomputed inside the save, 409 when not ready), and the read of the recorded user closure
    // (`sales.drafts.read`).
    Task<SalesOrderDraftResponse> CloseDraftAsync(Guid draftId, SalesDraftCloseRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftUserClosureResponse> GetDraftUserClosureAsync(Guid draftId,
        CancellationToken cancellationToken = default);

    // SAT-D538 (Soru 12) — an approved credit order converted to cash under the order header edit name `sales.orders.header.write` (reason
    // required, no way back, 409 while a vehicle of the order is on its way), and the read of the recorded conversion
    // (`sales.drafts.read`).
    Task<SalesOrderDraftResponse> ConvertDraftToCashAsync(Guid draftId, SalesDraftCashConversionRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftCashConversionResponse> GetDraftCashConversionAsync(Guid draftId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// SAT-D30 / SAT-D213 / SAT-D216: POST …/{id}/over-delivery-approval — one line's approval-band over-delivery approved at the
    /// shipped total the user saw, under <c>sales.orders.over-delivery.approve</c>; the shipper never approves (fail-closed when
    /// the delivery owner does not name the shipper).
    /// </summary>
    Task<SalesOrderDraftResponse> ApproveOverDeliveryAsync(Guid draftId, SalesDraftOverDeliveryApprovalRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>
    /// SAT-D17 / SAT-D168: POST …/{id}/line-closure — one line closed with a shortfall at the shipped total the user saw, under
    /// <c>sales.orders.lines.close</c>; no reason (SAT-D215), the shipper never closes (fail-closed when the delivery owner does
    /// not name the shipper), the block band never closes this way.
    /// </summary>
    Task<SalesOrderDraftResponse> CloseLineAsync(Guid draftId, SalesDraftLineClosureRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>
    /// SAT-D251..SAT-D255 / API-11: GET …/{id}/source-plan under the draft read — per active line the suggestion, the stock part
    /// derived from the allocation owner, the locked (shipped) part, the current recorded plan and the warnings.
    /// </summary>
    Task<SalesOrderDraftSourcePlanResponse> GetSourcePlanAsync(Guid draftId, CancellationToken cancellationToken = default);

    /// <summary>
    /// SAT-D252..SAT-D255 / API-11: POST …/{id}/source-plan under <c>sales.orders.source-plan.write</c> — the listed lines' plan
    /// recorded at the order's next version (no revision, no re-approval); the stock and locked parts are derived, the parts add
    /// up to the line quantity, an open linked supply needs the explicit confirmation and unreadable owners refuse.
    /// </summary>
    Task<SalesOrderDraftResponse> RecordSourcePlanAsync(Guid draftId, SalesDraftSourcePlanRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    // Partial delivery (user decision 2026-09-30) — the undelivered remainder of a partly delivered line is cancelled or
    // its quantity revised: requested under `sales.orders.quantity.write`, approved or rejected under `sales.orders.approve`;
    // the floor (loaded ≥ shipped ≥ delivered) is read from the delivery owner. The read of the lines' remainder facts and the
    // recorded changes is under `sales.drafts.read`.
    Task<SalesOrderDraftResponse> RequestRemainderChangeAsync(Guid draftId, SalesDraftRemainderChangeRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftResponse> ApproveRemainderChangeAsync(Guid draftId, int changeNo, SalesDraftRemainderDecisionRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftResponse> RejectRemainderChangeAsync(Guid draftId, int changeNo, SalesDraftRemainderDecisionRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOrderDraftRemainderChangesResponse> GetRemainderChangesAsync(Guid draftId,
        CancellationToken cancellationToken = default);
}

// Constructed by the server, never bound from the request body.
public sealed record SalesCommandMetadata(string IdempotencyKey, string CorrelationId,
    string? CausationId, DateTimeOffset RequestedAtUtc);
