import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InventoryOpeningBatchApprovalPage } from './InventoryOpeningBatchApprovalPage'
import { decideOpeningBatch, fetchOpeningBatchForReview, fetchOpeningBatchQueue } from './openingBatchApi'
import type { OpeningBatchView } from './openingBatchContract'

const scenario = vi.hoisted(() => ({ namespace: 'SENTETIK-a' as string | null, report: vi.fn() }))
vi.mock('./openingBatchApi', () => ({ fetchOpeningBatchQueue: vi.fn(), fetchOpeningBatchForReview: vi.fn(), decideOpeningBatch: vi.fn() }))
vi.mock('../shell/shellContext', () => ({
  useShellState: () => ({ sessionEpoch: 1, routeEntryGeneration: 1,
    activeContext: { userId: 'SENTETIK-approver', companyId: COMPANY, scopeMode: 'single', capabilities: [] } }),
}))
vi.mock('../shell/shellState', () => ({
  contextKey: () => scenario.namespace === null ? null : [scenario.namespace],
  contextKeyString: (key: readonly string[]) => key[0],
}))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ generation: 1 }), report: scenario.report }) }))

const COMPANY = '11111111-1111-4111-8111-111111111111'
const BATCH = '11111111-2222-4333-8444-555555555555'
const SHA = 'e'.repeat(64)
const waiting: OpeningBatchView = {
  batchId: BATCH, status: 'Submitted', fileName: 'SENTETIK-acilis.csv', contentSha256: SHA, countedOn: '2026-12-31',
  lineCount: 3, totalKg: '2242.625', submittedBy: 'SENTETIK-preparer', submittedAtUtc: '2026-12-02T17:00:00+00:00',
  decidedBy: null, decidedAtUtc: null, decisionReason: null, version: 1, appliedPieces: 0, applyFailureCode: null,
}
const clients: QueryClient[] = []

function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  clients.push(client)
  render(<QueryClientProvider client={client}><MemoryRouter><InventoryOpeningBatchApprovalPage /></MemoryRouter></QueryClientProvider>)
  return userEvent.setup()
}

beforeEach(() => {
  scenario.namespace = 'SENTETIK-a'
  scenario.report.mockReset()
  vi.mocked(fetchOpeningBatchQueue).mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [waiting] } })
  vi.mocked(fetchOpeningBatchForReview).mockReset().mockResolvedValue({ type: 'ok-single', data: waiting })
  vi.mocked(decideOpeningBatch).mockReset()
})
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()) })

