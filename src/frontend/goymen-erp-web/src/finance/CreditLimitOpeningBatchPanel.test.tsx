import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { CreditLimitOpeningBatchPanel } from './CreditLimitOpeningBatchPanel'
import { CREDIT_LIMIT_OPENING_TEXT as T } from './CreditLimitOpeningBatchText'
import {
  approvedView,
  CLO_BATCH,
  jsonOk,
  openingLines,
  openingPreview,
  openingView,
  problemOf,
} from './creditLimitOpeningFixtures'

// Synthetic consumer tests (YOL-D76), NOT_ENV: they prove neither real grants nor a real browser, API or SQL.
const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', async (original) => ({
  ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => ({ routeEntryGeneration: 0 }),
}))

const COMPANY = '11111111-2222-4333-8444-555555555555'

interface Call { readonly url: string; readonly method: string; readonly key: string | undefined; readonly body: unknown }

function serve(answer: (call: Call) => Response | Promise<Response>) {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    const headers = (init.headers ?? {}) as Record<string, string>
    const call: Call = { url, method: init.method ?? 'GET', key: headers['Idempotency-Key'],
      body: typeof init.body === 'string' ? JSON.parse(init.body) : null }
    calls.push(call)
    return answer(call)
  }))
  return calls
}

let clients: QueryClient[] = []

function renderPanel(canPrepare: boolean, canApprove: boolean) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  clients.push(client)
  return render(<QueryClientProvider client={client}>
    <CreditLimitOpeningBatchPanel companyId={COMPANY} namespace="SENTETIK-ns" canPrepare={canPrepare} canApprove={canApprove} />
  </QueryClientProvider>)
}

async function chooseFile() {
  const input = screen.getByLabelText(T.fileLabel) as HTMLInputElement
  await userEvent.upload(input, new File(['partyCode,cariUnvan,calismaSekli,currencyCode,creditLimit,belirleyen,gerekce\n'],
    'SENTETIK-limit.csv', { type: 'text/csv' }))
}

beforeEach(() => {
  boundary.report.mockClear()
})

afterEach(() => {
  cleanup()
  clients.forEach((client) => client.clear())
  clients = []
  vi.unstubAllGlobals()
})

