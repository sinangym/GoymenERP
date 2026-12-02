import { describe, expect, it } from 'vitest'
import { CAPABILITY, CAPABILITY_ROUTE } from '../shell/capabilities'
import { INVENTORY_STOCK_POSITIONS_CAPABILITY } from '../inventory/capabilities'
import { INVENTORY_LABEL_DETAIL_ROUTE } from '../inventory/labelDetailRoute'
import { ACCOUNTING_CAPABILITY, ACCOUNTING_ROUTE } from '../accounting/capabilities'
import { MANUFACTURING_CAPABILITY, MANUFACTURING_ROUTE } from '../manufacturing/capabilities'
import { FINANCE_CAPABILITY, FINANCE_ROUTE } from '../finance/capabilities'
import { PURCHASING_CAPABILITY, PURCHASING_ROUTE } from '../purchasing/capabilities'
import { hasOpenRecordTool, openRecordScreen, unsupportedOpenRecordScreen } from './aiOpenRecordContext'

const id = 'cccccccc-0000-0000-0000-000000000003'

describe('B1 exact supported record routes', () => {
  it('matches the actual native detail capability and route registry without changing native routes', () => {
    for (const [capability, parameter] of [
      [CAPABILITY.cariPartiesDetail, ':partyId'],
      [CAPABILITY.logisticsInstructionsDetail, ':instructionId'],
      [CAPABILITY.salesDraftsDetail, ':draftId'],
      [CAPABILITY.purchasingOrdersDetail, ':orderId'],
    ] as const) {
      const path = CAPABILITY_ROUTE[capability].replace(parameter, id)
      expect(openRecordScreen(path)?.detailCapability).toBe(capability)
    }
  })
  it('uses the actual receipt detail route and existing metadata capability', () => {
    const path = FINANCE_ROUTE.receiptsDetail.replace(':sourceId',id)
    expect(openRecordScreen(path)?.detailCapability).toBe(FINANCE_CAPABILITY.receiptsDetail)
  })
  it('uses the existing incoming-invoice exact owner route without obtaining a general invoice grant', () => {
    const path = PURCHASING_ROUTE[PURCHASING_CAPABILITY.invoiceDetail]!.replace(':invoiceId', id)
    expect(openRecordScreen(path)?.detailCapability).toBe(PURCHASING_CAPABILITY.invoiceDetail)
  })
  it('uses the native Accounting journal detail route and capability', () => {
    expect(openRecordScreen(ACCOUNTING_ROUTE.journalsDetail.replace(':journalId', id))?.detailCapability).toBe(ACCOUNTING_CAPABILITY.journalsDetail)
  })
  it('uses the actual label detail route and its existing stock-positions capability', () => {
    expect(openRecordScreen(INVENTORY_LABEL_DETAIL_ROUTE.replace(':labelId', id))?.detailCapability)
      .toBe(INVENTORY_STOCK_POSITIONS_CAPABILITY)
  })
  it.each([
    [MANUFACTURING_CAPABILITY.planDetail, ':planId'],
    [MANUFACTURING_CAPABILITY.orderDetail, ':orderId'],
  ])('reuses the native manufacturing route and capability %s', (capability, parameter) => {
    expect(openRecordScreen(MANUFACTURING_ROUTE[capability].replace(parameter, id))?.detailCapability).toBe(capability)
  })
  it.each([
    [`/satinalma/talepler/${id}`, 'purchasing.request.summary', 'purchasing.requests.detail', 'purchasing.request-summary.v1'],
    [`/satinalma/hizmet-siparisleri/${id}`, 'purchasing.service-order.summary', 'purchasing.service-orders.detail', 'purchasing.service-order-summary.v1'],
    [`/satis/iadeler/${id}`, 'sales.customer-return.summary', 'sales.customer-returns.detail', 'sales.customer-return-summary.v1'],
    [`/finans/tahsilatlar/${id}`, 'finance.receipt.summary', 'finance.receipts.detail', 'finance.receipt-summary.v1'],
    [`/muhasebe/fisler/${id}`, 'accounting.journal.summary', 'accounting.journals.detail', 'accounting.journal-summary.v1'],
    [`/cari/${id}`, 'counterparty.party.summary', 'cari.parties.detail', 'counterparty.party-summary.v1'],
    [`/lojistik/yukleme-talimatlari/${id}`, 'logistics.loading-instruction.shipment-status', 'logistics.instructions.detail', 'logistics.instruction-shipment-status.v1'],
    [`/satis/siparisler/${id}`, 'sales.order.draft-summary', 'sales.drafts.detail', 'sales.draft-summary.v1'],
    [`/satinalma/faturalar/${id}`, 'purchasing.invoice.status', 'purchasing.invoices.detail', 'purchasing.invoice-status.v1'],
    [`/satinalma/siparisler/${id}`, 'purchasing.order.summary', 'purchasing.orders.detail', 'purchasing.order-summary.v1'],
    [`/stok/etiket/${id}`, 'inventory.label.summary', 'inventory.stock-positions.list', 'inventory.label-summary.v1'],
    [`/uretim/plan/${id}`, 'manufacturing.plan.summary', 'manufacturing.plans.detail', 'manufacturing.plan-summary.v1'],
    [`/uretim/emir/${id}`, 'manufacturing.order.summary', 'manufacturing.orders.detail', 'manufacturing.order-summary.v1'],
  ])('binds only the native record reference for %s', (path, targetKind, detailCapability, toolId) => {
    const screen = openRecordScreen(path)
    expect(screen).toEqual({ context: { targetKind, targetId: id }, detailCapability, toolId, toolVersion: '1' })
    expect(hasOpenRecordTool(screen!, [{ toolId, version: '1', ownerModule: 'test', dataClass: 'Internal' }])).toBe(true)
    expect(hasOpenRecordTool(screen!, [{ toolId, version: '2', ownerModule: 'test', dataClass: 'Internal' }])).toBe(false)
    expect(hasOpenRecordTool(screen!, [])).toBe(false)
  })
  it.each(['/muhasebe/fisler', '/muhasebe/fisler/not-a-guid', '/muhasebe/fisler/00000000-0000-0000-0000-000000000000',
    `/muhasebe/fisler/${id}/extra`, `/muhasebe/fisler/${id}\n`, '/', '/cari', '/cari/yeni', `/cari/${id}/bilgiler`, `/cari/${id}/extra`,
    '/cari/00000000-0000-0000-0000-000000000000', '/cari/not-a-guid',
    '/lojistik/yukleme-talimatlari', '/lojistik/yukleme-talimatlari/yeni', `/onaylarim/counterparty.tax-identity-change.v1/${id}`,
    '/satis/siparisler', '/satis/siparisler/yeni', '/satis/siparisler/00000000-0000-0000-0000-000000000000',
    `/satis/siparisler/${id}/kontrol`, `/satis/siparisler/${id}/extra`, `/satis/siparisler/${id}\n`,
    '/finans/tahsilatlar', '/finans/tahsilatlar/yeni', '/finans/tahsilatlar/not-a-guid',
    '/finans/tahsilatlar/00000000-0000-0000-0000-000000000000', `/finans/tahsilatlar/${id}/extra`, `/finans/tahsilatlar/${id}\n`,
    '/satinalma/faturalar', '/satinalma/faturalar/yeni', '/satinalma/faturalar/not-a-guid',
    '/satinalma/faturalar/00000000-0000-0000-0000-000000000000', `/satinalma/faturalar/${id}/extra`, `/satinalma/faturalar/${id}\n`,
    '/satinalma/siparisler', '/satinalma/siparisler/yeni', '/satinalma/siparisler/not-a-guid',
    '/satinalma/siparisler/00000000-0000-0000-0000-000000000000',
    `/satinalma/siparisler/${id}/duzenle`, `/satinalma/siparisler/${id}/extra`, `/satinalma/siparisler/${id}\n`,
    '/stok/etiket', '/stok/etiket/yeni', '/stok/etiket/hareketler', '/stok/etiket/not-a-guid',
    '/stok/etiket/00000000-0000-0000-0000-000000000000',
    `/stok/etiket/${id}/duzenle`, `/stok/etiket/${id}/hareketler`, `/stok/etiket/${id}/extra`, `/stok/etiket/${id}\n`,
    '/uretim/planlar', '/uretim/emirler', '/uretim/plan/yeni', '/uretim/emir/yeni',
    '/uretim/plan/00000000-0000-0000-0000-000000000000', '/uretim/emir/not-a-guid',
    `/uretim/plan/${id}/duzenle`, `/uretim/emir/${id}/extra`, `/uretim/plan/${id}\n`, `/uretim/emir/${id}\r`,
    `/cari/${id}\n`, `/lojistik/yukleme-talimatlari/${id}\r`])
  ('preserves legacy mode outside exact supported record paths: %s', path => {
    expect(openRecordScreen(path)).toBeNull()
  })
})

