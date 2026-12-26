/**
 * S9a "Ters fiş bekleyen Finans retleri" — component/DOM tests through the real shell, the capability gate and the
 * auth boundary, over SENTETIK fixtures. NOT real-API, real-SQL or browser acceptance.
 */

import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ACCOUNTING_CAPABILITY, FINANCE_REJECTIONS_PATH, journalReversalApprovalPath } from './capabilities'
import { clearPendingFinanceRejections } from './financeRejectionApi'
import {
  SAMPLE_REVIEW_REASON_CLOSED,
  SAMPLE_REVIEW_REASON_GM,
  SAMPLE_REVIEW_REASON_MANAGER,
  SAMPLE_REVIEW_REASON_MANY_JOURNALS,
  sampleCandidates,
  sampleId,
  sampleManagerRejectedItem,
  sampleRejectionItems,
} from './financeRejectionTestSamples'
import {
  APPROVER,
  COMPANY_A,
  COMPANY_B,
  PERIOD_AUGUST,
  PERIOD_SEPTEMBER,
  installFetch,
  json,
  openPeriod,
  period,
  periodPage,
  problem,
  renderAt,
  requestsFor,
} from './testHarness'

const EVENT_ORIGINAL = 'f1000000-0000-4000-8000-000000000001'
const EVENT_PERIOD = 'f1000000-0000-4000-8000-000000000002'
const EVENT_PROPOSED = 'f1000000-0000-4000-8000-000000000003'
const EVENT_REVIEW = 'f1000000-0000-4000-8000-000000000004'
const EVENT_UNKNOWN = 'f1000000-0000-4000-8000-000000000005'
const EVENT_REJECTED = 'f1000000-0000-4000-8000-000000000006'
const PROPOSAL_REJECTED = 'a7000000-0000-4000-8000-00000000000a'
const PROPOSAL = 'a7000000-0000-4000-8000-000000000009'
const PERIOD_OCTOBER = 'a1000000-0000-4000-8000-000000000010'

const LIST = '/accounting/finance-rejections'
const POST_PATH = `${LIST}/${EVENT_PERIOD}/reversal-proposals`
const REVIEW_POST_PATH = `${LIST}/${EVENT_REVIEW}/reversal-proposals`
const CANDIDATES_PATH = `${LIST}/${EVENT_REVIEW}/reversal-candidates`
const JOURNAL_FREE = 'a3000000-0000-4000-8000-0000000000c1'
const JOURNAL_TAKEN = 'a3000000-0000-4000-8000-0000000000c2'
const CURRENCY = 'a5000000-0000-4000-8000-000000000001'

/** A synthetic `AccountingFinanceRejectionReversalCandidateV1` (1c5e51b1 summary; SENTETIK). */
function candidate(overrides: Record<string, unknown> = {}) {
  return {
    journalId: JOURNAL_FREE,
    kind: 'Original',
    periodId: PERIOD_OCTOBER,
    transactionDate: '2026-10-03',
    accountingDate: '2026-10-04',
    currencyId: CURRENCY,
    totalDebit: '1250.5',
    postingPurpose: 'synthetic-expense-payment',
    alreadyReversedOrProposed: false,
    currencyCode: null,
    ...overrides,
  }
}

const candidatesBody = (items: readonly unknown[], eventId: string = EVENT_REVIEW) => ({ companyId: COMPANY_A, eventId, items })
const eventOfCandidatesUrl = (url: string) => decodeURIComponent(url.split('/finance-rejections/')[1]!.split('/')[0]!)

const READER = [ACCOUNTING_CAPABILITY.financeRejectionsList]
const PROPOSER = [ACCOUNTING_CAPABILITY.financeRejectionsList, ACCOUNTING_CAPABILITY.periodsList, ACCOUNTING_CAPABILITY.financeRejectionsProposeReversal]
const CHECKER = [ACCOUNTING_CAPABILITY.financeRejectionsList, ACCOUNTING_CAPABILITY.journalReversalApprove]

function rejection(overrides: Record<string, unknown> = {}) {
  return {
    eventId: EVENT_PERIOD,
    companyId: COMPANY_A,
    sourceKind: 'expense-payment',
    sourceId: 'f2000000-0000-4000-8000-0000000000a1',
    rejectedBy: 'f3000000-0000-4000-8000-0000000000b1',
    recordedBy: 'f3000000-0000-4000-8000-0000000000b2',
    rejectedAtUtc: '2026-09-05T09:30:00+00:00',
    reversalOn: '2026-09-05',
    reason: 'SENTETIK ret gerekçesi',
    status: 'WaitingPeriod',
    proposalId: null,
    receivedAtUtc: '2026-09-05T09:31:00+00:00',
    parentEventId: null,
    proposalStatus: null,
    reviewReason: null,
    // #1441 update 802305bf: a source exactly when there is a reason ("recorded" unless the case says otherwise).
    reviewReasonSource: overrides.reviewReason !== undefined && overrides.reviewReason !== null ? 'recorded' : null,
    rejectedByStep: null,
    ...overrides,
  }
}

const ALL_STATUSES = [
  rejection({ eventId: EVENT_ORIGINAL, status: 'WaitingOriginal', sourceId: 'f2000000-0000-4000-8000-0000000000a0' }),
  rejection(),
  rejection({ eventId: EVENT_REVIEW, status: 'WaitingReview', sourceId: 'f2000000-0000-4000-8000-0000000000a4' }),
  rejection({ eventId: EVENT_UNKNOWN, status: 'SomethingLater', sourceId: 'f2000000-0000-4000-8000-0000000000a5' }),
  rejection({ eventId: EVENT_REJECTED, status: 'ReversalRejected', proposalId: PROPOSAL_REJECTED, sourceId: 'f2000000-0000-4000-8000-0000000000a6' }),
  rejection({ eventId: EVENT_PROPOSED, status: 'Proposed', proposalId: PROPOSAL, sourceId: 'f2000000-0000-4000-8000-0000000000a3' }),
]

const list = (items: readonly unknown[]) => json({ companyId: COMPANY_A, items })

const PERIODS = periodPage([
  openPeriod({ periodId: PERIOD_OCTOBER, startsOn: '2026-10-01', endsOn: '2026-10-31' }),
  period({ periodId: PERIOD_SEPTEMBER, status: 'Closed', version: 3, approvedByUserId: APPROVER, approvedAtUtc: '2026-08-31T10:00:00+00:00', closedByUserId: APPROVER, closedAtUtc: '2026-10-02T10:00:00+00:00' }),
  period({ periodId: PERIOD_AUGUST, startsOn: '2026-11-01', endsOn: '2026-11-30' }),
])

