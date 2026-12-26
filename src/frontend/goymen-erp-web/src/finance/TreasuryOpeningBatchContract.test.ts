import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  decodeTreasuryOpeningBatchView,
  decodeTreasuryOpeningDecisionResult,
  decodeTreasuryOpeningLines,
  decodeTreasuryOpeningPendingLines,
  decodeTreasuryOpeningPreview,
  decodeTreasuryOpeningProblemIssues,
  decodeTreasuryOpeningQueue,
  isTreasuryOpeningIncomplete,
} from './TreasuryOpeningBatchContract'
import {
  decideTreasuryOpeningBatch,
  excludeTreasuryOpeningLines,
  fetchTreasuryOpeningBatch,
  fetchTreasuryOpeningLines,
  fetchTreasuryOpeningPendingLines,
  previewTreasuryOpeningBatch,
  submitTreasuryOpeningBatch,
  treasuryOpeningKeyStoreKey,
} from './TreasuryOpeningBatchHttp'
import {
  TREASURY_OPENING_MAPPED_CODES,
  TREASURY_OPENING_TEXT,
  treasuryOpeningDecisionProblemText,
  treasuryOpeningProblemText,
} from './TreasuryOpeningBatchText'
import {
  approvedTreasuryView,
  bankLine,
  cashLine,
  rejectedTreasuryView,
  resolvedBankLine,
  resolvedCashLine,
  TOB_BATCH,
  TOB_OPENING_1,
  TOB_SHA,
  tobJson,
  treasuryLines,
  treasuryPendingLine,
  treasuryPendingLines,
  treasuryPreview,
  treasuryView,
} from './treasuryOpeningFixtures'

// Synthetic decoder and transport tests (Q-04 B), NOT_ENV: they prove neither real grants nor a real API or SQL.
const COMPANY = '11111111-2222-4333-8444-555555555555'
const OTHER_BATCH = 'ef6a7b8c-9d0e-4f1a-8b2c-5d6e7f8091a2'

afterEach(() => {
  vi.unstubAllGlobals()
  sessionStorage.clear()
})

