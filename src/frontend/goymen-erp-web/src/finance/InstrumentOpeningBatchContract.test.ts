import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  decodeInstrumentOpeningBatchView,
  decodeInstrumentOpeningDecisionResult,
  decodeInstrumentOpeningLines,
  decodeInstrumentOpeningPendingLines,
  decodeInstrumentOpeningPreview,
  decodeInstrumentOpeningProblemIssues,
  decodeInstrumentOpeningQueue,
  isInstrumentOpeningIncomplete,
} from './InstrumentOpeningBatchContract'
import {
  fetchInstrumentOpeningBatch,
  fetchInstrumentOpeningLines,
  instrumentOpeningKeyStoreKey,
  previewInstrumentOpeningBatch,
  reverseInstrumentOpeningLines,
  submitInstrumentOpeningBatch,
} from './InstrumentOpeningBatchHttp'
import { INSTRUMENT_OPENING_MAPPED_CODES } from './InstrumentOpeningBatchText'
import {
  approvedInstrumentView,
  givenLine,
  IOB_BATCH,
  IOB_INSTRUMENT,
  IOB_SHA,
  instrumentLines,
  instrumentPendingLine,
  instrumentPendingLines,
  instrumentPreview,
  instrumentView,
  iobJson,
  receivedLine,
  rejectedInstrumentView,
} from './instrumentOpeningFixtures'

// Synthetic decoder and transport tests (P2-f2), NOT_ENV.
const COMPANY = '11111111-2222-4333-8444-555555555555'
const OTHER_BATCH = 'ef6a7b8c-9d0e-4f1a-8b2c-5d6e7f8091a2'

afterEach(() => {
  vi.unstubAllGlobals()
  sessionStorage.clear()
})

