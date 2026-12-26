namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// The purchasing use cases of PUR-4a: a purchase request (Draft with lines → Submitted) and a purchase
/// order (Draft with lines → Approved), list and detail of each. Implementations obtain company, actor and
/// session from the authenticated server scope and re-measure the Purchasing permission at every fence
/// (#276), before the replay is read (ADR-011 §5) and right before the single save — never after the
/// commit (S03). Nothing here is physical: the goods receipt, its kantar quantity and the stock-in are
/// PUR-4b + Inventory T09; price is T28; the approval is a state transition, which approvals a purchase
/// needs is §8 policy and not chosen here.
/// </summary>
public interface IPurchasingService
{
    Task<PurchaseRequestResponse> CreateRequestAsync(CreatePurchaseRequestRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<PurchaseRequestResponse> SubmitRequestAsync(Guid requestId, SubmitPurchaseRequestRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>A1-1 (ALS-D2): Submitted → Approved under <c>purchasing.requests.approve</c>; the approver is neither preparer nor submitter.</summary>
    Task<PurchaseRequestResponse> ApproveRequestAsync(Guid requestId, ApprovePurchaseRequestRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>A1-1 (No.161 §1): Submitted | Approved → Rejected with a reason; refused while an APPROVED order is bound.</summary>
    Task<PurchaseRequestResponse> RejectRequestAsync(Guid requestId, RejectPurchaseRequestRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>A1-1b (ALS-D46, ALS-D47): Submitted → Withdrawn with a reason under <c>purchasing.requests.withdraw</c>, by the recorded preparer or submitter only.</summary>
    Task<PurchaseRequestResponse> WithdrawRequestAsync(Guid requestId, WithdrawPurchaseRequestRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<PurchaseRequestDetailView> GetRequestDetailAsync(Guid requestId, CancellationToken cancellationToken = default);

    Task<PurchaseRequestListResponse> GetRequestListAsync(PurchaseRequestListQuery query, CancellationToken cancellationToken = default);

    Task<PurchaseOrderResponse> CreateOrderAsync(CreatePurchaseOrderRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<PurchaseOrderResponse> ApproveOrderAsync(Guid orderId, ApprovePurchaseOrderRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// KLN-D130: the approver returns a Draft order to its preparer with a required reason under <c>purchasing.orders.approve</c>
    /// (hazırlayan ≠ karar veren); the order keeps a rejection mark and is not approvable until it changes or is resubmitted.
    /// </summary>
    Task<PurchaseOrderResponse> RejectOrderAsync(Guid orderId, RejectPurchaseOrderRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>AG-031 (ALS-D141): the preparer says what a service or expense line buys; a goods line is always stock.</summary>
    Task<PurchaseOrderResponse> ClassifyOrderLineAsync(Guid orderId, Guid lineId, ClassifyPurchaseOrderLineRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>AG-031 (ALS-D140): one approval step of one line by its own approver; the last decision approves or returns the order.</summary>
    Task<PurchaseOrderResponse> DecideOrderLineAsync(Guid orderId, Guid lineId, DecidePurchaseOrderLineRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>AG-031: whether the order's lines are decided one by one, what each line waits for and its recorded decisions.</summary>
    Task<PurchaseOrderLineApprovalsView> GetOrderLineApprovalsAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>KLN-D130: the preparer clears the rejection mark of an unchanged Draft under the order create permission.</summary>
    Task<PurchaseOrderResponse> ResubmitOrderAsync(Guid orderId, ResubmitPurchaseOrderRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// A1-3 (plan API-10; No.161 §2): Approved → Cancelled under <c>purchasing.orders.cancel</c> — the whole unaccepted remainder of
    /// every line, with a reason; accepted shares, lines and the request binding stay; nothing physical or financial is recorded.
    /// </summary>
    Task<PurchaseOrderResponse> CancelOrderAsync(Guid orderId, CancelPurchaseOrderRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// A3 API-30 (ALS-D33, ALS-D21): records a Draft or Approved order's general line delivery schedule (termin dilimleri) under
    /// <c>purchasing.orders.revise</c> (ALS-D94) — slices that sum exactly to the line's ordered quantity, replacing the previous
    /// schedule as a new revision at the next order version.
    /// </summary>
    Task<PurchaseOrderResponse> SetOrderLineScheduleAsync(Guid orderId, Guid lineId, SetPurchaseOrderLineScheduleRequest request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>
    /// API-11 (ALS-D10/ALS-D12): closes an Approved order's general line under <c>purchasing.orders.close</c> — its (and its technical
    /// slices') whole not-yet-accepted remainder becomes <c>closed</c>, with a reason; the accepted shares and the ordered quantity stay.
    /// </summary>
    Task<PurchaseOrderResponse> CloseOrderLineAsync(Guid orderId, Guid lineId, ClosePurchaseOrderLineRequest request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>API-11 (ALS-D12): reopens a closed general line of an Approved order under <c>purchasing.orders.close</c>, with a reason.</summary>
    Task<PurchaseOrderResponse> ReopenOrderLineAsync(Guid orderId, Guid lineId, ReopenPurchaseOrderLineRequest request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>
    /// ALC-SC33 (FNS-D79/D80/D83/D91): changes a Draft foreign-currency order's rate before approval under the order preparer's
    /// permission; refused once the order is approved (the rate is locked). The old rate, the new rate and the reason go to the audit.
    /// </summary>
    Task<PurchaseOrderResponse> ChangeOrderExchangeRateAsync(Guid orderId, ChangePurchaseOrderExchangeRateRequest request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>ALC-SC33: the rate recorded on the order under the order read; reads only, never recomputes.</summary>
    Task<PurchaseOrderExchangeRateView> GetOrderExchangeRateAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>A1-3 (plan API-10): the cancellation's impact preview under <c>purchasing.orders.cancel</c>; reads only.</summary>
    Task<PurchaseOrderCancelImpactView> GetOrderCancelImpactAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>F-017 F17-4: the order's active future allocations from the Inventory owner, under <c>purchasing.future-allocation.release</c>.</summary>
    Task<PurchaseOrderFutureAllocationLinksView> GetOrderFutureAllocationsAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>ALS-D83: drops one future allocation link (<c>purchasing-link-dropped</c>); the order version does not change.</summary>
    Task<PurchaseFutureAllocationReleaseResponse> ReleaseOrderFutureAllocationAsync(Guid orderId, Guid allocationId,
        ReleasePurchaseFutureAllocationRequest request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>ALS-D85: cancels the order's remainder together with the confirmed allocations, under both names.</summary>
    Task<PurchaseOrderResponse> CancelOrderWithAllocationReleaseAsync(Guid orderId, CancelPurchaseOrderWithAllocationReleaseRequest request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>F-017 §3.6: closes a general line's remainder together with its confirmed allocations, under both names.</summary>
    Task<PurchaseOrderResponse> CloseOrderLineWithAllocationReleaseAsync(Guid orderId, Guid lineId,
        ClosePurchaseOrderLineWithAllocationReleaseRequest request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<PurchaseOrderDetailView> GetOrderDetailAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>
    /// ALS-D94 / ALS-D81 (F-027): a line's delivery schedule history under the read name — every recorded revision, oldest first;
    /// reads only. An unknown order or line is 404.
    /// </summary>
    Task<PurchaseOrderLineScheduleHistoryView> GetOrderLineScheduleHistoryAsync(Guid orderId, Guid lineId,
        CancellationToken cancellationToken = default);

    /// <summary>A2a-2 (API-20): the order's totals under the read name; amounts only with the price read (PRS-02).</summary>
    Task<PurchaseOrderTotalsView> GetOrderTotalsAsync(Guid orderId, CancellationToken cancellationToken = default);

    Task<PurchaseOrderListResponse> GetOrderListAsync(PurchaseOrderListQuery query, CancellationToken cancellationToken = default);

    /// <summary>A2a-1 (TEK-01): the currencies the purchasing order operation's Settings money profile answers, under the create name.</summary>
    Task<PurchasingCurrencyCandidatesResponseV1> GetCurrencyCandidatesAsync(CancellationToken cancellationToken = default);
}