describe('kasa/banka açılış partisi sözleşmesi', () => {
  it('decodes the exact preview, view, lines and pending lines and keeps amounts as text', () => {
    const preview = decodeTreasuryOpeningPreview(treasuryPreview())
    expect(preview?.totals.map((item) => `${item.targetKind}|${item.currencyCode}|${item.totalAmount}`))
      .toEqual(['Bank|TRY|250000.75', 'Cash|TRY|1200.5'])
    expect(preview?.lines.map((item) => `${item.accountName}|${item.accountIdSuffix}`))
      .toEqual(['SENTETIK BANKA TL HESABI|9a1b', 'SENTETIK Merkez Kasa|7c2d'])
    expect(decodeTreasuryOpeningBatchView(treasuryView())?.status).toBe('Submitted')
    const lines = decodeTreasuryOpeningLines(treasuryLines())
    expect(lines?.items.map((item) => item.amount)).toEqual(['250000.75', '1200.5'])
    expect(decodeTreasuryOpeningPendingLines(treasuryPendingLines())?.items[0].blocks[0].code).toBe('opening_balance_exists')
  })

  it('refuses a missing, an extra, a mistyped and a null field (fail closed)', () => {
    const { applyFailureCode: _omitted, ...missing } = treasuryView()
    expect(decodeTreasuryOpeningBatchView(missing)).toBeNull()
    expect(decodeTreasuryOpeningBatchView(treasuryView({ warningCount: 0 }))).toBeNull()
    expect(decodeTreasuryOpeningBatchView(treasuryView({ reversedLines: 0 }))).toBeNull()
    expect(decodeTreasuryOpeningBatchView(treasuryView({ lineCount: '2' }))).toBeNull()
    expect(decodeTreasuryOpeningBatchView(treasuryView({ companyId: COMPANY }))).toBeNull()
    expect(decodeTreasuryOpeningLines(treasuryLines([bankLine({ amount: 250000.75 })]))).toBeNull()
    expect(decodeTreasuryOpeningLines(treasuryLines([bankLine({ accountName: null })]))).toBeNull()
    expect(decodeTreasuryOpeningPreview(treasuryPreview({ warnings: [] }))).toBeNull()
    const { lines: _lines, ...noLines } = treasuryPreview()
    expect(decodeTreasuryOpeningPreview(noLines)).toBeNull()
    expect(decodeTreasuryOpeningPreview(treasuryPreview({ lines: [resolvedBankLine({ accountIdSuffix: null }), resolvedCashLine()] })))
      .toBeNull()
    expect(decodeTreasuryOpeningPreview(treasuryPreview({ totals: [{ targetKind: 'Bank', currencyCode: 'TRY', lines: 1,
      totalAmount: '-1' }] }))).toBeNull()
    expect(decodeTreasuryOpeningPreview(treasuryPreview({ totals: [{ targetKind: 'Credit', currencyCode: 'TRY', lines: 1,
      totalAmount: '1' }] }))).toBeNull()
  })

  it('holds the line rules: positive amounts, a 4 character suffix of the account id, a known kind and state', () => {
    expect(decodeTreasuryOpeningLines(treasuryLines([bankLine({ amount: '0' })]))).toBeNull()
    expect(decodeTreasuryOpeningLines(treasuryLines([bankLine({ amount: '1,5' })]))).toBeNull()
    expect(decodeTreasuryOpeningLines(treasuryLines([bankLine({ accountIdSuffix: '7c2d' })]))).toBeNull()
    expect(decodeTreasuryOpeningLines(treasuryLines([bankLine({ accountIdSuffix: '9A1B' })]))).toBeNull()
    expect(decodeTreasuryOpeningLines(treasuryLines([bankLine({ targetKind: 'Credit' })]))).toBeNull()
    expect(decodeTreasuryOpeningLines(treasuryLines([bankLine({ state: 'Reversed' })]))).toBeNull()
    expect(decodeTreasuryOpeningPreview(treasuryPreview({ lines: [resolvedBankLine({ accountIdSuffix: '9a1b2' }), resolvedCashLine()] })))
      .toBeNull()
  })

  it('refuses a clean preview that does not resolve every line, lines out of order and duplicate totals', () => {
    expect(decodeTreasuryOpeningPreview(treasuryPreview({ lines: [resolvedBankLine()] }))).toBeNull()
    expect(decodeTreasuryOpeningPreview(treasuryPreview({ lines: [resolvedBankLine()],
      issues: [{ lineNumber: 3, field: 'accountCode', code: 'cash_account_unknown' }] }))?.lines).toHaveLength(1)
    expect(decodeTreasuryOpeningPreview(treasuryPreview({ lines: [resolvedCashLine(), resolvedBankLine()] }))).toBeNull()
    expect(decodeTreasuryOpeningPreview(treasuryPreview({ totals: [
      { targetKind: 'Bank', currencyCode: 'TRY', lines: 1, totalAmount: '1' },
      { targetKind: 'Bank', currencyCode: 'TRY', lines: 1, totalAmount: '2' }] }))).toBeNull()
    expect(decodeTreasuryOpeningLines(treasuryLines([cashLine(), bankLine()]))).toBeNull()
    expect(decodeTreasuryOpeningLines(treasuryLines([bankLine(), cashLine({ openingBalanceId: TOB_OPENING_1 })]))).toBeNull()
    expect(decodeTreasuryOpeningLines(treasuryLines([bankLine()], { offset: 1 }))).toBeNull()
    expect(decodeTreasuryOpeningPendingLines(treasuryPendingLines([treasuryPendingLine(), treasuryPendingLine()]))).toBeNull()
  })

  it('holds the decision rules: a separate decider, a rejection reason, counts inside the file, an open queue', () => {
    expect(decodeTreasuryOpeningBatchView(approvedTreasuryView({ decidedBy: 'SENTETIK-hazirlayan' }))).toBeNull()
    expect(decodeTreasuryOpeningBatchView(rejectedTreasuryView({ decisionReason: null }))).toBeNull()
    expect(decodeTreasuryOpeningBatchView(approvedTreasuryView({ excludedLines: 1 }))).toBeNull()
    expect(decodeTreasuryOpeningBatchView(treasuryView({ appliedLines: 1 }))).toBeNull()
    expect(isTreasuryOpeningIncomplete(decodeTreasuryOpeningBatchView(approvedTreasuryView({ appliedLines: 1 }))!)).toBe(true)
    expect(isTreasuryOpeningIncomplete(decodeTreasuryOpeningBatchView(approvedTreasuryView())!)).toBe(false)
    expect(decodeTreasuryOpeningQueue({ items: [rejectedTreasuryView()] })).toBeNull()
    expect(decodeTreasuryOpeningQueue({ items: [approvedTreasuryView()] })).toBeNull()
    expect(decodeTreasuryOpeningQueue({ items: [treasuryView(), treasuryView()] })).toBeNull()
    expect(decodeTreasuryOpeningQueue({ items: [treasuryView(), approvedTreasuryView({ batchId: OTHER_BATCH, appliedLines: 1 })] })
      ?.items).toHaveLength(2)
  })

  it('restates the decision: an approval is its recorded lines of the lines it records, a rejection is 0 of 0', () => {
    expect(decodeTreasuryOpeningDecisionResult({ batch: approvedTreasuryView(), appliedLines: 2, totalLines: 2 })).not.toBeNull()
    expect(decodeTreasuryOpeningDecisionResult({ batch: approvedTreasuryView({ appliedLines: 1, excludedLines: 1 }),
      appliedLines: 1, totalLines: 1 })).not.toBeNull()
    expect(decodeTreasuryOpeningDecisionResult({ batch: approvedTreasuryView(), appliedLines: 1, totalLines: 2 })).toBeNull()
    expect(decodeTreasuryOpeningDecisionResult({ batch: rejectedTreasuryView(), appliedLines: 0, totalLines: 0 })).not.toBeNull()
    expect(decodeTreasuryOpeningDecisionResult({ batch: treasuryView(), appliedLines: 0, totalLines: 0 })).toBeNull()
  })

  it('reads problem issues: absent is empty, malformed is null', () => {
    expect(decodeTreasuryOpeningProblemIssues({ code: 'x' })).toEqual([])
    expect(decodeTreasuryOpeningProblemIssues({ issues: [{ lineNumber: 3, field: 'accountCode', code: 'account_changed' }] }))
      .toHaveLength(1)
    expect(decodeTreasuryOpeningProblemIssues({ issues: [{ lineNumber: 3 }] })).toBeNull()
  })

  it('maps every reason code of FinanceTreasuryOpeningBatchCodesV1 to Turkish text', () => {
    const backendCodes = [
      'treasury_opening_batch_file_invalid', 'treasury_opening_batch_header_invalid', 'treasury_opening_batch_too_large',
      'treasury_opening_batch_empty', 'treasury_opening_batch_has_issues', 'treasury_opening_batch_hash_mismatch',
      'treasury_opening_batch_not_found', 'treasury_opening_batch_version_conflict', 'treasury_opening_batch_already_decided',
      'treasury_opening_batch_self_decision', 'treasury_opening_batch_reason_required',
      'treasury_opening_batch_idempotency_conflict', 'treasury_opening_batch_page_invalid',
      'treasury_opening_batch_validation_failed', 'treasury_opening_batch_source_already_loaded', 'treasury_opening_batch_stale',
      'treasury_opening_batch_apply_refused', 'treasury_opening_batch_not_incomplete', 'treasury_opening_batch_lines_required',
      'treasury_opening_batch_lines_invalid', 'treasury_opening_batch_period_not_open', 'treasury_opening_batch_owner_unavailable',
      'treasury_opening_batch_permission_unregistered', 'required', 'too_long', 'value_invalid', 'duplicate_in_file',
      'source_already_loaded', 'date_invalid', 'amount_invalid', 'amount_ambiguous', 'amount_decimal_comma', 'source_system_not_ascii', 'currency_unknown', 'currency_ambiguous', 'bank_account_unknown',
      'cash_account_unknown', 'opening_target_not_eligible', 'opening_currency_mismatch', 'opening_balance_exists',
      'target_duplicate_in_file', 'target_in_open_batch', 'opening_as_of_date_in_future', 'as_of_date_mismatch',
      'opening_balance_period_carried', 'account_changed', 'line_not_pending', 'line_not_blocked',
    ]
    expect(backendCodes.filter((code) => !TREASURY_OPENING_MAPPED_CODES.includes(code))).toEqual([])
  })

  it('names a decision sent with an old file summary plainly, and a changed byte before submit as a re-preview', () => {
    expect(treasuryOpeningDecisionProblemText(409, 'treasury_opening_batch_hash_mismatch'))
      .toBe(TREASURY_OPENING_TEXT.decisionHashMismatch)
    expect(treasuryOpeningProblemText(409, 'treasury_opening_batch_hash_mismatch')).toMatch(/yeniden önizleyin/)
    expect(treasuryOpeningDecisionProblemText(409, 'treasury_opening_batch_stale')).toMatch(/hiçbir şey kaydedilmedi/)
  })
})

