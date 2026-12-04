import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { CariOpeningBatchApprovalPage } from './CariOpeningBatchApprovalPage'
import {
  decideCariOpeningBatch,
  excludeCariOpeningBatchLines,
  fetchCariOpeningBatchForReview,
  fetchCariOpeningBatchLines,
  fetchCariOpeningBatchPendingLines,
  fetchCariOpeningBatchQueue,
} from './openingBatchApi'
import type { CariOpeningBatchPendingLines, CariOpeningBatchView } from './openingBatchContract'

const scenario = vi.hoisted(() => ({ report: vi.fn() }))
vi.mock('./openingBatchApi', async (original) => ({
  ...(await original<typeof import('./openingBatchApi')>()),
  fetchCariOpeningBatchQueue: vi.fn(), fetchCariOpeningBatchForReview: vi.fn(), fetchCariOpeningBatchLines: vi.fn(),
  decideCariOpeningBatch: vi.fn(), fetchCariOpeningBatchPendingLines: vi.fn(), excludeCariOpeningBatchLines: vi.fn(),
}))
vi.mock('../shell/shellContext', () => ({
  useShellState: () => ({ sessionEpoch: 1, routeEntryGeneration: 1,
    activeContext: { userId: 'SENTETIK-approver', companyId: COMPANY, scopeMode: 'single', capabilities: [] } }),
}))
vi.mock('../shell/shellState', () => ({ contextKey: () => ['SENTETIK-a'], contextKeyString: (key: readonly string[]) => key[0] }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ generation: 1 }), report: scenario.report }) }))

const COMPANY = '11111111-1111-4111-8111-111111111111'
const BATCH = '44444444-5555-4666-8777-888888888888'
const SHA = 'e'.repeat(64)
const CONFLICT = '55555555-6666-4777-8888-999999999999'
const waiting: CariOpeningBatchView = {
  batchId: BATCH, status: 'Submitted', fileName: 'SENTETIK-cari.csv', contentSha256: SHA, lineCount: 3, groupCount: 2,
  createCount: 1, linkCount: 1, mapCount: 0, warningCount: 1, submittedBy: 'SENTETIK-preparer', submittedAtUtc: '2026-12-03T08:00:00Z',
  decidedBy: null, decidedAtUtc: null, decisionReason: null, version: 1, appliedLines: 0, excludedLines: 0, applyFailureCode: null,
}
const approvedPart: CariOpeningBatchView = { ...waiting, status: 'Approved', decidedBy: 'SENTETIK-first-approver',
  decidedAtUtc: '2026-12-03T09:00:00Z', version: 2, appliedLines: 1 }
const pendingLines: CariOpeningBatchPendingLines = { batchId: BATCH, version: 2, items: [
  { lineNumber: 3, sourceSystem: 'SENTETIK-ESKI', sourceId: 'C-2', legalName: 'SENTETIK İkinci Ltd.', taxIdentityNumber: '9876543217',
    action: 'Link', blocks: [{ field: 'taxId', code: 'account_exists', conflictPartyId: CONFLICT, conflictPartyCode: 'CAR-990301' }] },
  { lineNumber: 4, sourceSystem: 'SENTETIK-ESKI', sourceId: 'C-3', legalName: 'SENTETIK Üçüncü Ltd.', taxIdentityNumber: null,
    action: 'Create', blocks: [] },
] }
const clients: QueryClient[] = []

function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  clients.push(client)
  render(<QueryClientProvider client={client}><MemoryRouter><CariOpeningBatchApprovalPage /></MemoryRouter></QueryClientProvider>)
  return userEvent.setup()
}

beforeEach(() => {
  scenario.report.mockReset()
  vi.mocked(fetchCariOpeningBatchQueue).mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [waiting] } })
  vi.mocked(fetchCariOpeningBatchForReview).mockReset().mockResolvedValue({ type: 'ok-single', data: waiting })
  vi.mocked(fetchCariOpeningBatchLines).mockReset().mockResolvedValue({ type: 'ok-single', data: { batchId: BATCH, version: 1, total: 3,
    offset: 0, items: [{ lineNumber: 2, sourceSystem: 'SENTETIK-ESKI', sourceId: 'C-1', integrationCode: 'SENTETIK-ENT', partyKind: 'Company',
      legalName: 'SENTETIK Birinci A.Ş.', taxIdentityNumber: '1234567890', foreignCountryCode: null, roles: ['Customer', 'Supplier'],
      action: 'Map', partyCode: 'CAR-990101', state: 'Pending', warnings: ['roles_added'] }] } })
  vi.mocked(decideCariOpeningBatch).mockReset()
  vi.mocked(excludeCariOpeningBatchLines).mockReset()
  vi.mocked(fetchCariOpeningBatchPendingLines).mockReset().mockResolvedValue({ type: 'ok-single', data: pendingLines })
})
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()) })

