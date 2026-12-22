import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { SHARE_KIND, type InstructionDetail } from './contract'
import { decodeShipmentCancellationList } from './shipmentCancellationContract'
import { SHIPMENT_CANCELLATION_TEXT as T } from './shipmentCancellationText'
import { ShipmentCancellationSection } from './ShipmentCancellationSection'

const companyId = '11111111-1111-4111-8111-111111111111'
const instructionId = '22222222-2222-4222-8222-222222222222'
const shipmentId = '33333333-3333-4333-8333-333333333333'
const detail = {
  instruction: { id: instructionId, version: '4' },
  shares: [{ shareId: shipmentId, kind: SHARE_KIND.shipped, quantity: '2' }],
} as unknown as InstructionDetail

const pending = {
  companyId, cancellationId: '44444444-4444-4444-8444-444444444444', instructionId, shipmentId, status: 'Pending', version: '1',
  reason: 'Sentetik iptal', requestedBy: 'syn-requester', requestedAtUtc: '2026-12-22T10:00:00Z', decidedBy: null,
  decidedAtUtc: null, note: null, goodsReturn: null, officialDocument: null, eDispatchNumbers: ['SYN-E-1'],
  officialDocumentRequired: true, isReplay: false, originalCorrelationId: 'syn',
}
const list = { companyId, instructionId, items: [pending] }
const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status })

afterEach(() => vi.unstubAllGlobals())

describe('ShipmentCancellationSection', () => {
  it('reads nothing until opened, asks for the official document and sends the same key again after an unknown answer', async () => {
    const posts: { url: string; key: string; body: string }[] = []
    const fetch = vi.fn(async (url: string, init: RequestInit) => {
      if (init.method === 'GET') return json(200, list)
      posts.push({ url, key: (init.headers as Record<string, string>)['Idempotency-Key'], body: String(init.body) })
      return posts.length === 1 ? json(503, {}) : json(409, { code: 'logistics_shipment_cancel_invoiced' })
    })
    vi.stubGlobal('fetch', fetch)
    const user = userEvent.setup()
    render(<ShipmentCancellationSection detail={detail} companyId={companyId} onRecorded={vi.fn()} />)
    expect(fetch).not.toHaveBeenCalled()

    await user.click(screen.getByRole('button', { name: T.open }))
    expect((await screen.findByTestId('logistics-shipment-cancel-document')).textContent).toContain('SYN-E-1')
    await user.click(screen.getByRole('button', { name: T.approve }))
    expect(screen.getByRole('alert').textContent).toBe(T.required)
    expect(posts).toHaveLength(0)

    await user.type(screen.getByLabelText(T.verifiedOn), '2026-12-22')
    await user.type(screen.getByLabelText(T.reference), 'SYN-GIRIS-1')
    await user.type(screen.getByLabelText(T.documentNumber), 'SYN-IPTAL-1')
    await user.type(screen.getByLabelText(T.documentDate), '2026-12-22')
    await user.click(screen.getByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.refusals.logistics_shipment_cancel_invoiced)).toBeTruthy()
    expect(posts[1]).toEqual(posts[0])
    expect(posts[0].url).toContain(`/logistics/shipment-cancellations/${pending.cancellationId}/approve`)
  })

  it('rejects a list of another instruction or with an extra field', () => {
    expect(decodeShipmentCancellationList(list, companyId, instructionId)).toHaveLength(1)
    expect(decodeShipmentCancellationList(list, companyId, shipmentId)).toBeNull()
    expect(decodeShipmentCancellationList({ ...list, items: [{ ...pending, extra: 1 }] }, companyId, instructionId)).toBeNull()
  })
})
