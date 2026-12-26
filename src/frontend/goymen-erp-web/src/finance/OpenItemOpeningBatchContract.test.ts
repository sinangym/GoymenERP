import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  decodeOpenItemOpeningBatchView,
  decodeOpenItemOpeningDecisionResult,
  decodeOpenItemOpeningLines,
  decodeOpenItemOpeningPendingLines,
  decodeOpenItemOpeningPreview,
  decodeOpenItemOpeningProblemIssues,
  decodeOpenItemOpeningQueue,
  isOpenItemOpeningIncomplete,
} from './OpenItemOpeningBatchContract'
import {
  claimOpenItemOpeningKey,
  decideOpenItemOpeningBatch,
  fetchOpenItemOpeningBatch,
  fetchOpenItemOpeningLines,
  fetchOpenItemOpeningPendingLines,
  openItemOpeningKeyStoreKey,
  previewOpenItemOpeningBatch,
  releaseOpenItemOpeningKey,
  submitOpenItemOpeningBatch,
} from './OpenItemOpeningBatchHttp'
import { INVOICE_OPENING_CUTOFF_TEXT, OPEN_ITEM_OPENING_MAPPED_CODES, openItemOpeningIssueSentence, openItemOpeningIssueText } from './OpenItemOpeningBatchText'
import {
  approvedOpenItemView,
  OIO_BATCH,
  OIO_OPEN_ITEM,
  OIO_OPEN_ITEM_2,
  OIO_SHA,
  oioJson,
  openItemLine,
  openItemLines,
  openItemPendingLine,
  openItemPendingLines,
  openItemPreview,
  openItemView,
  rejectedOpenItemView,
} from './openItemOpeningFixtures'

// Synthetic decoder and transport tests (P2-e), NOT_ENV.
const COMPANY = '11111111-2222-4333-8444-555555555555'
const OTHER_BATCH = 'ef6a7b8c-9d0e-4f1a-8b2c-5d6e7f8091a2'

afterEach(() => {
  vi.unstubAllGlobals()
  sessionStorage.clear()
})

