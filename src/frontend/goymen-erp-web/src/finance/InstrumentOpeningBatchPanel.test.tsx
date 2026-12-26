import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InstrumentOpeningBatchPanel } from './InstrumentOpeningBatchPanel'
import { instrumentOpeningKeyStoreKey } from './InstrumentOpeningBatchHttp'
import { INSTRUMENT_OPENING_TEXT as T } from './InstrumentOpeningBatchText'
import {
  approvedInstrumentView,
  IOB_SHA,
  instrumentLines,
  instrumentPendingLines,
  instrumentPreview,
  instrumentView,
  iobJson,
  iobProblem,
  receivedLine,
  givenLine,
} from './instrumentOpeningFixtures'

// Synthetic consumer tests (P2-f2), NOT_ENV: they prove neither real grants nor a real browser, API or SQL.
const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', async (original) => ({
  ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => ({ routeEntryGeneration: 0 }),
}))

const COMPANY = '11111111-2222-4333-8444-555555555555'
const SESSION = 'SENTETIK-oturum'
const ACTOR = 'SENTETIK-actor'
const SUBMIT_STORE = instrumentOpeningKeyStoreKey({ sessionBinding: SESSION, actorId: ACTOR, companyId: COMPANY }, 'submit')!

interface Call { readonly url: string; readonly method: string; readonly key: string | undefined; readonly body: unknown }

const NOT_LATE = { outcome: 'NotLate', late: false, lastDay: '2027-01-15', periodOpen: null, openingDate: null }

function serve(answer: (call: Call) => Response | Promise<Response>) {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    // kural: the late-transfer notice reads its own route; a normal opening shows nothing and is not counted.
    if (url.includes('/opening-late-transfer')) return iobJson(NOT_LATE)
    const headers = (init.headers ?? {}) as Record<string, string>
    const call: Call = { url, method: init.method ?? 'GET', key: headers['Idempotency-Key'],
      body: typeof init.body === 'string' ? JSON.parse(init.body) : null }
    calls.push(call)
    return answer(call)
  }))
  return calls
}

const submits = (calls: readonly Call[]) => calls.filter((call) => call.method === 'POST' && !call.url.endsWith('/preview'))

let clients: QueryClient[] = []

function renderPanel(canPrepare: boolean, canApprove: boolean) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  clients.push(client)
  return render(<QueryClientProvider client={client}>
    <InstrumentOpeningBatchPanel companyId={COMPANY} namespace="SENTETIK-ns" canPrepare={canPrepare} canApprove={canApprove}
      sessionBinding={SESSION} actorId={ACTOR} />
  </QueryClientProvider>)
}

async function chooseFile() {
  const input = screen.getByLabelText(T.fileLabel) as HTMLInputElement
  await userEvent.upload(input, new File(['sourceSystem,sourceId,direction\n'], 'SENTETIK-cek-senet.csv', { type: 'text/csv' }))
}

/** The approver's routes for one batch; `extra` answers anything else first. */
function approverRoutes(view: Record<string, unknown>, extra: (call: Call) => Response | null = () => null) {
  return (call: Call) => {
    const answered = extra(call)
    if (answered !== null) return answered
    if (call.url.endsWith('/review-queue')) return iobJson({ items: [view] })
    if (call.url.includes('/review/lines')) return iobJson(instrumentLines())
    if (call.url.endsWith('/review')) return iobJson(view)
    return new Response(null, { status: 404 })
  }
}

function stateOf(kind: string): HTMLElement | null {
  return document.querySelector(`[data-state="${kind}"]`)
}

beforeEach(() => {
  boundary.report.mockClear()
  sessionStorage.clear()
})

