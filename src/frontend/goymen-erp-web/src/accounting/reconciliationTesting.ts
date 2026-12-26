/**
 * Test-only SENTETIK fixtures of the İP-08 / M2 reconciliation wire shapes (OpenAPI field sets). Not UAT data; never
 * imported by a screen.
 */

export const RECON_COMPANY = 'e0422000-0000-4000-8000-000000000001'
export const RECON_ACTOR = 'e0422000-0000-4000-8000-000000000002'
export const RECON_MAKER = 'e0422000-0000-4000-8000-000000000003'
export const RECON_LIRA = 'e0422000-0000-4000-8000-0000000000a1'
export const RECON_DOLLAR = 'e0422000-0000-4000-8000-0000000000a2'
export const RECON_ACCOUNT = 'e0422000-0000-4000-8000-000000000120'
export const RECON_STOCK_ACCOUNT = 'e0422000-0000-4000-8000-000000000153'
export const RECON_BANK = 'e0422000-0000-4000-8000-0000000000b1'
export const RECON_ROW = 'e0422000-0000-4000-8000-0000000000c1'
export const RECON_HASH = `sha256:${'AB'.repeat(32)}`

export const partyLine = (patch: Record<string, unknown> = {}) => ({
  subledgerKind: 'Party', scopeId: null, currencyId: RECON_LIRA, accountIds: [RECON_ACCOUNT], accountCodes: ['120.01'],
  trialBalance: '1440', subledger: '1410', difference: '30', status: 'Difference', unavailableReason: null,
  valuationBasis: 'AsOf', subledgerReadAtUtc: null, stockDetail: null, lateAcceptance: null, ...patch,
})

export const lateAcceptance = (patch: Record<string, unknown> = {}) => ({
  code: 'party_late_acceptance', itemCount: 2, amount: '30', ...patch,
})

export const stockDetail = (patch: Record<string, unknown> = {}) => ({
  compared: {
    currencyId: RECON_LIRA, status: 'Value', exactTotal: '1200.004', unavailableCode: null, unavailableLocationId: null,
    unavailableProductId: null,
    parts: [
      { part: 'OnHand', status: 'Value', amount: '1000.004', unavailableCode: null, unavailableLocationId: null, unavailableProductId: null },
      { part: 'HeldElsewhere', status: 'Value', amount: '150', unavailableCode: null, unavailableLocationId: null, unavailableProductId: null },
      { part: 'InTransit', status: 'Value', amount: '50', unavailableCode: null, unavailableLocationId: null, unavailableProductId: null },
    ],
  },
  roundedTotal: '1200', scale: 2,
  parallelValuations: [{ currencyId: RECON_DOLLAR, status: 'Value', exactTotal: '40.5', unavailableCode: null,
    unavailableLocationId: null, unavailableProductId: null, parts: [] }],
  ...patch,
})

export const stockLine = (patch: Record<string, unknown> = {}) => ({
  subledgerKind: 'Stock', scopeId: null, currencyId: RECON_LIRA, accountIds: [RECON_STOCK_ACCOUNT], accountCodes: ['153'],
  trialBalance: '1200', subledger: '1200', difference: '0', status: 'Equal', unavailableReason: null,
  valuationBasis: 'Current', subledgerReadAtUtc: '2026-12-20T09:30:00+00:00', stockDetail: stockDetail(), lateAcceptance: null,
  ...patch,
})

export const reconciliationReport = (lines: readonly unknown[] = [partyLine(), stockLine()], patch: Record<string, unknown> = {}) => {
  const status = (value: string) => lines.filter((line) => (line as { status: string }).status === value).length
  return {
    asOf: '2026-11-30', lines,
    summary: { equalCount: status('Equal'), differenceCount: status('Difference'), unavailableCount: status('Unavailable') },
    receipt: { sourceId: 'accounting.subledger-reconciliation.v1', sourceVersion: RECON_HASH, companyId: RECON_COMPANY,
      actorId: 'SENTETIK-actor', serverAsOfUtc: '2026-12-20T09:30:01+00:00' },
    ...patch,
  }
}

export const controlAccount = (patch: Record<string, unknown> = {}) => ({
  id: RECON_ROW, accountId: RECON_ACCOUNT, accountCode: '120.01', subledgerKind: 'Party', scopeId: null, currencyId: null,
  isActive: false, version: '1', createdByUserId: RECON_MAKER, createdAtUtc: '2026-12-01T09:00:00+00:00',
  updatedByUserId: RECON_MAKER, updatedAtUtc: '2026-12-01T09:00:00+00:00', pendingIsActive: true,
  requestedByUserId: RECON_MAKER, requestedAtUtc: '2026-12-01T09:00:00+00:00', approvedByUserId: null, approvedAtUtc: null,
  approvedRequestedByUserId: null, ...patch,
})

export const approvedControlAccount = (patch: Record<string, unknown> = {}) => controlAccount({
  isActive: true, version: '2', pendingIsActive: null, requestedByUserId: null, requestedAtUtc: null,
  approvedByUserId: RECON_ACTOR, approvedAtUtc: '2026-12-01T10:00:00+00:00', approvedRequestedByUserId: RECON_MAKER,
  updatedByUserId: RECON_ACTOR, updatedAtUtc: '2026-12-01T10:00:00+00:00', ...patch,
})