describe('CariOpeningBatchApprovalPage (P2-c approver queue)', () => {
  it('says so when nothing is waiting and reports a 403 queue read to the auth boundary', async () => {
    vi.mocked(fetchCariOpeningBatchQueue).mockResolvedValueOnce({ type: 'ok-single', data: { items: [] } })
    mount()
    expect(await screen.findByText('Onay bekleyen cari açılış dosyası yok.')).toBeTruthy()
    cleanup()
    vi.mocked(fetchCariOpeningBatchQueue).mockResolvedValueOnce({ type: 'http', status: 403 })
    mount()
    await waitFor(() => expect(scenario.report).toHaveBeenCalledWith(403, { generation: 1 }))
  })

  it('opens a waiting batch on the review route with its plan lines and approves it at the shown version and hash', async () => {
    vi.mocked(decideCariOpeningBatch).mockResolvedValue({ type: 'applied', replayed: false, response: {
      batch: { ...waiting, status: 'Approved', decidedBy: 'SENTETIK-approver', decidedAtUtc: '2026-12-03T09:00:00Z', version: 2,
        appliedLines: 3 }, appliedLines: 3, totalLines: 3 } })
    const user = mount()
    await user.click(await screen.findByRole('button', { name: 'İncele' }))
    expect(fetchCariOpeningBatchForReview).toHaveBeenCalledWith(COMPANY, BATCH, expect.any(AbortSignal))
    expect(await screen.findByText('SENTETIK Birinci A.Ş.')).toBeTruthy()
    expect(screen.getByText('Mevcut hesaba eşle')).toBeTruthy()
    expect(screen.getByText('Mevcut hesaba dosyadaki eksik roller eklenir.')).toBeTruthy()
    expect(vi.mocked(fetchCariOpeningBatchLines).mock.calls[0].slice(1, 4)).toEqual([BATCH, true, 0])
    await user.click(screen.getByRole('button', { name: 'Partiyi onayla ve carileri aç' }))
    expect(await screen.findByText('Parti onaylandı; 3 satır carilere eşlendi.')).toBeTruthy()
    const [company, batchId, decision, key] = vi.mocked(decideCariOpeningBatch).mock.calls[0]
    expect([company, batchId, decision]).toEqual([COMPANY, BATCH, { approve: true, expectedVersion: 1, contentSha256: SHA, reason: null }])
    expect(key).toMatch(/^[0-9a-f-]{36}$/)
    await waitFor(() => expect(fetchCariOpeningBatchQueue).toHaveBeenCalledTimes(2))
  })

  it('shows a self decision and a stale plan as the owner refusals, with the lines the stale plan names', async () => {
    vi.mocked(decideCariOpeningBatch)
      .mockResolvedValueOnce({ type: 'failed', status: 409, code: 'counterparty_opening_batch_self_decision', replayed: false, issues: [] })
      .mockResolvedValueOnce({ type: 'failed', status: 409, code: 'counterparty_opening_batch_stale', replayed: false,
        issues: [{ lineNumber: 3, field: 'taxId', code: 'account_exists' }] })
    const user = mount()
    await user.click(await screen.findByRole('button', { name: 'İncele' }))
    await user.click(await screen.findByRole('button', { name: 'Partiyi onayla ve carileri aç' }))
    expect(await screen.findByText('Kendi gönderdiğiniz partiye karar veremezsiniz.')).toBeTruthy()
    await user.click(screen.getByRole('button', { name: 'Partiyi onayla ve carileri aç' }))
    expect(await screen.findByText(/bazı satırların planı değişti/)).toBeTruthy()
    expect(screen.getByRole('table', { name: 'Engel olan satırlar' }).textContent).toContain('Cari onaydan sonra bu şirkete bağlandı.')
    expect(scenario.report).not.toHaveBeenCalled()
  })

  it('continues a partly applied approval at the approved version', async () => {
    vi.mocked(fetchCariOpeningBatchQueue).mockResolvedValue({ type: 'ok-single', data: { items: [approvedPart] } })
    vi.mocked(fetchCariOpeningBatchForReview).mockResolvedValue({ type: 'ok-single', data: approvedPart })
    vi.mocked(decideCariOpeningBatch).mockResolvedValue({ type: 'applied', replayed: false, response: {
      batch: { ...approvedPart, appliedLines: 3 }, appliedLines: 3, totalLines: 3 } })
    const user = mount()
    expect(await screen.findByText('Uygulama tamamlanmadı')).toBeTruthy()
    await user.click(screen.getByRole('button', { name: 'İncele' }))
    expect(await screen.findByText(/3 satırın 1 tanesi carilere eşlendi/)).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Partiyi reddet' })).toBeNull()
    await user.click(screen.getByRole('button', { name: 'Uygulamayı sürdür' }))
    expect(await screen.findByText('Parti onaylandı; 3 satır carilere eşlendi.')).toBeTruthy()
    expect(vi.mocked(decideCariOpeningBatch).mock.calls[0][2]).toEqual({ approve: true, expectedVersion: 2, contentSha256: SHA, reason: null })
  })

  it('excludes a selected pending line with a reason and resends a lost answer with the same key', async () => {
    vi.mocked(fetchCariOpeningBatchQueue).mockResolvedValue({ type: 'ok-single', data: { items: [approvedPart] } })
    vi.mocked(fetchCariOpeningBatchForReview).mockResolvedValue({ type: 'ok-single', data: approvedPart })
    vi.mocked(excludeCariOpeningBatchLines)
      .mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
      .mockResolvedValueOnce({ type: 'applied', replayed: true, response: {
        batch: { ...approvedPart, version: 3, appliedLines: 2, excludedLines: 1 }, appliedLines: 2, totalLines: 2 } })
    const user = mount()
    await user.click(await screen.findByRole('button', { name: 'İncele' }))
    const table = await screen.findByRole('table', { name: 'Eşlenmemiş satırlar' })
    expect(table.textContent).toContain('Cari onaydan sonra bu şirkete bağlandı.')
    expect(table.textContent).toContain('Engel görünmüyor')
    // The block names the visible card it meets; a line nothing blocks cannot be selected.
    expect(screen.getByRole('link', { name: 'Çakışan kart CAR-990301' }).getAttribute('href')).toBe(`/cari/${CONFLICT}`)
    expect((screen.getByRole('checkbox', { name: 'Satır 4 seç' }) as HTMLInputElement).disabled).toBe(true)
    expect((screen.getByRole('checkbox', { name: 'Satır 3 seç' }) as HTMLInputElement).disabled).toBe(false)
    await user.click(screen.getByRole('button', { name: 'Seçili satırları çıkar ve kalanı uygula' }))
    expect(screen.getByText('Çıkarmak için en az bir satır seçin ve gerekçe yazın.')).toBeTruthy()
    expect(excludeCariOpeningBatchLines).not.toHaveBeenCalled()
    await user.click(screen.getByRole('checkbox', { name: 'Satır 3 seç' }))
    await user.type(screen.getByLabelText('Çıkarma gerekçesi'), ' SENTETIK elle çözülecek ')
    await user.click(screen.getByRole('button', { name: 'Seçili satırları çıkar ve kalanı uygula' }))
    await user.click(await screen.findByRole('button', { name: 'Aynı anahtarla yeniden gönder' }))
    expect(await screen.findByText(/1 satır gerekçeyle çıkarıldı; 2 satır carilere eşli\./)).toBeTruthy()
    const [first, second] = vi.mocked(excludeCariOpeningBatchLines).mock.calls
    expect([first[0], first[1], first[2]]).toEqual([COMPANY, BATCH,
      { expectedVersion: 2, contentSha256: SHA, lineNumbers: [3], reason: 'SENTETIK elle çözülecek' }])
    expect(second[3]).toBe(first[3])
  })

  it('rejects with the typed reason', async () => {
    vi.mocked(decideCariOpeningBatch).mockResolvedValue({ type: 'applied', replayed: false, response: {
      batch: { ...waiting, status: 'Rejected', decidedBy: 'SENTETIK-approver', decidedAtUtc: '2026-12-03T09:00:00Z',
        decisionReason: 'SENTETIK yanlış dosya', version: 2 }, appliedLines: 0, totalLines: 3 } })
    const user = mount()
    await user.click(await screen.findByRole('button', { name: 'İncele' }))
    await user.type(await screen.findByLabelText('Ret gerekçesi'), '  SENTETIK yanlış dosya ')
    await user.click(screen.getByRole('button', { name: 'Partiyi reddet' }))
    expect(await screen.findByText(/Parti reddedildi; hiçbir cari açılmadı/)).toBeTruthy()
    expect(vi.mocked(decideCariOpeningBatch).mock.calls[0][2])
      .toEqual({ approve: false, expectedVersion: 1, contentSha256: SHA, reason: 'SENTETIK yanlış dosya' })
  })
})
