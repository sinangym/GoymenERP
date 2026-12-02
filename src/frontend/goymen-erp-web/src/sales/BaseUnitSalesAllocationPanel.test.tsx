import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { BaseUnitSalesAllocationPanel } from './BaseUnitSalesAllocationPanel'
import { resetAdjustmentAttemptsForTests } from '../purchasing/useReceiptAdjustmentAttempt'
const api = vi.hoisted(() => ({ read: vi.fn(), create: vi.fn(), report: vi.fn() }))
vi.mock('../inventory/baseAllocationV2', () => ({ fetchBaseCandidates: api.read, createBaseAllocation: api.create }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ generation: 1 }), report: api.report }) }))
const id = (n: number) => `82500000-0000-4000-8000-${String(n).padStart(12, '0')}`
const source = { companyId: id(1), salesOrderId: id(2), salesOrderLineId: id(3), productId: id(4), productVersion: 'native-1', orderUnitId: id(5) }
const candidate = { labelId: id(6), labelVersion: '9007199254740993', labelCode: 'SENTETIK-BASE', unitId: id(5), unitProfileId: id(7), unitProfileVersion: '9007199254740995', quantityScale: 0, unreservedQuantity: '3' }
let client: QueryClient
const panel = (actor = 'actor-a', entry = 1, enabled = true) => <QueryClientProvider client={client}><BaseUnitSalesAllocationPanel source={source} namespace="SENTETIK" entry={entry} actor={actor} enabled={enabled} /></QueryClientProvider>
beforeEach(() => { vi.clearAllMocks(); resetAdjustmentAttemptsForTests(); client = new QueryClient({ defaultOptions: { queries: { retry: false } } }); api.read.mockResolvedValue({ type: 'ok-single', data: { ...source, items: [candidate], truncated: false } }) })
afterEach(() => { cleanup(); client.clear() })
async function fill() {
  const user = userEvent.setup()
  await user.click(screen.getByRole('button', { name: 'Temel birim stoklarını göster' }))
  await user.selectOptions(await screen.findByLabelText('Stok etiketi'), candidate.labelId)
  await user.type(screen.getByLabelText('Tahsis edilecek temel birim miktarı'), '2')
  await user.type(screen.getByLabelText('Temel birim tahsis gerekçesi'), 'SENTETIK kaynak')
  await user.click(screen.getByRole('button', { name: 'Temel birim tahsisini kaydet' }))
  return user
}
it('reads only on request and sends native source/label versions; retry after reopen keeps original body and key', async () => {
  api.create.mockResolvedValue({ type: 'unknown', reason: 'network-error' })
  const view = render(panel())
  expect(api.read).not.toHaveBeenCalled()
  const user = await fill()
  await screen.findByRole('button', { name: 'Aynı temel birim tahsisini yeniden gönder' })
  const call = api.create.mock.calls[0]
  expect(call[0]).toEqual(source); expect(call[1]).toEqual(candidate)
  expect(call[2]).toMatchObject({ salesOrderId: source.salesOrderId, salesOrderLineId: source.salesOrderLineId, labelId: candidate.labelId, expectedLabelVersion: candidate.labelVersion, quantity: '2', reason: 'SENTETIK kaynak', reservedUntilUtc: null })
  expect(call[2]).not.toHaveProperty('quantityKg')
  view.rerender(panel('actor-a', 2))
  await user.click(await screen.findByRole('button', { name: 'Aynı temel birim tahsisini yeniden gönder' }))
  await waitFor(() => expect(api.create).toHaveBeenCalledTimes(2))
  expect(api.create.mock.calls[1]).toEqual(call)
})
it('does not project late success into revoked or changed actor context', async () => {
  let finish!: (value: unknown) => void
  api.create.mockReturnValue(new Promise(resolve => { finish = resolve }))
  const view = render(panel()); await fill()
  await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1))
  view.rerender(panel('actor-b', 2, false))
  await act(async () => finish({ type: 'applied', response: {} }))
  expect(screen.queryByText('Temel birim tahsisi kaydedildi. Fiziksel stok çıkışı oluşmadı.')).toBeNull()
  expect(screen.queryByRole('button', { name: 'Temel birim tahsisini kaydet' })).toBeNull()
})