describe('çek/senet açılış partisi sözleşmesi', () => {
  it('decodes the exact preview, view, lines and pending lines and keeps amounts as text', () => {
    const preview = decodeInstrumentOpeningPreview(instrumentPreview())
    expect(preview?.totals.map((item) => `${item.direction}|${item.status}|${item.totalAmount}`))
      .toEqual(['Received|InPortfolio|15000.50', 'Given|Issued|2400'])
    expect(decodeInstrumentOpeningBatchView(instrumentView())?.reversedLines).toBe(0)
    const lines = decodeInstrumentOpeningLines(instrumentLines())
    expect(lines?.items.map((item) => item.amount)).toEqual(['15000.50', '2400'])
    expect(lines?.items[1].functionalAmount).toBe('87600.00')
    expect(decodeInstrumentOpeningPendingLines(instrumentPendingLines())?.items[0].blocks[0].code).toBe('serial_in_use')
  })

  it('refuses a missing, an extra, a mistyped and a null field (fail closed)', () => {
    const { reversedLines: _omitted, ...missing } = instrumentView()
    expect(decodeInstrumentOpeningBatchView(missing)).toBeNull()
    expect(decodeInstrumentOpeningBatchView(instrumentView({ templateKind: 'cheques' }))).toBeNull()
    expect(decodeInstrumentOpeningBatchView(instrumentView({ lineCount: '2' }))).toBeNull()
    expect(decodeInstrumentOpeningLines(instrumentLines([receivedLine({ amount: 15000.5 })]))).toBeNull()
    expect(decodeInstrumentOpeningLines(instrumentLines([receivedLine({ serialNumber: null })]))).toBeNull()
    expect(decodeInstrumentOpeningPreview(instrumentPreview({ totals: [{ direction: 'Received', status: 'InPortfolio',
      currencyCode: 'TRY', lines: 1, totalAmount: '-1' }] }))).toBeNull()
  })

  it('holds the direction rules: a status fits its direction, the drawer, bank account and endorsee come where they belong', () => {
    expect(decodeInstrumentOpeningLines(instrumentLines([receivedLine({ status: 'Issued' })]))).toBeNull()
    expect(decodeInstrumentOpeningLines(instrumentLines([givenLine({ lineNumber: 2, status: 'InPortfolio' })]))).toBeNull()
    expect(decodeInstrumentOpeningLines(instrumentLines([receivedLine({ drawer: null })]))).toBeNull()
    expect(decodeInstrumentOpeningLines(instrumentLines([givenLine({ lineNumber: 2, drawer: 'SENTETIK' })]))).toBeNull()
    expect(decodeInstrumentOpeningLines(instrumentLines([givenLine({ lineNumber: 2, bankAccountId: null })]))).toBeNull()
    expect(decodeInstrumentOpeningLines(instrumentLines([receivedLine({ status: 'Endorsed' })]))).toBeNull()
    expect(decodeInstrumentOpeningLines(instrumentLines([receivedLine({ status: 'Endorsed', endorseePartyCode: 'CAR-000202',
      endorseeLegalName: 'SENTETIK TEDARIK' })]))?.items[0].endorseePartyCode).toBe('CAR-000202')
    expect(decodeInstrumentOpeningLines(instrumentLines([receivedLine({ exchangeRate: '36.5' })]))).toBeNull()
    expect(decodeInstrumentOpeningLines(instrumentLines([receivedLine({ issuedOrReceivedOn: '2027-01-02' })]))).toBeNull()
    expect(decodeInstrumentOpeningPreview(instrumentPreview({ totals: [{ direction: 'Given', status: 'Bounced',
      currencyCode: 'TRY', lines: 1, totalAmount: '1' }] }))).toBeNull()
  })

  it('refuses lines out of order, a repeated instrument and a page past the total', () => {
    expect(decodeInstrumentOpeningLines(instrumentLines([givenLine(), receivedLine()]))).toBeNull()
    expect(decodeInstrumentOpeningLines(instrumentLines([receivedLine(), givenLine({ instrumentId: IOB_INSTRUMENT })]))).toBeNull()
    expect(decodeInstrumentOpeningLines(instrumentLines([receivedLine()], { offset: 1 }))).toBeNull()
    expect(decodeInstrumentOpeningPendingLines(instrumentPendingLines([instrumentPendingLine(), instrumentPendingLine()]))).toBeNull()
  })

  it('holds the decision rules and counts reversed lines inside the file', () => {
    expect(decodeInstrumentOpeningBatchView(approvedInstrumentView({ decidedBy: 'SENTETIK-hazirlayan' }))).toBeNull()
    expect(decodeInstrumentOpeningBatchView(rejectedInstrumentView({ decisionReason: null }))).toBeNull()
    expect(decodeInstrumentOpeningBatchView(approvedInstrumentView({ reversedLines: 1 }))).toBeNull()
    expect(decodeInstrumentOpeningBatchView(instrumentView({ reversedLines: 1 }))).toBeNull()
    const reversed = decodeInstrumentOpeningBatchView(approvedInstrumentView({ appliedLines: 1, reversedLines: 1 }))!
    expect(isInstrumentOpeningIncomplete(reversed)).toBe(false)
    expect(isInstrumentOpeningIncomplete(decodeInstrumentOpeningBatchView(approvedInstrumentView({ appliedLines: 1 }))!)).toBe(true)
    expect(decodeInstrumentOpeningQueue({ items: [rejectedInstrumentView()] })).toBeNull()
    expect(decodeInstrumentOpeningQueue({ items: [approvedInstrumentView()] })?.items).toHaveLength(1)
  })

  it('restates the decision: an approval is its recorded lines of the lines it records, a rejection is 0 of 0', () => {
    expect(decodeInstrumentOpeningDecisionResult({ batch: approvedInstrumentView(), appliedLines: 2, totalLines: 2 })).not.toBeNull()
    expect(decodeInstrumentOpeningDecisionResult({ batch: approvedInstrumentView({ appliedLines: 1, reversedLines: 1 }),
      appliedLines: 1, totalLines: 2 })).not.toBeNull()
    expect(decodeInstrumentOpeningDecisionResult({ batch: approvedInstrumentView(), appliedLines: 1, totalLines: 2 })).toBeNull()
    expect(decodeInstrumentOpeningDecisionResult({ batch: rejectedInstrumentView(), appliedLines: 0, totalLines: 0 })).not.toBeNull()
    expect(decodeInstrumentOpeningDecisionResult({ batch: instrumentView(), appliedLines: 0, totalLines: 0 })).toBeNull()
  })

  it('reads problem issues: absent is empty, malformed is null', () => {
    expect(decodeInstrumentOpeningProblemIssues({ code: 'x' })).toEqual([])
    expect(decodeInstrumentOpeningProblemIssues({ issues: [{ lineNumber: 2, field: 'serialNumber', code: 'serial_in_use' }] }))
      .toHaveLength(1)
    expect(decodeInstrumentOpeningProblemIssues({ issues: [{ lineNumber: 2 }] })).toBeNull()
  })

  it('maps every reason code of FinanceInstrumentOpeningBatchCodesV1 to Turkish text', () => {
    const backendCodes = [
      'instrument_opening_batch_file_invalid', 'instrument_opening_batch_header_invalid', 'instrument_opening_batch_too_large',
      'instrument_opening_batch_empty', 'instrument_opening_batch_has_issues', 'instrument_opening_batch_hash_mismatch',
      'instrument_opening_batch_not_found', 'instrument_opening_batch_version_conflict', 'instrument_opening_batch_already_decided',
      'instrument_opening_batch_self_decision', 'instrument_opening_batch_reason_required',
      'instrument_opening_batch_idempotency_conflict', 'instrument_opening_batch_page_invalid',
      'instrument_opening_batch_validation_failed', 'instrument_opening_batch_source_already_loaded',
      'instrument_opening_batch_stale', 'instrument_opening_batch_apply_refused', 'instrument_opening_batch_not_incomplete',
      'instrument_opening_batch_lines_required', 'instrument_opening_batch_lines_invalid',
      'instrument_opening_batch_period_not_open', 'instrument_opening_batch_owner_unavailable',
      'instrument_opening_batch_permission_unregistered', 'required', 'too_long', 'source_system_not_ascii', 'value_invalid', 'duplicate_in_file',
      'source_already_loaded', 'date_invalid', 'amount_invalid', 'lira_value_not_allowed', 'status_not_allowed',
      'field_not_allowed', 'date_after_opening', 'party_unknown', 'party_ambiguous', 'party_inactive', 'account_inactive',
      'party_role_missing', 'endorsee_same_account', 'currency_unknown', 'currency_ambiguous', 'money_profile_unavailable',
      'amount_scale_invalid', 'bank_account_unknown', 'bank_account_ineligible', 'serial_duplicate_in_file', 'serial_in_use',
      'serial_in_open_batch', 'as_of_date_mismatch', 'line_not_pending', 'line_not_blocked', 'line_not_applied', 'instrument_moved',
      'due_before_opening', 'matched_by_sales_code', 'matched_by_purchase_code', 'functional_amount_differs',
    ]
    expect(backendCodes.filter((code) => !INSTRUMENT_OPENING_MAPPED_CODES.includes(code))).toEqual([])
  })
})

