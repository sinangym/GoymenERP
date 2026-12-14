import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { CariOpeningBatchPage } from './CariOpeningBatchPage'
import { CariOpeningBatchStatusPage } from './CariOpeningBatchStatusPage'
import { fetchCariOpeningBatch, fetchCariOpeningBatchLines, previewCariOpeningBatch, submitCariOpeningBatch } from './openingBatchApi'
import type { CariOpeningBatchPreview, CariOpeningBatchView } from './openingBatchContract'
import { CARI_OPENING_TEXT } from './openingBatchText'

const scenario = vi.hoisted(() => ({ companyId: '11111111-1111-4111-8111-111111111111' as string | null, report: vi.fn() }))
vi.mock('./openingBatchApi', async (original) => ({
  ...(await original<typeof import('./openingBatchApi')>()),
  previewCariOpeningBatch: vi.fn(),
  submitCariOpeningBatch: vi.fn(),
  fetchCariOpeningBatch: vi.fn(),
  fetchCariOpeningBatchLines: vi.fn(),
  readCariFileAsBase64: vi.fn().mockResolvedValue('U0VOVEVUSUs='),
}))
vi.mock('../shell/shellContext', () => ({
  useShellState: () => ({ sessionEpoch: 1, routeEntryGeneration: 1,
    activeContext: scenario.companyId === null ? null : { userId: 'SENTETIK-actor', companyId: scenario.companyId, scopeMode: 'single', capabilities: [] } }),
}))
vi.mock('../shell/shellState', () => ({ contextKey: () => ['SENTETIK-a'], contextKeyString: (key: readonly string[]) => key[0] }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ generation: 1 }), report: scenario.report }) }))

const SHA = 'd'.repeat(64)
const BATCH = '44444444-5555-4666-8777-888888888888'

function preview(issues: CariOpeningBatchPreview['issues'] = []): CariOpeningBatchPreview {
  return { fileName: 'SENTETIK-cari.csv', contentSha256: SHA, lineCount: 3, groupCount: 2, createCount: 1, linkCount: 1, mapCount: 0,
    issues, warnings: [{ lineNumber: 3, field: 'legalName', code: 'legal_name_differs', partyCode: 'CAR-990101' }] }
}

const stored: CariOpeningBatchView = {
  batchId: BATCH, status: 'Submitted', fileName: 'SENTETIK-cari.csv', contentSha256: SHA, lineCount: 3, groupCount: 2,
  createCount: 1, linkCount: 1, mapCount: 0, warningCount: 1, submittedBy: 'SENTETIK-actor', submittedAtUtc: '2026-12-03T08:00:00Z',
  decidedBy: null, decidedAtUtc: null, decisionReason: null, version: 1, appliedLines: 0, excludedLines: 0, applyFailureCode: null,
}

async function chooseAndPreview() {
  const user = userEvent.setup()
  render(<MemoryRouter><CariOpeningBatchPage /></MemoryRouter>)
  await user.upload(screen.getByLabelText('Cari açılış dosyası (CSV)'), new File(['x'], 'SENTETIK-cari.csv', { type: 'text/csv' }))
  await user.click(screen.getByRole('button', { name: 'Önizle' }))
  return user
}

const clients: QueryClient[] = []

beforeEach(() => {
  scenario.companyId = '11111111-1111-4111-8111-111111111111'
  scenario.report.mockReset()
  vi.mocked(previewCariOpeningBatch).mockReset()
  vi.mocked(submitCariOpeningBatch).mockReset()
  vi.mocked(fetchCariOpeningBatch).mockReset()
  vi.mocked(fetchCariOpeningBatchLines).mockReset()
})
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()) })

