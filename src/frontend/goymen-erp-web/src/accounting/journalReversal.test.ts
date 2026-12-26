import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  decodeJournalReversalProposal,
  proposalRequest,
  validateProposalForm,
  type ProposalForm,
} from './journalReversalContract'
import {
  APPROVE_RULE_CODES,
  PROPOSE_RULE_CODES,
  classifyJournalReversalFailure,
  fetchJournalReversalProposal,
  sendJournalReversalCommand,
  type JournalReversalSnapshot,
} from './journalReversalApi'
import { NORMAL_JOURNAL_PERIOD_CODES, normalJournalApprovalFailureText, reversalFailureText } from './accountingText'
import { gmDecisionFailureText } from './gmReversalText'
import {
  APPROVER,
  COMPANY_A,
  COMPANY_B,
  JOURNAL,
  PERIOD_SEPTEMBER,
  PREPARER,
  PROPOSAL,
  approvedReversalProposal,
  json,
  problem,
  reversalProposal,
} from './testHarness'

afterEach(() => {
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

const FORM: ProposalForm = {
  periodId: PERIOD_SEPTEMBER,
  transactionDate: '2026-09-23',
  accountingDate: '2026-09-24',
  valueDate: '',
  reason: '  SENTETIK gerekçe  ',
}

const PROPOSE: JournalReversalSnapshot = {
  operation: 'propose',
  idempotencyKey: 'SENTETIK-key-1',
  request: proposalRequest(PROPOSAL, JOURNAL, FORM),
}

describe('journal reversal contract', () => {
  it('decodes a pending and an approved proposal of the bound company only', () => {
    expect(decodeJournalReversalProposal(reversalProposal(), COMPANY_A)?.status).toBe('Pending')
    expect(decodeJournalReversalProposal(approvedReversalProposal(), COMPANY_A)?.reversalJournalId).not.toBeNull()
    expect(decodeJournalReversalProposal(reversalProposal(), COMPANY_B)).toBeNull()
  })

  it('refuses extra or missing keys, unknown status and status-inconsistent shapes', () => {
    expect(decodeJournalReversalProposal({ ...reversalProposal(), extra: 1 }, COMPANY_A)).toBeNull()
    const { reason: _dropped, ...missing } = reversalProposal()
    expect(decodeJournalReversalProposal(missing, COMPANY_A)).toBeNull()
    expect(decodeJournalReversalProposal(reversalProposal({ status: 'Posted' }), COMPANY_A)).toBeNull()
    // Pending must carry no decision and no reversal journal.
    expect(decodeJournalReversalProposal(reversalProposal({ reversalJournalId: JOURNAL }), COMPANY_A)).toBeNull()
    // Approved must name exactly one reversal journal distinct from its source...
    expect(decodeJournalReversalProposal(approvedReversalProposal({ reversalJournalId: null }), COMPANY_A)).toBeNull()
    expect(decodeJournalReversalProposal(approvedReversalProposal({ reversalJournalId: JOURNAL }), COMPANY_A)).toBeNull()
    // ...and a checker who is not the proposer (maker ≠ checker is never shown as satisfied by the proposer).
    expect(decodeJournalReversalProposal(approvedReversalProposal({ decidedBy: PREPARER }), COMPANY_A)).toBeNull()
    expect(decodeJournalReversalProposal(reversalProposal({ version: 0 }), COMPANY_A)).toBeNull()
    expect(decodeJournalReversalProposal(reversalProposal({ reason: 'x'.repeat(1025) }), COMPANY_A)).toBeNull()
  })

  it('validates only the public syntax and trims the reason into the request', () => {
    expect(validateProposalForm(FORM)).toBeNull()
    expect(validateProposalForm({ ...FORM, periodId: 'not-a-guid' })).toBe('periodId')
    expect(validateProposalForm({ ...FORM, accountingDate: '' })).toBe('accountingDate')
    expect(validateProposalForm({ ...FORM, valueDate: '2026-02-30' })).toBe('valueDate')
    expect(validateProposalForm({ ...FORM, reason: '   ' })).toBe('reason')
    expect(validateProposalForm({ ...FORM, reason: 'x'.repeat(1025) })).toBe('reason')
    expect(proposalRequest(PROPOSAL, JOURNAL, FORM)).toEqual({
      proposalId: PROPOSAL,
      sourceJournalId: JOURNAL,
      periodId: PERIOD_SEPTEMBER,
      transactionDate: '2026-09-23',
      accountingDate: '2026-09-24',
      valueDate: null,
      reason: 'SENTETIK gerekçe',
    })
  })
})

/** A receivable that closes the expense stops the proposal as well as an older proposal's approval. */
const BOTH_ROUTES = 'accounting_journal_reversal_closed_by_receivable'

describe('journal reversal transport', () => {
  it('sends the frozen snapshot with its key and company, and reads a replay header', async () => {
    const fetchMock = vi.fn(async () => json(reversalProposal(), 201, { 'Idempotency-Replayed': 'true' }))
    vi.stubGlobal('fetch', fetchMock)
    const outcome = await sendJournalReversalCommand(COMPANY_A, PROPOSE)
    expect(outcome).toMatchObject({ type: 'applied', replayed: true })
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toMatch(/\/accounting\/journal-reversal-proposals$/)
    expect(init.method).toBe('POST')
    expect((init.headers as Record<string, string>)['Idempotency-Key']).toBe('SENTETIK-key-1')
    expect((init.headers as Record<string, string>)['X-Company-Id']).toBe(COMPANY_A)
    expect(JSON.parse(init.body as string)).toEqual(PROPOSE.request)
  })

  it('treats no answer, 5xx, an undescribed code or another proposal as UNKNOWN', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => {
      throw new TypeError('network')
    }))
    expect((await sendJournalReversalCommand(COMPANY_A, PROPOSE)).type).toBe('unknown')
    vi.stubGlobal('fetch', vi.fn(async () => problem(503)))
    expect(await sendJournalReversalCommand(COMPANY_A, PROPOSE)).toEqual({ type: 'unknown', reason: 'service' })
    vi.stubGlobal('fetch', vi.fn(async () => problem(422, { code: 'accounting_period_closed' })))
    // A code the propose route does not publish is not guessed.
    expect(await sendJournalReversalCommand(COMPANY_A, PROPOSE)).toEqual({ type: 'unknown', reason: 'malformed' })
    vi.stubGlobal('fetch', vi.fn(async () => json(reversalProposal({ proposalId: JOURNAL }), 201)))
    expect(await sendJournalReversalCommand(COMPANY_A, PROPOSE)).toEqual({ type: 'unknown', reason: 'malformed' })
  })

  it('classifies route-exact 422 codes and definite refusals', () => {
    for (const code of PROPOSE_RULE_CODES) {
      expect(classifyJournalReversalFailure('propose', 422, { code })).toEqual({ kind: 'rule', code })
      expect(classifyJournalReversalFailure('approve', 422, { code })).toEqual(code === BOTH_ROUTES ? { kind: 'rule', code } : null)
    }
    for (const code of APPROVE_RULE_CODES) {
      expect(classifyJournalReversalFailure('approve', 422, { code })).toEqual({ kind: 'rule', code })
      expect(classifyJournalReversalFailure('propose', 422, { code })).toEqual(code === BOTH_ROUTES ? { kind: 'rule', code } : null)
    }
    expect(classifyJournalReversalFailure('approve', 403, { code: 'forbidden' })).toEqual({ kind: 'forbidden' })
    expect(classifyJournalReversalFailure('approve', 404, null)).toEqual({ kind: 'not-found' })
    expect(classifyJournalReversalFailure('propose', 404, null)).toBeNull()
    expect(classifyJournalReversalFailure('propose', 409, { code: 'accounting_journal_reversal_proposal_content_conflict' }))
      .toEqual({ kind: 'content-conflict' })
    expect(classifyJournalReversalFailure('approve', 409, {
      code: 'accounting_version_conflict', expectedVersion: '1', currentVersion: '2',
    })).toEqual({ kind: 'version-conflict', expectedVersion: 1, currentVersion: 2 })
  })

  it('mirrors the owner catalogs exactly, including approval into a period that is not open (#485)', () => {
    // AccountingJournalReversalUnprocessableCodesV1.Propose / .Approve, route-exact; only the receivable refusal is in both.
    expect([...PROPOSE_RULE_CODES]).toEqual([
      'accounting_journal_reversal_source_journal_not_found',
      'accounting_journal_reversal_period_not_found',
      'accounting_journal_reversal_closed_by_receivable',
      'accounting_journal_reversal_opening_journal_closed',
    ])
    expect([...APPROVE_RULE_CODES]).toEqual([
      'accounting_invalid_reference',
      'accounting_reversal_of_reversal',
      'accounting_period_closed',
      'accounting_period_does_not_cover_date',
      'accounting_period_not_open',
      'accounting_period_not_found',
      'accounting_journal_reversal_closed_by_receivable',
      'accounting_journal_tl_equivalent_missing',
    ])
    expect([...APPROVE_RULE_CODES].filter((code) => PROPOSE_RULE_CODES.has(code))).toEqual([BOTH_ROUTES])
  })

  it('says what is missing when a foreign journal has no rate or TL equivalent, without blaming the period', () => {
    const missing = { kind: 'rule', code: 'accounting_journal_tl_equivalent_missing' } as const
    expect(classifyJournalReversalFailure('approve', 422, { code: missing.code })).toEqual(missing)
    for (const [text, reason] of [
      [reversalFailureText(missing), 'geçerli kur ve TL karşılığı yok'],
      [normalJournalApprovalFailureText(missing), 'geçerli kur yok ya da TL tutarı döviz × kur ile aynı değil'],
      [gmDecisionFailureText(missing), 'geçerli kur ve TL karşılığı yok'],
    ] as const) {
      expect(text).toContain(reason)
      expect(text).not.toContain(missing.code)
    }
    expect(NORMAL_JOURNAL_PERIOD_CODES.has(missing.code)).toBe(false)
  })

  it('reads an approval into a not-yet-open period as the definite 422 rule, not UNKNOWN', async () => {
    const notOpen = { code: 'accounting_period_not_open' }
    expect(classifyJournalReversalFailure('approve', 422, notOpen)).toEqual({ kind: 'rule', code: notOpen.code })
    // The propose route does not publish it: never guessed there.
    expect(classifyJournalReversalFailure('propose', 422, notOpen)).toBeNull()
    vi.stubGlobal('fetch', vi.fn(async () => problem(422, notOpen)))
    const outcome = await sendJournalReversalCommand(COMPANY_A, {
      operation: 'approve', idempotencyKey: 'SENTETIK-approve-not-open', proposalId: PROPOSAL, expectedVersion: 1,
    })
    expect(outcome).toEqual({ type: 'failed', failure: { kind: 'rule', code: 'accounting_period_not_open' } })
    expect(reversalFailureText({ kind: 'rule', code: 'accounting_period_not_open' })).not.toMatch(/^Kural reddetti/)
  })

  it('names why an opening journal is not reversed here (OPEN-ACF-1) and points to a correction journal', () => {
    const closed = { code: 'accounting_journal_reversal_opening_journal_closed' }
    expect(classifyJournalReversalFailure('propose', 422, closed)).toEqual({ kind: 'rule', code: closed.code })
    expect(classifyJournalReversalFailure('approve', 422, closed)).toBeNull()
    expect(reversalFailureText({ kind: 'rule', code: closed.code }))
      .toBe('Açılış fişinin ters kaydı karar bekliyor (OPEN-ACF-1). Düzeltme fişiyle düzeltin.')
  })

  it('approves with only the expected version in the body', async () => {
    const fetchMock = vi.fn(async () => json(approvedReversalProposal(), 200))
    vi.stubGlobal('fetch', fetchMock)
    const outcome = await sendJournalReversalCommand(COMPANY_A, {
      operation: 'approve', idempotencyKey: 'SENTETIK-approve', proposalId: PROPOSAL, expectedVersion: 1,
    })
    expect(outcome).toMatchObject({ type: 'applied', proposal: { status: 'Approved', decidedBy: APPROVER } })
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toMatch(new RegExp(`/journal-reversal-proposals/${PROPOSAL}/approval$`))
    expect(JSON.parse(init.body as string)).toEqual({ expectedVersion: 1 })
  })

  it('rejects with the expected version and the reason, and accepts only THIS rejection (#1441 update 802305bf)', async () => {
    const REJECT: JournalReversalSnapshot = {
      operation: 'reject', idempotencyKey: 'SENTETIK-reject', proposalId: PROPOSAL, expectedVersion: 1, reason: 'SENTETIK ret',
    }
    const rejected = (overrides: Record<string, unknown> = {}) =>
      reversalProposal({ status: 'Rejected', version: 2, decidedBy: APPROVER, decidedAtUtc: '2026-09-24T10:00:00+00:00', decisionReason: 'SENTETIK ret', ...overrides })
    const fetchMock = vi.fn(async () => json(rejected(), 200))
    vi.stubGlobal('fetch', fetchMock)
    expect(await sendJournalReversalCommand(COMPANY_A, REJECT)).toMatchObject({ type: 'applied', proposal: { status: 'Rejected', decisionReason: 'SENTETIK ret' } })
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toMatch(new RegExp(`/journal-reversal-proposals/${PROPOSAL}/rejection$`))
    expect(JSON.parse(init.body as string)).toEqual({ expectedVersion: 1, reason: 'SENTETIK ret' })
    expect((init.headers as Record<string, string>)['Idempotency-Key']).toBe('SENTETIK-reject')

    for (const answer of [
      approvedReversalProposal(),
      rejected({ decisionReason: 'SENTETIK başka gerekçe' }),
      rejected({ version: 1 }),
      reversalProposal({ version: 2 }),
      rejected({ proposalId: JOURNAL }),
    ]) {
      vi.stubGlobal('fetch', vi.fn(async () => json(answer, 200)))
      expect(await sendJournalReversalCommand(COMPANY_A, REJECT)).toEqual({ type: 'unknown', reason: 'malformed' })
    }
    vi.stubGlobal('fetch', vi.fn(async () => problem(503)))
    expect(await sendJournalReversalCommand(COMPANY_A, REJECT)).toEqual({ type: 'unknown', reason: 'service' })
  })

  it('classifies the rejection refusals; the General Manager wait is a refusal only on the rejection route', () => {
    expect(classifyJournalReversalFailure('reject', 403, { code: 'forbidden' })).toEqual({ kind: 'forbidden' })
    expect(classifyJournalReversalFailure('reject', 404, null)).toEqual({ kind: 'not-found' })
    expect(classifyJournalReversalFailure('reject', 409, { code: 'accounting_journal_reversal_awaiting_general_manager' }))
      .toEqual({ kind: 'awaiting-general-manager' })
    expect(classifyJournalReversalFailure('approve', 409, { code: 'accounting_journal_reversal_awaiting_general_manager' })).toBeNull()
    expect(classifyJournalReversalFailure('reject', 409, { code: 'accounting_journal_reversal_not_pending' })).toEqual({ kind: 'not-pending' })
    expect(classifyJournalReversalFailure('reject', 409, { code: 'accounting_concurrent_change' })).toEqual({ kind: 'concurrent-change' })
    expect(classifyJournalReversalFailure('reject', 409, { code: 'idempotency_conflict' })).toEqual({ kind: 'idempotency-conflict' })
    expect(classifyJournalReversalFailure('reject', 409, { code: 'accounting_version_conflict', expectedVersion: '1', currentVersion: '2' }))
      .toEqual({ kind: 'version-conflict', expectedVersion: 1, currentVersion: 2 })
    // No 422 is published for the rejection: never guessed.
    expect(classifyJournalReversalFailure('reject', 422, { code: 'accounting_period_closed' })).toBeNull()
  })

  it('reads one proposal as exactly 200 of the bound company', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json(reversalProposal())))
    expect((await fetchJournalReversalProposal(COMPANY_A, PROPOSAL)).type).toBe('ok-single')
    vi.stubGlobal('fetch', vi.fn(async () => json(reversalProposal({ companyId: COMPANY_B }))))
    expect((await fetchJournalReversalProposal(COMPANY_A, PROPOSAL)).type).toBe('malformed')
    vi.stubGlobal('fetch', vi.fn(async () => problem(404)))
    expect(await fetchJournalReversalProposal(COMPANY_A, PROPOSAL)).toMatchObject({ type: 'http', status: 404 })
  })
})