interface Options {
  readonly capabilities?: readonly string[]
  readonly lists?: ReadonlyArray<() => Response>
  readonly posts?: ReadonlyArray<(body: Record<string, unknown>) => Response | Promise<Response>>
  readonly periods?: () => Response
  readonly candidates?: (url: string) => Response
}

function install({
  capabilities = PROPOSER,
  lists = [() => list(ALL_STATUSES)],
  posts = [],
  periods = () => json(PERIODS),
  candidates = (url) =>
    json(candidatesBody([candidate(), candidate({ journalId: JOURNAL_TAKEN, kind: 'Correction', alreadyReversedOrProposed: true })], eventOfCandidatesUrl(url))),
}: Options) {
  let listCalls = 0
  let postCalls = 0
  return installFetch({
    capabilities,
    respond: (url, init) => {
      if (url.endsWith(LIST) && (init?.method ?? 'GET') === 'GET') {
        const responder = lists[Math.min(listCalls, lists.length - 1)]!
        listCalls += 1
        return responder()
      }
      if (url.includes('/accounting/periods')) return periods()
      // sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor (the candidates route is mocked).
      if (url.endsWith('/reversal-candidates') && (init?.method ?? 'GET') === 'GET') return candidates(url)
      if (url.endsWith('/reversal-proposals') && init?.method === 'POST') {
        const responder = posts[Math.min(postCalls, posts.length - 1)]!
        postCalls += 1
        return responder(JSON.parse(init.body as string) as Record<string, unknown>)
      }
      return undefined
    },
  })
}

function proposed(body: Record<string, unknown>, headers: Record<string, string> = {}, eventId: string = EVENT_PERIOD) {
  return json(rejection({ eventId, status: 'Proposed', proposalId: body.proposalId, proposalStatus: 'Pending' }), 201, headers)
}

function rowOf(eventId: string): HTMLElement {
  const row = document.querySelector(`tr[data-event="${eventId}"]`)
  if (!(row instanceof HTMLElement)) throw new Error(`row ${eventId} missing`)
  return row
}

async function stateBlock(kind: string): Promise<Element> {
  return waitFor(() => {
    const found = document.querySelector(`[data-state="${kind}"]`)
    if (found === null) throw new Error(`no ${kind} state yet`)
    return found
  })
}

async function openForm() {
  await screen.findByRole('table')
  fireEvent.click(within(rowOf(EVENT_PERIOD)).getByRole('button', { name: /Ters fiş öner/ }))
  await screen.findByRole('heading', { name: 'Açık dönemle ters fiş önerisi' })
  await waitFor(() => expect(screen.getByLabelText('Dönem')).toBeTruthy())
}

async function fillForm(overrides: Partial<Record<'transactionDate' | 'accountingDate', string>> = {}) {
  await openForm()
  fireEvent.change(screen.getByLabelText('Dönem'), { target: { value: PERIOD_OCTOBER } })
  fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: overrides.transactionDate ?? '2026-10-01' } })
  fireEvent.change(screen.getByLabelText('Muhasebe tarihi'), { target: { value: overrides.accountingDate ?? '2026-10-01' } })
  fireEvent.change(screen.getByLabelText('Gerekçe'), { target: { value: 'SENTETIK öneri gerekçesi' } })
}

const submit = () => fireEvent.click(screen.getByRole('button', { name: 'Öneriyi gönder' }))

beforeEach(() => clearPendingFinanceRejections())

