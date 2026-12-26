import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { OpeningStockPurposesPanel } from './OpeningStockPurposesPanel'
import { decodeOpeningStockPurposeList, decodeOpeningStockPurposeSetResult } from './openingStockPurposeContract'
import { OPENING_STOCK_PURPOSE_SCREEN_TEXT as P, OPENING_STOCK_CODE_STATUS_TEXT } from './openingJournalText'
import { RECON_ACCOUNT, RECON_BANK, RECON_COMPANY } from './reconciliationTesting'

const shell = vi.hoisted(() => ({ state: { routeEntryGeneration: 1 }, report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell.state }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK-snapshot', report: shell.report }) }))

const item = (patch: Record<string, unknown> = {}) => ({
  mikroCode: 'SENTETIK-KOD-A', amount: '800000', purpose: 'production-input', version: '1', chosenByUserId: RECON_BANK,
  chosenAtUtc: '2026-12-22T09:00:00+00:00', accountId: RECON_ACCOUNT, accountCode: '150.01', status: 'Assigned', ...patch,
})
const missing = item({ mikroCode: 'SENTETIK-KOD-B', amount: '200000', purpose: null, version: '0', chosenByUserId: null,
  chosenAtUtc: null, accountId: null, accountCode: null, status: 'PurposeMissing' })
const list = (patch: Record<string, unknown> = {}) => ({ purposes: ['production-input', 'resale'], items: [item(), missing],
  unattributed: [], ...patch })
const json = (body: unknown, code = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status: code, headers: { 'Content-Type': 'application/json', ...headers } })

function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}><OpeningStockPurposesPanel namespace="SENTETIK-ns" companyId={RECON_COMPANY} /></QueryClientProvider>)
}

beforeEach(() => Object.defineProperty(navigator, 'onLine', { value: true, configurable: true }))
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  shell.report.mockReset()
})

describe('opening stock purposes (YOL-D151)', () => {
  it('decodes the list exactly and refuses a chosen purpose without its version or an unknown purpose', () => {
    expect(decodeOpeningStockPurposeList(list())?.items.map(row => row.status)).toEqual(['Assigned', 'PurposeMissing'])
    expect(decodeOpeningStockPurposeList(list({ items: [item({ version: '0' })] }))).toBeNull()
    expect(decodeOpeningStockPurposeList(list({ items: [item({ purpose: 'SENTETIK-other' })] }))).toBeNull()
    expect(decodeOpeningStockPurposeList(list({ items: [item({ extra: 1 })] }))).toBeNull()
    expect(decodeOpeningStockPurposeList({ ...list(), extra: true })).toBeNull()
    expect(decodeOpeningStockPurposeSetResult({ items: [] })).toBeNull()
  })

  it('sends only the changed codes with the version seen, one key, and reloads', async () => {
    const calls: { url: string; init?: RequestInit }[] = []
    vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
      calls.push({ url, init })
      if (init?.method === 'POST') {
        return json({ items: [{ mikroCode: 'SENTETIK-KOD-B', purpose: 'resale', version: '1', chosenByUserId: RECON_BANK,
          chosenAtUtc: '2026-12-22T10:00:00+00:00' }] })
      }
      return json(list())
    }))
    mount()
    expect(await screen.findByText(OPENING_STOCK_CODE_STATUS_TEXT.PurposeMissing)).toBeTruthy()
    fireEvent.change(screen.getByLabelText(`${P.purpose} SENTETIK-KOD-B`), { target: { value: 'resale' } })
    fireEvent.click(screen.getByRole('button', { name: P.save }))
    expect(await screen.findByText(P.saved(1))).toBeTruthy()
    const post = calls.find(call => call.init?.method === 'POST')!
    expect(JSON.parse(String(post.init!.body))).toEqual({ items: [{ mikroCode: 'SENTETIK-KOD-B', purpose: 'resale', expectedVersion: '0' }] })
    expect((post.init!.headers as Record<string, string>)['Idempotency-Key']).toMatch(/^[0-9a-f-]{36}$/)
    await waitFor(() => expect(calls.filter(call => call.init?.method !== 'POST').length).toBeGreaterThanOrEqual(2))
  })

  it('shows a stale version as a conflict and nothing changed as a note, and an empty list as empty', async () => {
    vi.stubGlobal('fetch', vi.fn(async (_url: string, init?: RequestInit) => init?.method === 'POST'
      ? json({ code: 'accounting_version_conflict' }, 409) : json(list())))
    mount()
    fireEvent.click(await screen.findByRole('button', { name: P.save }))
    expect(await screen.findByText(P.nothingChanged)).toBeTruthy()
    fireEvent.change(screen.getByLabelText(`${P.purpose} SENTETIK-KOD-A`), { target: { value: 'resale' } })
    fireEvent.click(screen.getByRole('button', { name: P.save }))
    expect(await screen.findByText(P.conflict)).toBeTruthy()
    cleanup()
    vi.stubGlobal('fetch', vi.fn(async () => json(list({ items: [] }))))
    mount()
    expect(await screen.findByText(P.empty)).toBeTruthy()
  })

  it('reports a 403 to the shell boundary', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json({ status: 403 }, 403)))
    mount()
    await waitFor(() => expect(shell.report).toHaveBeenCalledWith(403, 'SENTETIK-snapshot'))
  })
})
