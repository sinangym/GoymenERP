/**
 * The shell mounts exactly the Sales capability ids and routes that lane declares.
 *
 * Two files, two single writers: `src/sales/capabilities.ts` belongs to the Sales lane (SİPARİŞ),
 * `src/shell/capabilities.ts` to the shared-integration owner. A rename on one side alone would make
 * the shell quietly stop mounting a screen the server has granted.
 *
 * WHAT THIS IS NOT: backend parity or availability. Whether a Sales screen opens is the server's
 * published snapshot (S03-c); an unpublished id keeps `CapabilityRoute` on the neutral not-found block.
 */

import { describe, expect, it } from 'vitest'
import { matchPath, matchRoutes } from 'react-router'
import { CAPABILITY, CAPABILITY_ROUTE, CAPABILITY_NAV_LABEL } from './capabilities'
import { SALES_WORK_DECISION_CAPABILITY, SALES_WORK_DECISION_ROUTE, SALES_CAPABILITY, SALES_POOL_CAPABILITY_ID, SALES_POOL_ROUTE, SALES_ROUTE, salesDetailPath,
  SALES_CONTRACT_CREATE_CAPABILITY, SALES_CONTRACT_DISCOUNT_APPROVE_CAPABILITY, SALES_CONTRACT_INCREASE_APPROVE_CAPABILITY,
  SALES_SHIPMENT_REQUESTS_CAPABILITY } from '../sales/capabilities'
import { shellRoutes } from './router'
import { workRoutes } from '../work/workRoutes'
import { WORK_ROUTE } from '../work/workText'
import { WORK_MANAGEMENT_ROUTE } from '../work/WorkManagementPage'
import { NAV_CAPABILITIES, NAV_GROUPS } from './navigation'

