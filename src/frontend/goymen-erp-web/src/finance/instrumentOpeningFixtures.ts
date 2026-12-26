/** P2-f2 SENTETIK fixtures for the cheque / note opening batch decoders and panel. NOT_ENV. */

export const IOB_BATCH = '7a1b2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c5d'
export const IOB_PARTY = 'ab2c3d4e-5f6a-4b7c-8d9e-1f2a3b4c5d6e'
export const IOB_ACCOUNT = 'bc3d4e5f-6a7b-4c8d-9e0f-2a3b4c5d6e7f'
export const IOB_INSTRUMENT = 'cd4e5f6a-7b8c-4d9e-8f0a-3b4c5d6e7f80'
export const IOB_INSTRUMENT_2 = 'de5f6a7b-8c9d-4e0f-9a1b-4c5d6e7f8091'
export const IOB_BANK_ACCOUNT = 'ef6a7b8c-9d0e-4f1a-8b2c-5d6e7f8091a2'
export const IOB_SHA = 'c'.repeat(64)

const TOTALS = [
  { direction: 'Received', status: 'InPortfolio', currencyCode: 'TRY', lines: 1, totalAmount: '15000.50' },
  { direction: 'Given', status: 'Issued', currencyCode: 'EUR', lines: 1, totalAmount: '2400' },
]

export function instrumentView(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    batchId: IOB_BATCH, status: 'Submitted', fileName: 'SENTETIK-cek-senet.csv', contentSha256: IOB_SHA, lineCount: 2,
    warningCount: 1, totals: TOTALS, submittedBy: 'SENTETIK-hazirlayan', submittedAtUtc: '2026-12-27T10:00:00+00:00',
    decidedBy: null, decidedAtUtc: null, decisionReason: null, version: 1, appliedLines: 0, excludedLines: 0, reversedLines: 0,
    applyFailureCode: null, ...overrides,
  }
}

export function approvedInstrumentView(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return instrumentView({ status: 'Approved', decidedBy: 'SENTETIK-onaylayan', decidedAtUtc: '2026-12-27T11:00:00+00:00', version: 2,
    appliedLines: 2, ...overrides })
}

export function rejectedInstrumentView(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return instrumentView({ status: 'Rejected', decidedBy: 'SENTETIK-onaylayan', decidedAtUtc: '2026-12-27T11:00:00+00:00', version: 2,
    decisionReason: 'SENTETIK ret', ...overrides })
}

export function instrumentPreview(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    fileName: 'SENTETIK-cek-senet.csv', contentSha256: IOB_SHA, lineCount: 2, totals: TOTALS, issues: [],
    warnings: [{ lineNumber: 2, field: 'dueOn', code: 'due_before_opening' }], ...overrides,
  }
}

/** A received cheque in the portfolio (TL). */
export function receivedLine(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    lineNumber: 2, sourceSystem: 'MIKRO', sourceId: 'SENTETIK-CS-0001', direction: 'Received', instrumentKind: 'Cheque',
    status: 'InPortfolio', serialNumber: 'SNT-0000001', drawer: 'SENTETIK KESIDECI', bankName: 'SENTETIK BANKA',
    branchName: 'MERKEZ', partyCodeAsWritten: '120.01.SNT001', partyCode: 'CAR-000101', legalName: 'SENTETIK ALFA TICARET',
    partyId: IOB_PARTY, companyAccountId: IOB_ACCOUNT, issuedOrReceivedOn: '2026-11-20', asOfDate: '2026-12-31',
    dueOn: '2027-02-15', currencyCode: 'TRY', amount: '15000.50', exchangeRate: null, functionalAmount: null,
    mikroFunctionalAmount: null, bankAccountName: null, bankAccountId: null, endorseePartyCode: null, endorseeLegalName: null,
    instrumentId: IOB_INSTRUMENT, state: 'Pending', warnings: [], exclusion: null, ...overrides,
  }
}

/** One of our own cheques given to a supplier (EUR). */
export function givenLine(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return receivedLine({
    lineNumber: 3, sourceId: 'SENTETIK-CS-0002', direction: 'Given', status: 'Issued', serialNumber: 'SNT-9000001', drawer: null,
    bankName: null, branchName: null, partyCodeAsWritten: '320.01.SNT002', partyCode: 'CAR-000202', legalName: 'SENTETIK TEDARIK',
    currencyCode: 'EUR', amount: '2400', exchangeRate: '36.5000', functionalAmount: '87600.00', mikroFunctionalAmount: '87600.00',
    bankAccountName: 'SENTETIK EUR HESABI', bankAccountId: IOB_BANK_ACCOUNT, instrumentId: IOB_INSTRUMENT_2, ...overrides,
  })
}

export function instrumentLines(items: readonly Record<string, unknown>[] = [receivedLine(), givenLine()],
  overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return { batchId: IOB_BATCH, version: 1, total: items.length === 0 ? 1 : items.length, offset: 0, items, ...overrides }
}

export function instrumentPendingLine(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    lineNumber: 3, sourceSystem: 'MIKRO', sourceId: 'SENTETIK-CS-0002', direction: 'Given', status: 'Issued',
    serialNumber: 'SNT-9000001', partyCode: 'CAR-000202', legalName: 'SENTETIK TEDARIK', currencyCode: 'EUR', amount: '2400',
    blocks: [{ field: 'serialNumber', code: 'serial_in_use' }], ...overrides,
  }
}

export function instrumentPendingLines(items: readonly Record<string, unknown>[] = [instrumentPendingLine()],
  overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return { batchId: IOB_BATCH, version: 2, items, ...overrides }
}

export function iobJson(body: unknown, status = 200, headers: Record<string, string> = {}): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
}

export function iobProblem(status: number, code: string, issues?: readonly unknown[]): Response {
  return new Response(JSON.stringify({ status, code, correlationId: 'SENTETIK-corr', ...(issues === undefined ? {} : { issues }) }),
    { status, headers: { 'Content-Type': 'application/problem+json' } })
}
