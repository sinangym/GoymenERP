/**
 * Sales screen mount ids and routes.
 *
 * STATUS: PUBLISHED. The backend shell provider (`SalesShellCapabilityProvider`) publishes
 * these ids and the shell mounts the three screens. They are split the way every other
 * lane splits them (a list grant does not imply a detail or a create grant). A capability
 * is not a permission: the API measures the grant afresh on every call, and an actor
 * without the capability gets the neutral not-found block.
 */

export const SALES_CAPABILITY = {
  /** S-02 sipariş taslakları listesi. */
  draftsList: 'sales.drafts.list',
  /** S-04 Sipariş 360 — draft detail. */
  draftsDetail: 'sales.drafts.detail',
  /** S-03 yeni satış siparişi taslağı. */
  draftsCreate: 'sales.drafts.create',
  /**
   * SALES-A1: the approve / reject CONTROL on the S-04 detail (a control of `draftsDetail`, not a
   * route: the shell publishes it only to an actor holding `sales.orders.approve` beside the read).
   * The submit button follows `draftsCreate`. The route of this control is the detail's own.
   */
  ordersApprove: 'sales.orders.approve',
  /** UI-60 S-07 Sevkiyat / İrsaliyeler — API-30 under `sales.drafts.read` (Sales shell contract 1.9). */
  dispatchesList: 'sales.dispatches.list',
  /** UI-61 S-08 Faturaya Hazır — API-31 under its own `sales.invoices.read` (Sales shell contract 1.9). */
  invoiceCandidatesList: 'sales.invoice-candidates.list',
  /**
   * UI-63 S-09 Satış faturaları — API-32 GET list under `sales.invoices.read` (SAT-D238: `sales.orders.price.read` is asked, not
   * required — without it the amounts come withheld; Sales shell contract 1.20). No control: a row opens the invoice detail read-only.
   */
  invoicesList: 'sales.invoices.list',
  officialCancellation: 'sales.invoices.official-cancellation',
  /** UI-80 Satış raporları — API-41 / API-42 under their own `sales.reports.read` (Sales shell contract 1.11). */
  reportsView: 'sales.reports.view',
  /**
   * UI-70b S-10 Müşteri iade faturaları — API-40 GET list under `sales.returns.read` beside `sales.orders.price.read` (the return
   * copies the original line's amounts; Sales shell contract 1.25). A row opens the return detail.
   */
  customerReturnsList: 'sales.customer-returns.list',
  /** UI-70b S-10 yeni iade faturası kaydı — `sales.returns.write` beside `sales.orders.price.read`, single company. */
  customerReturnsCreate: 'sales.customer-returns.create',
  /** UI-70b S-10 iade faturası detayı — `sales.returns.read` beside `sales.orders.price.read`. */
  customerReturnsDetail: 'sales.customer-returns.detail',
  /**
   * AG-079 / AG-108 S-11 Satış bağlantıları — the contracts with their bağlantı under `sales.contracts.read` alone (without the
   * price read the amounts come withheld, SAT-D361; Sales shell contract 1.39). Single company. Its controls are below.
   */
  contractsList: 'sales.contracts.list',
} as const

/**
 * Sales shell contract 1.39: the three CONTROLS of S-11 — recording a contract, its bağlantı and a product determination
 * (`sales.contracts.write`), the discount decision (`sales.contracts.discount.approve`) and the bağlantı increase decision
 * (`sales.contracts.commitment.increase.approve`, granted to no role yet) — each beside the contract read. The creator's and the
 * proposer's own decision is the server's refusal.
 */
export const SALES_CONTRACT_CREATE_CAPABILITY = 'sales.contracts.create' as const
export const SALES_CONTRACT_DISCOUNT_APPROVE_CAPABILITY = 'sales.contracts.discount-approve' as const
export const SALES_CONTRACT_INCREASE_APPROVE_CAPABILITY = 'sales.contracts.commitment.increase-approve' as const

/**
 * AG-109 (Sales shell contract 1.39): the shipment request CONTROL of S-04 on the order read alone; requesting, revising and
 * withdrawing also need the delivery-schedule control.
 */
export const SALES_SHIPMENT_REQUESTS_CAPABILITY = 'sales.orders.shipment-requests' as const

