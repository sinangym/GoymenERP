import { CAPABILITY, CAPABILITY_ROUTE } from '../shell/capabilities'
import type { AiOpenRecordContext, AiToolCapability } from './aiContract'

export interface AiOpenRecordScreen {
  readonly context: AiOpenRecordContext
  readonly detailCapability: string
  readonly toolId: string
  readonly toolVersion: string
}

// Only explicit owner READ families are supported. A route is a reference, never authorization or owner data.
export function openRecordScreen(pathname: string): AiOpenRecordScreen | null {
  const financeReceipt = /^\/finans\/tahsilatlar\/([0-9a-f-]+)$/i.exec(pathname)
  const journal = /^\/muhasebe\/fisler\/([0-9a-f-]+)$/i.exec(pathname)
  const party = /^\/cari\/([0-9a-f-]+)$/i.exec(pathname)
  const instruction = /^\/lojistik\/yukleme-talimatlari\/([0-9a-f-]+)$/i.exec(pathname)
  const draft = /^\/satis\/siparisler\/([0-9a-f-]+)$/i.exec(pathname)
  const purchaseRequest = /^\/satinalma\/talepler\/([0-9a-f-]+)$/i.exec(pathname)
  const serviceOrder = /^\/satinalma\/hizmet-siparisleri\/([0-9a-f-]+)$/i.exec(pathname)
  const customerReturn = /^\/satis\/iadeler\/([0-9a-f-]+)$/i.exec(pathname)
  const purchaseInvoice = /^\/satinalma\/faturalar\/([0-9a-f-]+)$/i.exec(pathname)
  const purchaseOrder = /^\/satinalma\/siparisler\/([0-9a-f-]+)$/i.exec(pathname)
  const inventoryLabel = /^\/stok\/etiket\/([0-9a-f-]+)$/i.exec(pathname)
  const productionPlan = /^\/uretim\/plan\/([0-9a-f-]+)$/i.exec(pathname)
  const productionOrder = /^\/uretim\/emir\/([0-9a-f-]+)$/i.exec(pathname)
  const match = financeReceipt ?? journal ?? party ?? instruction ?? draft ?? purchaseRequest ?? serviceOrder ?? customerReturn ?? purchaseInvoice ?? purchaseOrder ?? inventoryLabel ?? productionPlan ?? productionOrder
  const id = match?.[1]
  if (match?.[0] !== pathname || !id || id.length !== 36 || !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id)
    || id === '00000000-0000-0000-0000-000000000000') return null
  return financeReceipt ? {
    context: { targetKind: 'finance.receipt.summary', targetId: id },
    detailCapability: 'finance.receipts.detail', toolId: 'finance.receipt-summary.v1', toolVersion: '1',
  } : journal ? {
    context: { targetKind: 'accounting.journal.summary', targetId: id },
    detailCapability: 'accounting.journals.detail', toolId: 'accounting.journal-summary.v1', toolVersion: '1',
  } : party ? {
    context: { targetKind: 'counterparty.party.summary', targetId: id },
    detailCapability: 'cari.parties.detail', toolId: 'counterparty.party-summary.v1', toolVersion: '1',
  } : instruction ? {
    context: { targetKind: 'logistics.loading-instruction.shipment-status', targetId: id },
    detailCapability: 'logistics.instructions.detail', toolId: 'logistics.instruction-shipment-status.v1', toolVersion: '1',
  } : draft ? {
    context: { targetKind: 'sales.order.draft-summary', targetId: id },
    detailCapability: 'sales.drafts.detail', toolId: 'sales.draft-summary.v1', toolVersion: '1',
  } : purchaseRequest ? {
    context: { targetKind: 'purchasing.request.summary', targetId: id },
    detailCapability: 'purchasing.requests.detail', toolId: 'purchasing.request-summary.v1', toolVersion: '1',
  } : serviceOrder ? {
    context: { targetKind: 'purchasing.service-order.summary', targetId: id },
    detailCapability: 'purchasing.service-orders.detail', toolId: 'purchasing.service-order-summary.v1', toolVersion: '1',
  } : customerReturn ? {
    context: { targetKind: 'sales.customer-return.summary', targetId: id },
    detailCapability: 'sales.customer-returns.detail', toolId: 'sales.customer-return-summary.v1', toolVersion: '1',
  } : purchaseInvoice ? {
    context: { targetKind: 'purchasing.invoice.status', targetId: id },
    detailCapability: 'purchasing.invoices.detail', toolId: 'purchasing.invoice-status.v1', toolVersion: '1',
  } : purchaseOrder ? {
    context: { targetKind: 'purchasing.order.summary', targetId: id },
    detailCapability: 'purchasing.orders.detail', toolId: 'purchasing.order-summary.v1', toolVersion: '1',
  } : productionPlan ? {
    context: { targetKind: 'manufacturing.plan.summary', targetId: id },
    detailCapability: 'manufacturing.plans.detail', toolId: 'manufacturing.plan-summary.v1', toolVersion: '1',
  } : productionOrder ? {
    context: { targetKind: 'manufacturing.order.summary', targetId: id },
    detailCapability: 'manufacturing.orders.detail', toolId: 'manufacturing.order-summary.v1', toolVersion: '1',
  } : {
    context: { targetKind: 'inventory.label.summary', targetId: id },
    detailCapability: 'inventory.stock-positions.list', toolId: 'inventory.label-summary.v1', toolVersion: '1',
  }
}

export function hasOpenRecordTool(screen: AiOpenRecordScreen, tools: readonly AiToolCapability[]): boolean {
  return tools.some(tool => tool.toolId === screen.toolId && tool.version === screen.toolVersion)
}

/** Route metadata only: no tool, target kind, data, grant or owner-read proof is inferred. */
export interface AiUnsupportedOpenRecordScreen {
  readonly recordId: string
  readonly detailCapability: string
}

// Explicit native detail declarations whose exact owner-summary source is not implemented.
// Lists and workspaces with an internal selection are deliberately absent: a URL is not a guessed selection.
const unsupportedDetailCapabilities = [
  CAPABILITY.productItemsDetail,
  CAPABILITY.organizationLocationsDetail,
  CAPABILITY.organizationWorkCentersDetail,
  CAPABILITY.financeOpenItemsDetail,
  CAPABILITY.financeManualBankPaymentsDetail,
  CAPABILITY.accountingNormalDraftDetail,
  CAPABILITY.identityRolesDetail,
  CAPABILITY.logisticsSubcontractDetail,
] as const

/** The caller may show an explicit unsupported-record state and prevent an implicit broad ERP query.
 * General questions remain a separate user intent; this function never manufactures an AiOpenRecordContext. */
export function unsupportedOpenRecordScreen(pathname: string): AiUnsupportedOpenRecordScreen | null {
  if (openRecordScreen(pathname) !== null) return null
  for (const detailCapability of unsupportedDetailCapabilities) {
    const route = CAPABILITY_ROUTE[detailCapability]
    const lastSlash = route.lastIndexOf('/')
    // Only the real single exact-ID detail declaration is recognized; no generic /prefix/:anything matcher.
    if (!/^:[A-Za-z][A-Za-z0-9]*Id$/.test(route.slice(lastSlash + 1))) continue
    const prefix = route.slice(0, lastSlash + 1)
    if (prefix.includes(':') || pathname.slice(0, prefix.length).toLowerCase() !== prefix.toLowerCase()) continue
    const recordId = pathname.slice(prefix.length)
    if (recordId.length !== 36 || !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(recordId)
      || recordId === '00000000-0000-0000-0000-000000000000') continue
    return { recordId, detailCapability }
  }
  return null
}
