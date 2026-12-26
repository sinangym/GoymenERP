/** P2-e SENTETIK fixtures for the open item opening batch decoders and panel. NOT_ENV. */

export const OIO_BATCH = '9d1b2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c5d'
export const OIO_PARTY = 'ab2c3d4e-5f6a-4b7c-8d9e-1f2a3b4c5d6e'
export const OIO_ACCOUNT = 'bc3d4e5f-6a7b-4c8d-9e0f-2a3b4c5d6e7f'
export const OIO_OPEN_ITEM = 'cd4e5f6a-7b8c-4d9e-8f0a-3b4c5d6e7f80'
export const OIO_OPEN_ITEM_2 = 'de5f6a7b-8c9d-4e0f-9a1b-4c5d6e7f8091'
export const OIO_SHA = 'b'.repeat(64)

export function openItemView(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    batchId: OIO_BATCH, templateKind: 'receivables', status: 'Submitted', fileName: 'SENTETIK-acik-alacak.csv',
    contentSha256: OIO_SHA, lineCount: 2, warningCount: 1,
    totals: [
      { itemKind: 'Fatura', currencyCode: 'TRY', lines: 1, totalOutstanding: '1250.75' },
      { itemKind: 'Avans', currencyCode: 'EUR', lines: 1, totalOutstanding: '300' },
    ],
    submittedBy: 'SENTETIK-hazirlayan', submittedAtUtc: '2026-12-06T10:00:00+00:00', decidedBy: null, decidedAtUtc: null,
    decisionReason: null, version: 1, appliedLines: 0, excludedLines: 0, applyFailureCode: null, ...overrides,
  }
}

export function approvedOpenItemView(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return openItemView({ status: 'Approved', decidedBy: 'SENTETIK-onaylayan', decidedAtUtc: '2026-12-06T11:00:00+00:00', version: 2,
    appliedLines: 2, ...overrides })
}

export function rejectedOpenItemView(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return openItemView({ status: 'Rejected', decidedBy: 'SENTETIK-onaylayan', decidedAtUtc: '2026-12-06T11:00:00+00:00', version: 2,
    decisionReason: 'SENTETIK ret', ...overrides })
}

export function openItemPreview(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    templateKind: 'receivables', fileName: 'SENTETIK-acik-alacak.csv', contentSha256: OIO_SHA, lineCount: 2,
    totals: [
      { itemKind: 'Fatura', currencyCode: 'TRY', lines: 1, totalOutstanding: '1250.75' },
      { itemKind: 'Avans', currencyCode: 'EUR', lines: 1, totalOutstanding: '300' },
    ],
    issues: [], warnings: [{ lineNumber: 3, field: 'dueOn', code: 'due_on_advance' }], completions: [], ...overrides,
  }
}

export function openItemLine(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    lineNumber: 2, sourceSystem: 'MIKRO', sourceId: 'SENTETIK-F-0001', partyCodeAsWritten: '120.01.SNT001',
    partyCode: 'CAR-000101', legalName: 'SENTETIK ALFA TICARET', partyId: OIO_PARTY, companyAccountId: OIO_ACCOUNT,
    itemKind: 'Fatura', documentNumber: 'SNT2026000001', documentDate: '2026-10-15', dueOn: '2026-12-15', currencyCode: 'TRY',
    originalAmount: '2000.00', outstandingAmount: '1250.75', exchangeRate: null, functionalAmount: null,
    mikroFunctionalAmount: null, openItemId: OIO_OPEN_ITEM, state: 'Pending', warnings: [], exclusion: null, completion: null,
    ...overrides,
  }
}

export function openItemLines(items: readonly Record<string, unknown>[] = [openItemLine()],
  overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return { batchId: OIO_BATCH, version: 1, total: items.length === 0 ? 1 : items.length, offset: 0, items, ...overrides }
}

export function openItemPendingLine(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    lineNumber: 3, sourceSystem: 'MIKRO', sourceId: 'SENTETIK-A-0002', partyCode: 'CAR-000102', legalName: 'SENTETIK BETA',
    itemKind: 'Avans', documentNumber: 'SNTAV0002', currencyCode: 'EUR', outstandingAmount: '300',
    blocks: [{ field: 'partyCode', code: 'party_inactive' }], completion: null, ...overrides,
  }
}

export function openItemPendingLines(items: readonly Record<string, unknown>[] = [openItemPendingLine()],
  overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return { batchId: OIO_BATCH, version: 2, items, ...overrides }
}

export function oioJson(body: unknown, status = 200, headers: Record<string, string> = {}): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
}

export function oioProblem(status: number, code: string, issues?: readonly unknown[]): Response {
  return new Response(JSON.stringify({ status, code, correlationId: 'SENTETIK-corr', ...(issues === undefined ? {} : { issues }) }),
    { status, headers: { 'Content-Type': 'application/problem+json' } })
}

/** kural: a completion line's server figures (document 1000, paid 0 declared, opening 400, to add 600 → total 1000). */
export function openItemCompletion(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    lineNumber: 2, documentNumber: 'SNT-F-1', currencyCode: 'TRY', completedBatchId: OIO_BATCH, completedLineNumber: 2,
    documentAmount: '1000', paidBeforeCutoff: '0', openingOpenAmount: '400', amountToAdd: '600', resultingTotal: '1000',
    impliedPaidAtOpening: '600', openingOpenToday: '400', paidEvidence: 'SENTETIK Mikro hareket 7', ...overrides,
  }
}