describe('shell ↔ Sales lane capability ids', () => {
  it('mounts the standalone official cancellation route without the invoice list or price capability', () => {
    expect(CAPABILITY.salesOfficialInvoiceCancellation).toBe(SALES_CAPABILITY.officialCancellation)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesOfficialInvoiceCancellation]).toBe(SALES_ROUTE.officialCancellation)
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesOfficialInvoiceCancellation]).toBe('Resmî fatura iptal kaydı')
    expect(NAV_CAPABILITIES).toContain(CAPABILITY.salesOfficialInvoiceCancellation)
    expect(NAV_GROUPS.find((group) => group.id === 'sales')?.entries).toContain(CAPABILITY.salesOfficialInvoiceCancellation)
  })

  it.each(['customerReturn', 'contractDiscount', 'riskException', 'overDeliveryRequest', 'discount', 'quoteConversion', 'request', 'order', 'invoice', 'subcontractInvoice'] as const)('mounts the Sales %s purpose route exactly once ahead of the legacy generic detail', key => {
    const capability = SALES_WORK_DECISION_CAPABILITY[key]
    const path = SALES_WORK_DECISION_ROUTE[key]
    expect(Object.values(CAPABILITY)).toContain(capability)
    expect(CAPABILITY_ROUTE[capability]).toBe(path)
    expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
    expect(NAV_CAPABILITIES).not.toContain(capability)
    const mounted = workRoutes.filter(route => route.path === path.slice(1))
    expect(mounted).toHaveLength(1)
    const url = path.replace(':approvalId', 'cccccccc-0000-4000-8000-0000000000f1')
    // Both patterns match; static Sales kind must beat legacy :kind and the catch-all.
    expect(matchPath(WORK_ROUTE.approvalDetail, url)).not.toBeNull()
    expect(matchRoutes(shellRoutes, url)?.at(-1)?.route).toBe(mounted[0])
    for (const staticPath of [WORK_ROUTE.queue, WORK_MANAGEMENT_ROUTE]) {
      expect(matchPath(path, staticPath)).toBeNull()
      expect(matchRoutes(shellRoutes, staticPath)?.at(-1)?.route.path).toBe(staticPath.slice(1))
    }
  })

  it('declares the same three ids the lane does', () => {
    expect(CAPABILITY.salesDraftsList).toBe(SALES_CAPABILITY.draftsList)
    expect(CAPABILITY.salesDraftsDetail).toBe(SALES_CAPABILITY.draftsDetail)
    expect(CAPABILITY.salesDraftsCreate).toBe(SALES_CAPABILITY.draftsCreate)
  })

  it('mounts every routed Sales id the lane declares, and nothing else under sales.; the approve control is no route', () => {
    const shellSalesIds = (Object.values(CAPABILITY) as string[]).filter((id) => id.startsWith('sales.'))
    // SALES-A1: `sales.orders.approve` is a control of the S-04 detail (the provider's ParentCapabilityId),
    // checked inside the detail with hasCapability, so it belongs in no route registry (the Finance pattern).
    // UI-20: the two S-01 pool LISTS are named in the sidebar too (their routes stay the lane's pool gates).
    const laneRoutedIds = [
      ...(Object.values(SALES_CAPABILITY) as string[]).filter((id) => id !== SALES_CAPABILITY.ordersApprove),
      ...Object.values(SALES_WORK_DECISION_CAPABILITY),
      SALES_POOL_CAPABILITY_ID.requestsList,
      SALES_POOL_CAPABILITY_ID.quotesList,
    ]
    expect([...shellSalesIds].sort()).toEqual([...laneRoutedIds].sort())
    expect(Object.keys(CAPABILITY_ROUTE)).not.toContain(SALES_CAPABILITY.ordersApprove)
    expect(Object.keys(CAPABILITY_NAV_LABEL)).not.toContain(SALES_CAPABILITY.ordersApprove)
  })

  it('agrees with the lane on every route, value by value', () => {
    // UI-60 / UI-61 (Sales shell 1.9): the two static lists of the dispatch/invoice flow.
    expect(CAPABILITY.salesDispatchesList).toBe(SALES_CAPABILITY.dispatchesList)
    expect(CAPABILITY.salesInvoiceCandidatesList).toBe(SALES_CAPABILITY.invoiceCandidatesList)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesDispatchesList]).toBe(SALES_ROUTE.dispatches)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesInvoiceCandidatesList]).toBe(SALES_ROUTE.invoiceCandidates)
    // UI-80 (Sales shell 1.11): the reports screen.
    expect(CAPABILITY.salesReportsView).toBe(SALES_CAPABILITY.reportsView)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesReportsView]).toBe(SALES_ROUTE.reports)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList]).toBe(SALES_ROUTE.list)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate]).toBe(SALES_ROUTE.create)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesDraftsDetail]).toBe(SALES_ROUTE.detail)
  })

  it('matches the lane’s own link helper, and the static create route is never a draft id', () => {
    const draftId = '7b1c0f2e-0000-4a00-8000-000000000003'
    const match = matchPath(CAPABILITY_ROUTE[CAPABILITY.salesDraftsDetail], salesDetailPath(draftId))
    expect(match?.params.draftId).toBe(draftId)
    // The list pattern swallows neither the create route nor a draft.
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList], SALES_ROUTE.create)).toBeNull()
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList], salesDetailPath(draftId))).toBeNull()
  })

  it('keeps one Sales work-list nav entry while create stays mounted behind the list action', () => {
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsList]).toBe('Satış siparişleri')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsCreate]).toBe('')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsDetail]).toBe('')
    expect(NAV_CAPABILITIES).toContain(CAPABILITY.salesDraftsList)
    expect(NAV_CAPABILITIES).not.toContain(CAPABILITY.salesDraftsCreate)
  })

  it('names S-07 and S-08 under the Sales menu, each drawn only where its own capability is granted', () => {
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesDispatchesList]).toBe('Sevkiyat / irsaliyeler')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesInvoiceCandidatesList]).toBe('Faturaya hazır')
    expect(NAV_CAPABILITIES).toContain(CAPABILITY.salesDispatchesList)
    expect(NAV_CAPABILITIES).toContain(CAPABILITY.salesInvoiceCandidatesList)
    // Neither static route is ever read as a draft id.
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.salesDraftsDetail], SALES_ROUTE.dispatches)).toBeNull()
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.salesDraftsDetail], SALES_ROUTE.invoiceCandidates)).toBeNull()
  })

  it('names UI-63 S-09 under the Sales menu on the lane id and route, never read as a draft id', () => {
    expect(CAPABILITY.salesInvoicesList).toBe(SALES_CAPABILITY.invoicesList)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesInvoicesList]).toBe(SALES_ROUTE.invoices)
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesInvoicesList]).toBe('Satış faturaları')
    expect(NAV_CAPABILITIES).toContain(CAPABILITY.salesInvoicesList)
    expect(NAV_GROUPS.find((group) => group.id === 'sales')?.entries).toContain(CAPABILITY.salesInvoicesList)
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.salesDraftsDetail], SALES_ROUTE.invoices)).toBeNull()
  })

  it('mounts UI-70b S-10 customer returns on the lane ids and routes; none is in the menu (SAT-D8)', () => {
    expect(CAPABILITY.salesCustomerReturnsList).toBe(SALES_CAPABILITY.customerReturnsList)
    expect(CAPABILITY.salesCustomerReturnsCreate).toBe(SALES_CAPABILITY.customerReturnsCreate)
    expect(CAPABILITY.salesCustomerReturnsDetail).toBe(SALES_CAPABILITY.customerReturnsDetail)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesCustomerReturnsList]).toBe(SALES_ROUTE.customerReturns)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesCustomerReturnsCreate]).toBe(SALES_ROUTE.customerReturnCreate)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesCustomerReturnsDetail]).toBe(SALES_ROUTE.customerReturnDetail)
    // SAT-D8 (Sinan 8 Dec 2026): no separate menu entry; the list opens from the invoice list and the order.
    expect(NAV_CAPABILITIES).not.toContain(CAPABILITY.salesCustomerReturnsList)
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesCustomerReturnsList]).toBe('')
    expect(NAV_CAPABILITIES).not.toContain(CAPABILITY.salesCustomerReturnsCreate)
    expect(NAV_CAPABILITIES).not.toContain(CAPABILITY.salesCustomerReturnsDetail)
    // No return route is read as a draft id (the router table puts the static `yeni` before `:returnId`).
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.salesDraftsDetail], SALES_ROUTE.customerReturns)).toBeNull()
  })

  it('mounts AG-079 S-11 Satış bağlantıları on the lane id and route, in the Sales menu, behind its own capability gate', () => {
    expect(CAPABILITY.salesContractsList).toBe(SALES_CAPABILITY.contractsList)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesContractsList]).toBe(SALES_ROUTE.contracts)
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesContractsList]).toBe('Satış bağlantıları')
    expect(NAV_CAPABILITIES).toContain(CAPABILITY.salesContractsList)
    expect(NAV_GROUPS.find((group) => group.id === 'sales')?.entries).toContain(CAPABILITY.salesContractsList)
    // The route element is the shared entry gate on the list id: without the published id the neutral not-found block renders.
    const leaf = matchRoutes(shellRoutes, SALES_ROUTE.contracts)?.at(-1)?.route
    expect(leaf?.path).toBe(SALES_ROUTE.contracts.slice(1))
    expect((leaf?.element as { props?: { capability?: unknown } } | undefined)?.props?.capability).toBe(SALES_CAPABILITY.contractsList)
    // Its controls (create, discount decision, increase decision) and the S-04 shipment request control are no routes.
    for (const control of [SALES_CONTRACT_CREATE_CAPABILITY, SALES_CONTRACT_DISCOUNT_APPROVE_CAPABILITY,
      SALES_CONTRACT_INCREASE_APPROVE_CAPABILITY, SALES_SHIPMENT_REQUESTS_CAPABILITY]) {
      expect(Object.values(CAPABILITY)).not.toContain(control)
      expect(Object.keys(CAPABILITY_ROUTE)).not.toContain(control)
    }
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.salesDraftsDetail], SALES_ROUTE.contracts)).toBeNull()
  })

  it('names UI-80 under the Sales menu, drawn only where its own capability is granted', () => {
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesReportsView]).toBe('Satış raporları')
    expect(NAV_CAPABILITIES).toContain(CAPABILITY.salesReportsView)
    expect(NAV_GROUPS.find((group) => group.id === 'sales')?.entries).toContain(CAPABILITY.salesReportsView)
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.salesDraftsDetail], SALES_ROUTE.reports)).toBeNull()
  })

  it('names the S-01 request and quote pools under the Sales menu, on the lane’s own ids and routes', () => {
    expect(CAPABILITY.salesRequestsList).toBe(SALES_POOL_CAPABILITY_ID.requestsList)
    expect(CAPABILITY.salesQuotesList).toBe(SALES_POOL_CAPABILITY_ID.quotesList)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesRequestsList]).toBe(SALES_POOL_ROUTE.requests)
    expect(CAPABILITY_ROUTE[CAPABILITY.salesQuotesList]).toBe(SALES_POOL_ROUTE.quotes)
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesRequestsList]).toBe('Satış talepleri')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesQuotesList]).toBe('Satış teklifleri')
    const sales = NAV_GROUPS.find((group) => group.id === 'sales')?.entries ?? []
    expect(sales).toContain(CAPABILITY.salesRequestsList)
    expect(sales).toContain(CAPABILITY.salesQuotesList)
    // Neither the create nor the detail of a pool gets a sidebar entry: they are reached from the list.
    expect(NAV_CAPABILITIES).not.toContain(SALES_POOL_CAPABILITY_ID.requestsCreate)
    expect(NAV_CAPABILITIES).not.toContain(SALES_POOL_CAPABILITY_ID.quotesCreate)
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.salesDraftsDetail], SALES_POOL_ROUTE.requests)).toBeNull()
  })
})