describe('çek/senet açılış partisi taşıması', () => {
  function stub(answer: () => Response) {
    const calls: { url: string; headers: Record<string, string>; body: unknown }[] = []
    vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
      calls.push({ url, headers: (init.headers ?? {}) as Record<string, string>,
        body: typeof init.body === 'string' ? JSON.parse(init.body) : null })
      return answer()
    }))
    return calls
  }

  it('sends the company, the file name and the exact bytes without a template kind', async () => {
    const calls = stub(() => iobJson(instrumentPreview({ fileName: 'SENTETIK.csv' })))
    const outcome = await previewInstrumentOpeningBatch(COMPANY, { fileName: 'SENTETIK.csv', contentBase64: 'YQ==' })
    expect(outcome.type).toBe('previewed')
    expect(calls[0].url).toMatch(/\/finance\/instrument-opening-batches\/preview$/)
    expect(calls[0].headers['X-Company-Id']).toBe(COMPANY)
    expect(calls[0].body).toEqual({ fileName: 'SENTETIK.csv', content: 'YQ==' })
  })

  it('treats a body for another batch as malformed on every read, and a 200 submit without replay headers as unknown', async () => {
    stub(() => iobJson(instrumentView({ batchId: OTHER_BATCH })))
    expect(await fetchInstrumentOpeningBatch(COMPANY, IOB_BATCH, true)).toEqual({ type: 'malformed' })
    stub(() => iobJson(instrumentLines([receivedLine()], { batchId: OTHER_BATCH })))
    expect(await fetchInstrumentOpeningLines(COMPANY, IOB_BATCH, true, 0)).toEqual({ type: 'malformed' })
    stub(() => iobJson(instrumentView(), 200))
    expect(await submitInstrumentOpeningBatch(COMPANY, { fileName: 'SENTETIK.csv', contentBase64: 'YQ==' }, IOB_SHA, 'k'))
      .toEqual({ type: 'unknown', reason: 'undecodable' })
  })

  it('posts a reversal to the reversals route and accepts only an answer that records the reversed lines at a newer version', async () => {
    const reversal = { expectedVersion: 2, contentSha256: IOB_SHA, lineNumbers: [2], reason: 'SENTETIK yanlış yükleme' }
    const calls = stub(() => iobJson({ batch: approvedInstrumentView({ appliedLines: 1, reversedLines: 1, version: 3 }),
      appliedLines: 1, totalLines: 2 }))
    expect(await reverseInstrumentOpeningLines(COMPANY, IOB_BATCH, reversal, 'k-1')).toMatchObject({ type: 'applied', replayed: false })
    expect(calls[0].url).toMatch(new RegExp(`/instrument-opening-batches/${IOB_BATCH}/reversals$`))
    expect(calls[0].headers['Idempotency-Key']).toBe('k-1')
    expect(calls[0].body).toEqual(reversal)
    stub(() => iobJson({ batch: approvedInstrumentView({ version: 3 }), appliedLines: 2, totalLines: 2 }))
    expect(await reverseInstrumentOpeningLines(COMPANY, IOB_BATCH, reversal, 'k-1')).toEqual({ type: 'unknown', reason: 'undecodable' })
  })

  it('keys pending commands per session, actor, company and batch', () => {
    const binding = { sessionBinding: 'SENTETIK-oturum', actorId: 'actor-a', companyId: COMPANY }
    expect(instrumentOpeningKeyStoreKey(binding, 'reverse', IOB_BATCH))
      .toBe(`goymen.finance.instrument-opening.reverse.v1:SENTETIK-oturum:actor-a:${COMPANY}:${IOB_BATCH}`)
    expect(instrumentOpeningKeyStoreKey({ ...binding, sessionBinding: null }, 'submit')).toBeNull()
  })
})
