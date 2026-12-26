/**
 * ACC-V1 journal reversal screens — component/DOM tests through the real shell and gate, over SENTETIK fixtures.
 * NOT real-API, real-SQL or browser acceptance.
 */

import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ACCOUNTING_CAPABILITY, journalReversalApprovalPath } from './capabilities'
import {
  APPROVER,
  JOURNAL,
  PERIOD_SEPTEMBER,
  PREPARER,
  PROPOSAL,
  REVERSAL_JOURNAL,
  approvedReversalProposal,
  installFetch,
  journalDetail,
  json,
  problem,
  renderAt,
  requestsFor,
  reversalProposal,
} from './testHarness'

afterEach(() => {
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

const PROPOSER_CAPABILITIES = [
  ACCOUNTING_CAPABILITY.journalsList,
  ACCOUNTING_CAPABILITY.journalsDetail,
  ACCOUNTING_CAPABILITY.journalReversalPropose,
]
const CHECKER_CAPABILITIES = [
  ACCOUNTING_CAPABILITY.journalsList,
  ACCOUNTING_CAPABILITY.journalsDetail,
  ACCOUNTING_CAPABILITY.journalReversalApprove,
]
const PROPOSALS = '/accounting/journal-reversal-proposals'

function detailResponder(post: (init: RequestInit | undefined) => Response | Promise<Response>, journal = journalDetail()) {
  return (url: string, init: RequestInit | undefined) => {
    if (url.endsWith(`/accounting/journals/${JOURNAL}`)) return json(journal)
    if (url.endsWith(PROPOSALS) && init?.method === 'POST') return post(init)
    return undefined
  }
}

async function fillProposal() {
  await screen.findByRole('heading', { name: 'Ters kayıt öner' })
  fireEvent.change(screen.getByLabelText('İşlem tarihi', { selector: 'input' }), { target: { value: '2026-09-23' } })
  fireEvent.change(screen.getByLabelText('Muhasebe tarihi', { selector: 'input' }), { target: { value: '2026-09-24' } })
  fireEvent.change(screen.getByLabelText('Gerekçe'), { target: { value: 'SENTETIK gerekçe' } })
}

function bodyOf(request: { readonly body: unknown }) {
  return request.body as Record<string, unknown>
}

describe('reversal proposal on the journal detail', () => {
  it('stores one pending proposal for this journal and says the original is unchanged', async () => {
    const recorded = installFetch({
      capabilities: PROPOSER_CAPABILITIES,
      respond: detailResponder((init) => json({ ...reversalProposal(), proposalId: JSON.parse(init!.body as string).proposalId }, 201)),
    })
    renderAt(`/muhasebe/fisler/${JOURNAL}`)
    await fillProposal()
    // The period is prefilled from the journal and stays editable.
    expect((screen.getByLabelText('Ters kaydın dönemi (kimlik)') as HTMLInputElement).value).toBe(PERIOD_SEPTEMBER)
    fireEvent.click(screen.getByRole('button', { name: 'Ters kayıt öner' }))

    expect(await screen.findByText('Ters kayıt önerisi kaydedildi ve onay bekliyor. Asıl fiş değişmedi.')).toBeTruthy()
    const posts = requestsFor(recorded, PROPOSALS, 'POST')
    expect(posts).toHaveLength(1)
    expect(bodyOf(posts[0]!)).toMatchObject({
      sourceJournalId: JOURNAL, periodId: PERIOD_SEPTEMBER, transactionDate: '2026-09-23',
      accountingDate: '2026-09-24', valueDate: null, reason: 'SENTETIK gerekçe',
    })
    expect(posts[0]!.headers['Idempotency-Key']).toMatch(/^[0-9a-f-]{36}$/)
    expect(screen.getByText('Onay bekliyor')).toBeTruthy()
    // The proposer holds no approve capability here: no approval link is offered.
    expect(screen.queryByRole('link', { name: 'Onay ekranını aç' })).toBeNull()
  })

  it('freezes the form while in flight so rapid clicks send one command', async () => {
    let release: ((response: Response) => void) | undefined
    const pending = new Promise<Response>((resolve) => {
      release = resolve
    })
    const recorded = installFetch({ capabilities: PROPOSER_CAPABILITIES, respond: detailResponder(() => pending) })
    renderAt(`/muhasebe/fisler/${JOURNAL}`)
    await fillProposal()
    const submit = screen.getByRole('button', { name: 'Ters kayıt öner' })
    fireEvent.click(submit)
    fireEvent.click(submit)
    await waitFor(() => expect(requestsFor(recorded, PROPOSALS, 'POST')).toHaveLength(1))
    expect((submit as HTMLButtonElement).disabled).toBe(true)
    expect((screen.getByLabelText('Gerekçe') as HTMLTextAreaElement).disabled).toBe(true)
    const proposalId = bodyOf(requestsFor(recorded, PROPOSALS, 'POST')[0]!).proposalId
    release?.(json(reversalProposal({ proposalId }), 201))
    await screen.findByText('Onay bekliyor')
  })

  it('after an UNKNOWN outcome re-sends only the same key and the same proposal', async () => {
    let calls = 0
    const recorded = installFetch({
      capabilities: PROPOSER_CAPABILITIES,
      respond: detailResponder((init) => {
        calls += 1
        return calls === 1 ? problem(503) : json(reversalProposal({ proposalId: JSON.parse(init!.body as string).proposalId }), 201, { 'Idempotency-Replayed': 'true' })
      }),
    })
    renderAt(`/muhasebe/fisler/${JOURNAL}`)
    await fillProposal()
    fireEvent.click(screen.getByRole('button', { name: 'Ters kayıt öner' }))
    await screen.findByText('Sonuç bilinmiyor')
    // Nothing can be edited or submitted fresh while the outcome is unknown.
    expect((screen.getByRole('button', { name: 'Ters kayıt öner' }) as HTMLButtonElement).disabled).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: 'Aynı işlemi yeniden gönder' }))
    await screen.findByText('Bu öneri daha önce kaydedilmişti; sunucunun kayıtlı cevabı gösterildi.')
    const [first, second] = requestsFor(recorded, PROPOSALS, 'POST')
    expect(second!.headers['Idempotency-Key']).toBe(first!.headers['Idempotency-Key'])
    expect(second!.body).toEqual(first!.body)
  })

  it('shows a definite refusal by its code; a new attempt mints a new key and proposal id', async () => {
    let calls = 0
    const recorded = installFetch({
      capabilities: PROPOSER_CAPABILITIES,
      respond: detailResponder((init) => {
        calls += 1
        return calls === 1
          ? problem(422, { code: 'accounting_journal_reversal_period_not_found' })
          : json(reversalProposal({ proposalId: JSON.parse(init!.body as string).proposalId }), 201)
      }),
    })
    renderAt(`/muhasebe/fisler/${JOURNAL}`)
    await fillProposal()
    fireEvent.click(screen.getByRole('button', { name: 'Ters kayıt öner' }))
    expect(await screen.findByText('Bu şirkette seçilen dönem bulunamadı.')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Ters kayıt öner' }))
    await screen.findByText('Onay bekliyor')
    const [first, second] = requestsFor(recorded, PROPOSALS, 'POST')
    expect(second!.headers['Idempotency-Key']).not.toBe(first!.headers['Idempotency-Key'])
    expect(bodyOf(second!).proposalId).not.toBe(bodyOf(first!).proposalId)
  })

  it('refuses an invalid form locally and sends nothing', async () => {
    const recorded = installFetch({ capabilities: PROPOSER_CAPABILITIES, respond: detailResponder(() => problem(500)) })
    renderAt(`/muhasebe/fisler/${JOURNAL}`)
    await screen.findByRole('heading', { name: 'Ters kayıt öner' })
    fireEvent.click(screen.getByRole('button', { name: 'Ters kayıt öner' }))
    expect(await screen.findByText('İşlem tarihini girin.')).toBeTruthy()
    expect(requestsFor(recorded, PROPOSALS, 'POST')).toHaveLength(0)
  })

  it('is not offered without the propose capability, nor on a reversal journal', async () => {
    installFetch({
      capabilities: [ACCOUNTING_CAPABILITY.journalsList, ACCOUNTING_CAPABILITY.journalsDetail],
      respond: detailResponder(() => problem(500)),
    })
    const first = renderAt(`/muhasebe/fisler/${JOURNAL}`)
    await screen.findByText('Bu fiş bir kaynak kaydının türev muhasebe kaydıdır; ikinci bir para hareketi değildir.')
    expect(screen.queryByRole('heading', { name: 'Ters kayıt öner' })).toBeNull()
    first.view.unmount()
    vi.unstubAllGlobals()

    installFetch({
      capabilities: PROPOSER_CAPABILITIES,
      respond: detailResponder(() => problem(500), journalDetail({ kind: 'Reversal', linkedJournalId: REVERSAL_JOURNAL })),
    })
    renderAt(`/muhasebe/fisler/${JOURNAL}`)
    await screen.findByText('Bu fiş bir kaynak kaydının türev muhasebe kaydıdır; ikinci bir para hareketi değildir.')
    expect(screen.queryByRole('heading', { name: 'Ters kayıt öner' })).toBeNull()
  })
})

