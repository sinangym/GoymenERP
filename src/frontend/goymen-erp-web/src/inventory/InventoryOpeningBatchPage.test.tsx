import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InventoryOpeningBatchPage } from './InventoryOpeningBatchPage'
import { previewOpeningBatch, submitOpeningBatch } from './openingBatchApi'
import type { OpeningBatchPreview, OpeningBatchView } from './openingBatchContract'
import { OPENING_BATCH_TEXT } from './openingBatchText'

const scenario = vi.hoisted(() => ({ companyId: '11111111-1111-4111-8111-111111111111' as string | null, report: vi.fn() }))
vi.mock('./openingBatchApi', async (original) => ({
  ...(await original<typeof import('./openingBatchApi')>()),
  previewOpeningBatch: vi.fn(),
  submitOpeningBatch: vi.fn(),
  readFileAsBase64: vi.fn().mockResolvedValue('U0VOVEVUSUs='),
}))
vi.mock('../shell/shellContext', () => ({
  useShellState: () => ({ sessionEpoch: 1, routeEntryGeneration: 1,
    activeContext: scenario.companyId === null ? null : { userId: 'SENTETIK-actor', companyId: scenario.companyId, scopeMode: 'single', capabilities: [] } }),
}))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ generation: 1 }), report: scenario.report }) }))

const SHA = 'd'.repeat(64)
const BATCH = '11111111-2222-4333-8444-555555555555'

function preview(issues: OpeningBatchPreview['issues'] = []): OpeningBatchPreview {
  return { fileName: 'SENTETIK-acilis.csv', contentSha256: SHA, countedOn: '2026-12-31', lineCount: 2, totalKg: '10.500',
    locations: [{ locationCode: 'SENTETIK-HOL', pieces: 2, totalKg: '10.500' }], issues }
}

const stored: OpeningBatchView = {
  batchId: BATCH, status: 'Submitted', fileName: 'SENTETIK-acilis.csv', contentSha256: SHA, countedOn: '2026-12-31',
  lineCount: 2, totalKg: '10.500', submittedBy: 'SENTETIK-actor', submittedAtUtc: '2026-12-02T17:00:00+00:00',
  decidedBy: null, decidedAtUtc: null, decisionReason: null, version: 1, appliedPieces: 0, excludedPieces: 0, applyFailureCode: null,
}

async function chooseAndPreview() {
  const user = userEvent.setup()
  render(<MemoryRouter><InventoryOpeningBatchPage /></MemoryRouter>)
  await user.upload(screen.getByLabelText('Açılış sayım dosyası (CSV)'), new File(['x'], 'SENTETIK-acilis.csv', { type: 'text/csv' }))
  await user.type(screen.getByLabelText('Sayım tarihi'), '2026-12-31')
  await user.click(screen.getByRole('button', { name: 'Önizle' }))
  return user
}

beforeEach(() => {
  scenario.companyId = '11111111-1111-4111-8111-111111111111'
  scenario.report.mockReset()
  vi.mocked(previewOpeningBatch).mockReset()
  vi.mocked(submitOpeningBatch).mockReset()
})
afterEach(() => cleanup())