describe('kredi limiti açılış dosyası paneli', () => {
  it('shows nothing without either capability', () => {
    serve(() => jsonOk({}))
    const { container } = renderPanel(false, false)
    expect(container.innerHTML).toBe('')
  })

  it('previews the file, shows the server totals and warnings, and submits it once under one key', async () => {
    const calls = serve((call) => call.url.endsWith('/preview') ? jsonOk(openingPreview()) : jsonOk(openingView(), 201))
    renderPanel(true, false)
    await chooseFile()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    expect(await screen.findByText('2500.50')).toBeTruthy()
    expect(screen.getByText(T.noIssues)).toBeTruthy()
    expect(screen.getByText('Limit 0: limit tanımsız kalır, kayıt yazılmaz.')).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.submitAction }))
    expect(await screen.findByText(T.submittedTitle)).toBeTruthy()
    const submit = calls.filter((call) => call.method === 'POST' && !call.url.endsWith('/preview'))
    expect(submit).toHaveLength(1)
    expect(submit[0].key).toMatch(/^[0-9a-f-]{36}$/)
    expect(submit[0].body).toMatchObject({ fileName: 'SENTETIK-limit.csv', expectedContentSha256: 'a'.repeat(64) })
  })

  it('names a refused preview and keeps the same key when the submit outcome is unknown', async () => {
    let first = true
    const calls = serve((call) => {
      if (call.url.endsWith('/preview')) {
        if (first) { first = false; return problemOf(400, 'credit_limit_opening_batch_header_invalid') }
        return jsonOk(openingPreview())
      }
      return new Response(null, { status: 503 })
    })
    renderPanel(true, false)
    await chooseFile()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    expect(await screen.findByText('Başlık satırı şablonla birebir aynı değil (7 kolon).')).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.submitAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.resendAction }))
    await waitFor(() => expect(calls.filter((call) => call.method === 'POST' && !call.url.endsWith('/preview'))).toHaveLength(2))
    const keys = calls.filter((call) => call.method === 'POST' && !call.url.endsWith('/preview')).map((call) => call.key)
    expect(keys[0]).toBe(keys[1])
  })

  it('shows the empty queue and reports a forbidden queue to the shell', async () => {
    serve(() => jsonOk({ items: [] }))
    renderPanel(false, true)
    expect(await screen.findByText(T.queueEmpty)).toBeTruthy()
    cleanup()
    serve(() => new Response(null, { status: 403 }))
    renderPanel(false, true)
    await waitFor(() => expect(boundary.report).toHaveBeenCalledWith(403, { token: 1 }))
  })

  it('approves the whole file at the version and hash shown, and a rejection needs a reason', async () => {
    const calls = serve((call) => {
      if (call.url.endsWith('/review-queue')) return jsonOk({ items: [openingView()] })
      if (call.url.includes('/review/lines')) return jsonOk(openingLines())
      if (call.url.endsWith('/review')) return jsonOk(openingView())
      if (call.url.endsWith('/decision')) return jsonOk({ batch: approvedView(), appliedLines: 2, totalLines: 2 })
      return new Response(null, { status: 404 })
    })
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await screen.findByRole('button', { name: T.approveAction })
    await userEvent.click(screen.getByRole('button', { name: T.rejectAction }))
    expect(screen.getByText(T.rejectNeedsReason)).toBeTruthy()
    expect(calls.some((call) => call.url.endsWith('/decision'))).toBe(false)
    await userEvent.click(screen.getByRole('button', { name: T.approveAction }))
    expect(await screen.findByText(T.approvedResult(2, 2))).toBeTruthy()
    const decision = calls.find((call) => call.url.endsWith('/decision'))!
    expect(decision.body).toEqual({ approve: true, expectedVersion: 1, contentSha256: 'a'.repeat(64), reason: null })
  })

  it('shows an incomplete approval with its blocked lines and excludes a selected blocked line with a reason', async () => {
    const incomplete = approvedView({ appliedLines: 1, applyFailureCode: 'limit_changed' })
    const calls = serve((call) => {
      if (call.url.endsWith('/review-queue')) return jsonOk({ items: [incomplete] })
      if (call.url.includes('/review/lines')) return jsonOk(openingLines())
      if (call.url.endsWith('/review')) return jsonOk(incomplete)
      if (call.url.endsWith('/pending-lines')) return jsonOk({ batchId: CLO_BATCH, version: 2, items: [{ lineNumber: 3,
        partyCode: 'CAR-000102', legalName: 'SENTETIK BETA', currencyCode: 'EUR', limitAmount: '2000',
        blocks: [{ field: 'partyCode', code: 'limit_changed' }] }] })
      if (call.url.endsWith('/exclusions')) return jsonOk({ batch: approvedView({ appliedLines: 1, excludedLines: 1, version: 3 }),
        appliedLines: 1, totalLines: 1 })
      return new Response(null, { status: 404 })
    })
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    const pending = await screen.findByRole('table', { name: T.pendingTitle })
    expect(within(pending).getByText(/dosya gönderildikten sonra değişti/)).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.excludeAction }))
    expect(screen.getByText(T.excludeNeedsSelection)).toBeTruthy()
    await userEvent.click(screen.getByLabelText(T.selectLine(3)))
    await userEvent.type(screen.getByLabelText(T.excludeReasonLabel), 'SENTETIK neden')
    await userEvent.click(screen.getByRole('button', { name: T.excludeAction }))
    expect(await screen.findByText(T.approvedResult(1, 1))).toBeTruthy()
    const exclusion = calls.find((call) => call.url.endsWith('/exclusions'))!
    expect(exclusion.body).toEqual({ expectedVersion: 2, contentSha256: 'a'.repeat(64), lineNumbers: [3], reason: 'SENTETIK neden' })
  })
})