it('retains the native request detail path beside the new purpose without granting browse through the purpose',()=>{
 expect(SALES_WORK_DECISION_ROUTE.request).toBe('/onaylarim/sales.request.v1/:approvalId')
 expect(SALES_POOL_ROUTE.requestDetail).toBe('/satis/talepler/:requestId')
 expect(SALES_WORK_DECISION_CAPABILITY.request).not.toBe(SALES_POOL_CAPABILITY_ID.requestsDetail)
 expect(matchRoutes(shellRoutes,'/satis/talepler/cccccccc-0000-4000-8000-0000000000f1')?.at(-1)?.route.path).toBe('satis/talepler/:requestId')
})

it('retains the native quote detail path and separates its browse capability from conversion decisions',()=>{
 expect(SALES_WORK_DECISION_ROUTE.quoteConversion).toBe('/onaylarim/sales.quote-conversion-request.v1/:approvalId')
 expect(SALES_POOL_ROUTE.quoteDetail).toBe('/satis/teklifler/:quoteId')
 expect(SALES_WORK_DECISION_CAPABILITY.quoteConversion).not.toBe(SALES_POOL_CAPABILITY_ID.quotesDetail)
 expect(matchRoutes(shellRoutes,'/satis/teklifler/cccccccc-0000-4000-8000-0000000000f1')?.at(-1)?.route.path).toBe('satis/teklifler/:quoteId')
})