describe('kasa/banka açılış partisi taşıması', () => {
  function stub(answer: () => Response) {
    const calls: { url: string; headers: Record<string, string>; body: unknown }[] = []
    vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
      calls.push({ url, headers: (init.headers ?? {}) as Record<string, string>,
        body: typeof init.body === 'string' ? JSON.parse(init.body) : null })
      return answer()
    }))
    return calls
  }

  it('sends the company, the file name and the exact bytes', async () => {
    const calls = stub(() => tobJson(treasuryPreview({ fileName: 'SENTETIK.csv' })))
    const outcome = await previewTreasuryOpeningBatch(COMPANY, { fileName: 'SENTETIK.csv', contentBase64: 'YQ==' })
    expect(outcome.type).toBe('previewed')
    expect(calls[0].url).toMatch(/\/finance\/treasury-opening-batches\/preview$/)
    expect(calls[0].headers['X-Company-Id']).toBe(COMPANY)
    expect(calls[0].body).toEqual({ fileName: 'SENTETIK.csv', content: 'YQ==' })
  })

  it('treats a body for another batch as malformed on every read', async () => {
    stub(() => tobJson(treasuryView({ batchId: OTHER_BATCH })))
    expect(await fetchTreasuryOpeningBatch(COMPANY, TOB_BATCH, true)).toEqual({ type: 'malformed' })
    stub(() => tobJson(treasuryLines([bankLine()], { batchId: OTHER_BATCH })))
    expect(await fetchTreasuryOpeningLines(COMPANY, TOB_BATCH, true, 0)).toEqual({ type: 'malformed' })
    stub(() => tobJson(treasuryPendingLines(undefined, { batchId: OTHER_BATCH })))
    expect(await fetchTreasuryOpeningPendingLines(COMPANY, TOB_BATCH)).toEqual({ type: 'malformed' })
  })

  it('checks the replay headers: 201 first apply, 200 replay with the original correlation, anything else is unknown', async () => {
    const file = { fileName: 'SENTETIK.csv', contentBase64: 'YQ==' }
    stub(() => tobJson(treasuryView(), 201))
    expect(await submitTreasuryOpeningBatch(COMPANY, file, TOB_SHA, 'k')).toMatchObject({ type: 'applied', replayed: false })
    stub(() => tobJson(treasuryView(), 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-c' }))
    expect(await submitTreasuryOpeningBatch(COMPANY, file, TOB_SHA, 'k')).toMatchObject({ type: 'applied', replayed: true })
    stub(() => tobJson(treasuryView(), 200))
    expect(await submitTreasuryOpeningBatch(COMPANY, file, TOB_SHA, 'k')).toEqual({ type: 'unknown', reason: 'undecodable' })
    stub(() => tobJson(treasuryView({ contentSha256: 'e'.repeat(64) }), 201))
    expect(await submitTreasuryOpeningBatch(COMPANY, file, TOB_SHA, 'k')).toEqual({ type: 'unknown', reason: 'undecodable' })
    const decision = { approve: true, expectedVersion: 1, contentSha256: TOB_SHA, reason: null }
    const decided = { batch: approvedTreasuryView(), appliedLines: 2, totalLines: 2 }
    stub(() => tobJson(decided, 200, { 'Idempotency-Replayed': 'true' }))
    expect(await decideTreasuryOpeningBatch(COMPANY, TOB_BATCH, decision, 'k')).toEqual({ type: 'unknown', reason: 'undecodable' })
    stub(() => tobJson(decided, 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-c' }))
    expect(await decideTreasuryOpeningBatch(COMPANY, TOB_BATCH, decision, 'k')).toMatchObject({ type: 'applied', replayed: true })
    stub(() => tobJson({ batch: approvedTreasuryView({ batchId: OTHER_BATCH }), appliedLines: 2, totalLines: 2 }))
    expect(await decideTreasuryOpeningBatch(COMPANY, TOB_BATCH, decision, 'k')).toEqual({ type: 'unknown', reason: 'undecodable' })
  })

  it('posts an exclusion to its route and accepts only an answer at a newer version that counts the excluded lines', async () => {
    const exclusion = { expectedVersion: 2, contentSha256: TOB_SHA, lineNumbers: [3], reason: 'SENTETIK neden' }
    const calls = stub(() => tobJson({ batch: approvedTreasuryView({ appliedLines: 1, excludedLines: 1, version: 3 }),
      appliedLines: 1, totalLines: 1 }))
    expect(await excludeTreasuryOpeningLines(COMPANY, TOB_BATCH, exclusion, 'k-1')).toMatchObject({ type: 'applied' })
    expect(calls[0].url).toMatch(new RegExp(`/treasury-opening-batches/${TOB_BATCH}/exclusions$`))
    expect(calls[0].headers['Idempotency-Key']).toBe('k-1')
    expect(calls[0].body).toEqual(exclusion)
    stub(() => tobJson({ batch: approvedTreasuryView({ appliedLines: 1, version: 2 }), appliedLines: 1, totalLines: 2 }))
    expect(await excludeTreasuryOpeningLines(COMPANY, TOB_BATCH, exclusion, 'k-1')).toEqual({ type: 'unknown', reason: 'undecodable' })
  })

  it('keys pending commands per session, actor, company and batch', () => {
    const binding = { sessionBinding: 'SENTETIK-oturum', actorId: 'actor-a', companyId: COMPANY }
    expect(treasuryOpeningKeyStoreKey(binding, 'decide', TOB_BATCH))
      .toBe(`goymen.finance.treasury-opening.decide.v1:SENTETIK-oturum:actor-a:${COMPANY}:${TOB_BATCH}`)
    expect(treasuryOpeningKeyStoreKey({ ...binding, sessionBinding: null }, 'submit')).toBeNull()
  })
})
