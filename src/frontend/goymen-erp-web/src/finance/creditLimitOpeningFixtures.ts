/** YOL-D76 SENTETIK fixtures for the credit limit opening batch decoders and panel. NOT_ENV. */

export const CLO_BATCH = '6a1b2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c5d'
export const CLO_PARTY = '7b2c3d4e-5f6a-4b7c-8d9e-1f2a3b4c5d6e'
export const CLO_ACCOUNT = '8c3d4e5f-6a7b-4c8d-9e0f-2a3b4c5d6e7f'
export const CLO_SHA = 'a'.repeat(64)

export function openingView(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    batchId: CLO_BATCH, status: 'Submitted', fileName: 'SENTETIK-limit.csv', contentSha256: CLO_SHA, lineCount: 3,
    zeroLines: 1, warningCount: 2, totals: [{ currencyCode: 'TRY', lines: 2, totalLimit: '2500.50' }],
    submittedBy: 'SENTETIK-hazirlayan', submittedAtUtc: '2026-12-06T10:00:00+00:00', decidedBy: null, decidedAtUtc: null,
    decisionReason: null, version: 1, appliedLines: 0, excludedLines: 0, applyFailureCode: null, ...overrides,
  }
}

export function approvedView(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return openingView({ status: 'Approved', decidedBy: 'SENTETIK-onaylayan', decidedAtUtc: '2026-12-06T11:00:00+00:00', version: 2,
    appliedLines: 2, ...overrides })
}

export function openingPreview(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    fileName: 'SENTETIK-limit.csv', contentSha256: CLO_SHA, lineCount: 3, zeroLines: 1,
    totals: [{ currencyCode: 'TRY', lines: 2, totalLimit: '2500.50' }], issues: [],
    warnings: [{ lineNumber: 4, field: 'creditLimit', code: 'limit_zero_not_recorded' }], ...overrides,
  }
}

export function openingLine(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    lineNumber: 2, partyCodeAsWritten: '120.01.SNT001', partyCode: 'CAR-000101', legalName: 'SENTETIK ALFA TICARET',
    partyId: CLO_PARTY, companyAccountId: CLO_ACCOUNT, workingTerms: 'Vadeli', currencyCode: 'TRY', limitAmount: '1500.50',
    previousCurrencyCode: null, previousLimitAmount: null, determinedBy: 'SENTETIK Satis Muduru', note: null, state: 'Pending',
    warnings: [], ...overrides,
  }
}

export function openingLines(items: readonly Record<string, unknown>[] = [openingLine()]): Record<string, unknown> {
  return { batchId: CLO_BATCH, version: 1, total: items.length === 0 ? 1 : items.length, offset: 0, items }
}

export function jsonOk(body: unknown, status = 200, headers: Record<string, string> = {}): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
}

export function problemOf(status: number, code: string, issues?: readonly unknown[]): Response {
  return new Response(JSON.stringify({ status, code, correlationId: 'SENTETIK-corr', ...(issues === undefined ? {} : { issues }) }),
    { status, headers: { 'Content-Type': 'application/problem+json' } })
}