describe('açık kalem açılış partisi sözleşmesi', () => {
  it('decodes the exact preview, view, lines and pending lines and keeps amounts as text', () => {
    const preview = decodeOpenItemOpeningPreview(openItemPreview())
    expect(preview?.templateKind).toBe('receivables')
    expect(preview?.totals.map((item) => [item.itemKind, item.currencyCode, item.totalOutstanding]))
      .toEqual([['Fatura', 'TRY', '1250.75'], ['Avans', 'EUR', '300']])
    expect(decodeOpenItemOpeningBatchView(openItemView({ templateKind: 'payables' }))?.templateKind).toBe('payables')
    const lines = decodeOpenItemOpeningLines(openItemLines())
    expect(lines?.items[0].outstandingAmount).toBe('1250.75')
    expect(lines?.items[0].originalAmount).toBe('2000.00')
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ dueOn: null, itemKind: 'FazlaOdeme' })]))?.items[0].dueOn).toBeNull()
    expect(decodeOpenItemOpeningPendingLines(openItemPendingLines())?.items[0].blocks).toHaveLength(1)
  })

  it('decodes a dishonoured instrument item of the receivables file and refuses one in the payables file (P2-e3)', () => {
    const dishonoured = [{ itemKind: 'KarsiliksizEvrak', currencyCode: 'TRY', lines: 1, totalOutstanding: '4000' }]
    expect(decodeOpenItemOpeningPreview(openItemPreview({ totals: dishonoured }))?.totals[0].itemKind).toBe('KarsiliksizEvrak')
    expect(decodeOpenItemOpeningBatchView(openItemView({ totals: dishonoured }))?.totals[0].itemKind).toBe('KarsiliksizEvrak')
    expect(decodeOpenItemOpeningPreview(openItemPreview({ templateKind: 'payables', totals: dishonoured }))).toBeNull()
    expect(decodeOpenItemOpeningBatchView(openItemView({ templateKind: 'payables', totals: dishonoured }))).toBeNull()
    expect(openItemOpeningIssueText('opening_instrument_mismatch'))
      .toContain('açılış mutabakatında listelenir')
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ itemKind: 'KarsiliksizEvrak', documentNumber: 'CEK-SENTETIK-7',
      dueOn: '2026-11-20' })]))?.items[0].itemKind).toBe('KarsiliksizEvrak')
  })

  it('refuses a missing, an extra, a mistyped and a null field (fail closed)', () => {
    const { templateKind: _removed, ...missing } = openItemView()
    expect(decodeOpenItemOpeningBatchView(missing)).toBeNull()
    expect(decodeOpenItemOpeningBatchView(openItemView({ zeroLines: 0 }))).toBeNull()
    expect(decodeOpenItemOpeningBatchView(openItemView({ lineCount: '2' }))).toBeNull()
    expect(decodeOpenItemOpeningBatchView(openItemView({ fileName: null }))).toBeNull()
    expect(decodeOpenItemOpeningBatchView(openItemView({ templateKind: 'stock' }))).toBeNull()
    expect(decodeOpenItemOpeningBatchView(openItemView({ batchId: '00000000-0000-0000-0000-000000000000' }))).toBeNull()
    expect(decodeOpenItemOpeningBatchView(openItemView({ contentSha256: 'B'.repeat(64) }))).toBeNull()
    const { templateKind: _kind, ...previewMissing } = openItemPreview()
    expect(decodeOpenItemOpeningPreview(previewMissing)).toBeNull()
    expect(decodeOpenItemOpeningPreview(openItemPreview({ zeroLines: 0 }))).toBeNull()
    expect(decodeOpenItemOpeningPreview(openItemPreview({ totals: [{ itemKind: 'Fatura', currencyCode: 'TRY', lines: 1,
      totalOutstanding: '1,5' }] }))).toBeNull()
    expect(decodeOpenItemOpeningPreview(openItemPreview({ totals: [{ itemKind: 'Fatura', currencyCode: 'TRY', lines: 1,
      totalOutstanding: 1.5 }] }))).toBeNull()
    expect(decodeOpenItemOpeningPreview(openItemPreview({ totals: [{ itemKind: 'Iade', currencyCode: 'TRY', lines: 1,
      totalOutstanding: '1' }] }))).toBeNull()
    // One total per (item kind, currency).
    expect(decodeOpenItemOpeningPreview(openItemPreview({ totals: [
      { itemKind: 'Fatura', currencyCode: 'TRY', lines: 1, totalOutstanding: '1' },
      { itemKind: 'Fatura', currencyCode: 'TRY', lines: 1, totalOutstanding: '2' },
    ] }))).toBeNull()
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ outstandingAmount: 1250.75 })]))).toBeNull()
    // YOL-D103/YOL-D105: the three exchange facts come together as exact text, or all null.
    const foreign = decodeOpenItemOpeningLines(openItemLines([openItemLine({ currencyCode: 'EUR', exchangeRate: '35.1234',
      functionalAmount: '43930.59', mikroFunctionalAmount: '43930.60' })]))
    expect(foreign?.items[0].functionalAmount).toBe('43930.59')
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ exchangeRate: '35.1234' })]))).toBeNull()
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ exchangeRate: '35.1234', functionalAmount: 43930.59,
      mikroFunctionalAmount: '43930.60' })]))).toBeNull()
    const { exchangeRate: _rate, ...withoutRate } = openItemLine()
    expect(decodeOpenItemOpeningLines(openItemLines([withoutRate]))).toBeNull()
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ documentDate: '2026-02-30' })]))).toBeNull()
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ dueOn: '15.12.2026' })]))).toBeNull()
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ itemKind: 'Fazla ödeme' })]))).toBeNull()
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ state: 'NotRecorded' })]))).toBeNull()
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ openItemId: null })]))).toBeNull()
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ sourceId: '' })]))).toBeNull()
    const { sourceSystem: _source, ...lineMissing } = openItemLine()
    expect(decodeOpenItemOpeningLines(openItemLines([lineMissing]))).toBeNull()
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ extra: true })]))).toBeNull()
    expect(decodeOpenItemOpeningPendingLines(openItemPendingLines([openItemPendingLine({ outstandingAmount: null })]))).toBeNull()
    expect(decodeOpenItemOpeningPendingLines(openItemPendingLines([openItemPendingLine({ limitAmount: '1' })]))).toBeNull()
    const { documentNumber: _doc, ...pendingMissing } = openItemPendingLine()
    expect(decodeOpenItemOpeningPendingLines(openItemPendingLines([pendingMissing]))).toBeNull()
  })

  it('refuses lines out of order, a repeated open item and a page past the total', () => {
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine({ lineNumber: 3 }),
      openItemLine({ lineNumber: 2, openItemId: OIO_OPEN_ITEM_2 })]))).toBeNull()
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine(), openItemLine({ lineNumber: 3, openItemId: OIO_OPEN_ITEM })])))
      .toBeNull()
    expect(decodeOpenItemOpeningLines(openItemLines([openItemLine()], { offset: 1, total: 1 }))).toBeNull()
    expect(decodeOpenItemOpeningPendingLines(openItemPendingLines([openItemPendingLine({ lineNumber: 4 }),
      openItemPendingLine({ lineNumber: 3 })]))).toBeNull()
  })

  it('holds the decision rules: decider is not the preparer, a rejection names a reason, counts stay inside the file', () => {
    expect(decodeOpenItemOpeningBatchView(approvedOpenItemView({ decidedBy: 'SENTETIK-hazirlayan' }))).toBeNull()
    expect(decodeOpenItemOpeningBatchView(rejectedOpenItemView({ decisionReason: null }))).toBeNull()
    expect(decodeOpenItemOpeningBatchView(approvedOpenItemView({ appliedLines: 3 }))).toBeNull()
    expect(decodeOpenItemOpeningBatchView(openItemView({ appliedLines: 1 }))).toBeNull()
    expect(decodeOpenItemOpeningBatchView(openItemView({ decidedBy: 'SENTETIK-onaylayan' }))).toBeNull()
    expect(decodeOpenItemOpeningBatchView(openItemView({ applyFailureCode: 'party_inactive' }))).toBeNull()
  })

  it('an approved batch with every line recorded or excluded is complete; the queue holds only open work', () => {
    expect(isOpenItemOpeningIncomplete(decodeOpenItemOpeningBatchView(approvedOpenItemView())!)).toBe(false)
    expect(isOpenItemOpeningIncomplete(decodeOpenItemOpeningBatchView(approvedOpenItemView({ appliedLines: 1, excludedLines: 1 }))!))
      .toBe(false)
    expect(isOpenItemOpeningIncomplete(decodeOpenItemOpeningBatchView(approvedOpenItemView({ appliedLines: 1 }))!)).toBe(true)
    expect(decodeOpenItemOpeningQueue({ items: [approvedOpenItemView()] })).toBeNull()
    expect(decodeOpenItemOpeningQueue({ items: [openItemView(), openItemView()] })).toBeNull()
    expect(decodeOpenItemOpeningQueue({ items: [openItemView()] })?.items).toHaveLength(1)
    expect(decodeOpenItemOpeningQueue({ items: [openItemView()], extra: 1 })).toBeNull()
    expect(decodeOpenItemOpeningQueue({ items: null })).toBeNull()
  })

  it('restates the decision: an approval is its recorded lines of the lines it records, a rejection is 0 of 0', () => {
    expect(decodeOpenItemOpeningDecisionResult({ batch: approvedOpenItemView(), appliedLines: 2, totalLines: 2 })).not.toBeNull()
    expect(decodeOpenItemOpeningDecisionResult({ batch: approvedOpenItemView(), appliedLines: 2, totalLines: 3 })).toBeNull()
    expect(decodeOpenItemOpeningDecisionResult({ batch: approvedOpenItemView({ appliedLines: 1, excludedLines: 1, version: 3 }),
      appliedLines: 1, totalLines: 1 })).not.toBeNull()
    expect(decodeOpenItemOpeningDecisionResult({ batch: rejectedOpenItemView(), appliedLines: 0, totalLines: 0 })).not.toBeNull()
    expect(decodeOpenItemOpeningDecisionResult({ batch: openItemView(), appliedLines: 0, totalLines: 0 })).toBeNull()
  })

  it('reads problem issues: absent is empty, malformed is null', () => {
    expect(decodeOpenItemOpeningProblemIssues({ code: 'x' })).toEqual([])
    expect(decodeOpenItemOpeningProblemIssues({ issues: [{ lineNumber: 2, field: 'partyCode', code: 'party_unknown' }] }))
      .toHaveLength(1)
    expect(decodeOpenItemOpeningProblemIssues({ issues: [{ lineNumber: 2 }] })).toBeNull()
  })

  it('names the other customer and line of a sales number written twice, and refuses half of that pair', () => {
    const twice = { lineNumber: 2, field: 'documentNumber', code: 'document_on_other_party_in_file', otherLineNumber: 3,
      otherParty: 'CAR-000952 SENTETİK MÜŞTERİ B' }
    const [found] = decodeOpenItemOpeningProblemIssues({ issues: [twice] })!
    expect(openItemOpeningIssueSentence(found)).toBe('Bu satış faturası numarası CAR-000952 SENTETİK MÜŞTERİ B carisinde de var ' +
      '(satır 3). Hangisi doğruysa onu bırakın.')
    expect(openItemOpeningIssueSentence({ ...found, code: 'document_on_other_party_in_open_batch' }))
      .toContain('daha önce yüklenen dosyanın 3. satırı')
    const plain = { lineNumber: 2, field: 'partyCode', code: 'party_unknown', otherLineNumber: null, otherParty: null }
    expect(openItemOpeningIssueSentence(decodeOpenItemOpeningProblemIssues({ issues: [plain] })![0]))
      .toBe(openItemOpeningIssueText('party_unknown'))
    expect(decodeOpenItemOpeningProblemIssues({ issues: [{ ...twice, otherParty: null }] })).toBeNull()
    expect(decodeOpenItemOpeningProblemIssues({ issues: [{ ...plain, extra: 1 }] })).toBeNull()
  })

  it('maps every reason code of FinanceOpenItemOpeningBatchCodesV1 to Turkish text', () => {
    const backendCodes = [
      'open_item_opening_batch_file_invalid', 'open_item_opening_batch_header_invalid', 'open_item_opening_batch_kind_invalid',
      'open_item_opening_batch_too_large', 'open_item_opening_batch_empty', 'open_item_opening_batch_has_issues',
      'open_item_opening_batch_hash_mismatch', 'open_item_opening_batch_not_found', 'open_item_opening_batch_version_conflict',
      'open_item_opening_batch_already_decided', 'open_item_opening_batch_self_decision',
      'open_item_opening_batch_reason_required', 'open_item_opening_batch_idempotency_conflict',
      'open_item_opening_batch_page_invalid', 'open_item_opening_batch_validation_failed',
      'open_item_opening_batch_source_already_loaded', 'open_item_opening_batch_stale', 'open_item_opening_batch_apply_refused',
      'open_item_opening_batch_not_incomplete', 'open_item_opening_batch_lines_required', 'open_item_opening_batch_lines_invalid',
      'open_item_opening_batch_period_not_open', 'open_item_opening_batch_owner_unavailable',
      'open_item_opening_batch_permission_unregistered', 'required', 'too_long', 'source_system_not_ascii', 'value_invalid', 'duplicate_in_file',
      'source_already_loaded', 'date_invalid', 'amount_invalid', 'outstanding_above_original', 'party_unknown',
      'party_ambiguous', 'party_inactive', 'account_inactive', 'party_role_missing', 'currency_unknown', 'currency_ambiguous',
      'document_duplicate_in_file', 'document_in_open_batch', 'document_on_other_party_in_file',
      'document_on_other_party_in_open_batch', 'document_admitted_in_erp', 'document_lock_unavailable', 'document_after_opening_cutoff',
      'document_review_required', 'party_opening_balance_exists', 'line_not_pending',
      'line_not_blocked', 'due_before_document', 'matched_by_sales_code', 'matched_by_purchase_code', 'due_on_advance',
      'lira_value_not_allowed', 'functional_amount_differs',
    ]
    expect(backendCodes.filter((code) => !OPEN_ITEM_OPENING_MAPPED_CODES.includes(code))).toEqual([])
  })

  it('maps the invoice admission opening cut-off refusals to Turkish text without the word anahtar', () => {
    expect(Object.keys(INVOICE_OPENING_CUTOFF_TEXT).sort()).toEqual([
      'finance_invoice_before_opening_cutoff', 'finance_invoice_date_required_for_opening_cutoff', 'finance_invoice_in_opening',
      'finance_invoice_opening_cutoff_not_configured', 'finance_invoice_opening_cutoff_unavailable',
    ])
    expect(INVOICE_OPENING_CUTOFF_TEXT.finance_invoice_opening_cutoff_not_configured).toBe('Açılış kesim tarihi onaylanmadı.')
    for (const text of [...Object.values(INVOICE_OPENING_CUTOFF_TEXT), openItemOpeningIssueText('document_review_required'),
      openItemOpeningIssueText('document_after_opening_cutoff')]) expect(text.toLocaleLowerCase('tr')).not.toContain('anahtar')
  })
})

