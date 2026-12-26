import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { TreasuryOpeningBatchPanel } from './TreasuryOpeningBatchPanel'
import { treasuryOpeningKeyStoreKey } from './TreasuryOpeningBatchHttp'
import { TREASURY_OPENING_TEXT as T } from './TreasuryOpeningBatchText'
import {
  approvedTreasuryView,
  bankLine,
  cashLine,
  resolvedBankLine,
  TOB_SHA,
  tobJson,
  tobProblem,
  treasuryLines,
  treasuryPendingLines,
  treasuryPreview,
  treasuryView,
} from './treasuryOpeningFixtures'

// Synthetic consumer tests (Q-04 B), NOT_ENV: they prove neither real grants nor a real browser, API or SQL.
const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', async (original) => ({
  ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => ({ routeEntryGeneration: 0 }),
}))

const COMPANY = '11111111-2222-4333-8444-555555555555'
const SESSION = 'SENTETIK-oturum'
const ACTOR = 'SENTETIK-actor'
const BINDING = { sessionBinding: SESSION, actorId: ACTOR, companyId: COMPANY }
const SUBMIT_STORE = treasuryOpeningKeyStoreKey(BINDING, 'submit')!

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

const submits = (calls: readonly Call[]) => calls.filter((call) => call.method === 'POST' && !call.url.endsWith('/preview'))

let clients: QueryClient[] = []

function renderPanel(canPrepare: boolean, canApprove: boolean) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  clients.push(client)
  return render(<QueryClientProvider client={client}>
    <TreasuryOpeningBatchPanel companyId={COMPANY} namespace="SENTETIK-ns" canPrepare={canPrepare} canApprove={canApprove}
      sessionBinding={SESSION} actorId={ACTOR} />
  </QueryClientProvider>)
}

async function chooseFile() {
  const input = screen.getByLabelText(T.fileLabel) as HTMLInputElement
  await userEvent.upload(input, new File(['sourceSystem,sourceId,targetKind,accountCode,currencyCode,amount,asOfDate\n'],
    'SENTETIK-kasa-banka.csv', { type: 'text/csv' }))
}

async function previewFile() {
  await chooseFile()
  await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
}

