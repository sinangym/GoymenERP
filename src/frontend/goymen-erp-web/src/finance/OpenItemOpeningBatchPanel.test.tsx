import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { OpenItemOpeningBatchPanel } from './OpenItemOpeningBatchPanel'
import { openItemOpeningKeyStoreKey } from './OpenItemOpeningBatchHttp'
import { OPEN_ITEM_OPENING_COMPLETION_TEXT as C, OPEN_ITEM_OPENING_TEMPLATE_TEXT, OPEN_ITEM_OPENING_TEXT as T } from './OpenItemOpeningBatchText'
import { LATE_TRANSFER_TEXT as L } from './OpeningLateTransferText'
import {
  approvedOpenItemView,
  OIO_SHA,
  oioJson,
  oioProblem,
  openItemLine,
  openItemLines,
  OIO_BATCH,
  openItemCompletion,
  openItemPendingLine,
  openItemPendingLines,
  openItemPreview,
  openItemView,
  rejectedOpenItemView,
} from './openItemOpeningFixtures'

// Synthetic consumer tests (P2-e), NOT_ENV: they prove neither real grants nor a real browser, API or SQL.
const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', async (original) => ({
  ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => ({ routeEntryGeneration: 0 }),
}))

const COMPANY = '11111111-2222-4333-8444-555555555555'
const SESSION = 'SENTETIK-oturum'
const ACTOR = 'SENTETIK-actor'
const SUBMIT_STORE = openItemOpeningKeyStoreKey({ sessionBinding: SESSION, actorId: ACTOR, companyId: COMPANY }, 'submit')!

interface Call { readonly url: string; readonly method: string; readonly key: string | undefined; readonly body: unknown }

const NOT_LATE = { outcome: 'NotLate', late: false, lastDay: '2027-01-15', periodOpen: null, openingDate: null }
let lateTransfer: Response | null = null

function serve(answer: (call: Call) => Response | Promise<Response>) {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    // kural: the late-transfer notice reads its own route; a normal opening (NotLate) shows nothing and is not counted.
    if (url.includes('/opening-late-transfer')) return lateTransfer ?? oioJson(NOT_LATE)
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
    <OpenItemOpeningBatchPanel companyId={COMPANY} namespace="SENTETIK-ns" canPrepare={canPrepare} canApprove={canApprove}
      sessionBinding={SESSION} actorId={ACTOR} />
  </QueryClientProvider>)
}

async function chooseFile() {
  const input = screen.getByLabelText(T.fileLabel) as HTMLInputElement
  await userEvent.upload(input, new File([
    'sourceSystem,sourceId,partyCode,kalemTuru,documentNumber,documentDate,dueOn,currencyCode,originalAmount,outstandingAmount,faturaKuru,tlKarsiligi\n',
  ], 'SENTETIK-acik-alacak.csv', { type: 'text/csv' }))
}

