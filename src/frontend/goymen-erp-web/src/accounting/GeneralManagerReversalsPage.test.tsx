/**
 * S26b "Genel Müdür ters kayıt onayları" — component/DOM tests through the real shell, the capability gate and the
 * auth boundary, over SENTETIK samples of contract 1c5e51b1 §6. NOT real-API, real-SQL or browser acceptance.
 */

import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ACCOUNTING_CAPABILITY, ACCOUNTING_ROUTE, financeRejectionRowPath, journalReversalApprovalPath } from './capabilities'
import { clearPendingGmDecisions } from './gmReversalApi'
import { SAMPLE_GM_REJECT_REASON, sampleGmDecision, sampleGmItem, sampleGmList, sampleId } from './financeRejectionTestSamples'
import { COMPANY_A, installFetch, json, problem, renderAt, requestsFor } from './testHarness'

const PATH = ACCOUNTING_ROUTE.journalReversalGeneralManager
const LIST = '/accounting/journal-reversal-proposals/awaiting-general-manager'
const PROPOSAL = sampleId('0306')
const OTHER = sampleId('0308')
const APPROVE_URL = `/accounting/journal-reversal-proposals/${PROPOSAL}/general-manager-approval`
const REJECT_URL = `/accounting/journal-reversal-proposals/${PROPOSAL}/general-manager-rejection`
const GM = [ACCOUNTING_CAPABILITY.journalReversalGeneralManager]
const REPLAY = { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-correlation' }

const list = (items: readonly unknown[] = [sampleGmItem()]) => json(sampleGmList(COMPANY_A, items))
const approved = (headers: Record<string, string> = {}) => json(sampleGmDecision('approve', COMPANY_A), 200, headers)
const rejected = (headers: Record<string, string> = {}) => json(sampleGmDecision('reject', COMPANY_A), 200, headers)

interface Options {
  readonly capabilities?: readonly string[]
  readonly lists?: ReadonlyArray<() => Response | Promise<Response>>
  readonly decisions?: ReadonlyArray<(url: string, body: Record<string, unknown>) => Response | Promise<Response>>
}

function install({ capabilities = GM, lists = [() => list()], decisions = [] }: Options = {}) {
  let listCalls = 0
  let decisionCalls = 0
  return installFetch({
    capabilities,
    respond: (url, init) => {
      if (url.endsWith(LIST) && (init?.method ?? 'GET') === 'GET') {
        const responder = lists[Math.min(listCalls, lists.length - 1)]!
        listCalls += 1
        return responder()
      }
      if (init?.method === 'POST' && url.includes('/general-manager-')) {
        const responder = decisions[Math.min(decisionCalls, decisions.length - 1)]!
        decisionCalls += 1
        return responder(url, JSON.parse(init.body as string) as Record<string, unknown>)
      }
      return undefined
    },
  })
}

function rowOf(proposalId: string): HTMLElement {
  const row = document.querySelector(`tr[data-proposal="${proposalId}"]`)
  if (!(row instanceof HTMLElement)) throw new Error(`row ${proposalId} missing`)
  return row
}

async function stateBlock(kind: string): Promise<Element> {
  return waitFor(() => {
    const found = document.querySelector(`[data-state="${kind}"]`)
    if (found === null) throw new Error(`no ${kind} state yet`)
    return found
  })
}

async function openDetail(proposalId: string = PROPOSAL) {
  await screen.findByRole('table')
  fireEvent.click(within(rowOf(proposalId)).getByRole('button', { name: /Ayrıntı/ }))
  return screen.findByRole('heading', { name: 'Öneri ayrıntısı' })
}

const approveButton = () => screen.getByRole('button', { name: 'Onayla' }) as HTMLButtonElement
const rejectButton = () => screen.getByRole('button', { name: 'Reddet' }) as HTMLButtonElement
const reasonBox = () => screen.getByLabelText('Ret gerekçesi') as HTMLTextAreaElement
const listReads = (recorded: ReturnType<typeof install>) => requestsFor(recorded, LIST, 'GET').filter((request) => request.url.endsWith(LIST))

async function failureOf(kind: string): Promise<Element> {
  return waitFor(() => {
    const found = document.querySelector(`[data-failure="${kind}"]`)
    if (found === null) throw new Error(`no ${kind} yet`)
    return found
  })
}

beforeEach(() => clearPendingGmDecisions())

afterEach(() => {
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

describe('General Manager list', () => {
  it('shows the server columns with the kind, the formatted server amount and the source links', async () => {
    install({ capabilities: [...GM, ACCOUNTING_CAPABILITY.financeRejectionsList, ACCOUNTING_CAPABILITY.journalReversalApprove] })
    renderAt(PATH)
    await screen.findByRole('table')
    expect(screen.getByRole('columnheader', { name: 'Tür' })).toBeTruthy()
    const row = rowOf(PROPOSAL)
    expect(row.textContent).toContain('Finans reddi ters fişi')
    expect(row.textContent).toContain('2026-09-20')
    expect(row.querySelector('[data-total]')?.getAttribute('data-total')).toBe('1250.5')
    expect(row.textContent).toContain('1.250,5')
    expect(row.textContent).toContain('Finans reddi: SENTETIK kur hatası')
    expect(row.textContent).toContain(`…${sampleId('0011').slice(-8)}`)
    expect(row.textContent).toContain(`…${sampleId('0014').slice(-8)}`)
    expect(within(row).getByRole('link', { name: 'Finans reddini aç' }).getAttribute('href')).toBe(financeRejectionRowPath(sampleId('0106')))
    expect(within(row).getByRole('link', { name: 'Öneriyi aç' }).getAttribute('href')).toBe(journalReversalApprovalPath(PROPOSAL))
  })

  it('never shows the currency id, not even shortened or in an attribute; says the currency could not be read', async () => {
    const currencyId = sampleId('0601')
    install({ capabilities: [...GM, ACCOUNTING_CAPABILITY.financeRejectionsList, ACCOUNTING_CAPABILITY.journalReversalApprove] })
    renderAt(PATH)
    await screen.findByRole('table')
    const row = rowOf(PROPOSAL)
    expect(row.querySelector('[data-currency="unreadable"]')?.textContent).toBe('(para birimi okunamadı)')
    const page = () => document.body.innerHTML.toLowerCase()
    expect(page()).not.toContain(currencyId.toLowerCase())
    expect(page()).not.toContain(currencyId.slice(-8).toLowerCase())
    await openDetail()
    expect(document.querySelectorAll('[data-currency="unreadable"]').length).toBeGreaterThanOrEqual(2)
    expect(page()).not.toContain(currencyId.toLowerCase())
    expect(page()).not.toContain(currencyId.slice(-8).toLowerCase())
  })

  it('shows the finance rejection as a reference without the list capability, and no proposal link', async () => {
    install()
    renderAt(PATH)
    await screen.findByRole('table')
    const row = rowOf(PROPOSAL)
    expect(within(row).queryByRole('link')).toBeNull()
    expect(row.querySelector('[data-finance-rejection]')?.textContent).toContain(sampleId('0106').slice(-8))
  })

  it('shows any other kind as sent, under "diğer"', async () => {
    install({ lists: [() => list([sampleGmItem({ kind: 'NormalJournalReversal', financeRejectionEventId: null })])] })
    renderAt(PATH)
    await screen.findByRole('table')
    expect(rowOf(PROPOSAL).textContent).toContain('diğer: NormalJournalReversal')
    expect(rowOf(PROPOSAL).querySelector('[data-finance-rejection]')).toBeNull()
  })

  it('reads with the bound company only', async () => {
    const recorded = install()
    renderAt(PATH)
    await screen.findByRole('table')
    const reads = listReads(recorded)
    expect(reads).toHaveLength(1)
    expect(reads[0]!.headers['X-Company-Id']).toBe(COMPANY_A)
  })

  it('notes the 100-row limit when the server sent 100 rows', async () => {
    const hundred = Array.from({ length: 100 }, (_, index) => sampleGmItem({ proposalId: sampleId(String(0x3000 + index)) }))
    install({ lists: [() => list(hundred)] })
    renderAt(PATH)
    await screen.findByRole('table')
    expect(document.querySelector('[data-list="max"]')?.textContent).toContain('en fazla 100')
  })

  it('does not mount or read without the General Manager capability', async () => {
    const recorded = install({ capabilities: [ACCOUNTING_CAPABILITY.journalReversalApprove, ACCOUNTING_CAPABILITY.financeRejectionsList] })
    renderAt(PATH)
    await stateBlock('not-found')
    expect(listReads(recorded)).toHaveLength(0)
  })
})

describe('General Manager list states', () => {
  it('shows loading while the list is on its way', async () => {
    install({ lists: [() => new Promise<Response>(() => undefined)] })
    renderAt(PATH)
    await stateBlock('initial-loading')
  })

  it('says there is nothing waiting when the list is empty', async () => {
    install({ lists: [() => list([])] })
    renderAt(PATH)
    await stateBlock('empty-no-data')
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('closes the route on a 403 of the list read, without disclosing anything', async () => {
    const recorded = install({ lists: [() => problem(403, { code: 'forbidden' })] })
    renderAt(PATH)
    await stateBlock('not-found')
    expect(screen.queryByRole('table')).toBeNull()
    expect(listReads(recorded)).toHaveLength(1)
  })

  it('says the General Manager rule is unreadable on 503 and retries', async () => {
    const recorded = install({ lists: [() => problem(503, { code: 'service_unavailable' }), () => list()] })
    renderAt(PATH)
    await stateBlock('service-unavailable')
    expect(document.querySelector('[data-gm="service-unavailable"]')?.textContent).toBe('Genel Müdür onay kuralı şu an okunamıyor; öneri bekliyor.')
    fireEvent.click(screen.getByRole('button', { name: /Tekrar dene/i }))
    await screen.findByRole('table')
    expect(listReads(recorded)).toHaveLength(2)
  })

  it.each([
    ['another company', () => json(sampleGmList('bbbbbbbb-0000-0000-0000-000000000002'))],
    ['an extra key', () => json({ ...sampleGmList(COMPANY_A), nextCursor: null })],
    ['a numeric amount', () => list([sampleGmItem({ totalDebit: 1250.5 })])],
    ['a missing canDecide', () => list([(({ canDecide: _drop, ...rest }) => rest)(sampleGmItem())])],
  ])('fails closed on a malformed answer (%s)', async (_label, responder) => {
    install({ lists: [responder] })
    renderAt(PATH)
    await stateBlock('malformed-response')
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('shows the offline state when the read cannot leave', async () => {
    install({ lists: [() => Promise.reject(new TypeError('offline'))] })
    vi.spyOn(window.navigator, 'onLine', 'get').mockReturnValue(false)
    renderAt(PATH)
    await stateBlock('offline')
  })
})

describe('four-eyes rule', () => {
  it('shows no buttons and the written reason when the server says the actor cannot decide', async () => {
    const recorded = install({ lists: [() => list([sampleGmItem({ canDecide: false })])] })
    renderAt(PATH)
    await openDetail()
    expect(document.querySelector('[data-cannot-decide]')?.textContent).toBe(
      'Bu öneride karar veremezsiniz: öneren, ilk onaylayan, Finans\u2019ta reddeden veya kaydeden kişi karar veremez (dört göz kuralı). Karar başka bir Genel Müdür yetkilisinindir.',
    )
    expect(screen.queryByRole('button', { name: 'Onayla' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Reddet' })).toBeNull()
    expect(screen.queryByLabelText('Ret gerekçesi')).toBeNull()
    expect(requestsFor(recorded, '/general-manager-', 'POST')).toHaveLength(0)
  })

  it('shows the same written reason on a 403 decision and keeps the page open', async () => {
    const recorded = install({ decisions: [() => problem(403, { code: 'forbidden' })] })
    renderAt(PATH)
    await openDetail()
    fireEvent.click(approveButton())
    const alert = await failureOf('forbidden')
    expect(alert.textContent).toContain('dört göz kuralı')
    // A command refusal, not a read refusal: the list and the detail stay on screen.
    expect(screen.getByRole('table')).toBeTruthy()
    expect(document.querySelector('[data-state="not-found"]')).toBeNull()
    expect(requestsFor(recorded, APPROVE_URL, 'POST')).toHaveLength(1)
  })
})

describe('approve', () => {
  it('sends the expected version with a key, then reads the list again', async () => {
    const recorded = install({ lists: [() => list(), () => list([])], decisions: [() => approved()] })
    renderAt(PATH)
    await openDetail()
    fireEvent.click(approveButton())
    expect(await screen.findByText(/Ters fiş onaylandı ve kaydedildi/)).toBeTruthy()
    const posts = requestsFor(recorded, APPROVE_URL, 'POST')
    expect(posts).toHaveLength(1)
    expect(posts[0]!.body).toEqual({ expectedVersion: 2 })
    expect(posts[0]!.headers['Idempotency-Key']).toMatch(/^[0-9a-f-]{36}$/)
    expect(posts[0]!.headers['X-Company-Id']).toBe(COMPANY_A)
    await waitFor(() => expect(listReads(recorded)).toHaveLength(2))
    await stateBlock('empty-no-data')
  })

  it('says when the server replayed an earlier decision', async () => {
    install({ lists: [() => list(), () => list([])], decisions: [() => approved(REPLAY)] })
    renderAt(PATH)
    await openDetail()
    fireEvent.click(approveButton())
    expect(await screen.findByText(/daha önce kaydedilmişti/)).toBeTruthy()
  })

  it('treats a replay flag without the original correlation id as unknown', async () => {
    install({ decisions: [() => approved({ 'Idempotency-Replayed': 'true' })] })
    renderAt(PATH)
    await openDetail()
    fireEvent.click(approveButton())
    expect(await screen.findByText('Sonuç bilinmiyor')).toBeTruthy()
  })

  it('treats a 200 showing a rejection as unknown, not success', async () => {
    install({ decisions: [() => rejected()] })
    renderAt(PATH)
    await openDetail()
    fireEvent.click(approveButton())
    expect(await screen.findByText('Sonuç bilinmiyor')).toBeTruthy()
    expect(screen.getByText('Sunucu yanıtı beklenen biçimde değil.')).toBeTruthy()
  })

  it('keeps the same key after an unknown 503 (rule unreadable) and resends exactly that snapshot', async () => {
    const recorded = install({
      lists: [() => list(), () => list([])],
      decisions: [() => problem(503, { code: 'service_unavailable' }), () => approved(REPLAY)],
    })
    renderAt(PATH)
    await openDetail()
    fireEvent.click(approveButton())
    expect(await screen.findByText('Sonuç bilinmiyor')).toBeTruthy()
    expect(document.querySelector('[data-unknown="service"]')?.textContent).toBe('Genel Müdür onay kuralı şu an okunamıyor; öneri bekliyor.')
    expect(approveButton().disabled).toBe(true)
    expect(rejectButton().disabled).toBe(true)
    expect(reasonBox().disabled).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    expect(await screen.findByText(/Ters fiş onaylandı/)).toBeTruthy()
    const posts = requestsFor(recorded, APPROVE_URL, 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[1]!.headers['Idempotency-Key']).toBe(posts[0]!.headers['Idempotency-Key'])
    expect(posts[1]!.body).toEqual(posts[0]!.body)
  })

  it('keeps the unknown snapshot across a remount and offers only the same send', async () => {
    const recorded = install({ lists: [() => list()], decisions: [() => Promise.reject(new TypeError('network')), () => approved()] })
    const first = renderAt(PATH)
    await openDetail()
    fireEvent.click(approveButton())
    expect(await screen.findByText('Sonuç bilinmiyor')).toBeTruthy()
    first.view.unmount()

    renderAt(PATH)
    expect(await screen.findByText('Sonuç bilinmiyor')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    expect(await screen.findByText(/Ters fiş onaylandı/)).toBeTruthy()
    const posts = requestsFor(recorded, APPROVE_URL, 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[1]!.headers['Idempotency-Key']).toBe(posts[0]!.headers['Idempotency-Key'])
  })

  it('mints a new key for a new attempt after a definite refusal', async () => {
    const recorded = install({ decisions: [() => problem(422, { code: 'accounting_period_closed' }), () => approved()], lists: [() => list(), () => list([])] })
    renderAt(PATH)
    await openDetail()
    fireEvent.click(approveButton())
    expect((await failureOf('rule')).textContent).toContain('accounting_period_closed')
    expect(approveButton().disabled).toBe(false)
    fireEvent.click(approveButton())
    expect(await screen.findByText(/Ters fiş onaylandı/)).toBeTruthy()
    const posts = requestsFor(recorded, APPROVE_URL, 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[1]!.headers['Idempotency-Key']).not.toBe(posts[0]!.headers['Idempotency-Key'])
  })
})

describe('reject', () => {
  it('requires a reason and sends nothing without one', async () => {
    const recorded = install()
    renderAt(PATH)
    await openDetail()
    fireEvent.change(reasonBox(), { target: { value: '   ' } })
    fireEvent.click(rejectButton())
    expect(document.querySelector('[data-issue="reason"]')?.textContent).toBe('Ret gerekçesi boş olamaz ve 1024 karakteri geçemez.')
    expect(reasonBox().getAttribute('aria-invalid')).toBe('true')
    expect(requestsFor(recorded, '/general-manager-', 'POST')).toHaveLength(0)
  })

  it('sends the reason with the expected version and says the rejection is unresolved and reopened', async () => {
    const recorded = install({ lists: [() => list(), () => list([])], decisions: [() => rejected()] })
    renderAt(PATH)
    await openDetail()
    fireEvent.change(reasonBox(), { target: { value: `  ${SAMPLE_GM_REJECT_REASON} ` } })
    fireEvent.click(rejectButton())
    expect(
      await screen.findByText('Ters fiş reddedildi, çözülmedi — Finans reddi muhasebe listesinde yeniden öneriye açıldı'),
    ).toBeTruthy()
    const posts = requestsFor(recorded, REJECT_URL, 'POST')
    expect(posts).toHaveLength(1)
    expect(posts[0]!.body).toEqual({ expectedVersion: 2, reason: SAMPLE_GM_REJECT_REASON })
    expect(posts[0]!.headers['Idempotency-Key']).toMatch(/^[0-9a-f-]{36}$/)
    await waitFor(() => expect(listReads(recorded)).toHaveLength(2))
  })

  it('says only "unresolved" for a kind that does not answer a Finance rejection', async () => {
    install({
      lists: [() => list([sampleGmItem({ kind: 'NormalJournalReversal', financeRejectionEventId: null })]), () => list([])],
      decisions: [() => rejected()],
    })
    renderAt(PATH)
    await openDetail()
    fireEvent.change(reasonBox(), { target: { value: SAMPLE_GM_REJECT_REASON } })
    fireEvent.click(rejectButton())
    const notice = await waitFor(() => {
      const found = document.querySelector('[data-outcome="rejected"]')
      if (found === null) throw new Error('no notice yet')
      return found
    })
    expect(notice.textContent).toBe('Ters fiş reddedildi, çözülmedi')
  })

  it('shows the server reason-field refusal at the field and mints a new key next time', async () => {
    const recorded = install({
      lists: [() => list(), () => list([])],
      decisions: [() => problem(400, { code: 'accounting_request_invalid', field: 'reason' }), () => rejected()],
    })
    renderAt(PATH)
    await openDetail()
    fireEvent.change(reasonBox(), { target: { value: SAMPLE_GM_REJECT_REASON } })
    fireEvent.click(rejectButton())
    await waitFor(() => expect(document.querySelector('[data-issue="reason"]')).not.toBeNull())
    fireEvent.click(rejectButton())
    expect(await screen.findByText(/Ters fiş reddedildi, çözülmedi/)).toBeTruthy()
    const posts = requestsFor(recorded, REJECT_URL, 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[1]!.headers['Idempotency-Key']).not.toBe(posts[0]!.headers['Idempotency-Key'])
  })

  it('keeps the same key and reason after an unknown outcome', async () => {
    const recorded = install({
      lists: [() => list(), () => list([])],
      decisions: [() => new Response('<html>', { status: 502 }), () => rejected(REPLAY)],
    })
    renderAt(PATH)
    await openDetail()
    fireEvent.change(reasonBox(), { target: { value: SAMPLE_GM_REJECT_REASON } })
    fireEvent.click(rejectButton())
    expect(await screen.findByText('Sonuç bilinmiyor')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    expect(await screen.findByText(/Ters fiş reddedildi, çözülmedi/)).toBeTruthy()
    const posts = requestsFor(recorded, REJECT_URL, 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[1]!.headers['Idempotency-Key']).toBe(posts[0]!.headers['Idempotency-Key'])
    expect(posts[1]!.body).toEqual(posts[0]!.body)
  })
})

describe('stale proposal refusals reload the list', () => {
  it.each([
    [
      '409 accounting_version_conflict',
      () => problem(409, { code: 'accounting_version_conflict', field: 'expectedVersion', expectedVersion: '2', currentVersion: '3' }),
      'version-conflict',
      'Öneri bu arada değişti',
    ],
    [
      '409 not awaiting the General Manager',
      () => problem(409, { code: 'accounting_journal_reversal_not_awaiting_general_manager' }),
      'not-awaiting',
      'Bu öneri artık Genel Müdür onayı beklemiyor',
    ],
    ['404', () => new Response(null, { status: 404 }), 'not-found', 'bulunamadı'],
  ])('%s', async (_label, responder, kind, text) => {
    const recorded = install({
      lists: [() => list([sampleGmItem(), sampleGmItem({ proposalId: OTHER })]), () => list([sampleGmItem({ version: 3 }), sampleGmItem({ proposalId: OTHER })])],
      decisions: [() => responder()],
    })
    renderAt(PATH)
    await openDetail()
    fireEvent.click(approveButton())
    const notice = await waitFor(() => {
      const found = document.querySelector(`[data-outcome="refused"][data-failure="${kind}"]`)
      if (found === null) throw new Error('no notice yet')
      return found
    })
    expect(notice.textContent).toContain(text)
    await waitFor(() => expect(listReads(recorded)).toHaveLength(2))
    expect(screen.queryByRole('heading', { name: 'Öneri ayrıntısı' })).toBeNull()
  })

  it('names the awaiting-General-Manager conflict if it appears', async () => {
    install({ decisions: [() => problem(409, { code: 'accounting_journal_reversal_awaiting_general_manager' })] })
    renderAt(PATH)
    await openDetail()
    fireEvent.click(approveButton())
    const notice = await waitFor(() => {
      const found = document.querySelector('[data-outcome="refused"][data-failure="awaiting"]')
      if (found === null) throw new Error('no notice yet')
      return found
    })
    expect(notice.textContent).toContain('Genel Müdür onayı bekliyor')
  })

  it('after a version conflict, the next approval sends the new version with a new key', async () => {
    const recorded = install({
      lists: [() => list(), () => list([sampleGmItem({ version: 3 })]), () => list([])],
      decisions: [() => problem(409, { code: 'accounting_version_conflict' }), () => json(sampleGmDecision('approve', COMPANY_A, { version: 4 }))],
    })
    renderAt(PATH)
    await openDetail()
    fireEvent.click(approveButton())
    await waitFor(() => expect(listReads(recorded)).toHaveLength(2))
    await openDetail()
    fireEvent.click(approveButton())
    await waitFor(() => expect(requestsFor(recorded, APPROVE_URL, 'POST')).toHaveLength(2))
    const posts = requestsFor(recorded, APPROVE_URL, 'POST')
    expect(posts[1]!.body).toEqual({ expectedVersion: 3 })
    expect(posts[1]!.headers['Idempotency-Key']).not.toBe(posts[0]!.headers['Idempotency-Key'])
  })
})
