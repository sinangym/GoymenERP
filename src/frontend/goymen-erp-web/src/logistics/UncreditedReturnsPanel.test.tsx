import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { UncreditedReturnsPanel } from './UncreditedReturnsPanel'
import { UNCREDITED_RETURNS_TEXT as T } from './logisticsText'

const id = (tail: string) => `00000000-0000-4000-8000-0000000000${tail}`
const item = { customerReturnId: id('a1'), customerPartyId: id('a2'), productId: id('a3'), sourceOrderId: id('a4'),
  sourceShipmentId: id('a5'), quantity: '40.5', unit: 'Kilogram', enteredAtUtc: '2026-09-19T10:00:00Z', salesReturnStatus: 'Unknown' }
const answer = (body: unknown, status = 200) => vi.stubGlobal('fetch', vi.fn(async () =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })))
const load = async () => {
  render(<UncreditedReturnsPanel companyId={id('c1')} />)
  await userEvent.click(screen.getByTestId('logistics-uncredited-load'))
}

afterEach(() => { cleanup(); vi.unstubAllGlobals() })

describe('KT-16 returns not yet credited', () => {
  it('lists an entry with an unreadable sales status as unknown', async () => {
    answer({ items: [item], hasMore: false, heldHasMore: false, held: [{ customerReturnId: id('b1'), customerPartyId: id('a2'),
      productId: id('a3'), sourceOrderId: id('a4'), sourceShipmentId: id('a5'), quantity: '3', unit: 'Kilogram', status: 'Rejected',
      arrivedAtUtc: '2026-09-19T10:00:00Z', waitingDays: 12, heldLocation: 'SENTETIK raf', rejectionReason: 'SENTETIK neden',
      heldResponsible: null }] })
    await load()
    const row = await screen.findByTestId(`logistics-uncredited-${item.customerReturnId}`)
    expect(row.textContent).toContain('40.5 kg')
    expect(row.textContent).toContain(T.statuses.Unknown)
    const held = screen.getByTestId(`logistics-held-${id('b1')}`).textContent
    for (const part of ['SENTETIK raf', 'SENTETIK neden', T.notEntered, '12', T.heldStatuses.Rejected]) expect(held).toContain(part)
  })

  it.each([
    ['empty', { items: [], hasMore: false, held: [], heldHasMore: false }, 200, T.empty],
    ['forbidden', {}, 403, T.forbidden],
    ['an unexpected shape', { items: [{ ...item, amount: '1' }], hasMore: false, held: [], heldHasMore: false }, 200, T.failed],
  ])('says so when the answer is %s', async (_name, body, status, text) => {
    answer(body, status)
    await load()
    expect(await screen.findByText(text)).toBeTruthy()
  })
})