/** WP8 purpose routes: native decision permissions only, no invoice/draft browsing grant. */
export const SALES_WORK_DECISION_CAPABILITY = { customerReturn: 'sales.customer-return.work-decision', contractDiscount: 'sales.contract-discount.work-decision', remainderChange: 'sales.remainder-change.work-decision', riskException: 'sales.risk-exception.work-decision', overDeliveryRequest: 'sales.over-delivery-request.work-decision', discount: 'sales.discount-exception.work-decision', priceFloor: 'sales.price-floor-exception.work-decision', quoteConversion: 'sales.quote-conversion-request.work-decision', request: 'sales.request.work-decision', order: 'sales.order-draft.work-decision', invoice: 'sales.invoice.work-decision', subcontractInvoice: 'sales.subcontract-invoice.work-decision' } as const
export const SALES_WORK_DECISION_ROUTE = { customerReturn: '/onaylarim/sales.customer-return.v1/:approvalId', contractDiscount: '/onaylarim/sales.contract-discount.v1/:approvalId', remainderChange: '/onaylarim/sales.remainder-change.v1/:approvalId', riskException: '/onaylarim/sales.risk-exception.v1/:approvalId', overDeliveryRequest: '/onaylarim/sales.over-delivery-request.v1/:approvalId', discount: '/onaylarim/sales.discount-exception.v1/:approvalId', priceFloor: '/onaylarim/sales.price-floor-exception.v1/:approvalId', quoteConversion: '/onaylarim/sales.quote-conversion-request.v1/:approvalId', request: '/onaylarim/sales.request.v1/:approvalId', order: '/onaylarim/sales.order-draft.v1/:approvalId', invoice: '/onaylarim/sales.invoice.v1/:approvalId', subcontractInvoice: '/onaylarim/sales.subcontract-invoice.v1/:approvalId' } as const

/**
 * API-40 / SAT-D290 / SAT-D291: the three CONTROLS of the S-10 return detail (submission, approval, finalisation), each published
 * only beside its own name (`sales.returns.write` / `sales.returns.approve` / `sales.returns.finalize`). The preparer never
 * approves their own return; the server decides it.
 */
export const SALES_CUSTOMER_RETURN_SUBMIT_CAPABILITY = 'sales.customer-returns.submit' as const
export const SALES_CUSTOMER_RETURN_APPROVE_CAPABILITY = 'sales.customer-returns.approve' as const
export const SALES_CUSTOMER_RETURN_FINALIZE_CAPABILITY = 'sales.customer-returns.finalize' as const

/** Q9: non-routed control for recording customer acceptance of the current approved revision. */
export const SALES_CUSTOMER_ACCEPTANCE_RECORD_CAPABILITY = 'sales.orders.customer-acceptance.record' as const

/** K3: the commercial-revision CONTROL on S-04; separate from every routed Sales screen. */
export const SALES_PRICE_WRITE_CAPABILITY = 'sales.orders.price.write' as const
export const SALES_PRICE_FLOOR_EXCEPTION_APPROVE_CAPABILITY = 'sales.orders.price-floor-exception.approve' as const

/**
 * DEC-SAL-003: the planner's delivery-schedule update CONTROL on S-04 (dates only, no re-approval, audited). The shell
 * publishes it only to an actor holding `sales.orders.delivery-schedule.write` beside the read.
 */
export const SALES_DELIVERY_SCHEDULE_WRITE_CAPABILITY = 'sales.orders.delivery-schedule.write' as const

/**
 * DEC-SAL-005: the impact-preview + cancel CONTROL on S-04 for an approved order. The shell publishes it only to an actor
 * holding `sales.orders.cancel` beside the read; create, approve, price and schedule never confer it.
 */
export const SALES_CANCEL_CAPABILITY = 'sales.orders.cancel' as const

/**
 * Delegation No 30 / SAT-D12: the force-close impact preview + command CONTROL on S-04 for an approved order. The shell
 * publishes it only to an actor holding `sales.orders.force-close` beside the read; cancel never confers it.
 */
export const SALES_FORCE_CLOSE_CAPABILITY = 'sales.orders.force-close' as const

/**
 * SAT-D32 / SAT-D168: the user-closure CONTROL on S-04 ("Siparişi kapat") for a "kapanmaya hazır" order. The shell publishes
 * it only to an actor holding `sales.orders.close` beside the read; cancel and force-close never confer it.
 */
