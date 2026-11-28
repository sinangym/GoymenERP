import { describe, expect, it } from 'vitest'
import { CAPABILITY, CAPABILITY_ROUTE } from '../shell/capabilities'
import { INVENTORY_STOCK_POSITIONS_CAPABILITY } from '../inventory/capabilities'
import { INVENTORY_LABEL_DETAIL_ROUTE } from '../inventory/labelDetailRoute'
import { hasOpenRecordTool, openRecordScreen } from './aiOpenRecordContext'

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
  it('uses the actual label detail route and its existing stock-positions capability', () => {
    expect(openRecordScreen(INVENTORY_LABEL_DETAIL_ROUTE.replace(':labelId', id))?.detailCapability)
      .toBe(INVENTORY_STOCK_POSITIONS_CAPABILITY)
  })
  it.each([
    [`/cari/${id}`, 'counterparty.party.summary', 'cari.parties.detail', 'counterparty.party-summary.v1'],
    [`/lojistik/yukleme-talimatlari/${id}`, 'logistics.loading-instruction.shipment-status', 'logistics.instructions.detail', 'logistics.instruction-shipment-status.v1'],
    [`/satis/siparisler/${id}`, 'sales.order.draft-summary', 'sales.drafts.detail', 'sales.draft-summary.v1'],
    [`/satinalma/siparisler/${id}`, 'purchasing.order.summary', 'purchasing.orders.detail', 'purchasing.order-summary.v1'],
    [`/stok/etiket/${id}`, 'inventory.label.summary', 'inventory.stock-positions.list', 'inventory.label-summary.v1'],
  ])('binds only the native record reference for %s', (path, targetKind, detailCapability, toolId) => {
    const screen = openRecordScreen(path)
    expect(screen).toEqual({ context: { targetKind, targetId: id }, detailCapability, toolId, toolVersion: '1' })
    expect(hasOpenRecordTool(screen!, [{ toolId, version: '1', ownerModule: 'test', dataClass: 'Internal' }])).toBe(true)
    expect(hasOpenRecordTool(screen!, [{ toolId, version: '2', ownerModule: 'test', dataClass: 'Internal' }])).toBe(false)
    expect(hasOpenRecordTool(screen!, [])).toBe(false)
  })
  it.each(['/', '/cari', '/cari/yeni', `/cari/${id}/bilgiler`, `/cari/${id}/extra`,
    '/cari/00000000-0000-0000-0000-000000000000', '/cari/not-a-guid',
    '/lojistik/yukleme-talimatlari', '/lojistik/yukleme-talimatlari/yeni', `/onaylarim/counterparty.tax-identity-change.v1/${id}`,
    '/satis/siparisler', '/satis/siparisler/yeni', '/satis/siparisler/00000000-0000-0000-0000-000000000000',
    `/satis/siparisler/${id}/kontrol`, `/satis/siparisler/${id}/extra`, `/satis/siparisler/${id}\n`,
    '/satinalma/siparisler', '/satinalma/siparisler/yeni', '/satinalma/siparisler/not-a-guid',
    '/satinalma/siparisler/00000000-0000-0000-0000-000000000000',
    `/satinalma/siparisler/${id}/duzenle`, `/satinalma/siparisler/${id}/extra`, `/satinalma/siparisler/${id}\n`,
    '/stok/etiket', '/stok/etiket/yeni', '/stok/etiket/hareketler', '/stok/etiket/not-a-guid',
    '/stok/etiket/00000000-0000-0000-0000-000000000000',
    `/stok/etiket/${id}/duzenle`, `/stok/etiket/${id}/hareketler`, `/stok/etiket/${id}/extra`, `/stok/etiket/${id}\n`,
    `/cari/${id}\n`, `/lojistik/yukleme-talimatlari/${id}\r`])
  ('preserves legacy mode outside exact supported record paths: %s', path => {
    expect(openRecordScreen(path)).toBeNull()
  })
})