/** The approver's routes for one batch; `extra` answers anything else first. */
function approverRoutes(view: Record<string, unknown>, extra: (call: Call) => Response | null = () => null) {
  return (call: Call) => {
    const answered = extra(call)
    if (answered !== null) return answered
    if (call.url.endsWith('/review-queue')) return oioJson({ items: [view] })
    if (call.url.includes('/review/lines')) return oioJson(openItemLines())
    if (call.url.endsWith('/review')) return oioJson(view)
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
  lateTransfer = null
  cleanup()
  clients.forEach((client) => client.clear())
  clients = []
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('açık kalem açılış dosyası paneli', () => {
  it('shows nothing without either capability', () => {
    serve(() => oioJson({}))
    const { container } = renderPanel(false, false)
    expect(container.innerHTML).toBe('')
  })

  it('offers both templates, previews the payables file with the server totals per item kind, and submits it once under one key', async () => {
    const payables = { templateKind: 'payables' }
    const calls = serve((call) => call.url.endsWith('/preview')
      ? oioJson(openItemPreview(payables)) : oioJson(openItemView(payables), 201))
    renderPanel(true, false)
    const select = screen.getByLabelText(T.templateLabel) as HTMLSelectElement
    expect([...select.options].map((option) => option.text))
      .toEqual([OPEN_ITEM_OPENING_TEMPLATE_TEXT.receivables, OPEN_ITEM_OPENING_TEMPLATE_TEXT.payables])
    await userEvent.selectOptions(select, 'payables')
    await chooseFile()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    const totals = await screen.findByRole('table', { name: T.totalsTitle })
    expect(within(totals).getByText('1250.75')).toBeTruthy()
    expect(within(totals).getByText('Fatura')).toBeTruthy()
    expect(within(totals).getByText('Avans')).toBeTruthy()
    expect(screen.getByText(T.noIssues)).toBeTruthy()
    expect(screen.getByText('Avans veya fazla ödeme satırında vade var; yazıldığı gibi tutulur.')).toBeTruthy()
    expect(calls[0].body).toMatchObject({ templateKind: 'payables', fileName: 'SENTETIK-acik-alacak.csv' })
    await userEvent.click(screen.getByRole('button', { name: T.submitAction }))
    expect(await screen.findByText(T.submittedTitle)).toBeTruthy()
    expect(submits(calls)).toHaveLength(1)
    expect(submits(calls)[0].key).toMatch(/^[0-9a-f-]{36}$/)
    expect(submits(calls)[0].body).toMatchObject({ templateKind: 'payables', fileName: 'SENTETIK-acik-alacak.csv',
      expectedContentSha256: OIO_SHA })
    expect(sessionStorage.getItem(SUBMIT_STORE)).toBeNull()
  })

  it('names a refused preview, keeps the same reserved key when the submit outcome is unknown, and releases it on the answer', async () => {
    let previewed = 0
    let submitted = 0
    const calls = serve((call) => {
      if (call.url.endsWith('/preview')) {
        previewed += 1
        return previewed === 1 ? oioProblem(400, 'open_item_opening_batch_header_invalid') : oioJson(openItemPreview())
      }
      submitted += 1
      return submitted === 1 ? new Response(null, { status: 503 }) : oioJson(openItemView(), 201)
    })
    renderPanel(true, false)
    await chooseFile()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    expect(await screen.findByText('Başlık satırı şablonla birebir aynı değil (12 kolon).')).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.submitAction }))
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    const reserved = JSON.parse(sessionStorage.getItem(SUBMIT_STORE) ?? 'null') as { key: string } | null
    expect(reserved?.key).toBe(submits(calls)[0].key)
    await userEvent.click(screen.getByRole('button', { name: T.resendAction }))
    expect(await screen.findByText(T.submittedTitle)).toBeTruthy()
    expect(submits(calls).map((call) => call.key)).toEqual([reserved?.key, reserved?.key])
    expect(sessionStorage.getItem(SUBMIT_STORE)).toBeNull()
  })

  it('shows the refused lines of a 422 submit and the offline outcome without sending', async () => {
    const calls = serve((call) => call.url.endsWith('/preview') ? oioJson(openItemPreview())
      : oioProblem(422, 'open_item_opening_batch_has_issues', [{ lineNumber: 2, field: 'partyCode', code: 'party_role_missing' }]))
    renderPanel(true, false)
    await chooseFile()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.submitAction }))
    const issues = await screen.findByRole('table', { name: T.issuesTitle })
    expect(within(issues).getByText(/bu şablonun rolünde değil/)).toBeTruthy()
    expect(screen.getByText('Dosyada engelleyen sorunlar var.')).toBeTruthy()
    expect(sessionStorage.getItem(SUBMIT_STORE)).toBeNull()
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false)
    const before = calls.length
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    expect(await screen.findByText(T.offlineOutcome)).toBeTruthy()
    expect(calls.length).toBe(before)
  })

  it('shows loading, then the empty queue', async () => {
    let release: (response: Response) => void = () => {}
    serve(() => new Promise<Response>((resolve) => { release = resolve }))
    renderPanel(false, true)
    expect(stateOf('initial-loading')).not.toBeNull()
    release(oioJson({ items: [] }))
    expect(await screen.findByText(T.queueEmpty)).toBeTruthy()
  })

  it('reports 401 and 403 on the queue to the shell and shows distinct states', async () => {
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

  it('retries a 503 queue, and shows offline, network error and a malformed queue', async () => {
    let first = true
    serve(() => {
      if (first) { first = false; return new Response(null, { status: 503 }) }
      return oioJson({ items: [] })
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
    serve(() => oioJson({ items: [approvedOpenItemView()] }))
    renderPanel(false, true)
    await waitFor(() => expect(stateOf('malformed-response')).not.toBeNull())
    cleanup()
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false)
    renderPanel(false, true)
    await waitFor(() => expect(stateOf('offline')).not.toBeNull())
  })

  it('shows not-found and conflict states of the review read', async () => {
    serve(approverRoutes(openItemView(), (call) => call.url.endsWith('/review') ? oioProblem(404, 'open_item_opening_batch_not_found') : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await waitFor(() => expect(stateOf('not-found')).not.toBeNull())
    cleanup()
    serve(approverRoutes(openItemView(), (call) => call.url.endsWith('/review') ? oioProblem(409, 'open_item_opening_batch_version_conflict') : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await waitFor(() => expect(stateOf('conflict')).not.toBeNull())
  })

  it('approves the whole file at the version and hash shown, and a rejection needs a reason', async () => {
    const calls = serve(approverRoutes(openItemView(), (call) => call.url.endsWith('/decision')
      ? oioJson({ batch: approvedOpenItemView(), appliedLines: 2, totalLines: 2 }) : null))
    renderPanel(false, true)
    expect(await screen.findByText(OPEN_ITEM_OPENING_TEMPLATE_TEXT.receivables)).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.reviewAction }))
    await screen.findByRole('button', { name: T.approveAction })
    const lines = await screen.findByRole('table', { name: T.linesTitle })
    expect(within(lines).getByText('1250.75 TRY')).toBeTruthy()
    expect(within(lines).getByText('2026-12-15')).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.rejectAction }))
    expect(screen.getByText(T.rejectNeedsReason)).toBeTruthy()
    expect(calls.some((call) => call.url.endsWith('/decision'))).toBe(false)
    await userEvent.click(screen.getByRole('button', { name: T.approveAction }))
    expect(await screen.findByText(T.approvedResult(2, 2))).toBeTruthy()
    const decision = calls.find((call) => call.url.endsWith('/decision'))!
    expect(decision.body).toEqual({ approve: true, expectedVersion: 1, contentSha256: OIO_SHA, reason: null })
  })

  it('shows a foreign-currency line with its own rate and the server\'s TL value beside Mikro\'s, without computing it', async () => {
    serve(approverRoutes(openItemView(), (call) => call.url.includes('/review/lines')
      ? oioJson(openItemLines([openItemLine({ currencyCode: 'EUR', exchangeRate: '35.1234', functionalAmount: '43930.59',
        mikroFunctionalAmount: '43930.60', warnings: ['functional_amount_differs'] })])) : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    const lines = await screen.findByRole('table', { name: T.linesTitle })
    expect(within(lines).getByText('1250.75 EUR')).toBeTruthy()
    expect(within(lines).getByText('35.1234')).toBeTruthy()
    expect(within(lines).getByText('43930.59 TRY')).toBeTruthy()
    expect(within(lines).getByText('43930.60 TRY')).toBeTruthy()
    expect(within(lines).getByText(/Mikro TL karşılığı ERP hesabından farklı/)).toBeTruthy()
  })

  it('rejects with the reason written and shows a replayed decision as the first answer', async () => {
    const calls = serve(approverRoutes(openItemView(), (call) => call.url.endsWith('/decision')
      ? oioJson({ batch: rejectedOpenItemView({ decisionReason: 'SENTETIK neden' }), appliedLines: 0, totalLines: 0 }, 200,
        { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-corr' })
      : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await userEvent.type(await screen.findByLabelText(T.approveReasonLabel), 'SENTETIK neden')
    await userEvent.click(screen.getByRole('button', { name: T.rejectAction }))
    expect(await screen.findByText(new RegExp(T.rejectedResult))).toBeTruthy()
    expect(screen.getByText(/Bu karar daha önce verilmişti/)).toBeTruthy()
    expect(calls.find((call) => call.url.endsWith('/decision'))!.body)
      .toEqual({ approve: false, expectedVersion: 1, contentSha256: OIO_SHA, reason: 'SENTETIK neden' })
  })

  it('names a refused decision (409 period not open) with its stable code', async () => {
    serve(approverRoutes(openItemView(), (call) => call.url.endsWith('/decision')
      ? oioProblem(409, 'open_item_opening_batch_period_not_open') : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.approveAction }))
    expect(await screen.findByText('Açılış dönemi açık değil; dosya gönderilemez ve onaylanamaz.')).toBeTruthy()
  })

  it('pages the review lines with the server offset', async () => {
    const calls = serve(approverRoutes(openItemView({ lineCount: 101 }), (call) => {
      if (!call.url.includes('/review/lines')) return null
      const offset = Number(new URL(call.url, 'http://sentetik.local').searchParams.get('offset'))
      return oioJson(openItemLines([openItemLine({ lineNumber: offset + 2 })], { total: 101, offset }))
    }))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    expect(await screen.findByText(T.pageSummary(1, 1, 101))).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.nextPage }))
    expect(await screen.findByText(T.pageSummary(101, 101, 101))).toBeTruthy()
    expect(calls.some((call) => call.url.includes('/review/lines?offset=100&limit=100'))).toBe(true)
  })

  it('shows an incomplete approval with its blocked lines and excludes a selected blocked line with a reason', async () => {
    const incomplete = approvedOpenItemView({ appliedLines: 1, applyFailureCode: 'party_inactive' })
    const calls = serve(approverRoutes(incomplete, (call) => {
      if (call.url.endsWith('/pending-lines')) return oioJson(openItemPendingLines())
      if (call.url.endsWith('/exclusions')) return oioJson({ batch: approvedOpenItemView({ appliedLines: 1, excludedLines: 1, version: 3 }),
        appliedLines: 1, totalLines: 1 })
      return null
    }))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    expect(await screen.findByText(T.incompleteDetail(1, 0, 2))).toBeTruthy()
    const pending = await screen.findByRole('table', { name: T.pendingTitle })
    expect(within(pending).getByText('Cari kodu: Cari pasif.')).toBeTruthy()
    expect(within(pending).getByText('300 EUR')).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.excludeAction }))
    expect(screen.getByText(T.excludeNeedsSelection)).toBeTruthy()
    await userEvent.click(screen.getByLabelText(T.selectLine(3)))
    await userEvent.type(screen.getByLabelText(T.excludeReasonLabel), 'SENTETIK neden')
    await userEvent.click(screen.getByRole('button', { name: T.excludeAction }))
    expect(await screen.findByText(T.approvedResult(1, 1))).toBeTruthy()
    const exclusion = calls.find((call) => call.url.endsWith('/exclusions'))!
    expect(exclusion.body).toEqual({ expectedVersion: 2, contentSha256: OIO_SHA, lineNumbers: [3], reason: 'SENTETIK neden' })
    expect(exclusion.key).toMatch(/^[0-9a-f-]{36}$/)
  })

  it('shows a conflict on the pending lines read (the batch is no longer incomplete)', async () => {
    serve(approverRoutes(approvedOpenItemView({ appliedLines: 1 }), (call) => call.url.endsWith('/pending-lines')
      ? oioProblem(409, 'open_item_opening_batch_not_incomplete') : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await waitFor(() => expect(stateOf('conflict')).not.toBeNull())
  })

  it('keeps the same key for a decision whose outcome is unknown', async () => {
    let first = true
    const calls = serve(approverRoutes(openItemView(), (call) => {
      if (!call.url.endsWith('/decision')) return null
      if (first) { first = false; return new Response(null, { status: 503 }) }
      return oioJson({ batch: approvedOpenItemView(), appliedLines: 2, totalLines: 2 })
    }))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.approveAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.resendAction }))
    expect(await screen.findByText(T.approvedResult(2, 2))).toBeTruthy()
    const keys = calls.filter((call) => call.url.endsWith('/decision')).map((call) => call.key)
    expect(keys).toHaveLength(2)
    expect(keys[0]).toBe(keys[1])
  })

  it('kural: shows the late batch notice with its last day, sends the approval reason and waits for a period decision', async () => {
    lateTransfer = oioJson({ outcome: 'LateAwaitingPeriodDecision', late: true, lastDay: '2027-01-15', periodOpen: false,
      openingDate: '2026-12-31' })
    const calls = serve(approverRoutes(openItemView(), (call) => call.url.endsWith('/decision')
      ? oioJson({ batch: openItemView({ status: 'AwaitingPeriodDecision', decidedBy: 'SENTETIK-onaylayan',
        decidedAtUtc: '2026-12-06T11:00:00+00:00', decisionReason: 'SENTETIK gec', version: 2 }), appliedLines: 0, totalLines: 0 })
      : null))
    renderPanel(false, true)
    expect(await screen.findByText(L.lastDay('2027-01-15'))).toBeTruthy()
    expect(screen.getByText(L.periodClosed)).toBeTruthy()
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await userEvent.type(await screen.findByLabelText(T.approveReasonLabel), 'SENTETIK gec')
    await userEvent.click(screen.getByRole('button', { name: T.approveAction }))
    expect(await screen.findByText(new RegExp(T.awaitingResult))).toBeTruthy()
    expect(calls.find((call) => call.url.endsWith('/decision'))!.body).toEqual({ approve: true, expectedVersion: 1,
      contentSha256: OIO_SHA, reason: 'SENTETIK gec' })
  })

  it('kural: a late line after the last day names the late ledger day decision and offers only the exclusion', async () => {
    const incomplete = approvedOpenItemView({ appliedLines: 1, applyFailureCode: 'late_transfer_after_last_day' })
    const calls = serve(approverRoutes(incomplete, (call) => {
      if (call.url.endsWith('/pending-lines')) return oioJson(openItemPendingLines([openItemPendingLine({
        blocks: [{ field: '*', code: 'late_transfer_after_last_day' }] })]))
      if (call.url.endsWith('/exclusions')) return oioJson({ batch: approvedOpenItemView({ appliedLines: 1, excludedLines: 1, version: 3 }),
        appliedLines: 1, totalLines: 2 })
      return null
    }))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    const pending = await screen.findByRole('table', { name: T.pendingTitle })
    expect(within(pending).getByText(/onaylı geç defter günü kararıyla/)).toBeTruthy()
    expect(screen.queryByRole('button', { name: /geç satırları kabul/ })).toBeNull()
    // The one decision is asked on the same screen, for this batch (FNS-D310).
    await waitFor(() => expect(calls.some((call) => call.url.includes('/opening-late-ledger-days') && call.url.includes(incomplete.batchId as string))).toBe(true))
    await userEvent.click(screen.getByLabelText(T.selectLine(3)))
    await userEvent.type(screen.getByLabelText(T.excludeReasonLabel), 'SENTETIK son günden sonra')
    await userEvent.click(screen.getByRole('button', { name: T.excludeAction }))
    await waitFor(() => expect(calls.find((call) => call.url.endsWith('/exclusions'))?.body).toEqual({ expectedVersion: 2,
      contentSha256: OIO_SHA, lineNumbers: [3], reason: 'SENTETIK son günden sonra' }))
  })

  it('kural: shows the server figures of a completion line before the submit (only formatted, never computed)', async () => {
    serve((call) => call.url.endsWith('/preview') ? oioJson(openItemPreview({ completions: [openItemCompletion()] }))
      : oioJson(openItemView(), 201))
    renderPanel(true, false)
    await chooseFile()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    const card = await screen.findByRole('status', { name: T.completionsTitle })
    expect(within(card).getAllByText('1.000 TRY', { selector: 'dd' })).toHaveLength(2)
    expect(within(card).getByText(C.contradiction('600', '0', 'TRY'))).toBeTruthy()
  })

  it('kural rule B: the approval names every completion line acknowledged one by one, no select-all', async () => {
    const calls = serve(approverRoutes(openItemView(), (call) => {
      if (call.url.endsWith('/review/completions')) return oioJson({ batchId: OIO_BATCH, version: 1,
        items: [openItemCompletion(), openItemCompletion({ lineNumber: 3, documentNumber: 'SNT-F-2' })] })
      if (call.url.endsWith('/decision')) return oioJson({ batch: approvedOpenItemView(), appliedLines: 2, totalLines: 2 })
      return null
    }))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    const box = await screen.findByLabelText(C.acknowledgeLine(2))
    await userEvent.click(box)
    await userEvent.click(screen.getByRole('button', { name: T.approveAction }))
    expect(screen.getByText(T.ackNeedsAll)).toBeTruthy()
    expect(calls.some((call) => call.url.endsWith('/decision'))).toBe(false)
    await userEvent.click(screen.getByLabelText(C.acknowledgeLine(3)))
    await userEvent.click(screen.getByRole('button', { name: T.approveAction }))
    expect(await screen.findByText(T.approvedResult(2, 2))).toBeTruthy()
    expect(calls.find((call) => call.url.endsWith('/decision'))!.body).toEqual({ approve: true, expectedVersion: 1,
      contentSha256: OIO_SHA, reason: null, acknowledgedCompletionLines: [2, 3] })
    expect(screen.queryByRole('button', { name: /tümünü/i })).toBeNull()
  })
})