describe('InventoryOpeningBatchApprovalPage (P2-b approver queue)', () => {
  it('says so when nothing is waiting', async () => {
    vi.mocked(fetchOpeningBatchQueue).mockResolvedValue({ type: 'ok-single', data: { items: [] } })
    mount()
    expect(await screen.findByText('Onay bekleyen açılış dosyası yok.')).toBeTruthy()
  })

  it('reports a 403 queue read to the auth boundary', async () => {
    vi.mocked(fetchOpeningBatchQueue).mockResolvedValue({ type: 'http', status: 403 })
    mount()
    await waitFor(() => expect(scenario.report).toHaveBeenCalledWith(403, { generation: 1 }))
  })

  it('opens a waiting batch on the review route and approves it at the shown version and hash', async () => {
    vi.mocked(decideOpeningBatch).mockResolvedValue({ type: 'applied', replayed: false, response: {
      batch: { ...waiting, status: 'Approved', decidedBy: 'SENTETIK-approver', decidedAtUtc: '2026-12-02T18:00:00Z', version: 2, appliedPieces: 3 },
      recordedPieces: 3, totalPieces: 3 } })
    const user = mount()
    await user.click(await screen.findByRole('button', { name: 'İncele' }))
    expect(fetchOpeningBatchForReview).toHaveBeenCalledWith(COMPANY, BATCH, expect.any(AbortSignal))
    await user.click(await screen.findByRole('button', { name: 'Partiyi onayla ve stoka kaydet' }))
    expect(await screen.findByText('Parti onaylandı; 3 parça açılış stoku olarak kaydedildi.')).toBeTruthy()
    const [company, batchId, decision, key] = vi.mocked(decideOpeningBatch).mock.calls[0]
    expect([company, batchId, decision]).toEqual([COMPANY, BATCH, { approve: true, expectedVersion: 1, contentSha256: SHA, reason: null }])
    expect(key).toMatch(/^[0-9a-f-]{36}$/)
    // The queue is read again after the decision.
    await waitFor(() => expect(fetchOpeningBatchQueue).toHaveBeenCalledTimes(2))
  })

  it('shows the server refusal of a self decision and of a rejection without reason', async () => {
    vi.mocked(decideOpeningBatch)
      .mockResolvedValueOnce({ type: 'failed', status: 409, code: 'inventory_opening_batch_self_decision', replayed: false, issues: [] })
      .mockResolvedValueOnce({ type: 'failed', status: 400, code: 'inventory_opening_batch_reason_required', replayed: false, issues: [] })
    const user = mount()
    await user.click(await screen.findByRole('button', { name: 'İncele' }))
    await user.click(await screen.findByRole('button', { name: 'Partiyi onayla ve stoka kaydet' }))
    // maker ≠ checker is the owner's coded 409, never an authorization loss.
    expect(await screen.findByText('Kendi gönderdiğiniz partiye karar veremezsiniz.')).toBeTruthy()
    expect(scenario.report).not.toHaveBeenCalled()
    await user.click(screen.getByRole('button', { name: 'Partiyi reddet' }))
    expect(await screen.findByText('Ret için gerekçe yazın.')).toBeTruthy()
    expect(vi.mocked(decideOpeningBatch).mock.calls[1][2]).toEqual({ approve: false, expectedVersion: 1, contentSha256: SHA, reason: null })
  })

  it('shows the lines a stale approval names and keeps the batch decidable', async () => {
    vi.mocked(decideOpeningBatch).mockResolvedValue({ type: 'failed', status: 409, code: 'inventory_opening_batch_stale', replayed: false,
      issues: [{ lineNumber: 2, field: 'locationCode', code: 'location_inactive' }] })
    const user = mount()
    await user.click(await screen.findByRole('button', { name: 'İncele' }))
    await user.click(await screen.findByRole('button', { name: 'Partiyi onayla ve stoka kaydet' }))
    expect(await screen.findByText(/bazı satırlar artık kaydedilemez/)).toBeTruthy()
    expect(screen.getByRole('table', { name: 'Engel olan satırlar' }).textContent).toContain('Lokasyon pasif.')
    expect(scenario.report).not.toHaveBeenCalled()
  })

  it('lists an approved batch whose application stopped and continues it at the approved version', async () => {
    const stopped: OpeningBatchView = { ...waiting, status: 'Approved', decidedBy: 'SENTETIK-first-approver',
      decidedAtUtc: '2026-12-02T18:00:00Z', version: 2, appliedPieces: 1, applyFailureCode: 'inventory_product_ineligible' }
    vi.mocked(fetchOpeningBatchQueue).mockResolvedValue({ type: 'ok-single', data: { items: [stopped] } })
    vi.mocked(fetchOpeningBatchForReview).mockResolvedValue({ type: 'ok-single', data: stopped })
    vi.mocked(decideOpeningBatch).mockResolvedValue({ type: 'applied', replayed: false, response: {
      batch: { ...stopped, appliedPieces: 3, applyFailureCode: null }, recordedPieces: 3, totalPieces: 3 } })
    const user = mount()
    expect(await screen.findByText('Uygulama tamamlanmadı')).toBeTruthy()
    await user.click(screen.getByRole('button', { name: 'İncele' }))
    expect(await screen.findByText(/3 parçanın 1 tanesi stoka kaydedildi/)).toBeTruthy()
    expect(screen.getByText('Ürün kartı onaydan sonra değişti veya stokta izlenemiyor.')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Partiyi reddet' })).toBeNull()
    await user.click(screen.getByRole('button', { name: 'Uygulamayı sürdür' }))
    expect(await screen.findByText('Parti onaylandı; 3 parça açılış stoku olarak kaydedildi.')).toBeTruthy()
    expect(vi.mocked(decideOpeningBatch).mock.calls[0][2]).toEqual({ approve: true, expectedVersion: 2, contentSha256: SHA, reason: null })
  })

  it('rejects with the typed reason and resends a lost answer with the same key', async () => {
    vi.mocked(decideOpeningBatch)
      .mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
      .mockResolvedValueOnce({ type: 'applied', replayed: true, response: {
        batch: { ...waiting, status: 'Rejected', decidedBy: 'SENTETIK-approver', decidedAtUtc: '2026-12-02T18:00:00Z',
          decisionReason: 'SENTETIK sayım tekrarlanacak', version: 2 }, recordedPieces: 0, totalPieces: 0 } })
    const user = mount()
    await user.click(await screen.findByRole('button', { name: 'İncele' }))
    await user.type(await screen.findByLabelText('Ret gerekçesi'), '  SENTETIK sayım tekrarlanacak ')
    await user.click(screen.getByRole('button', { name: 'Partiyi reddet' }))
    await user.click(await screen.findByRole('button', { name: 'Aynı anahtarla yeniden gönder' }))
    expect(await screen.findByText(/Parti reddedildi; stoka hiçbir şey yazılmadı\./)).toBeTruthy()
    const [first, second] = vi.mocked(decideOpeningBatch).mock.calls
    expect(first[2]).toEqual({ approve: false, expectedVersion: 1, contentSha256: SHA, reason: 'SENTETIK sayım tekrarlanacak' })
    expect(second[3]).toBe(first[3])
  })
})