describe('açık kalem açılış partisi taşıması', () => {
  function stub(answer: () => Response) {
    const calls: { url: string; headers: Record<string, string>; body: unknown }[] = []
    vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
      calls.push({ url, headers: (init.headers ?? {}) as Record<string, string>,
        body: typeof init.body === 'string' ? JSON.parse(init.body) : null })
      return answer()
    }))
    return calls
  }

  it('sends the company and the template kind, and treats a preview for another template as undecodable', async () => {
    const calls = stub(() => oioJson(openItemPreview()))
    const file = { templateKind: 'payables' as const, fileName: 'SENTETIK.csv', contentBase64: 'YQ==' }
    expect(await previewOpenItemOpeningBatch(COMPANY, file)).toEqual({ type: 'unknown', reason: 'undecodable' })
    expect(calls[0].headers['X-Company-Id']).toBe(COMPANY)
    expect(calls[0].body).toEqual({ templateKind: 'payables', fileName: 'SENTETIK.csv', content: 'YQ==' })
  })

  it('treats a body for another batch as malformed (wrong id) on every read', async () => {
    stub(() => oioJson(openItemView({ batchId: OTHER_BATCH })))
    expect(await fetchOpenItemOpeningBatch(COMPANY, OIO_BATCH, true)).toEqual({ type: 'malformed' })
    stub(() => oioJson(openItemLines([openItemLine()], { batchId: OTHER_BATCH })))
    expect(await fetchOpenItemOpeningLines(COMPANY, OIO_BATCH, true, 0)).toEqual({ type: 'malformed' })
    stub(() => oioJson(openItemLines([openItemLine()])))
    expect(await fetchOpenItemOpeningLines(COMPANY, OIO_BATCH, true, 100)).toEqual({ type: 'malformed' })
    stub(() => oioJson(openItemPendingLines([openItemPendingLine()], { batchId: OTHER_BATCH })))
    expect(await fetchOpenItemOpeningPendingLines(COMPANY, OIO_BATCH)).toEqual({ type: 'malformed' })
  })

  it('checks replay headers against the body: a 200 submit without them, or a decision with them half-set, is unknown', async () => {
    const file = { templateKind: 'receivables' as const, fileName: 'SENTETIK.csv', contentBase64: 'YQ==' }
    stub(() => oioJson(openItemView(), 200))
    expect(await submitOpenItemOpeningBatch(COMPANY, file, OIO_SHA, 'k')).toEqual({ type: 'unknown', reason: 'undecodable' })
    stub(() => oioJson(openItemView(), 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'c-1' }))
    expect(await submitOpenItemOpeningBatch(COMPANY, file, OIO_SHA, 'k')).toMatchObject({ type: 'applied', replayed: true })
    stub(() => oioJson(openItemView({ templateKind: 'payables' }), 201))
    expect(await submitOpenItemOpeningBatch(COMPANY, file, OIO_SHA, 'k')).toEqual({ type: 'unknown', reason: 'undecodable' })
    const decision = { approve: true, expectedVersion: 1, contentSha256: OIO_SHA, reason: null }
    stub(() => oioJson({ batch: approvedOpenItemView(), appliedLines: 2, totalLines: 2 }, 200, { 'Idempotency-Replayed': 'true' }))
    expect(await decideOpenItemOpeningBatch(COMPANY, OIO_BATCH, decision, 'k')).toEqual({ type: 'unknown', reason: 'undecodable' })
    stub(() => oioJson({ batch: approvedOpenItemView({ batchId: OTHER_BATCH }), appliedLines: 2, totalLines: 2 }))
    expect(await decideOpenItemOpeningBatch(COMPANY, OIO_BATCH, decision, 'k')).toEqual({ type: 'unknown', reason: 'undecodable' })
    stub(() => new Response(null, { status: 503 }))
    expect(await decideOpenItemOpeningBatch(COMPANY, OIO_BATCH, decision, 'k')).toEqual({ type: 'unknown', reason: 'service-unavailable' })
  })

  it('keeps one key per pending command in the session store and releases it on a definite answer', () => {
    const binding = { sessionBinding: 'SENTETIK-oturum', actorId: 'actor-a', companyId: COMPANY }
    const storeKey = openItemOpeningKeyStoreKey(binding, 'decide', OIO_BATCH)
    expect(storeKey).toBe(`goymen.finance.open-item-opening.decide.v1:SENTETIK-oturum:actor-a:${COMPANY}:${OIO_BATCH}`)
    expect(openItemOpeningKeyStoreKey({ ...binding, sessionBinding: null }, 'submit')).toBeNull()
    const first = claimOpenItemOpeningKey(storeKey, 'same')
    expect(claimOpenItemOpeningKey(storeKey, 'same')).toBe(first)
    const other = claimOpenItemOpeningKey(storeKey, 'other')
    expect(other).not.toBe(first)
    releaseOpenItemOpeningKey(storeKey, other)
    expect(sessionStorage.getItem(storeKey!)).toBeNull()
  })
})
