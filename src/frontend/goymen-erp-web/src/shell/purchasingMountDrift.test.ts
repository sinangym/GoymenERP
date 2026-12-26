import { describe, expect, it } from 'vitest'
import { matchPath, matchRoutes } from 'react-router'
import { CAPABILITY, CAPABILITY_NAV_LABEL, CAPABILITY_ROUTE } from './capabilities'
import { shellRoutes } from './router'
import {
  PURCHASING_CAPABILITY,
  PURCHASING_NAV_LABEL,
  PURCHASING_ROUTE,
  purchaseOrderDetailPath,
  purchaseRequestDetailPath,
} from '../purchasing/capabilities'
import { WORK_INBOX_KINDS } from '../work/workInboxKinds'
import { workRoutes } from '../work/workRoutes'
import { WORK_ROUTE } from '../work/workText'
import { NAV_CAPABILITIES } from './navigation'
import { purchasingRoutes } from '../purchasing/purchasingRoutes'

describe('shell ↔ Purchasing lane route catalogue', () => {
  it.each([
    [CAPABILITY.purchasingRequestWorkDecision, 'purchasing.request.v1'],
    [CAPABILITY.purchasingOrderWorkDecision, 'purchasing.order.v1'],
    [CAPABILITY.purchasingOrderLineStockWorkDecision, 'purchasing.order-line-stock.v1'],
    [CAPABILITY.purchasingOrderLineDepartmentWorkDecision, 'purchasing.order-line-department.v1'],
    [CAPABILITY.purchasingOrderLineGeneralManagerWorkDecision, 'purchasing.order-line-general-manager.v1'],
    [CAPABILITY.purchasingOrderLineSecondManagerWorkDecision, 'purchasing.order-line-second-manager.v1'],
    [CAPABILITY.purchasingSupplierReturnWorkDecision, 'purchasing.supplier-return-cost-exception.v1'],
    [CAPABILITY.purchasingGoodsReceiptBatchWorkDecision, 'purchasing.goods-receipt-batch.v1'],
    [CAPABILITY.purchasingInvoiceVarianceWorkDecision, 'purchasing.incoming-invoice-variance.v1'],
    [CAPABILITY.purchasingServiceOrderWorkDecision, 'purchasing.service-order.v1'],
  ] as const)('mounts %s once ahead of legacy generic detail without a menu entry', (capability, kind) => {
    const path = `/onaylarim/${kind}/:approvalId`
    expect(CAPABILITY_ROUTE[capability]).toBe(path)
    expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
    expect(NAV_CAPABILITIES).not.toContain(capability)
    expect(WORK_INBOX_KINDS.find(row => row.kind === kind)?.capability).toBe(capability)
    const routes = workRoutes.filter(route => route.path === path.slice(1))
    expect(routes).toHaveLength(1)
    const url = path.replace(':approvalId', 'cccccccc-0000-4000-8000-0000000000f1')
    expect(matchPath(WORK_ROUTE.approvalDetail, url)).not.toBeNull()
    expect(matchRoutes(shellRoutes, url)?.at(-1)?.route).toBe(routes[0])
    expect(matchRoutes(shellRoutes, WORK_ROUTE.queue)?.at(-1)?.route.path).toBe(WORK_ROUTE.queue.slice(1))
    expect(matchPath(path, WORK_ROUTE.queue)).toBeNull()
  })

  it('mounts order and invoice routes while keeping mutation controls out of the route catalogue', () => {
    expect(CAPABILITY.purchasingRequestsList).toBe(PURCHASING_CAPABILITY.requestList)
    expect(CAPABILITY.purchasingRequestsCreate).toBe(PURCHASING_CAPABILITY.requestCreate)
    expect(CAPABILITY.purchasingRequestsDetail).toBe(PURCHASING_CAPABILITY.requestDetail)
    expect(CAPABILITY.purchasingOrdersList).toBe(PURCHASING_CAPABILITY.orderList)
    expect(CAPABILITY.purchasingOrdersCreate).toBe(PURCHASING_CAPABILITY.orderCreate)
    expect(CAPABILITY.purchasingOrdersDetail).toBe(PURCHASING_CAPABILITY.orderDetail)

    expect(CAPABILITY.purchasingUnorderedAcceptanceRecord).toBe(PURCHASING_CAPABILITY.unorderedAcceptanceRecord)

    const shellIds = (Object.values(CAPABILITY) as string[]).filter((id) => id.startsWith('purchasing.'))
    expect([...shellIds].sort()).toEqual([
      CAPABILITY.purchasingRequestWorkDecision,
      CAPABILITY.purchasingOrderWorkDecision,
      CAPABILITY.purchasingOrderLineStockWorkDecision,
      CAPABILITY.purchasingOrderLineDepartmentWorkDecision,
      CAPABILITY.purchasingOrderLineGeneralManagerWorkDecision,
      CAPABILITY.purchasingOrderLineSecondManagerWorkDecision,
      CAPABILITY.purchasingSupplierReturnWorkDecision,
      CAPABILITY.purchasingGoodsReceiptBatchWorkDecision,
      CAPABILITY.purchasingInvoiceVarianceWorkDecision,
      CAPABILITY.purchasingServiceOrderWorkDecision,
      PURCHASING_CAPABILITY.unorderedAcceptanceRecord,
      PURCHASING_CAPABILITY.requestCreate,
      PURCHASING_CAPABILITY.requestDetail,
      PURCHASING_CAPABILITY.requestList,
      PURCHASING_CAPABILITY.orderCreate,
      PURCHASING_CAPABILITY.orderDetail,
      PURCHASING_CAPABILITY.orderList,
      PURCHASING_CAPABILITY.invoiceList,
      PURCHASING_CAPABILITY.additionalCostRead,
      PURCHASING_CAPABILITY.invoiceDetail,
      PURCHASING_CAPABILITY.serviceOrderList,
      PURCHASING_CAPABILITY.serviceOrderCreate,
      PURCHASING_CAPABILITY.serviceOrderDetail,
    ].sort())
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.requestSubmit)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.requestApprove)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.requestWithdraw)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.orderApprove)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.orderCancel)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.orderLineScheduleWrite)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.invoiceMatch)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.invoiceImport)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.additionalCostRecord)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.invoiceApproveVariance)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.invoiceFinalize)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.serviceOrderApprove)
    expect(shellIds).not.toContain(PURCHASING_CAPABILITY.serviceOrderAccept)
  })

  it('mounts the actual invoice list and detail under their owner capability routes', () => {
    for (const [shellId, ownerId] of [
      [CAPABILITY.purchasingInvoicesList, PURCHASING_CAPABILITY.invoiceList],
      [CAPABILITY.purchasingAdditionalCostsRead, PURCHASING_CAPABILITY.additionalCostRead],
      [CAPABILITY.purchasingInvoicesDetail, PURCHASING_CAPABILITY.invoiceDetail],
      [CAPABILITY.purchasingServiceOrdersList, PURCHASING_CAPABILITY.serviceOrderList],
      [CAPABILITY.purchasingServiceOrdersCreate, PURCHASING_CAPABILITY.serviceOrderCreate],
      [CAPABILITY.purchasingServiceOrdersDetail, PURCHASING_CAPABILITY.serviceOrderDetail],
    ] as const) {
      expect(shellId).toBe(ownerId)
      expect(CAPABILITY_ROUTE[shellId]).toBe(PURCHASING_ROUTE[ownerId])
      const actualPath = CAPABILITY_ROUTE[shellId].replace(':sourceKind', 'goods')
        .replace(/:(invoiceId|serviceOrderId|orderId)/g, '7b1c0f2e-0000-4a00-8000-000000000009')
      expect(matchRoutes(shellRoutes, actualPath)?.at(-1)?.route.path).toBe(CAPABILITY_ROUTE[shellId].slice(1))
    }
  })

  it('agrees with the lane on every route and never reads a static create segment as a record id', () => {
    expect(CAPABILITY_ROUTE[CAPABILITY.purchasingRequestsList]).toBe(
      PURCHASING_ROUTE[PURCHASING_CAPABILITY.requestList],
    )
    expect(CAPABILITY_ROUTE[CAPABILITY.purchasingRequestsCreate]).toBe(
      PURCHASING_ROUTE[PURCHASING_CAPABILITY.requestCreate],
    )
    expect(CAPABILITY_ROUTE[CAPABILITY.purchasingRequestsDetail]).toBe(
      PURCHASING_ROUTE[PURCHASING_CAPABILITY.requestDetail],
    )
    expect(CAPABILITY_ROUTE[CAPABILITY.purchasingOrdersList]).toBe(
      PURCHASING_ROUTE[PURCHASING_CAPABILITY.orderList],
    )
    expect(CAPABILITY_ROUTE[CAPABILITY.purchasingOrdersCreate]).toBe(
      PURCHASING_ROUTE[PURCHASING_CAPABILITY.orderCreate],
    )
    expect(CAPABILITY_ROUTE[CAPABILITY.purchasingOrdersDetail]).toBe(
      PURCHASING_ROUTE[PURCHASING_CAPABILITY.orderDetail],
    )

    const requestId = '7b1c0f2e-0000-4a00-8000-000000000001'
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.purchasingRequestsDetail], purchaseRequestDetailPath(requestId))?.params.requestId)
      .toBe(requestId)
    const requestCreateBranch = matchRoutes(shellRoutes, PURCHASING_ROUTE[PURCHASING_CAPABILITY.requestCreate])
    expect(requestCreateBranch?.at(-1)?.route.path).toBe(
      CAPABILITY_ROUTE[CAPABILITY.purchasingRequestsCreate].slice(1),
    )
    expect(requestCreateBranch?.at(-1)?.route.path).not.toBe(
      CAPABILITY_ROUTE[CAPABILITY.purchasingRequestsDetail].slice(1),
    )

    const orderId = '7b1c0f2e-0000-4a00-8000-000000000003'
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.purchasingOrdersDetail], purchaseOrderDetailPath(orderId))?.params.orderId)
      .toBe(orderId)
    const createBranch = matchRoutes(shellRoutes, PURCHASING_ROUTE[PURCHASING_CAPABILITY.orderCreate])
    expect(createBranch?.at(-1)?.route.path).toBe(
      CAPABILITY_ROUTE[CAPABILITY.purchasingOrdersCreate].slice(1),
    )
    expect(createBranch?.at(-1)?.route.path).not.toBe(
      CAPABILITY_ROUTE[CAPABILITY.purchasingOrdersDetail].slice(1),
    )

    const shellChildren = shellRoutes[0]?.children ?? []
    const ownerRequestCreate = purchasingRoutes.find((route) =>
      route.path === PURCHASING_ROUTE[PURCHASING_CAPABILITY.requestCreate].slice(1))
    expect(ownerRequestCreate).toBeDefined()
    expect(shellChildren.filter((route) => route.path === ownerRequestCreate?.path)).toEqual([ownerRequestCreate])
    const ownerCreate = purchasingRoutes.find((route) =>
      route.path === PURCHASING_ROUTE[PURCHASING_CAPABILITY.orderCreate].slice(1))
    expect(ownerCreate).toBeDefined()
    expect(shellChildren.filter((route) => route.path === ownerCreate?.path)).toEqual([ownerCreate])
  })

  it('mounts the standalone unordered acceptance once with its exact native owner capability and menu entry', () => {
    const capability = CAPABILITY.purchasingUnorderedAcceptanceRecord
    const path = '/satinalma/siparissiz-kabul'
    expect(CAPABILITY_ROUTE[capability]).toBe(PURCHASING_ROUTE[PURCHASING_CAPABILITY.unorderedAcceptanceRecord])
    expect(CAPABILITY_NAV_LABEL[capability]).toBe(PURCHASING_NAV_LABEL[PURCHASING_CAPABILITY.unorderedAcceptanceRecord])
    expect(NAV_CAPABILITIES).toContain(capability)
    const ownerRoutes = purchasingRoutes.filter(route => route.path === path.slice(1))
    expect(ownerRoutes).toHaveLength(1)
    expect(ownerRoutes[0]?.element).toMatchObject({ props: { capability } })
    const children = shellRoutes[0]?.children ?? []
    expect(children.filter(route => route.path === path.slice(1))).toEqual(ownerRoutes)
    expect(matchRoutes(shellRoutes, path)?.at(-1)?.route).toBe(ownerRoutes[0])
  })

  it('gives only the two lists their lane navigation labels', () => {
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.purchasingRequestsList]).toBe(
      PURCHASING_NAV_LABEL[PURCHASING_CAPABILITY.requestList],
    )
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.purchasingRequestsCreate]).toBe('')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.purchasingRequestsDetail]).toBe('')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.purchasingOrdersList]).toBe(
      PURCHASING_NAV_LABEL[PURCHASING_CAPABILITY.orderList],
    )
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.purchasingOrdersCreate]).toBe('')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.purchasingOrdersDetail]).toBe('')
  })
})