export const SALES_CLOSE_CAPABILITY = 'sales.orders.close' as const

/**
 * DEC-SAL-002: the quantity-revision CONTROL on S-04 ("Revizyon oluştur"). The shell publishes it only to an actor holding
 * `sales.orders.quantity.write` beside the read; create, approve, price, schedule and cancel never confer it.
 */
export const SALES_QUANTITY_WRITE_CAPABILITY = 'sales.orders.quantity.write' as const

/**
 * API-04 (DEC-SAL-002, DEC-SAL-008): the header-revision CONTROL on S-04 ("Başlığı revize et": customer account, currency, due
 * terms, sales owner, delivery address and contact). The shell publishes it only to an actor holding
 * `sales.orders.header.write` beside the read; create, approve, price, quantity, schedule and cancel never confer it.
 */
export const SALES_HEADER_WRITE_CAPABILITY = 'sales.orders.header.write' as const

/**
 * SAT-D30 / SAT-D168: the over-delivery approval CONTROL on S-04 ("Fazla teslimi onayla") for a line awaiting approval in the
 * tolerance approval band. The shell publishes it only to an actor holding `sales.orders.over-delivery.approve` beside the
 * read; no other Sales name confers it.
 */
export const SALES_OVER_DELIVERY_APPROVE_CAPABILITY = 'sales.orders.over-delivery.approve' as const

/**
 * SAT-D17 / SAT-D168: the line-closure CONTROL on S-04 ("Satırı eksikle kapat") for an order line with a shortfall. The shell
 * publishes it only to an actor holding `sales.orders.lines.close` beside the read; no other Sales name confers it.
 */
export const SALES_LINE_CLOSE_CAPABILITY = 'sales.orders.lines.close' as const

/**
 * SAT-D252..SAT-D255 / API-11: the source-plan CONTROL on S-04 ("Kaynak planını kaydet"). The shell publishes it only to an
 * actor holding `sales.orders.source-plan.write` beside the read; the plan itself is read under the draft read.
 */
export const SALES_SOURCE_PLAN_WRITE_CAPABILITY = 'sales.orders.source-plan.write' as const

/**
 * API-07 / SAT-D159: the risk exception request CONTROL on S-04 ("Risk istisnası iste"). The shell publishes it only to an actor
 * holding `sales.orders.risk-exception.request` beside the read; the request API itself does not need the read (SAT-D162).
 */
export const SALES_RISK_EXCEPTION_REQUEST_CAPABILITY = 'sales.orders.risk-exception.request' as const

/**
 * API-07 / SAT-D153: the risk exception decision CONTROL on S-04 ("Onayla" / "Reddet"). The shell publishes it only to an actor
 * holding `sales.orders.risk-exception.approve` beside the read; the requester never decides their own request (server rule).
 */
export const SALES_RISK_EXCEPTION_APPROVE_CAPABILITY = 'sales.orders.risk-exception.approve' as const

export type SalesCapabilityId =
  | (typeof SALES_CAPABILITY)[keyof typeof SALES_CAPABILITY]
  | typeof SALES_PRICE_WRITE_CAPABILITY
  | typeof SALES_PRICE_FLOOR_EXCEPTION_APPROVE_CAPABILITY
  | typeof SALES_DELIVERY_SCHEDULE_WRITE_CAPABILITY
  | typeof SALES_CANCEL_CAPABILITY
  | typeof SALES_FORCE_CLOSE_CAPABILITY
  | typeof SALES_CLOSE_CAPABILITY
  | typeof SALES_OVER_DELIVERY_APPROVE_CAPABILITY
  | typeof SALES_LINE_CLOSE_CAPABILITY
  | typeof SALES_SOURCE_PLAN_WRITE_CAPABILITY
  | typeof SALES_RISK_EXCEPTION_REQUEST_CAPABILITY
  | typeof SALES_RISK_EXCEPTION_APPROVE_CAPABILITY
  | typeof SALES_QUANTITY_WRITE_CAPABILITY
  | typeof SALES_HEADER_WRITE_CAPABILITY
  | typeof SALES_CUSTOMER_ACCEPTANCE_RECORD_CAPABILITY
  | typeof SALES_INVOICE_WRITE_CAPABILITY
  | typeof SALES_INVOICE_APPROVE_CAPABILITY
  | typeof SALES_CUSTOMER_RETURN_SUBMIT_CAPABILITY
  | typeof SALES_CUSTOMER_RETURN_APPROVE_CAPABILITY
  | typeof SALES_CUSTOMER_RETURN_FINALIZE_CAPABILITY
  | typeof SALES_CONTRACT_CREATE_CAPABILITY
  | typeof SALES_CONTRACT_DISCOUNT_APPROVE_CAPABILITY
  | typeof SALES_CONTRACT_INCREASE_APPROVE_CAPABILITY
  | typeof SALES_SHIPMENT_REQUESTS_CAPABILITY

