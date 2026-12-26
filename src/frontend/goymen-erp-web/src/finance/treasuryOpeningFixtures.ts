/** Q-04 B SENTETIK fixtures for the cash / bank opening batch decoders and panel. NOT_ENV. */

export const TOB_BATCH = '4b2c3d4e-5f6a-4b7c-8d9e-0f1a2b3c4d5e'
export const TOB_BANK_ACCOUNT = '5c3d4e5f-6a7b-4c8d-9e0f-1a2b3c4d9a1b'
export const TOB_CASH_ACCOUNT = '6d4e5f6a-7b8c-4d9e-8f0a-2b3c4d5e7c2d'
export const TOB_OPENING_1 = '7e5f6a7b-8c9d-4e0f-9a1b-3c4d5e6f7081'
export const TOB_OPENING_2 = '8f6a7b8c-9d0e-4f1a-8b2c-4d5e6f708192'
export const TOB_SHA = 'd'.repeat(64)

const TOTALS = [
  { targetKind: 'Bank', currencyCode: 'TRY', lines: 1, totalAmount: '250000.75' },
  { targetKind: 'Cash', currencyCode: 'TRY', lines: 1, totalAmount: '1200.5' },
]

export function treasuryView(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    batchId: TOB_BATCH, status: 'Submitted', fileName: 'SENTETIK-kasa-banka.csv', contentSha256: TOB_SHA, lineCount: 2,
    totals: TOTALS, submittedBy: 'SENTETIK-hazirlayan', submittedAtUtc: '2026-12-22T10:00:00+00:00', decidedBy: null,
    decidedAtUtc: null, decisionReason: null, version: 1, appliedLines: 0, excludedLines: 0, applyFailureCode: null, ...overrides,
  }
}

export function approvedTreasuryView(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return treasuryView({ status: 'Approved', decidedBy: 'SENTETIK-onaylayan', decidedAtUtc: '2026-12-22T11:00:00+00:00', version: 2,
    appliedLines: 2, ...overrides })
}

export function rejectedTreasuryView(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return treasuryView({ status: 'Rejected', decidedBy: 'SENTETIK-onaylayan', decidedAtUtc: '2026-12-22T11:00:00+00:00', version: 2,
    decisionReason: 'SENTETIK ret', ...overrides })
}

/** A bank line resolved by its short code. */
export function resolvedBankLine(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    lineNumber: 2, sourceSystem: 'MIKRO', sourceId: 'SENTETIK-KB-0001', targetKind: 'Bank', accountCodeAsWritten: 'SNT-BNK-01',
    accountName: 'SENTETIK BANKA TL HESABI', accountIdSuffix: '9a1b', currencyCode: 'TRY', amount: '250000.75',
    asOfDate: '2026-12-31', ...overrides,
  }
}

/** A cash line resolved by the cash account's exact display name. */
export function resolvedCashLine(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return resolvedBankLine({ lineNumber: 3, sourceId: 'SENTETIK-KB-0002', targetKind: 'Cash', accountCodeAsWritten: 'SENTETIK Merkez Kasa',
    accountName: 'SENTETIK Merkez Kasa', accountIdSuffix: '7c2d', amount: '1200.5', ...overrides })
}

export function treasuryPreview(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    fileName: 'SENTETIK-kasa-banka.csv', contentSha256: TOB_SHA, lineCount: 2, totals: TOTALS,
    lines: [resolvedBankLine(), resolvedCashLine()], issues: [], ...overrides,
  }
}

export function bankLine(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    lineNumber: 2, sourceSystem: 'MIKRO', sourceId: 'SENTETIK-KB-0001', targetKind: 'Bank', accountCodeAsWritten: 'SNT-BNK-01',
    accountId: TOB_BANK_ACCOUNT, accountName: 'SENTETIK BANKA TL HESABI', accountIdSuffix: '9a1b', currencyCode: 'TRY',
    amount: '250000.75', asOfDate: '2026-12-31', openingBalanceId: TOB_OPENING_1, state: 'Pending', ...overrides,
  }
}

export function cashLine(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return bankLine({ lineNumber: 3, sourceId: 'SENTETIK-KB-0002', targetKind: 'Cash', accountCodeAsWritten: 'SENTETIK Merkez Kasa',
    accountId: TOB_CASH_ACCOUNT, accountName: 'SENTETIK Merkez Kasa', accountIdSuffix: '7c2d', amount: '1200.5',
    openingBalanceId: TOB_OPENING_2, ...overrides })
}

export function treasuryLines(items: readonly Record<string, unknown>[] = [bankLine(), cashLine()],
  overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return { batchId: TOB_BATCH, version: 1, total: items.length === 0 ? 1 : items.length, offset: 0, items, ...overrides }
}

export function treasuryPendingLine(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    lineNumber: 3, sourceSystem: 'MIKRO', sourceId: 'SENTETIK-KB-0002', targetKind: 'Cash',
    accountCodeAsWritten: 'SENTETIK Merkez Kasa', accountName: 'SENTETIK Merkez Kasa', currencyCode: 'TRY', amount: '1200.5',
    blocks: [{ field: 'accountCode', code: 'opening_balance_exists' }], ...overrides,
  }
}

export function treasuryPendingLines(items: readonly Record<string, unknown>[] = [treasuryPendingLine()],
  overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return { batchId: TOB_BATCH, version: 2, items, ...overrides }
}

export function tobJson(body: unknown, status = 200, headers: Record<string, string> = {}): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
}

export function tobProblem(status: number, code: string, issues?: readonly unknown[]): Response {
  return new Response(JSON.stringify({ status, code, correlationId: 'SENTETIK-corr', ...(issues === undefined ? {} : { issues }) }),
    { status, headers: { 'Content-Type': 'application/problem+json' } })
}