describe('B1 explicit unsupported native exact detail metadata', () => {
  it.each([
    CAPABILITY.productItemsDetail,
    CAPABILITY.organizationLocationsDetail,
    CAPABILITY.organizationWorkCentersDetail,
    CAPABILITY.financeOpenItemsDetail,
    CAPABILITY.financeManualBankPaymentsDetail,
    CAPABILITY.accountingNormalDraftDetail,
    CAPABILITY.identityRolesDetail,
    CAPABILITY.logisticsSubcontractDetail,
  ])('identifies only the actual unsupported detail declaration %s without inventing an owner tool', capability => {
    const route = CAPABILITY_ROUTE[capability]
    const path = route.replace(/:[A-Za-z][A-Za-z0-9]*Id$/, id)
    expect(unsupportedOpenRecordScreen(path)).toEqual({ recordId: id, detailCapability: capability })
    expect(openRecordScreen(path)).toBeNull()
    expect(unsupportedOpenRecordScreen(path.toUpperCase())?.detailCapability).toBe(capability)
    for (const invalid of [path + '/extra', path + '/', path + '\n', path.replace(id, 'yeni'), path.replace(id, 'not-an-id'),
      path.replace(id, '00000000-0000-0000-0000-000000000000')]) expect(unsupportedOpenRecordScreen(invalid)).toBeNull()
  })
  it.each([
    CAPABILITY.cariPartiesDetail,
    CAPABILITY.logisticsInstructionsDetail,
    CAPABILITY.salesDraftsDetail,
    CAPABILITY.purchasingOrdersDetail,
    CAPABILITY.purchasingInvoicesDetail,
    CAPABILITY.salesCustomerReturnsDetail,
    CAPABILITY.purchasingRequestsDetail,
    CAPABILITY.purchasingServiceOrdersDetail,
    CAPABILITY.financeReceiptsDetail,
    CAPABILITY.manufacturingPlansDetail,
    CAPABILITY.manufacturingOrdersDetail,
    CAPABILITY.accountingJournalsDetail,
  ])('never overrides an existing exact owner-source family %s', capability => {
    const path = CAPABILITY_ROUTE[capability].replace(/:[A-Za-z][A-Za-z0-9]*Id$/, id)
    expect(openRecordScreen(path)).not.toBeNull()
    expect(unsupportedOpenRecordScreen(path)).toBeNull()
  })
  it.each([
    '/', '/urun', '/urun/yeni', '/finans/krediler', '/finans/banka-hesaplari', '/finans/tahsilatlar', '/finans/acik-kalemler',
    '/stok/transferler', '/stok/transferler/planla', '/satinalma/siparissiz-kabul', '/satinalma/hizmet-siparisleri', '/satinalma/talepler',
    `/stok/etiket/${id}`, `/onaylarim/purchasing.order.v1/${id}`, `/unknown-record-family/${id}`,
    `/satinalma/ek-masraflar/order/${id}`,
  ])('does not manufacture a record selection for a list/workspace or unknown family %s', path => {
    expect(unsupportedOpenRecordScreen(path)).toBeNull()
  })
})

it.each([
  [PURCHASING_CAPABILITY.requestDetail,':requestId'],
  [PURCHASING_CAPABILITY.serviceOrderDetail,':serviceOrderId'],
] as const)('uses native purchasing route/capability %s for a supported exact owner', (capability,parameter) => {
  const path = PURCHASING_ROUTE[capability]!.replace(parameter,id)
  expect(openRecordScreen(path)?.detailCapability).toBe(capability)
  expect(unsupportedOpenRecordScreen(path)).toBeNull()
  for (const invalid of [path + '/extra',path + '\n',path.replace(id,'yeni'),path.replace(id,'00000000-0000-0000-0000-000000000000')])
    expect(openRecordScreen(invalid)).toBeNull()
})