/**
 * API-32 / API-33 / API-36 (SAT-D202, SAT-D204, SAT-D230, SAT-D249): the invoice CONTROLS, non-routed control ids named after the
 * backend permissions and published by the Sales shell provider 1.27 as controls of the S-09 list (each on the invoice read, the
 * price read and its own name):
 *  - `sales.invoices.write`: "Fatura taslağı hazırla" on S-08, and submit / cancel on the draft;
 *  - `sales.invoices.approve`: approve / reject (never the preparer, SAT-D88 / SAT-D204, which the server decides);
 *  - `sales.invoices.match`: the official e-invoice match form (an excess also needs `sales.invoices.approve`, SAT-D106);
 *  - `sales.invoices.finalize`: finalize a matched invoice and re-send it to Finance (normal permission, SAT-D249).
 * Without the capability `hasCapability` fails closed and the control stays hidden; the API re-measures every call either way.
 */
export const SALES_INVOICE_WRITE_CAPABILITY = 'sales.invoices.write' as const
export const SALES_INVOICE_APPROVE_CAPABILITY = 'sales.invoices.approve' as const
export const SALES_INVOICE_MATCH_CAPABILITY = 'sales.invoices.match' as const
export const SALES_INVOICE_FINALIZE_CAPABILITY = 'sales.invoices.finalize' as const

export const SALES_ROUTE = {
  list: '/satis/siparisler',
  // Static before the parameter route: `yeni` must never be read as a draft id.
  create: '/satis/siparisler/yeni',
  detail: '/satis/siparisler/:draftId',
  /** S-07: static, never a draft id. */
  dispatches: '/satis/sevkiyatlar',
  /** S-08: static, never a draft id. */
  invoiceCandidates: '/satis/faturaya-hazir',
  /** UI-63 S-09: static, never a draft id. */
  invoices: '/satis/faturalar',
  officialCancellation: '/satis/fatura-resmi-iptal',
  /** UI-80: static, never a draft id. */
  reports: '/satis/raporlar',
  /** UI-50 S-05 Fiyat–İskonto–Marj–Risk Kontrolü: a read-only view of one draft, under the detail's own id. */
  priceControl: '/satis/siparisler/:draftId/kontrol',
  /** UI-51 S-06 Satış Onayları: static, never a draft id; under the existing approve control's id (no new capability). */
  approvals: '/satis/onaylar',
  /**
   * UI-65 Kontrol Merkezi (API-37, `sales.invoices.read`): static, never a draft id. The backend publishes no own id for it yet;
   * the route stands on the S-08 id, published beside the same `sales.invoices.read` (./salesRoutes.tsx).
   */
  controlCenter: '/satis/kontrol-merkezi',
  /** UI-70b S-10: static, never a draft id. */
  customerReturns: '/satis/iadeler',
  // Static `yeni` before the parameter route: it must never be read as a return id.
  customerReturnCreate: '/satis/iadeler/yeni',
  customerReturnDetail: '/satis/iadeler/:returnId',
  /** AG-079 S-11: static. */
  contracts: '/satis/baglantilar',
} as const

export const salesCustomerReturnPath = (returnId: string) => `/satis/iadeler/${encodeURIComponent(returnId)}`

export const salesDetailPath = (draftId: string) => `/satis/siparisler/${encodeURIComponent(draftId)}`

/**
 * KLN-D117 (Sinan 2026-11-21): "Satışa tahsis et" started from a stock label row. The S-02 list carries the label code in
 * `?tahsisEtiketi=`; the user chooses the approved order, whose S-04 allocation tab opens with the code in the label search
 * (`?sekme=tahsis&etiket=`). The allocation itself is the same server command as from the order line.
 */
