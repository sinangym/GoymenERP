import { cleanup, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { PurchaseOrderRejectionPanel } from './PurchaseOrderRejectionPanel'
import type { PurchaseOrderRejection, PurchaseOrderStatus, PurchaseOrderSummary } from './contract'
import { resubmitPurchaseOrder, type OrderResubmissionOutcome } from './orderResubmissionApi'
import { ORDER_REJECTION_TEXT as T, ORDER_RESUBMISSION_PROBLEM_TEXT } from './purchasingText'

// SENTETIK: synthetic identities and texts only.
const scenario = vi.hoisted(() => ({ report: vi.fn() }))
const COMPANY = '22222222-2222-4222-8222-222222222222'
const ACTOR = '33333333-3333-4333-8333-333333333333'
const ORDER = '11111111-1111-4111-8111-111111111111'
const AT = '2026-12-14T09:00:00Z'
const REJECTION: PurchaseOrderRejection = { rejectedBy: 'SENTETIK-onayci', rejectedAtUtc: AT, reason: 'SENTETIK birim fiyat yanlış' }

vi.mock('../shell/useAuthBoundary', () => ({
  useAuthBoundary: () => ({ capture: () => ({ token: 1 }), report: scenario.report }),
}))
vi.mock('./orderResubmissionApi', () => ({ resubmitPurchaseOrder: vi.fn() }))

function order(status: PurchaseOrderStatus = 'Draft', version = '5'): PurchaseOrderSummary {
  return {
    id: ORDER, companyId: COMPANY, status, version, supplierPartyId: '44444444-4444-4444-8444-444444444444',
    companyAccountId: '55555555-5555-4555-8555-555555555555', sourceRequestId: null, effectiveOn: '2026-12-14',
    createdAtUtc: AT, updatedAtUtc: AT, lineCount: 1,
  }
}

function applied(replayed = false): OrderResubmissionOutcome {
  return {
    type: 'applied', replayed,
    response: { detail: { order: order('Draft', '6'), lines: [], acceptances: [], cancellation: null }, isReplay: replayed, originalCorrelationId: 'corr-1' },
  }
}

function mount({ rejection = REJECTION as PurchaseOrderRejection | null, canResubmit = true, status = 'Draft' as PurchaseOrderStatus,
  onSettled = vi.fn(async () => undefined) } = {}) {
  const view = render(<PurchaseOrderRejectionPanel sessionEpoch={1} fenceKey="SENTETIK-context-a::1" actorId={ACTOR} companyId={COMPANY}
    order={order(status)} rejection={rejection ?? undefined} canResubmit={canResubmit} onSettled={onSettled} />)
  return { ...view, onSettled }
}

beforeEach(() => {
  scenario.report.mockReset()
  vi.mocked(resubmitPurchaseOrder).mockReset()
  sessionStorage.clear()
})
afterEach(() => cleanup())

describe('KLN-D130 purchase order rejection banner and "Yeniden gönder"', () => {
  it('shows "Reddedildi" with only the last reason, who and when', () => {
    mount()
    const card = screen.getByTestId('purchase-order-rejection')
    expect(within(card).getByRole('heading', { name: T.heading })).toBeTruthy()
    expect(within(card).getByText(T.status)).toBeTruthy()
    const facts = within(screen.getByTestId('purchase-order-rejection-facts'))
    expect(facts.getByText(REJECTION.reason)).toBeTruthy()
    expect(facts.getByText(REJECTION.rejectedBy)).toBeTruthy()
    expect(facts.getByText(AT).getAttribute('dateTime')).toBe(AT)
    expect(screen.getByRole('button', { name: T.resubmit })).toBeTruthy()
  })

  it('draws nothing while the order carries no mark', () => {
    const { container } = mount({ rejection: null })
    expect(container.textContent).toBe('')
  })

  it('shows the banner without the button when the create capability is missing', () => {
    mount({ canResubmit: false })
    expect(screen.getByTestId('purchase-order-rejection-facts')).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.resubmit })).toBeNull()
  })

  it('resubmits with the displayed version and a fresh key, then re-reads the order', async () => {
    vi.mocked(resubmitPurchaseOrder).mockResolvedValue(applied())
    const user = userEvent.setup(); const { onSettled } = mount()
    await user.click(screen.getByRole('button', { name: T.resubmit }))
    await screen.findByText(T.resubmitted)
    const [company, orderId, version, key] = vi.mocked(resubmitPurchaseOrder).mock.calls[0]
    expect([company, orderId, version]).toEqual([COMPANY, ORDER, '5'])
    expect(key).toMatch(/^[0-9a-f-]{36}$/)
    expect(onSettled).toHaveBeenCalledTimes(1)
    expect(sessionStorage.length).toBe(0)
  })

  it('keeps an unknown result across a remount and resends exactly the same key and version', async () => {
    vi.mocked(resubmitPurchaseOrder).mockResolvedValueOnce({ type: 'unknown', reason: 'service-unavailable' })
    const user = userEvent.setup(); mount()
    await user.click(screen.getByRole('button', { name: T.resubmit }))
    await screen.findByText(T.unknown)
    expect(sessionStorage.length).toBe(1)
    const first = vi.mocked(resubmitPurchaseOrder).mock.calls[0]
    cleanup(); mount()
    expect(screen.getByText(T.unknown)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.resubmit })).toBeNull()
    vi.mocked(resubmitPurchaseOrder).mockResolvedValueOnce(applied(true))
    await user.click(screen.getByRole('button', { name: T.retry }))
    await screen.findByText(T.replayed)
    expect(vi.mocked(resubmitPurchaseOrder).mock.calls[1]).toEqual(first)
    expect(sessionStorage.length).toBe(0)
  })

  it.each([
    [409, 'purchasing_order_not_preparer'],
    [409, 'purchasing_order_not_rejected'],
    [409, 'version_conflict'],
    [409, 'purchasing_order_maker_unknown'],
  ])('names the %i refusal %s in Turkish and re-reads the order', async (status, code) => {
    vi.mocked(resubmitPurchaseOrder).mockResolvedValue({ type: 'failed', status, code, replayed: false })
    const user = userEvent.setup(); const { onSettled } = mount()
    await user.click(screen.getByRole('button', { name: T.resubmit }))
    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain(T.failed)
    expect(alert.textContent).toContain(ORDER_RESUBMISSION_PROBLEM_TEXT[code])
    expect(alert.textContent).toContain(T.reread)
    expect(onSettled).toHaveBeenCalledTimes(1)
    expect(scenario.report).not.toHaveBeenCalled()
  })

  it('reports a 403 to the auth boundary with the forbidden text and does not re-read', async () => {
    vi.mocked(resubmitPurchaseOrder).mockResolvedValue({ type: 'failed', status: 403, code: 'forbidden', replayed: false })
    const user = userEvent.setup(); const { onSettled } = mount()
    await user.click(screen.getByRole('button', { name: T.resubmit }))
    expect((await screen.findByRole('alert')).textContent).toContain(ORDER_RESUBMISSION_PROBLEM_TEXT.forbidden)
    expect(scenario.report).toHaveBeenCalledWith(403, { token: 1 })
    expect(onSettled).not.toHaveBeenCalled()
  })

  it('allows no second click while sending', async () => {
    let release!: (outcome: OrderResubmissionOutcome) => void
    vi.mocked(resubmitPurchaseOrder).mockImplementation(() => new Promise((resolve) => { release = resolve }))
    const user = userEvent.setup(); mount()
    await user.click(screen.getByRole('button', { name: T.resubmit }))
    expect((screen.getByRole('button', { name: T.resubmitting }) as HTMLButtonElement).disabled).toBe(true)
    release(applied())
    await screen.findByText(T.resubmitted)
    expect(resubmitPurchaseOrder).toHaveBeenCalledTimes(1)
  })
})