it('mounts one standalone Floor purpose beside its unchanged native detail route without navigation grants',()=>{
 expect(SALES_WORK_DECISION_CAPABILITY.priceFloor).toBe('sales.price-floor-exception.work-decision')
 expect(SALES_WORK_DECISION_ROUTE.priceFloor).toBe('/onaylarim/sales.price-floor-exception.v1/:approvalId')
 expect(CAPABILITY_ROUTE[CAPABILITY.salesPriceFloorWorkDecision]).toBe(SALES_WORK_DECISION_ROUTE.priceFloor)
 expect(NAV_CAPABILITIES).not.toContain(CAPABILITY.salesPriceFloorWorkDecision)
 expect(matchRoutes(shellRoutes,'/onaylarim/sales.price-floor-exception.v1/cccccccc-0000-4000-8000-0000000000f1')?.at(-1)?.route.path).toBe('onaylarim/sales.price-floor-exception.v1/:approvalId')
 expect(matchRoutes(shellRoutes,'/satis/siparisler/cccccccc-0000-4000-8000-0000000000f1')?.at(-1)?.route.path).toBe('satis/siparisler/:draftId')
})


it('retains the native order detail route beside the standalone Discount purpose without a browse grant',()=>{
 expect(SALES_WORK_DECISION_CAPABILITY.discount).toBe('sales.discount-exception.work-decision')
 expect(SALES_WORK_DECISION_ROUTE.discount).toBe('/onaylarim/sales.discount-exception.v1/:approvalId')
 expect(CAPABILITY_ROUTE[CAPABILITY.salesDiscountWorkDecision]).toBe(SALES_WORK_DECISION_ROUTE.discount)
 expect(NAV_CAPABILITIES).not.toContain(CAPABILITY.salesDiscountWorkDecision)
 expect(matchRoutes(shellRoutes,'/onaylarim/sales.discount-exception.v1/cccccccc-0000-4000-8000-0000000000f1')?.at(-1)?.route.path).toBe('onaylarim/sales.discount-exception.v1/:approvalId')
 expect(matchRoutes(shellRoutes,'/satis/siparisler/cccccccc-0000-4000-8000-0000000000f1')?.at(-1)?.route.path).toBe('satis/siparisler/:draftId')
})