afterEach(() => {
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

describe('finance rejection list — each status row', () => {
  it('shows the server columns, one Turkish label per status and the maker-checker note', async () => {
    install({ capabilities: [...PROPOSER, ACCOUNTING_CAPABILITY.journalReversalApprove] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    expect(screen.getByRole('note').textContent).toContain('onaylayamaz')
    expect(screen.getByRole('note').textContent).toContain('403')

    const original = rowOf(EVENT_ORIGINAL)
    expect(original.textContent).toContain('Asıl fiş kesinleşmedi')
    expect(original.textContent).toContain('Masraf ödemesi')
    expect(original.textContent).toContain('2026-09-05')
    expect(original.textContent).toContain('SENTETIK ret gerekçesi')
    expect(within(original).queryByRole('button')).toBeNull()

    const waiting = rowOf(EVENT_PERIOD)
    expect(waiting.textContent).toContain('Dönem seçimi bekliyor')
    expect((within(waiting).getByRole('button', { name: /Ters fiş öner/ }) as HTMLButtonElement).disabled).toBe(false)

    const review = rowOf(EVENT_REVIEW)
    expect(review.textContent).toContain('Muhasebe incelemesi bekliyor')
    expect((within(review).getByRole('button', { name: /Ters fiş öner/ }) as HTMLButtonElement).disabled).toBe(false)

    const unknown = rowOf(EVENT_UNKNOWN)
    expect(unknown.textContent).toContain('İnceleme bekliyor / tanınmayan durum')
    expect(unknown.textContent).toContain('SomethingLater')
    expect(within(unknown).queryByRole('button')).toBeNull()

    const rejected = rowOf(EVENT_REJECTED)
    // No proposal status on this row: the neutral words, never "Genel Müdür reddetti".
    expect(rejected.textContent).toContain('Ters fiş önerisi reddedildi')
    expect(rejected.textContent).toContain('yeniden öneri açılabilir')
    expect(rejected.textContent).not.toContain('Genel Müdür reddetti')
    expect(rejected.textContent).not.toContain('tanınmayan durum')
    expect(rejected.querySelector('[data-attention="reversal-rejected"]')?.tagName).toBe('STRONG')
    expect(within(rejected).getByRole('link', { name: /Öneriyi aç/ }).getAttribute('href')).toBe(journalReversalApprovalPath(PROPOSAL_REJECTED))
    // A rejected reversal may be proposed again.
    expect(within(rejected).getByRole('button', { name: /Ters fiş öner/ })).toBeTruthy()

    const proposedRow = rowOf(EVENT_PROPOSED)
    expect(proposedRow.textContent).toContain('Öneri onay bekliyor')
    expect(within(proposedRow).getByRole('link', { name: /Öneriyi aç/ }).getAttribute('href')).toBe(journalReversalApprovalPath(PROPOSAL))
    expect(within(proposedRow).queryByRole('button')).toBeNull()

    // No free-text journal id anywhere.
    expect(screen.queryByRole('textbox')).toBeNull()
  })

  it('shows the proposal as a reference, not a dead link, without the approval capability', async () => {
    install({ capabilities: READER })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    const proposedRow = rowOf(EVENT_PROPOSED)
    expect(within(proposedRow).queryByRole('link')).toBeNull()
    expect(proposedRow.textContent).toContain(`…${PROPOSAL.slice(-8)}`)
  })
})

describe('permission gating', () => {
  it('without the period list, opens the form disabled with the reason and reads no periods', async () => {
    const recorded = install({ capabilities: [ACCOUNTING_CAPABILITY.financeRejectionsList, ACCOUNTING_CAPABILITY.financeRejectionsProposeReversal] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    fireEvent.click(within(rowOf(EVENT_PERIOD)).getByRole('button', { name: /Ters fiş öner/ }))
    await screen.findByRole('heading', { name: 'Açık dönemle ters fiş önerisi' })
    expect(document.querySelector('[data-periods="forbidden"]')?.textContent).toContain('dönemlerini okuma yetkiniz yok')
    expect((screen.getByRole('button', { name: 'Öneriyi gönder' }) as HTMLButtonElement).disabled).toBe(true)
    expect((screen.getByLabelText('Dönem') as HTMLSelectElement).disabled).toBe(true)
    expect((screen.getByRole('button', { name: 'Vazgeç' }) as HTMLButtonElement).disabled).toBe(false)
    expect(requestsFor(recorded, '/accounting/periods')).toHaveLength(0)
  })

  it('does not use the journal detail propose control for this list', async () => {
    install({ capabilities: [ACCOUNTING_CAPABILITY.financeRejectionsList, ACCOUNTING_CAPABILITY.periodsList, ACCOUNTING_CAPABILITY.journalReversalPropose] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    expect(screen.queryByRole('button', { name: /Ters fiş öner/ })).toBeNull()
  })

  it('offers no propose action, active or disabled, without the reversal propose capability', async () => {
    const recorded = install({ capabilities: CHECKER })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    expect(screen.queryByRole('button', { name: /Ters fiş öner/ })).toBeNull()
    expect(requestsFor(recorded, '/accounting/periods')).toHaveLength(0)
  })

  it.each([
    ['the period list only', [ACCOUNTING_CAPABILITY.periodsList]],
    ['the journal list only', [ACCOUNTING_CAPABILITY.journalsList]],
    ['the propose control only', [ACCOUNTING_CAPABILITY.financeRejectionsProposeReversal]],
  ])('does not mount or read without the finance rejection list capability (%s)', async (_label, capabilities) => {
    const recorded = install({ capabilities })
    renderAt(FINANCE_REJECTIONS_PATH)
    await stateBlock('not-found')
    expect(requestsFor(recorded, LIST)).toHaveLength(0)
  })

  it('reads with the bound company only', async () => {
    const recorded = install({ capabilities: READER })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    const reads = requestsFor(recorded, LIST, 'GET')
    expect(reads).toHaveLength(1)
    expect(reads[0]!.headers['X-Company-Id']).toBe(COMPANY_A)
  })
})

describe('list states', () => {
  it('says there is nothing waiting when the list is empty', async () => {
    install({ lists: [() => list([])] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await stateBlock('empty-no-data')
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('reports a 403 to the auth boundary, which closes the route without disclosing anything', async () => {
    const recorded = install({ lists: [() => problem(403, { code: 'forbidden' })] })
    renderAt(FINANCE_REJECTIONS_PATH)
    // The house behaviour (accountPlan.test.tsx): the real boundary closes CapabilityRoute onto the neutral block.
    await stateBlock('not-found')
    expect(screen.queryByRole('table')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Tekrar dene' })).toBeNull()
    expect(requestsFor(recorded, LIST, 'GET')).toHaveLength(1)
  })

  it('offers a retry on 503 and shows the list after it', async () => {
    const recorded = install({ lists: [() => problem(503, { code: 'service_unavailable' }), () => list(ALL_STATUSES)] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await stateBlock('service-unavailable')
    fireEvent.click(screen.getByRole('button', { name: /Tekrar dene/i }))
    await screen.findByRole('table')
    expect(requestsFor(recorded, LIST, 'GET')).toHaveLength(2)
  })

  it.each([
    ['another company', () => json({ companyId: 'bbbbbbbb-0000-0000-0000-000000000002', items: [] })],
    ['an extra key', () => json({ companyId: COMPANY_A, items: [], nextCursor: null })],
    ['a numeric status', () => list([rejection({ status: 2 })])],
  ])('fails closed on a malformed answer (%s)', async (_label, responder) => {
    install({ lists: [responder] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await stateBlock('malformed-response')
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('shows the offline state when the read cannot leave', async () => {
    installFetch({ capabilities: READER, respond: (url) => (url.endsWith(LIST) ? Promise.reject(new TypeError('offline')) : undefined) })
    vi.spyOn(window.navigator, 'onLine', 'get').mockReturnValue(false)
    renderAt(FINANCE_REJECTIONS_PATH)
    await stateBlock('offline')
  })

  it('drops a late company-A answer after company B becomes current (stale)', async () => {
    let release: ((response: Response) => void) | null = null
    const delayed = new Promise<Response>((resolve) => {
      release = resolve
    })
    let companyAReadStarted = false
    installFetch({
      capabilities: READER,
      respond: (url, init) => {
        if (!url.endsWith(LIST)) return undefined
        const company = new Headers(init?.headers).get('X-Company-Id')
        if (company === COMPANY_A) {
          companyAReadStarted = true
          return delayed
        }
        return json({ companyId: COMPANY_B, items: [] })
      },
    })
    renderAt(FINANCE_REJECTIONS_PATH)
    await waitFor(() => expect(companyAReadStarted).toBe(true))
    fireEvent.change(screen.getByRole('combobox', { name: 'Şirket' }), { target: { value: COMPANY_B } })
    await stateBlock('empty-no-data')
    await act(async () => {
      release?.(list(ALL_STATUSES))
      await delayed
    })
    expect(screen.queryByRole('table')).toBeNull()
    expect(document.querySelector('[data-state="empty-no-data"]')).not.toBeNull()
  })

  it('shows loading while the list is on its way', async () => {
    installFetch({ capabilities: READER, respond: (url) => (url.endsWith(LIST) ? new Promise<Response>(() => undefined) : undefined) })
    renderAt(FINANCE_REJECTIONS_PATH)
    await stateBlock('initial-loading')
  })
})

describe('open-period proposal', () => {
  it('lists only open periods as choices and names why the others cannot be chosen', async () => {
    install({})
    renderAt(FINANCE_REJECTIONS_PATH)
    await openForm()
    const options = within(screen.getByLabelText('Dönem')).getAllByRole('option') as HTMLOptionElement[]
    const byValue = new Map(options.map((option) => [option.value, option]))
    expect(byValue.get(PERIOD_OCTOBER)?.disabled).toBe(false)
    expect(byValue.get(PERIOD_SEPTEMBER)?.disabled).toBe(true)
    expect(byValue.get(PERIOD_SEPTEMBER)?.textContent).toContain('kapalı, seçilemez')
    expect(byValue.get(PERIOD_AUGUST)?.disabled).toBe(true)
    expect(byValue.get(PERIOD_AUGUST)?.textContent).toContain('onaylanmadı, seçilemez')
    // The proposing row's own action is hidden while its form is open.
    expect(within(rowOf(EVENT_PERIOD)).queryByRole('button')).toBeNull()
  })

  it('sends one command with a client proposal id and key, then reads the list again', async () => {
    const recorded = install({
      lists: [() => list(ALL_STATUSES), () => list([rejection({ status: 'Proposed', proposalId: PROPOSAL })])],
      posts: [(body) => proposed(body)],
    })
    renderAt(FINANCE_REJECTIONS_PATH)
    await fillForm()
    submit()
    expect(await screen.findByText(/Ters fiş önerisi kaydedildi ve onay bekliyor/)).toBeTruthy()

    const posts = requestsFor(recorded, POST_PATH, 'POST')
    expect(posts).toHaveLength(1)
    const body = posts[0]!.body as Record<string, unknown>
    expect(body).toEqual({
      proposalId: body.proposalId,
      periodId: PERIOD_OCTOBER,
      transactionDate: '2026-10-01',
      accountingDate: '2026-10-01',
      valueDate: null,
      reason: 'SENTETIK öneri gerekçesi',
      journalId: null,
    })
    expect(typeof body.proposalId).toBe('string')
    expect(posts[0]!.headers['Idempotency-Key']).toMatch(/^[0-9a-f-]{36}$/)
    expect(posts[0]!.headers['Idempotency-Key']).not.toBe(body.proposalId)
    expect(posts[0]!.headers['X-Company-Id']).toBe(COMPANY_A)
    await waitFor(() => expect(requestsFor(recorded, LIST, 'GET')).toHaveLength(2))
    await waitFor(() => expect(rowOf(EVENT_PERIOD).textContent).toContain('Öneri onay bekliyor'))
    expect(screen.queryByRole('heading', { name: 'Açık dönemle ters fiş önerisi' })).toBeNull()
  })

  it('says when the server replayed an earlier result', async () => {
    install({ posts: [(body) => proposed(body, { 'Idempotency-Replayed': 'true' })] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await fillForm()
    submit()
    expect(await screen.findByText(/daha önce kaydedilmişti/)).toBeTruthy()
  })

  it('helps with a date outside the chosen period and sends nothing', async () => {
    const recorded = install({})
    renderAt(FINANCE_REJECTIONS_PATH)
    await fillForm({ accountingDate: '2026-11-02' })
    submit()
    expect((await screen.findByRole('alert')).textContent).toBe('Muhasebe tarihi seçilen dönemin içinde olmalı.')
    expect(requestsFor(recorded, POST_PATH, 'POST')).toHaveLength(0)
  })

  it.each([
    ['400 request_invalid', () => problem(400, { code: 'accounting_request_invalid' }), 'validation', 'request_invalid'],
    ['404 finance_rejection_not_found', () => problem(404), 'not-found', 'bulunamadı'],
    ['404 without a body', () => new Response(null, { status: 404 }), 'not-found', 'bulunamadı'],
    ['409 correction linked', () => problem(409, { code: 'finance_rejection_correction_linked' }), 'correction-linked', 'Önce düzeltme fişini ters çevirin'],
    ['409 not waiting', () => problem(409, { code: 'finance_rejection_not_waiting_for_period' }), 'not-waiting', 'dönem seçimi beklemiyor'],
    ['409 original unavailable', () => problem(409, { code: 'finance_rejection_original_unavailable' }), 'original-unavailable', 'kesinleşmiş muhasebe fişi yok'],
    ['409 concurrent change', () => problem(409, { code: 'accounting_concurrent_change' }), 'concurrent-change', 'aynı anda'],
    ['409 version conflict', () => problem(409, { code: 'accounting_version_conflict' }), 'concurrent-change', 'aynı anda'],
    ['409 content conflict', () => problem(409, { code: 'accounting_journal_reversal_proposal_content_conflict' }), 'content-conflict', 'başka içerikle'],
    ['422 period not open', () => problem(422, { code: 'finance_rejection_period_not_open' }), 'period-not-open', 'açık değil'],
    ['415', () => new Response(null, { status: 415 }), 'unsupported-media', '415'],
  ])('maps %s to its own text and unfreezes the form', async (_label, responder, kind, text) => {
    install({ posts: [() => responder()] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await fillForm()
    submit()
    const alert = await waitFor(() => {
      const found = document.querySelector(`[data-failure="${kind}"]`)
      if (found === null) throw new Error('no failure yet')
      return found
    })
    expect(alert.textContent?.toLowerCase()).toContain(text.toLowerCase())
    expect((screen.getByRole('button', { name: 'Öneriyi gönder' }) as HTMLButtonElement).disabled).toBe(false)
    expect(document.querySelector('[data-outcome="unknown"]')).toBeNull()
  })

  it('keeps the same key and proposal id after an unknown 503 and resends exactly that snapshot', async () => {
    const recorded = install({
      lists: [() => list(ALL_STATUSES), () => list([rejection({ status: 'Proposed', proposalId: PROPOSAL })])],
      posts: [() => problem(503, { code: 'service_unavailable' }), (body) => proposed(body, { 'Idempotency-Replayed': 'true' })],
    })
    renderAt(FINANCE_REJECTIONS_PATH)
    await fillForm()
    submit()
    expect(await screen.findByText('Sonuç bilinmiyor')).toBeTruthy()
    expect(screen.getByText('Servis geçici olarak kullanılamıyor (503).')).toBeTruthy()
    // Frozen: no new attempt, no edit, no cancel.
    expect((screen.getByRole('button', { name: 'Öneriyi gönder' }) as HTMLButtonElement).disabled).toBe(true)
    expect((screen.getByLabelText('Gerekçe') as HTMLTextAreaElement).disabled).toBe(true)
    expect((screen.getByRole('button', { name: 'Vazgeç' }) as HTMLButtonElement).disabled).toBe(true)

    fireEvent.click(screen.getByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    expect(await screen.findByText(/daha önce kaydedilmişti/)).toBeTruthy()
    const posts = requestsFor(recorded, POST_PATH, 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[1]!.headers['Idempotency-Key']).toBe(posts[0]!.headers['Idempotency-Key'])
    expect(posts[1]!.body).toEqual(posts[0]!.body)
  })

  it('keeps the unknown snapshot across a remount and offers only the same send', async () => {
    const recorded = install({ posts: [() => Promise.reject(new TypeError('network')), (body) => proposed(body)] })
    const first = renderAt(FINANCE_REJECTIONS_PATH)
    await fillForm()
    submit()
    expect(await screen.findByText('Sonuç bilinmiyor')).toBeTruthy()
    first.view.unmount()

    renderAt(FINANCE_REJECTIONS_PATH)
    expect(await screen.findByText('Sonuç bilinmiyor')).toBeTruthy()
    expect(((await screen.findByLabelText('Gerekçe')) as HTMLTextAreaElement).value).toBe('SENTETIK öneri gerekçesi')
    fireEvent.click(screen.getByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    expect(await screen.findByText(/Ters fiş önerisi kaydedildi/)).toBeTruthy()
    const posts = requestsFor(recorded, POST_PATH, 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[1]!.headers['Idempotency-Key']).toBe(posts[0]!.headers['Idempotency-Key'])
    expect((posts[1]!.body as Record<string, unknown>).proposalId).toBe((posts[0]!.body as Record<string, unknown>).proposalId)
  })

  it('mints a new key and proposal id for a new attempt after a definite refusal', async () => {
    const recorded = install({ posts: [() => problem(422, { code: 'finance_rejection_period_not_open' }), (body) => proposed(body)] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await fillForm()
    submit()
    await waitFor(() => expect(document.querySelector('[data-failure="period-not-open"]')).not.toBeNull())
    submit()
    expect(await screen.findByText(/Ters fiş önerisi kaydedildi/)).toBeTruthy()
    const posts = requestsFor(recorded, POST_PATH, 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[1]!.headers['Idempotency-Key']).not.toBe(posts[0]!.headers['Idempotency-Key'])
    expect((posts[1]!.body as Record<string, unknown>).proposalId).not.toBe((posts[0]!.body as Record<string, unknown>).proposalId)
  })

  it('treats a 201 for another proposal as unknown, not success', async () => {
    install({ posts: [() => json(rejection({ status: 'Proposed', proposalId: PROPOSAL }), 201)] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await fillForm()
    submit()
    expect(await screen.findByText('Sonuç bilinmiyor')).toBeTruthy()
    expect(screen.getByText('Sunucu yanıtı beklenen biçimde değil.')).toBeTruthy()
  })

  it('reports a 403 on the proposal to the auth boundary, which closes the page; nothing is resent', async () => {
    const recorded = install({ posts: [() => problem(403, { code: 'forbidden' })] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await fillForm()
    submit()
    await stateBlock('not-found')
    expect(screen.queryByRole('button', { name: 'Öneriyi gönder' })).toBeNull()
    expect(requestsFor(recorded, POST_PATH, 'POST')).toHaveLength(1)
  })

  it('shows the periods read state and no form while the periods are unavailable', async () => {
    const recorded = install({ periods: () => problem(503, { code: 'service_unavailable' }) })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    fireEvent.click(within(rowOf(EVENT_PERIOD)).getByRole('button', { name: /Ters fiş öner/ }))
    await stateBlock('service-unavailable')
    expect(screen.queryByRole('button', { name: 'Öneriyi gönder' })).toBeNull()
    expect(requestsFor(recorded, POST_PATH, 'POST')).toHaveLength(0)
  })
})

// sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor (candidates route mocked).
describe('WaitingReview: choose the journal to reverse', () => {
  async function openReview() {
    await screen.findByRole('table')
    fireEvent.click(within(rowOf(EVENT_REVIEW)).getByRole('button', { name: /Ters fiş öner/ }))
    await screen.findByRole('heading', { name: 'Açık dönemle ters fiş önerisi' })
  }

  async function fillReview() {
    await openReview()
    await screen.findByRole('group', { name: 'Tersleyecek fiş' })
    fireEvent.change(screen.getByLabelText('Dönem'), { target: { value: PERIOD_OCTOBER } })
    fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-10-05' } })
    fireEvent.change(screen.getByLabelText('Muhasebe tarihi'), { target: { value: '2026-10-05' } })
    fireEvent.change(screen.getByLabelText('Gerekçe'), { target: { value: 'SENTETIK inceleme gerekçesi' } })
  }

  const radioOf = (journalId: string) => {
    const input = document.querySelector(`label[data-journal="${journalId}"] input[type="radio"]`)
    if (!(input instanceof HTMLInputElement)) throw new Error(`candidate ${journalId} missing`)
    return input
  }

  it('shows each candidate with the server facts and names why a reversed one cannot be chosen', async () => {
    const recorded = install({})
    renderAt(FINANCE_REJECTIONS_PATH)
    await openReview()
    const group = await screen.findByRole('group', { name: 'Tersleyecek fiş' })
    const free = group.querySelector(`label[data-journal="${JOURNAL_FREE}"]`)!
    expect(free.textContent).toContain('Asıl fiş')
    expect(group.querySelector(`label[data-journal="${JOURNAL_TAKEN}"]`)!.textContent).toContain('Düzeltme fişi')
    expect(free.textContent).toContain('2026-10-04')
    expect(free.textContent).toContain('synthetic-expense-payment')
    expect(free.textContent).toContain('1.250,5')
    // No currency code from the server: the currency id is shown instead.
    expect(free.querySelector('[data-currency="id"]')?.textContent).toBe(CURRENCY)
    expect(free.querySelector('[data-currency="code"]')).toBeNull()
    expect(free.textContent).toContain('2026-10-01 – 2026-10-31')
    expect(radioOf(JOURNAL_FREE).disabled).toBe(false)
    const taken = radioOf(JOURNAL_TAKEN)
    expect(taken.disabled).toBe(true)
    expect(document.getElementById(taken.getAttribute('aria-describedby')!)?.textContent).toContain('ters kaydı veya bekleyen önerisi var')
    expect(requestsFor(recorded, CANDIDATES_PATH, 'GET')[0]!.headers['X-Company-Id']).toBe(COMPANY_A)
    // No free-text journal id.
    expect(screen.queryAllByRole('textbox').every((box) => box.tagName === 'TEXTAREA')).toBe(true)
  })

  it('requires a choice and sends nothing without one', async () => {
    const recorded = install({})
    renderAt(FINANCE_REJECTIONS_PATH)
    await fillReview()
    submit()
    expect((await screen.findByRole('alert')).textContent).toBe('Tersleyecek fişi seçin.')
    expect(requestsFor(recorded, REVIEW_POST_PATH, 'POST')).toHaveLength(0)
  })

  it('sends the chosen journal with the proposal and reads the list again', async () => {
    const recorded = install({
      lists: [() => list(ALL_STATUSES), () => list([rejection({ eventId: EVENT_REVIEW, status: 'Proposed', proposalId: PROPOSAL })])],
      posts: [(body) => proposed(body, {}, EVENT_REVIEW)],
    })
    renderAt(FINANCE_REJECTIONS_PATH)
    await fillReview()
    fireEvent.click(radioOf(JOURNAL_FREE))
    submit()
    expect(await screen.findByText(/Ters fiş önerisi kaydedildi ve onay bekliyor/)).toBeTruthy()
    const posts = requestsFor(recorded, REVIEW_POST_PATH, 'POST')
    expect(posts).toHaveLength(1)
    expect(posts[0]!.body).toMatchObject({ journalId: JOURNAL_FREE, periodId: PERIOD_OCTOBER, accountingDate: '2026-10-05' })
    await waitFor(() => expect(requestsFor(recorded, LIST, 'GET').filter((request) => request.url.endsWith(LIST))).toHaveLength(2))
  })

  it('shows an unknown kind as sent, under "diğer"', async () => {
    install({ candidates: () => json(candidatesBody([candidate({ kind: 'Adjustment' })])) })
    renderAt(FINANCE_REJECTIONS_PATH)
    await openReview()
    await screen.findByRole('group', { name: 'Tersleyecek fiş' })
    expect(document.querySelector(`label[data-journal="${JOURNAL_FREE}"]`)!.textContent).toContain('diğer: Adjustment')
  })

  it('says plainly that no journal is posted yet when the candidates are empty, with nothing to select', async () => {
    const recorded = install({ candidates: () => json(candidatesBody([])) })
    renderAt(FINANCE_REJECTIONS_PATH)
    await openReview()
    expect(await screen.findByText(/henüz kesinleşmiş \(kayda geçmiş\) muhasebe fişi yok/)).toBeTruthy()
    expect(document.querySelector('input[type="radio"]')).toBeNull()
    submit()
    expect((await screen.findByRole('alert')).textContent).toBe('Tersleyecek fişi seçin.')
    expect(requestsFor(recorded, REVIEW_POST_PATH, 'POST')).toHaveLength(0)
  })

  it.each([
    ['400 accounting_request_invalid', () => problem(400, { code: 'accounting_request_invalid' }), 'malformed-response'],
    ['404 without a body', () => new Response(null, { status: 404 }), 'not-found'],
    ['409', () => problem(409, { code: 'accounting_concurrent_change' }), 'conflict'],
    ['503', () => problem(503, { code: 'service_unavailable' }), 'service-unavailable'],
    ['a malformed body', () => json({ ...candidatesBody([]), eventId: EVENT_PERIOD }), 'malformed-response'],
  ])('shows the candidates read state for %s and no form', async (_label, responder, kind) => {
    const recorded = install({ candidates: responder })
    renderAt(FINANCE_REJECTIONS_PATH)
    await openReview()
    await stateBlock(kind)
    expect(screen.queryByRole('button', { name: 'Öneriyi gönder' })).toBeNull()
    expect(requestsFor(recorded, REVIEW_POST_PATH, 'POST')).toHaveLength(0)
  })

  it('reports a 403 on the candidates to the auth boundary, which closes the page', async () => {
    install({ candidates: () => problem(403, { code: 'forbidden' }) })
    renderAt(FINANCE_REJECTIONS_PATH)
    await openReview()
    await stateBlock('not-found')
    expect(screen.queryByRole('table')).toBeNull()
  })
})

// ---------------------------------------------------------------------------------
// Contract 1c5e51b1 (sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor)
// ---------------------------------------------------------------------------------

const SAMPLE_ITEMS = sampleRejectionItems(COMPANY_A)
const sampleList = () => list(SAMPLE_ITEMS)
const S = (suffix: string) => sampleId(suffix)

describe('contract sample rows', () => {
  it('shows each sample row with its status, proposal status and the review reason verbatim', async () => {
    install({ capabilities: PROPOSER, lists: [sampleList] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')

    expect(rowOf(S('0101')).querySelector('[data-status-cell]')?.textContent).toBe('Dönem seçimi bekliyor')

    const many = rowOf(S('0102'))
    expect(many.textContent).toContain('Muhasebe incelemesi bekliyor')
    // A derived reason (from the current records) is followed by the note; a recorded one is shown as is.
    expect(many.querySelector('[data-review-reason]')?.textContent).toBe(`Gerekçe: ${SAMPLE_REVIEW_REASON_MANY_JOURNALS} (güncel kayıtlara göre)`)
    expect(many.querySelector('[data-review-reason-derived]')).not.toBeNull()
    expect(many.querySelector('[data-reopenable]')).toBeNull()

    const closed = rowOf(S('0103'))
    expect(closed.querySelector('[data-attention="closed-by-system"]')?.textContent).toBe('Sistem kapattı')
    expect(closed.querySelector('[data-review-reason]')?.textContent).toBe(`Gerekçe: ${SAMPLE_REVIEW_REASON_CLOSED}`)
    expect(closed.querySelector('[data-review-reason-derived]')).toBeNull()
    expect(closed.querySelector('[data-reopenable]')?.textContent).toBe(' — yeniden öneri açılabilir')
    expect(closed.querySelector('[data-proposal-status-label]')?.textContent).toContain('Sistem kapattı')

    const gm = rowOf(S('0104'))
    expect(gm.querySelector('[data-attention="reversal-rejected"]')?.textContent).toBe('Genel Müdür reddetti')
    expect(gm.querySelector('[data-review-reason]')?.textContent).toBe(`Gerekçe: ${SAMPLE_REVIEW_REASON_GM}`)
    expect(gm.querySelector('[data-reopenable]')?.textContent).toBe(' — yeniden öneri açılabilir')
    expect(gm.querySelector('[data-proposal-status-label]')?.textContent).toContain('Reddedildi')

    const none = rowOf(S('0105'))
    expect(none.textContent).toContain('Bu işlemin muhasebe fişi yok, ters fiş gerekmez')
    expect(none.textContent).toContain('Döviz alım satımı')

    const part = rowOf(S('0106'))
    expect(part.querySelector('[data-status-cell]')?.textContent).toBe('Genel Müdür onayı bekleniyor')
    expect(part.querySelector('[data-proposal-status-label]')?.textContent).toContain('Genel Müdür onayı bekleniyor')
    const parentLink = within(part).getByRole('link', { name: new RegExp(`…${S('0105').slice(-8)}$`) })
    expect(parentLink.getAttribute('href')).toBe(`#${rowOf(S('0105')).id}`)

    const pending = rowOf(S('0107'))
    expect(pending.querySelector('[data-status-cell]')?.textContent).toBe('Öneri onay bekliyor')
    expect(pending.querySelector('[data-proposal-status-label]')?.textContent).toContain('Onay bekliyor')
    expect(pending.textContent).toContain('Virman')
  })

  it('shows the parent as a reference when the parent row is not in the list', async () => {
    install({ capabilities: READER, lists: [() => list(SAMPLE_ITEMS.filter((item) => item.eventId !== S('0105')))] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    const part = rowOf(S('0106'))
    expect(part.querySelector('[data-parent]')?.textContent).toContain(S('0105').slice(-8))
    expect(part.querySelector('[data-parent] a')).toBeNull()
  })

  it('names the rejecting step of a ReversalRejected row only from rejectedByStep', async () => {
    const managerRow = sampleManagerRejectedItem(COMPANY_A)
    install({
      capabilities: READER,
      lists: [
        () =>
          list([
            rejection({ eventId: EVENT_REJECTED, status: 'ReversalRejected', proposalId: PROPOSAL_REJECTED, proposalStatus: 'Rejected', reviewReason: 'SENTETIK GM gerekçesi', rejectedByStep: 'general-manager' }),
            managerRow,
            // Proposal status Rejected without a step: neutral, never "Genel Müdür reddetti".
            rejection({ eventId: EVENT_UNKNOWN, status: 'ReversalRejected', proposalId: PROPOSAL, proposalStatus: 'Rejected', reviewReason: 'SENTETIK başka gerekçe' }),
            rejection({ eventId: EVENT_ORIGINAL, status: 'ReversalRejected', proposalId: PROPOSAL, proposalStatus: 'Rejected', reviewReason: 'SENTETIK üçüncü gerekçe', rejectedByStep: 'board' }),
          ]),
      ],
    })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    const gm = rowOf(EVENT_REJECTED)
    expect(gm.querySelector('[data-status-cell]')?.textContent).toBe('Genel Müdür reddettiGerekçe: SENTETIK GM gerekçesi — yeniden öneri açılabilir')

    const manager = rowOf(managerRow.eventId)
    expect(manager.querySelector('[data-attention="reversal-rejected"]')?.textContent).toBe('Muhasebe onayında reddedildi')
    expect(manager.querySelector('[data-status-cell]')?.textContent).toBe(
      `Muhasebe onayında reddedildiGerekçe: ${SAMPLE_REVIEW_REASON_MANAGER} — yeniden öneri açılabilir`,
    )
    expect(manager.textContent).not.toContain('Genel Müdür reddetti')

    const neutral = rowOf(EVENT_UNKNOWN)
    expect(neutral.querySelector('[data-status-cell]')?.textContent).toBe('Ters fiş önerisi reddedildiGerekçe: SENTETIK başka gerekçe — yeniden öneri açılabilir')
    expect(neutral.textContent).not.toContain('Genel Müdür reddetti')

    const unrecognised = rowOf(EVENT_ORIGINAL)
    expect(unrecognised.querySelector('[data-attention="reversal-rejected"]')?.textContent).toBe('Ters fiş önerisi reddedildi')
    expect(unrecognised.querySelector('[data-rejected-by-step-unknown]')?.textContent).toBe('Sunucudaki ret adımı: board')
    expect(unrecognised.textContent).toContain('yeniden öneri açılabilir')
  })

  it('keeps the list readable with an unrecognised reason source and shows it as such', async () => {
    install({
      capabilities: READER,
      lists: [() => list([rejection({ eventId: EVENT_REVIEW, status: 'WaitingReview', reviewReason: 'SENTETIK inceleme', reviewReasonSource: 'estimated' })])],
    })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    const row = rowOf(EVENT_REVIEW)
    expect(row.querySelector('[data-review-reason]')?.textContent).toBe('Gerekçe: SENTETIK inceleme')
    expect(row.querySelector('[data-review-reason-source-unknown]')?.textContent).toBe('Sunucudaki gerekçe kaynağı: estimated')
  })

  it('keeps the list readable with an unknown proposal status', async () => {
    install({ capabilities: READER, lists: [() => list([rejection({ eventId: EVENT_PROPOSED, status: 'Proposed', proposalId: PROPOSAL, proposalStatus: 'AwaitingBoard' })])] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    const row = rowOf(EVENT_PROPOSED)
    expect(row.textContent).toContain('Tanınmayan öneri durumu')
    expect(row.textContent).toContain('AwaitingBoard')
  })

  it('notes the 100-row limit only when the server sent 100 rows', async () => {
    const hundred = Array.from({ length: 100 }, (_, index) =>
      rejection({ eventId: `f1000000-0000-4000-8000-${(0x1000 + index).toString(16).padStart(12, '0')}`, status: 'WaitingOriginal' }),
    )
    install({ capabilities: READER, lists: [() => list(hundred)] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    expect(document.querySelector('[data-list="max"]')?.textContent).toContain('en fazla 100')
  })

  it('has no limit note for a shorter list', async () => {
    install({ capabilities: READER, lists: [sampleList] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    expect(document.querySelector('[data-list="max"]')).toBeNull()
  })
})

describe('propose button matrix', () => {
  const PROPOSABLE = [S('0101'), S('0102'), S('0103'), S('0104')]
  const NOT_PROPOSABLE = [S('0105'), S('0106'), S('0107')]

  it('offers the button only on WaitingPeriod, WaitingReview and ReversalRejected rows', async () => {
    install({ capabilities: PROPOSER, lists: [sampleList] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    for (const eventId of PROPOSABLE) expect(within(rowOf(eventId)).getByRole('button', { name: /Ters fiş öner/ })).toBeTruthy()
    for (const eventId of NOT_PROPOSABLE) expect(within(rowOf(eventId)).queryByRole('button')).toBeNull()
  })

  it.each([
    ['reader', READER],
    ['checker', CHECKER],
  ])('offers no button anywhere to a %s', async (_label, capabilities) => {
    install({ capabilities, lists: [sampleList] })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    expect(screen.queryByRole('button', { name: /Ters fiş öner/ })).toBeNull()
  })
})

describe('re-proposing a rejected reversal', () => {
  async function openRejected() {
    await screen.findByRole('table')
    fireEvent.click(within(rowOf(EVENT_REJECTED)).getByRole('button', { name: /Ters fiş öner/ }))
    await screen.findByRole('heading', { name: 'Açık dönemle ters fiş önerisi' })
  }

  async function fill() {
    await waitFor(() => expect((screen.getByLabelText('Dönem') as HTMLSelectElement).options.length).toBeGreaterThan(1))
    fireEvent.change(screen.getByLabelText('Dönem'), { target: { value: PERIOD_OCTOBER } })
    fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-10-05' } })
    fireEvent.change(screen.getByLabelText('Muhasebe tarihi'), { target: { value: '2026-10-05' } })
    fireEvent.change(screen.getByLabelText('Gerekçe'), { target: { value: 'SENTETIK yeniden öneri' } })
  }

  const REJECTED_POST = `${LIST}/${EVENT_REJECTED}/reversal-proposals`

  it('sends journalId null when the source has a single posted journal', async () => {
    const recorded = install({
      candidates: (url) => json(candidatesBody([candidate()], eventOfCandidatesUrl(url))),
      posts: [(body) => proposed(body, {}, EVENT_REJECTED)],
    })
    renderAt(FINANCE_REJECTIONS_PATH)
    await openRejected()
    await fill()
    expect(screen.queryByRole('group', { name: 'Tersleyecek fiş' })).toBeNull()
    submit()
    expect(await screen.findByText(/Ters fiş önerisi kaydedildi/)).toBeTruthy()
    expect(requestsFor(recorded, REJECTED_POST, 'POST')[0]!.body).toMatchObject({ journalId: null, periodId: PERIOD_OCTOBER })
  })

  it('requires the journal choice when the source has several posted journals', async () => {
    const recorded = install({
      candidates: (url) => json(candidatesBody([candidate(), candidate({ journalId: JOURNAL_TAKEN })], eventOfCandidatesUrl(url))),
      posts: [(body) => proposed(body, {}, EVENT_REJECTED)],
    })
    renderAt(FINANCE_REJECTIONS_PATH)
    await openRejected()
    await screen.findByRole('group', { name: 'Tersleyecek fiş' })
    await fill()
    submit()
    expect((await screen.findByRole('alert')).textContent).toBe('Tersleyecek fişi seçin.')
    expect(requestsFor(recorded, REJECTED_POST, 'POST')).toHaveLength(0)
    const radio = document.querySelector(`label[data-journal="${JOURNAL_TAKEN}"] input[type="radio"]`) as HTMLInputElement
    fireEvent.click(radio)
    submit()
    expect(await screen.findByText(/Ters fiş önerisi kaydedildi/)).toBeTruthy()
    expect(requestsFor(recorded, REJECTED_POST, 'POST')[0]!.body).toMatchObject({ journalId: JOURNAL_TAKEN })
  })
})

describe('system close on submit (409 finance_rejection_correction_linked)', () => {
  it('shows the written reason and reads the list again, where the row is back in review', async () => {
    const recorded = install({
      lists: [
        () => list(ALL_STATUSES),
        () =>
          list([
            rejection({ status: 'WaitingReview', proposalStatus: 'ClosedBySystem', reviewReason: 'SENTETIK sistem kapattı gerekçesi' }),
          ]),
      ],
      posts: [() => problem(409, { code: 'finance_rejection_correction_linked' })],
    })
    renderAt(FINANCE_REJECTIONS_PATH)
    await fillForm()
    submit()
    const alert = await waitFor(() => {
      const found = document.querySelector('[data-failure="correction-linked"]')
      if (found === null) throw new Error('no failure yet')
      return found
    })
    expect(alert.textContent).toBe('Sistem kapattı: asıl fişe sonradan düzeltme fişi bağlandı. Önce düzeltme fişini ters çevirin.')
    await waitFor(() => expect(requestsFor(recorded, LIST, 'GET').filter((request) => request.url.endsWith(LIST))).toHaveLength(2))
    await waitFor(() => expect(rowOf(EVENT_PERIOD).textContent).toContain('SENTETIK sistem kapattı gerekçesi'))
    expect(rowOf(EVENT_PERIOD).querySelector('[data-attention="closed-by-system"]')?.textContent).toBe('Sistem kapattı')
    expect(document.querySelector('[data-outcome="unknown"]')).toBeNull()
  })
})

describe('candidate currency', () => {
  it('shows the server currency code, or the currency id when the code is null (sample §4)', async () => {
    const eventId = S('0102')
    install({
      lists: [sampleList],
      candidates: () => json(sampleCandidates(COMPANY_A, eventId)),
    })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    fireEvent.click(within(rowOf(eventId)).getByRole('button', { name: /Ters fiş öner/ }))
    const group = await screen.findByRole('group', { name: 'Tersleyecek fiş' })
    const coded = group.querySelector(`label[data-journal="${S('0401')}"]`)!
    expect(coded.querySelector('[data-currency="code"]')?.textContent).toBe('TRY')
    expect(coded.querySelector('[data-currency="id"]')).toBeNull()
    expect(coded.textContent).toContain('1.250,5')
    const uncoded = group.querySelector(`label[data-journal="${S('0402')}"]`)!
    expect(uncoded.querySelector('[data-currency="id"]')?.textContent).toBe(S('0602'))
    expect(uncoded.querySelector('[data-currency="code"]')).toBeNull()
  })

  it('shows the service-unavailable state when the candidates answer 503', async () => {
    install({ candidates: () => problem(503, { code: 'service_unavailable' }) })
    renderAt(FINANCE_REJECTIONS_PATH)
    await screen.findByRole('table')
    fireEvent.click(within(rowOf(EVENT_REVIEW)).getByRole('button', { name: /Ters fiş öner/ }))
    await stateBlock('service-unavailable')
    expect(screen.getByRole('button', { name: /Tekrar dene/i })).toBeTruthy()
  })
})