describe('reversal approval (maker ≠ checker)', () => {
  function approvalResponder(approve: () => Response | Promise<Response>, proposal = reversalProposal()) {
    return (url: string, init: RequestInit | undefined) => {
      if (url.endsWith(`${PROPOSALS}/${PROPOSAL}`) && (init?.method ?? 'GET') === 'GET') return json(proposal)
      if (url.endsWith(`${PROPOSALS}/${PROPOSAL}/approval`) && init?.method === 'POST') return approve()
      return undefined
    }
  }

  it('lets ANOTHER user approve once and links both journals', async () => {
    const recorded = installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: approvalResponder(() => json(approvedReversalProposal())),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    const approve = await screen.findByRole('button', { name: 'Ters kaydı onayla' })
    fireEvent.click(approve)
    fireEvent.click(approve)
    expect(await screen.findByText('Onaylandı: ters fiş oluşturuldu. Asıl fiş ve ters fiş birbirine bağlı kalır.')).toBeTruthy()
    const posts = requestsFor(recorded, `${PROPOSAL}/approval`, 'POST')
    expect(posts).toHaveLength(1)
    expect(posts[0]!.body).toEqual({ expectedVersion: 1 })
    expect(screen.getByRole('link', { name: 'Ters fişi aç' }).getAttribute('href')).toBe(`/muhasebe/fisler/${REVERSAL_JOURNAL}`)
    expect(screen.getByRole('link', { name: 'Asıl fişi aç' }).getAttribute('href')).toBe(`/muhasebe/fisler/${JOURNAL}`)
    expect(screen.queryByRole('button', { name: 'Ters kaydı onayla' })).toBeNull()
  })

  it('says the general manager still has to approve when the manager approval moves the proposal to that step', async () => {
    installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: approvalResponder(() => json(reversalProposal({ status: 'AwaitingGeneralManager', version: 2 }))),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    fireEvent.click(await screen.findByRole('button', { name: 'Ters kaydı onayla' }))
    expect(await screen.findByText('Onaylandı; Genel Müdür onayı bekliyor, ters fiş henüz yazılmadı.')).toBeTruthy()
    expect(screen.queryByText('Onaylandı: ters fiş oluşturuldu. Asıl fiş ve ters fiş birbirine bağlı kalır.')).toBeNull()
    expect(screen.queryByRole('link', { name: 'Ters fişi aç' })).toBeNull()
  })

  it('does not call a still-pending answer to an approval an approval', async () => {
    installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: approvalResponder(() => json(reversalProposal({ version: 2 }))),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    fireEvent.click(await screen.findByRole('button', { name: 'Ters kaydı onayla' }))
    expect(await screen.findByText('Sonuç bilinmiyor')).toBeTruthy()
    expect(screen.queryByText('Onaylandı; Genel Müdür onayı bekliyor, ters fiş henüz yazılmadı.')).toBeNull()
    expect(screen.queryByText('Onaylandı: ters fiş oluşturuldu. Asıl fiş ve ters fiş birbirine bağlı kalır.')).toBeNull()
  })

  it('never offers the approval to the proposer, even with the approve capability, and sends nothing', async () => {
    const recorded = installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: PREPARER,
      respond: approvalResponder(() => json(approvedReversalProposal())),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    const note = await screen.findByText('Öneren kendi önerisini reddedemez ve onaylayamaz; geri çekme de yoktur.')
    expect(note.getAttribute('data-maker-checker')).toBe('own-proposal')
    const page = screen.getByRole('heading', { name: 'Ters kayıt onayı' }).closest('section') as HTMLElement
    expect(within(page).queryByRole('button', { name: 'Ters kaydı onayla' })).toBeNull()
    expect(within(page).queryByRole('button', { name: 'Reddet' })).toBeNull()
    expect(within(page).queryByLabelText('Ret gerekçesi')).toBeNull()
    expect(requestsFor(recorded, '/approval', 'POST')).toHaveLength(0)
    expect(requestsFor(recorded, '/rejection', 'POST')).toHaveLength(0)
  })

  it('reports the server’s 403 to the auth boundary, which withdraws the approval control', async () => {
    const recorded = installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: approvalResponder(() => problem(403, { code: 'forbidden' })),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    fireEvent.click(await screen.findByRole('button', { name: 'Ters kaydı onayla' }))
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Ters kaydı onayla' })).toBeNull())
    expect(requestsFor(recorded, '/approval', 'POST')).toHaveLength(1)
  })

  it('shows an already-approved proposal without an approve action', async () => {
    installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: approvalResponder(() => problem(500), approvedReversalProposal()),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    expect(await screen.findByText('Onaylandı — ters fiş oluşturuldu')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Ters kaydı onayla' })).toBeNull()
  })

  it('stays closed and reads nothing while the server does not publish the approval', async () => {
    const recorded = installFetch({
      capabilities: [ACCOUNTING_CAPABILITY.journalsList, ACCOUNTING_CAPABILITY.journalsDetail],
      identityUserId: APPROVER,
      respond: approvalResponder(() => problem(500)),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    await waitFor(() => expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
    expect(requestsFor(recorded, PROPOSALS)).toHaveLength(0)
  })

  it('shows a proposal awaiting the general manager read-only, with no approve action (S26b status 4)', async () => {
    const recorded = installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: approvalResponder(() => problem(500), reversalProposal({ status: 'AwaitingGeneralManager', version: 2 })),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    expect(await screen.findByText('Genel müdür onayı bekliyor')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Ters kaydı onayla' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Reddet' })).toBeNull()
    expect(screen.getByRole('link', { name: 'Asıl fişi aç' })).toBeTruthy()
    expect(requestsFor(recorded, '/approval', 'POST')).toHaveLength(0)
  })
})


describe('manager rejection on the approval page (#1441 update 802305bf)', () => {
  const REJECTION = `${PROPOSALS}/${PROPOSAL}/rejection`
  const REASON = 'SENTETIK muhasebe onayında gerekçe yetersiz'

  function rejectedProposal(overrides: Record<string, unknown> = {}) {
    return reversalProposal({
      status: 'Rejected',
      version: 2,
      decidedBy: APPROVER,
      decidedAtUtc: '2026-09-24T10:00:00+00:00',
      decisionReason: REASON,
      ...overrides,
    })
  }

  /** `reads` answers successive GETs of the proposal (the last one repeats); `rejects` answers successive POSTs. */
  function rejectionResponder(
    rejects: ReadonlyArray<(init: RequestInit | undefined) => Response | Promise<Response>>,
    reads: ReadonlyArray<() => Response> = [() => json(reversalProposal())],
  ) {
    let readCalls = 0
    let rejectCalls = 0
    return (url: string, init: RequestInit | undefined) => {
      if (url.endsWith(`${PROPOSALS}/${PROPOSAL}`) && (init?.method ?? 'GET') === 'GET') {
        const read = reads[Math.min(readCalls, reads.length - 1)]!
        readCalls += 1
        return read()
      }
      if (url.endsWith(REJECTION) && init?.method === 'POST') {
        const answer = rejects[Math.min(rejectCalls, rejects.length - 1)]!
        rejectCalls += 1
        return answer(init)
      }
      return undefined
    }
  }

  const proposalReads = (recorded: ReturnType<typeof installFetch>) =>
    requestsFor(recorded, PROPOSALS, 'GET').filter((request) => request.url.endsWith(`${PROPOSALS}/${PROPOSAL}`))

  async function fillReason(reason = REASON) {
    fireEvent.change(await screen.findByLabelText('Ret gerekçesi'), { target: { value: reason } })
  }

  async function failureOf(kind: string): Promise<Element> {
    return waitFor(() => {
      const found = document.querySelector(`[data-failure="${kind}"]`)
      if (found === null) throw new Error(`no ${kind} yet`)
      return found
    })
  }

  it('offers Reddet next to Ters kaydı onayla, requires a reason and sends one command; shows the rejected proposal', async () => {
    const recorded = installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: rejectionResponder([() => json(rejectedProposal())]),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    const reject = await screen.findByRole('button', { name: 'Reddet' })
    expect(screen.getByRole('button', { name: 'Ters kaydı onayla' })).toBeTruthy()
    expect((screen.getByLabelText('Ret gerekçesi') as HTMLTextAreaElement).maxLength).toBe(1024)

    // A blank reason is refused locally; nothing is sent.
    fireEvent.change(screen.getByLabelText('Ret gerekçesi'), { target: { value: '   ' } })
    fireEvent.click(reject)
    expect(await screen.findByText('Ret gerekçesi boş olamaz ve 1024 karakteri geçemez.')).toBeTruthy()
    expect(requestsFor(recorded, '/rejection', 'POST')).toHaveLength(0)

    await fillReason(`  ${REASON}  `)
    fireEvent.click(reject)
    fireEvent.click(reject)
    expect(await screen.findByText('Öneri reddedildi: ters fiş oluşturulmadı, asıl fiş değişmedi.')).toBeTruthy()
    const posts = requestsFor(recorded, '/rejection', 'POST')
    expect(posts).toHaveLength(1)
    expect(posts[0]!.body).toEqual({ expectedVersion: 1, reason: REASON })
    expect(posts[0]!.headers['Idempotency-Key']).toMatch(/^[0-9a-f-]{36}$/)
    expect(requestsFor(recorded, '/approval', 'POST')).toHaveLength(0)
    expect(screen.getByText('Reddedildi')).toBeTruthy()
    expect(screen.getByText('Reddeden')).toBeTruthy()
    expect(document.querySelector('[data-decision-reason]')?.textContent).toBe(REASON)
    expect(screen.queryByRole('button', { name: 'Reddet' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Ters kaydı onayla' })).toBeNull()
    expect(screen.queryByRole('link', { name: 'Ters fişi aç' })).toBeNull()
  })

  it('freezes both actions and the reason while in flight', async () => {
    let release: ((response: Response) => void) | undefined
    const pending = new Promise<Response>((resolve) => {
      release = resolve
    })
    const recorded = installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: rejectionResponder([() => pending]),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    await fillReason()
    fireEvent.click(screen.getByRole('button', { name: 'Reddet' }))
    await waitFor(() => expect(requestsFor(recorded, '/rejection', 'POST')).toHaveLength(1))
    expect((screen.getByRole('button', { name: 'Reddet' }) as HTMLButtonElement).disabled).toBe(true)
    expect((screen.getByRole('button', { name: 'Ters kaydı onayla' }) as HTMLButtonElement).disabled).toBe(true)
    expect((screen.getByLabelText('Ret gerekçesi') as HTMLTextAreaElement).disabled).toBe(true)
    release?.(json(rejectedProposal()))
    await screen.findByText('Öneri reddedildi: ters fiş oluşturulmadı, asıl fiş değişmedi.')
  })

  it.each([
    ['a 503', () => problem(503)],
    ['no answer', () => Promise.reject(new TypeError('SENTETIK ağ hatası'))],
    ['an unreadable 200', () => json(rejectedProposal({ decisionReason: 'SENTETIK başka gerekçe' }))],
    ['a 200 without a newer version', () => json(rejectedProposal({ version: 1 }))],
  ])('after an UNKNOWN outcome (%s) re-sends only the same key and the same body', async (_label, first) => {
    const recorded = installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: rejectionResponder([first, () => json(rejectedProposal(), 200, { 'Idempotency-Replayed': 'true' })]),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    await fillReason()
    fireEvent.click(screen.getByRole('button', { name: 'Reddet' }))
    await screen.findByText('Sonuç bilinmiyor')
    // Nothing new can start while the outcome is unknown.
    expect((screen.getByRole('button', { name: 'Reddet' }) as HTMLButtonElement).disabled).toBe(true)
    expect((screen.getByRole('button', { name: 'Ters kaydı onayla' }) as HTMLButtonElement).disabled).toBe(true)
    expect((screen.getByLabelText('Ret gerekçesi') as HTMLTextAreaElement).disabled).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: 'Aynı işlemi yeniden gönder' }))
    expect(await screen.findByText('Bu ret daha önce kaydedilmişti; sunucunun kayıtlı cevabı gösterildi.')).toBeTruthy()
    const [one, two] = requestsFor(recorded, '/rejection', 'POST')
    expect(two!.headers['Idempotency-Key']).toBe(one!.headers['Idempotency-Key'])
    expect(two!.body).toEqual(one!.body)
    expect(requestsFor(recorded, '/rejection', 'POST')).toHaveLength(2)
  })

  it('writes the 403 as a four-eyes refusal and keeps the page; the next attempt mints a new key', async () => {
    const recorded = installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: rejectionResponder([() => problem(403, { code: 'forbidden' }), () => json(rejectedProposal())]),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    await fillReason()
    fireEvent.click(screen.getByRole('button', { name: 'Reddet' }))
    const alert = await failureOf('forbidden')
    expect(alert.textContent).toContain('dört göz kuralı')
    expect(alert.textContent).toContain('Hiçbir şey kaydedilmedi.')
    // Not a route close: the proposal, the heading and the actions stay.
    expect(screen.getByRole('heading', { name: 'Ters kayıt onayı' })).toBeTruthy()
    expect(document.querySelector('[data-state="forbidden"]')).toBeNull()
    expect(document.querySelector('[data-proposal]')).not.toBeNull()
    const reject = screen.getByRole('button', { name: 'Reddet' }) as HTMLButtonElement
    expect(reject.disabled).toBe(false)
    fireEvent.click(reject)
    await screen.findByText('Öneri reddedildi: ters fiş oluşturulmadı, asıl fiş değişmedi.')
    const [one, two] = requestsFor(recorded, '/rejection', 'POST')
    expect(two!.headers['Idempotency-Key']).not.toBe(one!.headers['Idempotency-Key'])
    expect(two!.body).toEqual(one!.body)
  })

  it('says the proposal waits for the General Manager and reads it again (409 awaiting_general_manager)', async () => {
    const recorded = installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: rejectionResponder(
        [() => problem(409, { code: 'accounting_journal_reversal_awaiting_general_manager' })],
        [() => json(reversalProposal()), () => json(reversalProposal({ status: 'AwaitingGeneralManager', version: 2 }))],
      ),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    await fillReason()
    fireEvent.click(screen.getByRole('button', { name: 'Reddet' }))
    const alert = await failureOf('awaiting-general-manager')
    expect(alert.textContent).toBe('Öneri Genel Müdür onayını bekliyor; ilk onay adımında artık karar verilemez.')
    await waitFor(() => expect(proposalReads(recorded)).toHaveLength(2))
    expect(await screen.findByText('Genel müdür onayı bekliyor')).toBeTruthy()
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Reddet' })).toBeNull())
    expect(screen.queryByRole('button', { name: 'Ters kaydı onayla' })).toBeNull()
  })

  it('says the proposal no longer waits for approval and reads it again (409 not_pending)', async () => {
    const recorded = installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: rejectionResponder(
        [() => problem(409, { code: 'accounting_journal_reversal_not_pending' })],
        [() => json(reversalProposal()), () => json(approvedReversalProposal())],
      ),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    await fillReason()
    fireEvent.click(screen.getByRole('button', { name: 'Reddet' }))
    expect((await failureOf('not-pending')).textContent).toBe('Öneri artık onay beklemiyor.')
    await waitFor(() => expect(proposalReads(recorded)).toHaveLength(2))
    expect(await screen.findByText('Onaylandı — ters fiş oluşturuldu')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Reddet' })).toBeNull()
  })

  it.each([
    ['accounting_version_conflict', 'version-conflict', { expectedVersion: '1', currentVersion: '2' }],
    ['accounting_concurrent_change', 'concurrent-change', {}],
  ])('says the proposal changed and reads it again (409 %s); a new attempt sends the new version and a new key', async (code, kind, extra) => {
    const recorded = installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: rejectionResponder(
        [() => problem(409, { code, ...extra }), () => json(rejectedProposal({ version: 3 }))],
        [() => json(reversalProposal()), () => json(reversalProposal({ version: 2 }))],
      ),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    await fillReason()
    fireEvent.click(screen.getByRole('button', { name: 'Reddet' }))
    expect((await failureOf(kind)).textContent).toBe('Öneri siz okurken değişti; hiçbir şey kaydedilmedi. Güncel hâli yeniden okundu.')
    await waitFor(() => expect(proposalReads(recorded)).toHaveLength(2))
    await waitFor(() => expect(screen.getByText('Sürüm').nextElementSibling?.textContent).toBe('2'))
    fireEvent.click(screen.getByRole('button', { name: 'Reddet' }))
    await screen.findByText('Öneri reddedildi: ters fiş oluşturulmadı, asıl fiş değişmedi.')
    const [one, two] = requestsFor(recorded, '/rejection', 'POST')
    expect(two!.body).toEqual({ expectedVersion: 2, reason: REASON })
    expect(two!.headers['Idempotency-Key']).not.toBe(one!.headers['Idempotency-Key'])
  })

  it.each([
    ['idempotency_conflict', () => problem(409, { code: 'idempotency_conflict' }), 'idempotency-conflict', 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi. Hiçbir şey varsayılmadı.'],
    ['404', () => problem(404), 'not-found', 'Ters kayıt önerisi bulunamadı.'],
  ])('shows %s as a definite refusal', async (_label, answer, kind, text) => {
    installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: rejectionResponder([answer]),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    await fillReason()
    fireEvent.click(screen.getByRole('button', { name: 'Reddet' }))
    expect((await failureOf(kind)).textContent).toBe(text)
    expect(document.querySelector('[data-outcome="unknown"]')).toBeNull()
  })

  // Without the approve capability the route itself stays closed (see 'stays closed and reads nothing' above).
  it('is not offered on a proposal that is not pending, which shows its rejection reason', async () => {
    installFetch({
      capabilities: CHECKER_CAPABILITIES,
      identityUserId: APPROVER,
      respond: rejectionResponder([() => problem(500)], [() => json(rejectedProposal())]),
    })
    renderAt(journalReversalApprovalPath(PROPOSAL))
    expect(await screen.findByText('Reddedildi')).toBeTruthy()
    expect(document.querySelector('[data-decision-reason]')?.textContent).toBe(REASON)
    expect(screen.queryByRole('button', { name: 'Reddet' })).toBeNull()
    expect(screen.queryByLabelText('Ret gerekçesi', { selector: 'textarea' })).toBeNull()
  })
})