describe('CariOpeningBatchPage (P2-c upload)', () => {
  it('needs one authorized company and a chosen file before any request', async () => {
    scenario.companyId = null
    render(<MemoryRouter><CariOpeningBatchPage /></MemoryRouter>)
    expect(screen.getByRole('alert').textContent).toContain('tek şirket')
    cleanup()
    scenario.companyId = '11111111-1111-4111-8111-111111111111'
    const user = userEvent.setup()
    render(<MemoryRouter><CariOpeningBatchPage /></MemoryRouter>)
    await user.click(screen.getByRole('button', { name: 'Önizle' }))
    expect(screen.getByRole('alert').textContent).toBe('Bir dosya seçin.')
    expect(previewCariOpeningBatch).not.toHaveBeenCalled()
  })

  it('shows the plan, the blocking issues and the warnings and keeps submit closed while an issue remains', async () => {
    vi.mocked(previewCariOpeningBatch).mockResolvedValue({ type: 'previewed',
      preview: preview([{ lineNumber: 2, field: 'taxId', code: 'tax_identity_placeholder' }]) })
    await chooseAndPreview()
    expect(await screen.findByText('Yer tutucu vergi kimliği (1111111111 gibi) kabul edilmez.')).toBeTruthy()
    expect(screen.getByText('Dosyadaki unvan mevcut cariden farklı; mevcut unvan korunur.')).toBeTruthy()
    expect(screen.getByText('CAR-990101')).toBeTruthy()
    expect((screen.getByRole('button', { name: 'Onaya gönder' }) as HTMLButtonElement).disabled).toBe(true)
    expect(previewCariOpeningBatch).toHaveBeenCalledWith('11111111-1111-4111-8111-111111111111',
      { fileName: 'SENTETIK-cari.csv', contentBase64: 'U0VOVEVUSUs=' })
  })

  it('submits a clean preview bound to its hash and links the stored batch', async () => {
    vi.mocked(previewCariOpeningBatch).mockResolvedValue({ type: 'previewed', preview: preview() })
    vi.mocked(submitCariOpeningBatch).mockResolvedValue({ type: 'applied', response: stored, replayed: false })
    const user = await chooseAndPreview()
    expect(await screen.findByText('Sorun yok; dosya onaya gönderilebilir.')).toBeTruthy()
    await user.click(screen.getByRole('button', { name: 'Onaya gönder' }))
    expect(await screen.findByRole('heading', { name: 'Dosya onaya gönderildi' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Parti durumunu aç' }).getAttribute('href')).toBe(`/cari/acilis/partiler/${BATCH}`)
    const [, file, hash, key] = vi.mocked(submitCariOpeningBatch).mock.calls[0]
    expect(file.contentBase64).toBe('U0VOVEVUSUs=')
    expect(hash).toBe(SHA)
    expect(key).toMatch(/^[0-9a-f-]{36}$/)
  })

  it('resends a lost answer with the same key and the same bytes', async () => {
    vi.mocked(previewCariOpeningBatch).mockResolvedValue({ type: 'previewed', preview: preview() })
    vi.mocked(submitCariOpeningBatch)
      .mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
      .mockResolvedValueOnce({ type: 'applied', response: stored, replayed: true })
    const user = await chooseAndPreview()
    await user.click(await screen.findByRole('button', { name: 'Onaya gönder' }))
    await user.click(await screen.findByRole('button', { name: 'Yeniden gönder' }))
    await waitFor(() => expect(submitCariOpeningBatch).toHaveBeenCalledTimes(2))
    const [first, second] = vi.mocked(submitCariOpeningBatch).mock.calls
    expect(second[3]).toBe(first[3])
    expect(second[1]).toEqual(first[1])
    expect(await screen.findByText('Bu dosya daha önce gönderilmişti; ikinci kez kaydedilmedi, kayıtlı parti gösteriliyor.')).toBeTruthy()
  })

  it('an unknown preview names the preview button, not a resend that is not on the screen (#1381 review)', async () => {
    vi.mocked(previewCariOpeningBatch).mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
    await chooseAndPreview()
    expect(await screen.findByText(CARI_OPENING_TEXT.previewUnknown)).toBeTruthy()
    expect(screen.queryByText(CARI_OPENING_TEXT.unknownOutcome)).toBeNull()
    expect(screen.queryByRole('button', { name: CARI_OPENING_TEXT.resendAction })).toBeNull()
    expect(screen.getByRole('button', { name: 'Önizle' })).toBeTruthy()
    expect(submitCariOpeningBatch).not.toHaveBeenCalled()
  })

  it('shows the server refusal and its refused lines, and reports 403 to the auth boundary', async () => {
    vi.mocked(previewCariOpeningBatch).mockResolvedValue({ type: 'previewed', preview: preview() })
    vi.mocked(submitCariOpeningBatch).mockResolvedValueOnce({ type: 'failed', status: 422, code: 'counterparty_opening_batch_has_issues',
      replayed: false, issues: [{ lineNumber: 2, field: 'sourceId', code: 'source_already_loaded' }] })
    const user = await chooseAndPreview()
    await user.click(await screen.findByRole('button', { name: 'Onaya gönder' }))
    expect(await screen.findByText('Dosyada düzeltilmesi gereken satırlar var; hiçbir şey kaydedilmedi.')).toBeTruthy()
    expect(screen.getByText('Bu kaynak kaydı daha önce yüklendi.')).toBeTruthy()

    vi.mocked(previewCariOpeningBatch).mockResolvedValueOnce({ type: 'refused', status: 403, code: null })
    await user.click(screen.getByRole('button', { name: 'Önizle' }))
    expect(await screen.findByText('Bu işlem için yetkiniz yok.')).toBeTruthy()
    expect(scenario.report).toHaveBeenCalledWith(403, { generation: 1 })
  })
})

describe('CariOpeningBatchStatusPage (P2-c preparer read)', () => {
  function mount() {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
    clients.push(client)
    render(<QueryClientProvider client={client}><MemoryRouter initialEntries={[`/cari/acilis/partiler/${BATCH}`]}>
      <Routes><Route path="/cari/acilis/partiler/:batchId" element={<CariOpeningBatchStatusPage />} /></Routes>
    </MemoryRouter></QueryClientProvider>)
    return userEvent.setup()
  }

  it('shows the stored facts and pages the preparer lines', async () => {
    vi.mocked(fetchCariOpeningBatch).mockResolvedValue({ type: 'ok-single', data: stored })
    vi.mocked(fetchCariOpeningBatchLines).mockResolvedValue({ type: 'ok-single', data: { batchId: BATCH, version: 1, total: 3, offset: 0,
      items: [{ lineNumber: 2, sourceSystem: 'SENTETIK-ESKI', sourceId: 'C-1', integrationCode: null, partyKind: 'Company',
        legalName: 'SENTETIK Ticaret A.Ş.', taxIdentityNumber: null, foreignCountryCode: 'DE', roles: ['Customer'], action: 'Create',
        partyCode: null, state: 'Pending', warnings: [] }] } })
    mount()
    expect(await screen.findByText('SENTETIK Ticaret A.Ş.')).toBeTruthy()
    expect(screen.getByText('Yurt dışı vergi kimliği (DE)')).toBeTruthy()
    expect(screen.getByText('Yeni cari')).toBeTruthy()
    expect(screen.getByText('3 satırdan 1–1')).toBeTruthy()
    expect(fetchCariOpeningBatch).toHaveBeenCalledWith('11111111-1111-4111-8111-111111111111', BATCH, expect.anything())
    expect(vi.mocked(fetchCariOpeningBatchLines).mock.calls[0].slice(1, 4)).toEqual([BATCH, false, 0])
  })

  it('reports a 403 batch read to the auth boundary', async () => {
    vi.mocked(fetchCariOpeningBatch).mockResolvedValue({ type: 'http', status: 403 })
    mount()
    await waitFor(() => expect(scenario.report).toHaveBeenCalledWith(403, { generation: 1 }))
    expect(fetchCariOpeningBatchLines).not.toHaveBeenCalled()
  })
})
