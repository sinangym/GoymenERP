import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { BaseUnitAllocationPanel } from './BaseUnitAllocationPanel'
import type { InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
import { resetAdjustmentAttemptsForTests } from '../purchasing/useReceiptAdjustmentAttempt'
const api = vi.hoisted(() => ({ read: vi.fn(), resize: vi.fn(), release: vi.fn(), report: vi.fn() }))
vi.mock('./baseAllocationV2', () => ({ fetchBaseLabelAllocations: api.read, resizeBaseAllocation: api.resize, releaseBaseAllocation: api.release }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ generation: 1 }), report: api.report }) }))
const id = (n: number) => `82400000-0000-4000-8000-${String(n).padStart(12, '0')}`
const label: InventoryLabelPhysicalV2 = { companyId: id(1), labelId: id(2), labelVersion: '9007199254740993', labelCode: 'SENTETIK', productId: id(3), productVersion: '1', lotId: id(4), quantityKind: 'BaseUnit', unitId: id(5), unitProfileId: id(6), unitProfileVersion: 1, quantityScale: 0, physicalQuantity: '3', freePhysicalQuantity: '3', blockedPhysicalQuantity: '0', quantityKg: null, costStatus: 'Unavailable', balances: [] }
const allocation = { allocationId: id(7), companyId: label.companyId, version: '9007199254740995', status: 'Active', labelId: label.labelId, productId: label.productId,
  demandKind: 'sales.order-line', demandId: id(8), demandLineId: id(9), demandProductVersion: '1', unitId: label.unitId, unitProfileId: id(6), unitProfileVersion: '1', quantityScale: 0,
  allocatedQuantity: '2', remainingQuantity: '2', reason: 'SENTETIK satış tahsisi', reservedUntilUtc: null, createdAtUtc: '2026-11-29T08:00:00Z', updatedAtUtc: '2026-11-29T08:00:00Z' }
let client: QueryClient
const changed = vi.fn()
const panel = (actor = 'actor-a', entry = 1, enabled = true) => <QueryClientProvider client={client}><BaseUnitAllocationPanel label={label} namespace="SENTETIK" entry={entry} actor={actor} enabled={enabled} onChanged={changed} /></QueryClientProvider>
beforeEach(() => {
  vi.clearAllMocks(); resetAdjustmentAttemptsForTests(); client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  api.read.mockResolvedValue({ type: 'ok-single', data: { labelId: label.labelId, labelVersion: label.labelVersion, items: [{ allocation, releasedAtUtc: null, releaseReason: null, changes: [] }], windowFull: false } })
})
afterEach(() => { cleanup(); client.clear() })
it('uses the real owner reservation IDs and exact versions, retaining the same unknown attempt after reopen', async () => {
  api.resize.mockResolvedValue({ type: 'unknown', reason: 'network-error' })
  const view = render(panel()); const user = userEvent.setup()
  await user.type(await screen.findByLabelText('Yeni kalan temel birim miktarı'), '1')
  await user.type(screen.getByLabelText('Tahsis işlem gerekçesi'), 'SENTETIK azaltma')
  await user.click(screen.getByRole('button', { name: 'Kalan tahsisi güncelle' }))
  await screen.findByRole('button', { name: 'Aynı tahsis işlemini yeniden gönder' })
  expect(api.resize.mock.calls[0][2]).toEqual({ expectedAllocationVersion: allocation.version, reason: 'SENTETIK azaltma',
    salesOrderId: allocation.demandId, salesOrderLineId: allocation.demandLineId, targetLabelId: label.labelId,
    expectedTargetLabelVersion: label.labelVersion, quantity: '1', newAllocationId: null })
  view.rerender(panel('actor-a', 2))
  await user.click(await screen.findByRole('button', { name: 'Aynı tahsis işlemini yeniden gönder' }))
  await waitFor(() => expect(api.resize).toHaveBeenCalledTimes(2))
  expect(api.resize.mock.calls[1]).toEqual(api.resize.mock.calls[0])
  expect(changed).not.toHaveBeenCalled()
})
it('does not project a late release into another actor context and hides revoked mutation controls', async () => {
  let finish!: (value: unknown) => void
  api.release.mockReturnValue(new Promise(resolve => { finish = resolve }))
  const view = render(panel()); const user = userEvent.setup()
  await user.type(await screen.findByLabelText('Tahsis işlem gerekçesi'), 'SENTETIK serbest bırakma')
  await user.click(screen.getByRole('button', { name: 'Tahsisi serbest bırak' }))
  await waitFor(() => expect(api.release).toHaveBeenCalledTimes(1))
  view.rerender(panel('actor-b', 2, false))
  await act(async () => finish({ type: 'applied', response: { ...allocation, status: 'Released', remainingQuantity: '0' } }))
  expect(screen.queryByRole('button', { name: 'Tahsisi serbest bırak' })).toBeNull()
  expect(screen.queryByText('Tahsis işlemi kaydedildi. Fiziksel stok hareketi oluşmadı.')).toBeNull()
  expect(changed).not.toHaveBeenCalled()
})
