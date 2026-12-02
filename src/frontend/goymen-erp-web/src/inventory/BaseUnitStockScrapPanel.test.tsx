import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { BaseUnitStockScrapPanel } from './BaseUnitStockScrapPanel'
import type { InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
import { resetAdjustmentAttemptsForTests } from '../purchasing/useReceiptAdjustmentAttempt'
const api = vi.hoisted(() => ({ read: vi.fn(), record: vi.fn(), decide: vi.fn(), report: vi.fn() }))
vi.mock('./stockScrapBaseV2', async original => ({ ...await original<typeof import('./stockScrapBaseV2')>(), fetchBaseScraps: api.read, recordBaseScrap: api.record, decideBaseScrap: api.decide }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ generation: 1 }), report: api.report }) }))
const id = (n: number) => `82400000-0000-4000-8000-${String(n).padStart(12, '0')}`
const label: InventoryLabelPhysicalV2 = { companyId: id(1), labelId: id(2), labelVersion: '9007199254740993', labelCode: 'SENTETIK', productId: id(3), productVersion: 'v1', lotId: id(4), quantityKind: 'BaseUnit', unitId: id(5), unitProfileId: id(6), unitProfileVersion: 1, quantityScale: 0, physicalQuantity: '3', freePhysicalQuantity: '3', blockedPhysicalQuantity: '0', quantityKg: null, costStatus: 'Unavailable', balances: [] }
let client: QueryClient
const changed = vi.fn()
const panel = (actor = 'actor-a', canRecord = true, entry = 1) => <QueryClientProvider client={client}><BaseUnitStockScrapPanel label={label} namespace="SENTETIK" entry={entry} actor={actor} canRecord={canRecord} canApprove={false} onChanged={changed} /></QueryClientProvider>
beforeEach(() => { vi.clearAllMocks(); sessionStorage.clear(); resetAdjustmentAttemptsForTests(); client = new QueryClient({ defaultOptions: { queries: { retry: false } } }); api.read.mockResolvedValue({ type: 'ok-single', data: { labelId: label.labelId, items: [], windowFull: false } }) })
afterEach(() => { cleanup(); client.clear() })
async function enter() {
  const user = userEvent.setup()
  await user.type(screen.getByLabelText('Hurdaya ayrılan temel birim miktarı'), '1')
  await user.type(screen.getByLabelText('Hurda gerekçesi'), 'Hasarlı malzeme')
  await user.click(screen.getByRole('button', { name: 'Hurda talebi kaydet' }))
}
it('freezes the native label version and retries an unknown write with identical content/key', async () => {
  api.record.mockResolvedValue({ type: 'unknown', reason: 'network-error' })
  render(panel()); await enter()
  await screen.findByRole('button', { name: 'Aynı işlemi yeniden gönder' })
  await userEvent.click(screen.getByRole('button', { name: 'Aynı işlemi yeniden gönder' }))
  await waitFor(() => expect(api.record).toHaveBeenCalledTimes(2))
  expect(api.record.mock.calls[1]).toEqual(api.record.mock.calls[0])
  expect(api.record.mock.calls[0][1]).toMatchObject({ labelId: label.labelId, expectedLabelVersion: '9007199254740993', scrapQuantity: '1' })
  expect(api.record.mock.calls[0][1]).not.toHaveProperty('quantityKg')
  expect(changed).not.toHaveBeenCalled()
})
it('does not project a late successful write after an actor fence change', async () => {
  let finish!: (v: unknown) => void
  api.record.mockReturnValue(new Promise(resolve => { finish = resolve }))
  const view = render(panel()); await enter()
  await waitFor(() => expect(api.record).toHaveBeenCalledTimes(1))
  view.rerender(panel('actor-b'))
  await act(async () => finish({ type: 'applied', response: {} }))
  expect(changed).not.toHaveBeenCalled()
  expect(screen.queryByText('Hurda işlemi kaydedildi.')).toBeNull()
})
it('removes the mutation surface when the current permission is revoked', async () => {
  const view = render(panel())
  await screen.findByRole('button', { name: 'Hurda talebi kaydet' })
  view.rerender(panel('actor-a', false))
  expect(screen.queryByRole('button', { name: 'Hurda talebi kaydet' })).toBeNull()
  expect(api.record).not.toHaveBeenCalled()
})

it('keeps a restored unknown request retryable after reopening the same label', async () => {
  api.record.mockResolvedValue({ type: 'unknown', reason: 'network-error' })
  const view = render(panel()); await enter()
  await screen.findByRole('button', { name: 'Aynı işlemi yeniden gönder' })
  view.rerender(panel('actor-a', true, 2))
  await userEvent.click(await screen.findByRole('button', { name: 'Aynı işlemi yeniden gönder' }))
  await waitFor(() => expect(api.record).toHaveBeenCalledTimes(2))
  expect(api.record.mock.calls[1]).toEqual(api.record.mock.calls[0])
})