export const ALLOCATION_LABEL_PARAM = 'tahsisEtiketi' as const
export const ORDER_LABEL_PARAM = 'etiket' as const
/** A carried label code longer than this is ignored (the picker's own code bound). */
export const CARRIED_LABEL_CODE_MAX_LENGTH = 64

/** A carried label code: trimmed, bounded, printable; anything else is no code. */
export function carriedLabelCode(value: string | null): string | null {
  if (value === null) return null
  const trimmed = value.trim()
  const printable = [...trimmed].every((character) => character.charCodeAt(0) >= 0x20 && character.charCodeAt(0) !== 0x7f)
  return trimmed !== '' && trimmed.length <= CARRIED_LABEL_CODE_MAX_LENGTH && printable ? trimmed : null
}

export const salesAllocationFromLabelPath = (labelCode: string) =>
  `${SALES_ROUTE.list}?${new URLSearchParams({ [ALLOCATION_LABEL_PARAM]: labelCode }).toString()}`

export const salesAllocationDetailPath = (draftId: string, labelCode: string) =>
  `${salesDetailPath(draftId)}?${new URLSearchParams({ sekme: 'tahsis', [ORDER_LABEL_PARAM]: labelCode }).toString()}`
export const salesPriceControlPath = (draftId: string) => `${salesDetailPath(draftId)}/kontrol`
/** S-06 query member naming the approval row to bring into view (SAT-D243: the Work inbox links each Sales row here). */
export const SALES_APPROVAL_PARAM = 'onay'
/** S-06 with one approval row marked: the same record the Work `/onaylarim` "Satış" filter lists (one record, two views). */
export const salesApprovalPath = (approvalId: string) =>
  `${SALES_ROUTE.approvals}?${new URLSearchParams({ [SALES_APPROVAL_PARAM]: approvalId }).toString()}`

/**
 * UI-20 / S-01 "Satış Talebi / Teklif Havuzu": the ids the backend shell provider publishes (Sales shell contract 1.9), keyed
 * by the pool's own capability keys. Each screen is its own grant (a list grant does not imply a detail or a create grant);
 * the four non-routed controls share their detail's route. Listing an id grants nothing: the shell publishes it only to an
 * actor holding the names beside it, and the API re-measures every call.
 */
export const SALES_POOL_CAPABILITY_ID = {
  /** S-01 talep listesi — `sales.requests.read`. */
  requestsList: 'sales.requests.list',
  /** S-01 talep detayı — `sales.requests.read`. */
  requestsDetail: 'sales.requests.detail',
  /** S-01 yeni talep — `sales.requests.write`. */
  requestsCreate: 'sales.requests.create',
  /** Talep detayında onay / ret kontrolü — `sales.requests.read` + `sales.requests.approve` (SAT-D22). */
  requestsDecide: 'sales.requests.approve',
  /** S-01 teklif listesi — `sales.quotes.read`. */
  quotesList: 'sales.quotes.list',
  /** S-01 teklif detayı — `sales.quotes.read`. */
  quotesDetail: 'sales.quotes.detail',
  /** S-01 yeni teklif — `sales.quotes.write`. */
  quotesCreate: 'sales.quotes.create',
  /** Teklif detayında revizyon ve kayıp kontrolü — `sales.quotes.read` + `sales.quotes.write`. */
  quotesWrite: 'sales.quotes.write',
  /** Teklif detayında "Siparişe dönüştür" — `sales.quotes.read` + `sales.quotes.write` + `sales.drafts.create`. */
  quotesConvert: 'sales.quotes.convert',
  /**
   * Teklif detayında süresi geçmiş teklifin siparişe dönüştürülme onayı — `sales.quotes.read` +
   * `sales.quotes.expired-conversion.approve` (SAT-D24 / SAT-D44; bu izin hiçbir role verilmedi).
   */
  quotesApproveExpired: 'sales.quotes.expired-conversion.approve',
} as const

/** The S-01 pool routes the backend declares beside the ids above. Static `yeni` before each parameter route. */
export const SALES_POOL_ROUTE = {
  requests: '/satis/talepler',
  requestCreate: '/satis/talepler/yeni',
  requestDetail: '/satis/talepler/:requestId',
  quotes: '/satis/teklifler',
  quoteCreate: '/satis/teklifler/yeni',
  quoteDetail: '/satis/teklifler/:quoteId',
} as const
