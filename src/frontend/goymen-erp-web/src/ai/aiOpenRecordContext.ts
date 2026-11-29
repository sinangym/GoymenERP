import type { AiOpenRecordContext, AiToolCapability } from './aiContract'

export interface AiOpenRecordScreen {
  readonly context: AiOpenRecordContext
  readonly detailCapability: string
  readonly toolId: string
  readonly toolVersion: string
}

// Only explicit owner READ families are supported. A route is a reference, never authorization or owner data.
export function openRecordScreen(pathname: string): AiOpenRecordScreen | null {
  const journal = /^\/muhasebe\/fisler\/([0-9a-f-]+)$/i.exec(pathname)
  const party = /^\/cari\/([0-9a-f-]+)$/i.exec(pathname)
  const instruction = /^\/lojistik\/yukleme-talimatlari\/([0-9a-f-]+)$/i.exec(pathname)
  const draft = /^\/satis\/siparisler\/([0-9a-f-]+)$/i.exec(pathname)
  const purchaseInvoice = /^\/satinalma\/faturalar\/([0-9a-f-]+)$/i.exec(pathname)
  const purchaseOrder = /^\/satinalma\/siparisler\/([0-9a-f-]+)$/i.exec(pathname)
  const inventoryLabel = /^\/stok\/etiket\/([0-9a-f-]+)$/i.exec(pathname)
  const productionPlan = /^\/uretim\/plan\/([0-9a-f-]+)$/i.exec(pathname)
  const productionOrder = /^\/uretim\/emir\/([0-9a-f-]+)$/i.exec(pathname)
  const match = journal ?? party ?? instruction ?? draft ?? purchaseInvoice ?? purchaseOrder ?? inventoryLabel ?? productionPlan ?? productionOrder
  const id = match?.[1]
  if (match?.[0] !== pathname || !id || id.length !== 36 || !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id)
    || id === '00000000-0000-0000-0000-000000000000') return null
  return journal ? {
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