afterEach(() => {
  cleanup()
  clients.forEach((client) => client.clear())
  clients = []
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('çek/senet açılış dosyası paneli', () => {
  it('shows nothing without either capability', () => {
    serve(() => iobJson({}))
    const { container } = renderPanel(false, false)
    expect(container.innerHTML).toBe('')
  })

  it('previews the file with the server totals per direction, status and currency, and submits it once under one key', async () => {
    const calls = serve((call) => call.url.endsWith('/preview') ? iobJson(instrumentPreview()) : iobJson(instrumentView(), 201))
    renderPanel(true, false)
    expect(screen.queryByRole('combobox')).toBeNull()
    await chooseFile()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    const totals = await screen.findByRole('table', { name: T.totalsTitle })
    expect(within(totals).getByText('15000.50')).toBeTruthy()
    expect(within(totals).getByText('Alınan (müşteri)')).toBeTruthy()
    expect(within(totals).getByText('Portföyde')).toBeTruthy()
    expect(within(totals).getByText('Verilen (kendi)')).toBeTruthy()
    expect(screen.getByText(T.noIssues)).toBeTruthy()
    expect(screen.getByText('Vade açılış tarihinden önce (vadesi geçmiş).')).toBeTruthy()
    expect(calls[0].body).toMatchObject({ fileName: 'SENTETIK-cek-senet.csv' })
    await userEvent.click(screen.getByRole('button', { name: T.submitAction }))
    expect(await screen.findByText(T.submittedTitle)).toBeTruthy()
    expect(submits(calls)).toHaveLength(1)
    expect(submits(calls)[0].key).toMatch(/^[0-9a-f-]{36}$/)
    expect(submits(calls)[0].body).toMatchObject({ fileName: 'SENTETIK-cek-senet.csv', expectedContentSha256: IOB_SHA })
    expect(sessionStorage.getItem(SUBMIT_STORE)).toBeNull()
  })

  it('names a refused header, keeps the same reserved key when the submit outcome is unknown, and releases it on the answer', async () => {
    let previewed = 0
    let submitted = 0
    const calls = serve((call) => {
      if (call.url.endsWith('/preview')) {
        previewed += 1
        return previewed === 1 ? iobProblem(400, 'instrument_opening_batch_header_invalid') : iobJson(instrumentPreview())
      }
      submitted += 1
      return submitted === 1 ? new Response(null, { status: 503 }) : iobJson(instrumentView(), 201)
    })
    renderPanel(true, false)
    await chooseFile()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    expect(await screen.findByText('Başlık satırı şablon v2 ile birebir aynı değil (20 kolon).')).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.submitAction }))
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    const reserved = JSON.parse(sessionStorage.getItem(SUBMIT_STORE) ?? 'null') as { key: string } | null
    expect(reserved?.key).toBe(submits(calls)[0].key)
    await userEvent.click(screen.getByRole('button', { name: T.resendAction }))
    expect(await screen.findByText(T.submittedTitle)).toBeTruthy()
    expect(submits(calls).map((call) => call.key)).toEqual([reserved?.key, reserved?.key])
  })

  it('shows the refused lines of a 422 submit (serial already in use) and the offline outcome without sending', async () => {
    const calls = serve((call) => call.url.endsWith('/preview') ? iobJson(instrumentPreview())
      : iobProblem(422, 'instrument_opening_batch_has_issues', [{ lineNumber: 2, field: 'serialNumber', code: 'serial_in_use' }]))
    renderPanel(true, false)
    await chooseFile()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.submitAction }))
    const issues = await screen.findByRole('table', { name: T.issuesTitle })
    expect(within(issues).getByText('Bu çek/senet ERP\'de zaten kayıtlı.')).toBeTruthy()
    expect(within(issues).getByText('Çek/senet no')).toBeTruthy()
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false)
    const before = calls.length
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    expect(await screen.findByText(T.offlineOutcome)).toBeTruthy()
    expect(calls.length).toBe(before)
  })

  it('shows loading, then the empty queue; reports 401 and 403 with distinct states', async () => {
    let release: (response: Response) => void = () => {}
    serve(() => new Promise<Response>((resolve) => { release = resolve }))
    renderPanel(false, true)
    expect(stateOf('initial-loading')).not.toBeNull()
    release(iobJson({ items: [] }))
    expect(await screen.findByText(T.queueEmpty)).toBeTruthy()
    cleanup()
    serve(() => new Response(null, { status: 401 }))
    renderPanel(false, true)
    await waitFor(() => expect(stateOf('unauthenticated')).not.toBeNull())
    expect(boundary.report).toHaveBeenCalledWith(401, { token: 1 })
    cleanup()
    serve(() => new Response(null, { status: 403 }))
    renderPanel(false, true)
    await waitFor(() => expect(stateOf('forbidden')).not.toBeNull())
    expect(boundary.report).toHaveBeenCalledWith(403, { token: 1 })
  })

  it('retries a 503 queue, and shows network error, a malformed queue, offline, not-found and conflict', async () => {
    let first = true
    serve(() => {
      if (first) { first = false; return new Response(null, { status: 503 }) }
      return iobJson({ items: [] })
    })
    renderPanel(false, true)
    await waitFor(() => expect(stateOf('service-unavailable')).not.toBeNull())
    await userEvent.click(screen.getByRole('button', { name: 'Tekrar dene' }))
    expect(await screen.findByText(T.queueEmpty)).toBeTruthy()
    cleanup()
    vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('SENTETIK ağ hatası') }))
    renderPanel(false, true)
    await waitFor(() => expect(stateOf('network-error')).not.toBeNull())
    cleanup()
    serve(() => iobJson({ items: [instrumentView({ status: 'Rejected' })] }))
    renderPanel(false, true)
    await waitFor(() => expect(stateOf('malformed-response')).not.toBeNull())
    cleanup()
    serve(approverRoutes(instrumentView(), (call) => call.url.endsWith('/review') ? iobProblem(404, 'instrument_opening_batch_not_found') : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await waitFor(() => expect(stateOf('not-found')).not.toBeNull())
    cleanup()
    serve(approverRoutes(instrumentView(), (call) => call.url.endsWith('/review') ? iobProblem(409, 'instrument_opening_batch_version_conflict') : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await waitFor(() => expect(stateOf('conflict')).not.toBeNull())
    cleanup()
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false)
    renderPanel(false, true)
    await waitFor(() => expect(stateOf('offline')).not.toBeNull())
  })

  it('approves the whole file at the version and hash shown with the lines of both directions, and a rejection needs a reason', async () => {
    const calls = serve(approverRoutes(instrumentView(), (call) => call.url.endsWith('/decision')
      ? iobJson({ batch: approvedInstrumentView(), appliedLines: 2, totalLines: 2 }) : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await screen.findByRole('button', { name: T.approveAction })
    const lines = await screen.findByRole('table', { name: T.linesTitle })
    expect(within(lines).getByText('15000.50 TRY')).toBeTruthy()
    expect(within(lines).getByText('SENTETIK KESIDECI')).toBeTruthy()
    expect(within(lines).getByText('SENTETIK BANKA / MERKEZ')).toBeTruthy()
    expect(within(lines).getByText('2400 EUR')).toBeTruthy()
    expect(within(lines).getByText('36.5000')).toBeTruthy()
    expect(within(lines).getAllByText('87600.00 TRY')).toHaveLength(2)
    expect(within(lines).getByText('SENTETIK EUR HESABI')).toBeTruthy()
    expect(screen.queryByText(T.reverseTitle)).toBeNull()
    await userEvent.click(screen.getByRole('button', { name: T.rejectAction }))
    expect(screen.getByText(T.rejectNeedsReason)).toBeTruthy()
    expect(calls.some((call) => call.url.endsWith('/decision'))).toBe(false)
    await userEvent.click(screen.getByRole('button', { name: T.approveAction }))
    expect(await screen.findByText(T.approvedResult(2, 2))).toBeTruthy()
    expect(calls.find((call) => call.url.endsWith('/decision'))!.body)
      .toEqual({ approve: true, expectedVersion: 1, contentSha256: IOB_SHA, reason: null })
  })

  it('names a refused decision (409 period not open) with its stable code', async () => {
    serve(approverRoutes(instrumentView(), (call) => call.url.endsWith('/decision')
      ? iobProblem(409, 'instrument_opening_batch_period_not_open') : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.approveAction }))
    expect(await screen.findByText(/Açılış dönemi açık değil/)).toBeTruthy()
  })

  it('shows an incomplete approval with its blocked lines and excludes a selected blocked line with a reason', async () => {
    const incomplete = approvedInstrumentView({ appliedLines: 1, applyFailureCode: 'serial_in_use' })
    const calls = serve(approverRoutes(incomplete, (call) => {
      if (call.url.endsWith('/pending-lines')) return iobJson(instrumentPendingLines())
      if (call.url.endsWith('/exclusions')) return iobJson({ batch: approvedInstrumentView({ appliedLines: 1, excludedLines: 1, version: 3 }),
        appliedLines: 1, totalLines: 1 })
      if (call.url.includes('/review/lines')) return iobJson(instrumentLines([receivedLine({ state: 'Applied' }), givenLine()]))
      return null
    }))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    expect(await screen.findByText(T.incompleteDetail(1, 0, 2))).toBeTruthy()
    const pending = await screen.findByRole('table', { name: T.pendingTitle })
    expect(within(pending).getByText('Çek/senet no: Bu çek/senet ERP\'de zaten kayıtlı.')).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.excludeAction }))
    expect(screen.getByText(T.excludeNeedsSelection)).toBeTruthy()
    await userEvent.click(within(pending).getByLabelText(T.selectLine(3)))
    await userEvent.type(screen.getByLabelText(T.excludeReasonLabel), 'SENTETIK neden')
    await userEvent.click(screen.getByRole('button', { name: T.excludeAction }))
    expect(await screen.findByText(T.approvedResult(1, 1))).toBeTruthy()
    expect(calls.find((call) => call.url.endsWith('/exclusions'))!.body)
      .toEqual({ expectedVersion: 2, contentSha256: IOB_SHA, lineNumbers: [3], reason: 'SENTETIK neden' })
  })

  it('reverses a selected recorded instrument of an approved file with a reason, and keeps the key on an unknown outcome', async () => {
    let first = true
    const calls = serve(approverRoutes(approvedInstrumentView(), (call) => {
      if (call.url.includes('/review/lines')) return iobJson(instrumentLines([receivedLine({ state: 'Applied' }),
        givenLine({ state: 'Applied' })], { version: 2 }))
      if (!call.url.endsWith('/reversals')) return null
      if (first) { first = false; return new Response(null, { status: 503 }) }
      return iobJson({ batch: approvedInstrumentView({ appliedLines: 1, reversedLines: 1, version: 3 }), appliedLines: 1, totalLines: 2 })
    }))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    expect(await screen.findByText(T.reverseTitle)).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.reverseAction }))
    expect(screen.getByText(T.reverseNeedsSelection)).toBeTruthy()
    await userEvent.click(screen.getByLabelText(T.selectLine(2)))
    await userEvent.type(screen.getByLabelText(T.reverseReasonLabel), 'SENTETIK yanlış yükleme')
    await userEvent.click(screen.getByRole('button', { name: T.reverseAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.resendAction }))
    expect(await screen.findByText(T.reversedResult(1))).toBeTruthy()
    const reversals = calls.filter((call) => call.url.endsWith('/reversals'))
    expect(reversals).toHaveLength(2)
    expect(reversals[0].key).toBe(reversals[1].key)
    expect(reversals[0].body).toEqual({ expectedVersion: 2, contentSha256: IOB_SHA, lineNumbers: [2], reason: 'SENTETIK yanlış yükleme' })
  })

  it('names a refused reversal of an instrument that moved since the opening', async () => {
    serve(approverRoutes(approvedInstrumentView(), (call) => {
      if (call.url.includes('/review/lines')) return iobJson(instrumentLines([receivedLine({ state: 'Applied' })], { version: 2 }))
      if (call.url.endsWith('/reversals')) return iobProblem(422, 'instrument_opening_batch_lines_invalid',
        [{ lineNumber: 2, field: 'lineNumbers', code: 'instrument_moved' }])
      return null
    }))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await userEvent.click(await screen.findByLabelText(T.selectLine(2)))
    await userEvent.type(screen.getByLabelText(T.reverseReasonLabel), 'SENTETIK neden')
    await userEvent.click(screen.getByRole('button', { name: T.reverseAction }))
    const refused = await screen.findByRole('table', { name: T.refusedLinesTitle })
    expect(within(refused).getByText(/açılıştan sonra işlem görmüş/)).toBeTruthy()
    expect(screen.getByText('Seçilen satırların bazıları bu işleme uygun değil.')).toBeTruthy()
  })
})