it('publishes the numbered over-delivery request purpose without granting native order browsing or changing its legacy route',()=>{
 expect(SALES_WORK_DECISION_CAPABILITY.overDeliveryRequest).toBe('sales.over-delivery-request.work-decision')
 expect(SALES_WORK_DECISION_ROUTE.overDeliveryRequest).toBe('/onaylarim/sales.over-delivery-request.v1/:approvalId')
 expect(CAPABILITY_ROUTE[CAPABILITY.salesOverDeliveryRequestWorkDecision]).toBe(SALES_WORK_DECISION_ROUTE.overDeliveryRequest)
 expect(NAV_CAPABILITIES).not.toContain(CAPABILITY.salesOverDeliveryRequestWorkDecision)
 expect(matchRoutes(shellRoutes,'/onaylarim/sales.over-delivery-request.v1/cccccccc-0000-4000-8000-0000000000f1')?.at(-1)?.route.path).toBe('onaylarim/sales.over-delivery-request.v1/:approvalId')
 expect(matchRoutes(shellRoutes,'/satis/siparisler/cccccccc-0000-4000-8000-0000000000f1')?.at(-1)?.route.path).toBe('satis/siparisler/:draftId')
})

it('keeps the native risk control/order route separate from the standalone price-free Risk purpose',()=>{
 expect(SALES_WORK_DECISION_CAPABILITY.riskException).toBe('sales.risk-exception.work-decision');expect(SALES_WORK_DECISION_ROUTE.riskException).toBe('/onaylarim/sales.risk-exception.v1/:approvalId')
 expect(matchRoutes(shellRoutes,'/satis/siparisler/cccccccc-0000-4000-8000-0000000000f1')?.at(-1)?.route.path).toBe('satis/siparisler/:draftId')
 expect(NAV_CAPABILITIES).not.toContain(SALES_WORK_DECISION_CAPABILITY.riskException)
})


it('publishes exactly one quantity-only remainder purpose beside the unchanged native order route',()=>{
 expect(SALES_WORK_DECISION_CAPABILITY.remainderChange).toBe('sales.remainder-change.work-decision')
 expect(SALES_WORK_DECISION_ROUTE.remainderChange).toBe('/onaylarim/sales.remainder-change.v1/:approvalId')
 expect(CAPABILITY_ROUTE[CAPABILITY.salesRemainderChangeWorkDecision]).toBe(SALES_WORK_DECISION_ROUTE.remainderChange)
 expect(CAPABILITY_NAV_LABEL[CAPABILITY.salesRemainderChangeWorkDecision]).toBe('')
 expect(NAV_CAPABILITIES).not.toContain(CAPABILITY.salesRemainderChangeWorkDecision)
 expect(matchRoutes(shellRoutes,'/onaylarim/sales.remainder-change.v1/cccccccc-0000-4000-8000-0000000000f1')?.at(-1)?.route.path).toBe('onaylarim/sales.remainder-change.v1/:approvalId')
 expect(matchRoutes(shellRoutes,'/satis/siparisler/cccccccc-0000-4000-8000-0000000000f1')?.at(-1)?.route.path).toBe('satis/siparisler/:draftId')
})