describe('InventoryOpeningBatchPage (P2-b upload)', () => {
  it('needs one authorized company', () => {
    scenario.companyId = null
    render(<MemoryRouter><InventoryOpeningBatchPage /></MemoryRouter>)
    expect(screen.getByRole('alert').textContent).toContain('tek şirket')
  })

  it('refuses to preview without a file and a date, before any request', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><InventoryOpeningBatchPage /></MemoryRouter>)
    await user.click(screen.getByRole('button', { name: 'Önizle' }))
    expect(screen.getByRole('alert').textContent).toBe('Bir dosya ve geçerli bir sayım tarihi seçin.')
    expect(previewOpeningBatch).not.toHaveBeenCalled()
  })

  it('shows the per-line issues and keeps submit closed while any remains', async () => {
    vi.mocked(previewOpeningBatch).mockResolvedValue({ type: 'previewed', preview: preview([{ lineNumber: 3, field: 'labelCode', code: 'label_code_taken' }]) })
    await chooseAndPreview()
    expect(await screen.findByText('Etiket kodu başka bir etikette kullanılıyor.')).toBeTruthy()
    expect(screen.getByText('Etiket kodu')).toBeTruthy()
    expect((screen.getByRole('button', { name: 'Onaya gönder' }) as HTMLButtonElement).disabled).toBe(true)
    expect(previewOpeningBatch).toHaveBeenCalledWith('11111111-1111-4111-8111-111111111111',
      { fileName: 'SENTETIK-acilis.csv', countedOn: '2026-12-31', contentBase64: 'U0VOVEVUSUs=' })
  })

  it('lists every line missing its piece count once, by its line number, and keeps submit closed (AG-020)', async () => {
    vi.mocked(previewOpeningBatch).mockResolvedValue({ type: 'previewed', preview: preview([
      { lineNumber: 2, field: 'pieceCount', code: 'piece_count_required' },
      { lineNumber: 4, field: 'labelCode', code: 'label_code_taken' },
      { lineNumber: 5, field: 'pieceCount', code: 'piece_count_required' },
    ]) })
    await chooseAndPreview()
    const table = await screen.findByRole('table', { name: OPENING_BATCH_TEXT.issuesTitle })
    const rows = Array.from(table.querySelectorAll('tbody tr')).map((row) => Array.from(row.querySelectorAll('td')).map((cell) => cell.textContent))
    const missing = rows.filter((cells) => cells[2] === 'Bu ürün kg ile birlikte adetle de sayılır; adet zorunlu.')
    expect(missing.map((cells) => cells[0])).toEqual(['2', '5'])
    expect(rows).toHaveLength(3)
    expect((screen.getByRole('button', { name: 'Onaya gönder' }) as HTMLButtonElement).disabled).toBe(true)
  })

  it('submits a clean preview bound to its hash and links the stored batch', async () => {
    vi.mocked(previewOpeningBatch).mockResolvedValue({ type: 'previewed', preview: preview() })
    vi.mocked(submitOpeningBatch).mockResolvedValue({ type: 'applied', response: stored, replayed: false })
    const user = await chooseAndPreview()
    expect(await screen.findByText('Sorun yok; dosya onaya gönderilebilir.')).toBeTruthy()
    expect(screen.getByText('SENTETIK-HOL')).toBeTruthy()
    await user.click(screen.getByRole('button', { name: 'Onaya gönder' }))
    expect(await screen.findByRole('heading', { name: 'Dosya onaya gönderildi' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Parti durumunu aç' }).getAttribute('href')).toBe(`/stok/acilis/toplu/${BATCH}`)
    const [, file, hash, key] = vi.mocked(submitOpeningBatch).mock.calls[0]
    expect(file.contentBase64).toBe('U0VOVEVUSUs=')
    expect(hash).toBe(SHA)
    expect(key).toMatch(/^[0-9a-f-]{36}$/)
  })

  it('an unknown preview names the preview button, not a resend that is not on the screen', async () => {
    vi.mocked(previewOpeningBatch).mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
    await chooseAndPreview()
    expect(await screen.findByText(OPENING_BATCH_TEXT.previewUnknown)).toBeTruthy()
    expect(screen.queryByText(OPENING_BATCH_TEXT.unknownOutcome)).toBeNull()
    expect(screen.queryByRole('button', { name: OPENING_BATCH_TEXT.resendAction })).toBeNull()
    expect(screen.getByRole('button', { name: 'Önizle' })).toBeTruthy()
    expect(submitOpeningBatch).not.toHaveBeenCalled()
  })

  it('resends a lost answer with the same key and the same bytes', async () => {
    vi.mocked(previewOpeningBatch).mockResolvedValue({ type: 'previewed', preview: preview() })
    vi.mocked(submitOpeningBatch)
      .mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
      .mockResolvedValueOnce({ type: 'applied', response: stored, replayed: true })
    const user = await chooseAndPreview()
    await user.click(await screen.findByRole('button', { name: 'Onaya gönder' }))
    await user.click(await screen.findByRole('button', { name: 'Yeniden gönder' }))
    await waitFor(() => expect(submitOpeningBatch).toHaveBeenCalledTimes(2))
    const [first, second] = vi.mocked(submitOpeningBatch).mock.calls
    expect(second[3]).toBe(first[3])
    expect(second[1]).toEqual(first[1])
    expect(await screen.findByText('Bu dosya daha önce gönderilmişti; ikinci kez kaydedilmedi, kayıtlı parti gösteriliyor.')).toBeTruthy()
  })

  it('shows the server refusal and its refused lines, and reports 403 to the auth boundary', async () => {
    vi.mocked(previewOpeningBatch).mockResolvedValue({ type: 'previewed', preview: preview() })
    vi.mocked(submitOpeningBatch).mockResolvedValueOnce({ type: 'failed', status: 422, code: 'inventory_opening_batch_has_issues', replayed: false,
      issues: [{ lineNumber: 2, field: 'sourceId', code: 'source_already_loaded' }] })
    const user = await chooseAndPreview()
    await user.click(await screen.findByRole('button', { name: 'Onaya gönder' }))
    expect(await screen.findByText('Dosyada düzeltilmesi gereken satırlar var; hiçbir şey kaydedilmedi.')).toBeTruthy()
    expect(screen.getByText('Bu kaynak kaydı daha önce yüklendi.')).toBeTruthy()

    vi.mocked(previewOpeningBatch).mockResolvedValueOnce({ type: 'refused', status: 403, code: null })
    await user.click(screen.getByRole('button', { name: 'Önizle' }))
    expect(await screen.findByText('Bu işlem için yetkiniz yok.')).toBeTruthy()
    expect(scenario.report).toHaveBeenCalledWith(403, { generation: 1 })
  })
})