/** The approver's routes for one batch; `extra` answers anything else first. */
function approverRoutes(view: Record<string, unknown>, extra: (call: Call) => Response | null = () => null) {
  return (call: Call) => {
    const answered = extra(call)
    if (answered !== null) return answered
    if (call.url.endsWith('/review-queue')) return tobJson({ items: [view] })
    if (call.url.includes('/review/lines')) return tobJson(treasuryLines())
    if (call.url.endsWith('/review')) return tobJson(view)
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

describe('kasa/banka açılış dosyası paneli', () => {
  it('shows nothing without either capability', () => {
    serve(() => tobJson({}))
    const { container } = renderPanel(false, false)
    expect(container.innerHTML).toBe('')
  })

  it('states the separation of duties and what to do when a wrong file was approved', () => {
    serve(() => tobJson({ items: [] }))
    renderPanel(true, false)
    expect(screen.getByText(T.separationHint)).toBeTruthy()
    expect(screen.getByText(T.wrongFileHint)).toBeTruthy()
    expect(T.wrongFileHint).toMatch(/ters kayd/)
    expect(T.wrongFileHint).toMatch(/sourceId/)
    expect(T.wrongFileHint).toMatch(/tekil açılış/)
  })

  it('previews the resolved lines with account name, currency, id tail and the cash note, the server totals per currency, and submits once', async () => {
    const calls = serve((call) => call.url.endsWith('/preview') ? tobJson(treasuryPreview()) : tobJson(treasuryView(), 201))
    renderPanel(true, false)
    await previewFile()
    const totals = await screen.findByRole('table', { name: T.totalsTitle })
    expect(within(totals).getByText('250000.75')).toBeTruthy()
    expect(within(totals).getByText('1200.5')).toBeTruthy()
    expect(within(totals).getAllByText('TRY')).toHaveLength(2)
    const resolved = screen.getByRole('table', { name: T.resolvedTitle })
    const rows = within(resolved).getAllByRole('row')
    expect(within(rows[1]).getByText('SENTETIK BANKA TL HESABI')).toBeTruthy()
    expect(within(rows[1]).getByText('…9a1b')).toBeTruthy()
    expect(within(rows[1]).getByText('TRY')).toBeTruthy()
    expect(within(rows[1]).queryByText(T.cashNameNote)).toBeNull()
    expect(within(rows[2]).getAllByText('SENTETIK Merkez Kasa')).toHaveLength(2)
    expect(within(rows[2]).getByText('…7c2d')).toBeTruthy()
    expect(within(rows[2]).getByText(T.cashNameNote)).toBeTruthy()
    expect(screen.getByText(T.noIssues)).toBeTruthy()
    expect(calls[0].body).toMatchObject({ fileName: 'SENTETIK-kasa-banka.csv' })
    await userEvent.click(screen.getByRole('button', { name: T.submitAction }))
    expect(await screen.findByText(T.submittedTitle)).toBeTruthy()
    expect(submits(calls)).toHaveLength(1)
    expect(submits(calls)[0].key).toMatch(/^[0-9a-f-]{36}$/)
    expect(submits(calls)[0].body).toMatchObject({ fileName: 'SENTETIK-kasa-banka.csv', expectedContentSha256: TOB_SHA })
    expect(sessionStorage.getItem(SUBMIT_STORE)).toBeNull()
  })

  it('shows each line issue by its line number in the file and offers no submit while any remains', async () => {
    serve(() => tobJson(treasuryPreview({ lines: [resolvedBankLine()], issues: [
      { lineNumber: 2, field: 'amount', code: 'amount_invalid' },
      { lineNumber: 3, field: 'accountCode', code: 'cash_account_unknown' },
    ] })))
    renderPanel(true, false)
    await previewFile()
    const issues = await screen.findByRole('table', { name: T.issuesTitle })
    const rows = within(issues).getAllByRole('row')
    expect(within(rows[1]).getByText('2')).toBeTruthy()
    expect(within(rows[1]).getByText('Tutar')).toBeTruthy()
    expect(within(rows[2]).getByText('3')).toBeTruthy()
    expect(within(rows[2]).getByText(/Kasada bu sütuna kasa adını aynen yazın/)).toBeTruthy()
    const resolved = screen.getByRole('table', { name: T.resolvedTitle })
    expect(within(resolved).getByText(/Tutar: Tutar sıfırdan büyük/)).toBeTruthy()
    expect((screen.getByRole('button', { name: T.submitAction }) as HTMLButtonElement).disabled).toBe(true)
  })

  it('refuses a file changed by one byte since the preview (409 hash mismatch) and names it', async () => {
    serve((call) => call.url.endsWith('/preview') ? tobJson(treasuryPreview())
      : tobProblem(409, 'treasury_opening_batch_hash_mismatch'))
    renderPanel(true, false)
    await previewFile()
    await userEvent.click(await screen.findByRole('button', { name: T.submitAction }))
    expect(await screen.findByText('Dosya önizlemeden sonra değişti (tek bir bayt bile); yeniden önizleyin.')).toBeTruthy()
    expect(sessionStorage.getItem(SUBMIT_STORE)).toBeNull()
  })

  it('names a refused header, keeps the same reserved key when the submit outcome is unknown, and releases it on the answer', async () => {
    let previewed = 0
    let submitted = 0
    const calls = serve((call) => {
      if (call.url.endsWith('/preview')) {
        previewed += 1
        return previewed === 1 ? tobProblem(400, 'treasury_opening_batch_header_invalid') : tobJson(treasuryPreview())
      }
      submitted += 1
      return submitted === 1 ? new Response(null, { status: 503 })
        : tobJson(treasuryView(), 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-c' })
    })
    renderPanel(true, false)
    await previewFile()
    expect(await screen.findByText(/Başlık satırı şablonla birebir aynı değil/)).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.submitAction }))
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    const reserved = JSON.parse(sessionStorage.getItem(SUBMIT_STORE) ?? 'null') as { key: string } | null
    expect(reserved?.key).toBe(submits(calls)[0].key)
    await userEvent.click(screen.getByRole('button', { name: T.resendAction }))
    expect(await screen.findByText(T.submittedTitle)).toBeTruthy()
    expect(screen.getByText(T.submittedReplay)).toBeTruthy()
    expect(submits(calls).map((call) => call.key)).toEqual([reserved?.key, reserved?.key])
    expect(sessionStorage.getItem(SUBMIT_STORE)).toBeNull()
  })

  it('keeps the key when a 200 submit carries no replay headers (unknown), and shows a malformed preview as unknown', async () => {
    let previewed = 0
    const calls = serve((call) => {
      if (call.url.endsWith('/preview')) {
        previewed += 1
        return previewed === 1 ? tobJson(treasuryPreview({ lines: 'x' })) : tobJson(treasuryPreview())
      }
      return tobJson(treasuryView(), 200)
    })
    renderPanel(true, false)
    await previewFile()
    expect(await screen.findByText(T.previewUnknown)).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.submitAction }))
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    const reserved = JSON.parse(sessionStorage.getItem(SUBMIT_STORE) ?? 'null') as { key: string } | null
    expect(reserved?.key).toBe(submits(calls)[0].key)
  })

  it('shows the refused lines of a 422 submit and the offline outcome without sending', async () => {
    const calls = serve((call) => call.url.endsWith('/preview') ? tobJson(treasuryPreview())
      : tobProblem(422, 'treasury_opening_batch_has_issues', [{ lineNumber: 2, field: 'accountCode', code: 'target_in_open_batch' }]))
    renderPanel(true, false)
    await previewFile()
    await userEvent.click(await screen.findByRole('button', { name: T.submitAction }))
    const issues = await screen.findByRole('table', { name: T.issuesTitle })
    expect(within(issues).getByText(/onay bekleyen veya tamamlanmamış başka bir dosyada/)).toBeTruthy()
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false)
    const before = calls.length
    await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
    expect(await screen.findByText(T.offlineOutcome)).toBeTruthy()
    expect(calls.length).toBe(before)
  })

  it('reports a 401 and a 403 preview to the shell and shows their text', async () => {
    serve(() => new Response(null, { status: 403 }))
    renderPanel(true, false)
    await previewFile()
    expect(await screen.findByText('Bu işlem için yetkiniz yok.')).toBeTruthy()
    expect(boundary.report).toHaveBeenCalledWith(403, { token: 1 })
    cleanup()
    serve(() => new Response(null, { status: 401 }))
    renderPanel(true, false)
    await previewFile()
    expect(await screen.findByText('Oturum sona erdi; yeniden giriş yapın.')).toBeTruthy()
    expect(boundary.report).toHaveBeenCalledWith(401, { token: 1 })
  })

  it('shows loading, then the empty queue; reports 401 and 403 with distinct states', async () => {
    let release: (response: Response) => void = () => {}
    serve(() => new Promise<Response>((resolve) => { release = resolve }))
    renderPanel(false, true)
    expect(stateOf('initial-loading')).not.toBeNull()
    release(tobJson({ items: [] }))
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
      return tobJson({ items: [] })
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
    serve(() => tobJson({ items: [treasuryView({ status: 'Rejected' })] }))
    renderPanel(false, true)
    await waitFor(() => expect(stateOf('malformed-response')).not.toBeNull())
    cleanup()
    serve(approverRoutes(treasuryView(), (call) => call.url.endsWith('/review') ? tobProblem(404, 'treasury_opening_batch_not_found') : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await waitFor(() => expect(stateOf('not-found')).not.toBeNull())
    cleanup()
    serve(approverRoutes(treasuryView(), (call) => call.url.endsWith('/review') ? tobProblem(409, 'treasury_opening_batch_version_conflict') : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await waitFor(() => expect(stateOf('conflict')).not.toBeNull())
    cleanup()
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false)
    renderPanel(false, true)
    await waitFor(() => expect(stateOf('offline')).not.toBeNull())
  })

  it('approves the whole file at the version and hash shown with its stored lines, and a rejection needs a reason', async () => {
    const calls = serve(approverRoutes(treasuryView(), (call) => call.url.endsWith('/decision')
      ? tobJson({ batch: approvedTreasuryView(), appliedLines: 2, totalLines: 2 }) : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await screen.findByRole('button', { name: T.approveAction })
    const lines = await screen.findByRole('table', { name: T.linesTitle })
    expect(within(lines).getByText('250000.75 TRY')).toBeTruthy()
    expect(within(lines).getByText('…9a1b')).toBeTruthy()
    expect(within(lines).getByText(T.cashNameNote)).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.rejectAction }))
    expect(screen.getByText(T.rejectNeedsReason)).toBeTruthy()
    expect(calls.some((call) => call.url.endsWith('/decision'))).toBe(false)
    await userEvent.click(screen.getByRole('button', { name: T.approveAction }))
    expect(await screen.findByText(T.approvedResult(2, 2))).toBeTruthy()
    expect(calls.find((call) => call.url.endsWith('/decision'))!.body)
      .toEqual({ approve: true, expectedVersion: 1, contentSha256: TOB_SHA, reason: null })
  })

  it('keeps the decision controls for the preparer and shows the server refusal (409 self decision, 403)', async () => {
    serve(approverRoutes(treasuryView({ submittedBy: ACTOR }), (call) => call.url.endsWith('/decision')
      ? tobProblem(409, 'treasury_opening_batch_self_decision') : null))
    renderPanel(true, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.approveAction }))
    expect(await screen.findByText(/Dosyayı hazırlayan kişi kendi dosyasına karar veremez/)).toBeTruthy()
    cleanup()
    serve(approverRoutes(treasuryView(), (call) => call.url.endsWith('/decision') ? new Response(null, { status: 403 }) : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.approveAction }))
    expect(await screen.findByText('Bu işlem için yetkiniz yok.')).toBeTruthy()
    expect(boundary.report).toHaveBeenCalledWith(403, { token: 1 })
  })

  it('names an approval sent with an old file summary (409 hash mismatch) and a stale re-check with its lines', async () => {
    serve(approverRoutes(treasuryView(), (call) => call.url.endsWith('/decision')
      ? tobProblem(409, 'treasury_opening_batch_hash_mismatch') : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.approveAction }))
    expect(await screen.findByText(T.decisionHashMismatch)).toBeTruthy()
    cleanup()
    serve(approverRoutes(treasuryView(), (call) => call.url.endsWith('/decision')
      ? tobProblem(409, 'treasury_opening_batch_stale', [{ lineNumber: 3, field: 'accountCode', code: 'account_changed' }]) : null))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.approveAction }))
    const refused = await screen.findByRole('table', { name: T.refusedLinesTitle })
    expect(within(refused).getByText('3')).toBeTruthy()
    expect(within(refused).getByText(/gönderimde eşleştiği hesaptan başka/)).toBeTruthy()
    expect(screen.getByText(/Onaydan önceki kontrol bazı satırları reddetti/)).toBeTruthy()
  })

  it('retries an unknown decision with the same key and accepts the replay', async () => {
    let first = true
    const calls = serve(approverRoutes(treasuryView(), (call) => {
      if (!call.url.endsWith('/decision')) return null
      if (first) { first = false; return new Response(null, { status: 503 }) }
      return tobJson({ batch: approvedTreasuryView(), appliedLines: 2, totalLines: 2 }, 200,
        { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-c' })
    }))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    await userEvent.click(await screen.findByRole('button', { name: T.approveAction }))
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    const store = treasuryOpeningKeyStoreKey(BINDING, 'decide', '4b2c3d4e-5f6a-4b7c-8d9e-0f1a2b3c4d5e')!
    expect(sessionStorage.getItem(store)).not.toBeNull()
    await userEvent.click(screen.getByRole('button', { name: T.resendAction }))
    expect(await screen.findByText(new RegExp(T.decisionReplay.replace(/[()]/g, '\\$&')))).toBeTruthy()
    const decisions = calls.filter((call) => call.url.endsWith('/decision'))
    expect(decisions).toHaveLength(2)
    expect(decisions[0].key).toBe(decisions[1].key)
    expect(sessionStorage.getItem(store)).toBeNull()
  })

  it('shows an incomplete approval with its blocked lines and excludes a selected blocked line with a reason', async () => {
    const incomplete = approvedTreasuryView({ appliedLines: 1, applyFailureCode: 'opening_balance_exists' })
    const calls = serve(approverRoutes(incomplete, (call) => {
      if (call.url.endsWith('/pending-lines')) return tobJson(treasuryPendingLines())
      if (call.url.endsWith('/exclusions')) return tobJson({ batch: approvedTreasuryView({ appliedLines: 1, excludedLines: 1, version: 3 }),
        appliedLines: 1, totalLines: 1 })
      if (call.url.includes('/review/lines')) return tobJson(treasuryLines([bankLine({ state: 'Applied' }), cashLine()]))
      return null
    }))
    renderPanel(false, true)
    await userEvent.click(await screen.findByRole('button', { name: T.reviewAction }))
    expect(await screen.findByText(T.incompleteDetail(1, 0, 2))).toBeTruthy()
    const pending = await screen.findByRole('table', { name: T.pendingTitle })
    expect(within(pending).getByText(/Hesap kodu \/ kasa adı: Bu hesap ve para birimi için/)).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.excludeAction }))
    expect(screen.getByText(T.excludeNeedsSelection)).toBeTruthy()
    await userEvent.click(within(pending).getByLabelText(T.selectLine(3)))
    await userEvent.type(screen.getByLabelText(T.excludeReasonLabel), 'SENTETIK neden')
    await userEvent.click(screen.getByRole('button', { name: T.excludeAction }))
    expect(await screen.findByText(T.approvedResult(1, 1))).toBeTruthy()
    expect(calls.find((call) => call.url.endsWith('/exclusions'))!.body)
      .toEqual({ expectedVersion: 2, contentSha256: TOB_SHA, lineNumbers: [3], reason: 'SENTETIK neden' })
  })
})
