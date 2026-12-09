/** FX-E test fixtures (SENTETIK): one measured, one pending and one reversed line and one candidate. */

import { LEDGER_ACCOUNT, LEDGER_PARTY } from './partyLedgerFixtures'
import { COMPANY_A } from './testHarness'

export const EXCHANGE_USD = 'c8000000-0000-4000-8000-000000000008'
export const EXCHANGE_FROM_DAY = '2026-12-01'
export const EXCHANGE_TO_DAY = '2026-12-09'

export function exchangeLine(overrides: Record<string, unknown> = {}) {
  return {
    allocationId: 'e1000000-0000-4000-8000-000000000001',
    source: 'Receipt',
    openItemId: 'e2000000-0000-4000-8000-000000000002',
    partyId: LEDGER_PARTY,
    companyAccountId: LEDGER_ACCOUNT,
    currencyId: EXCHANGE_USD,
    amount: '100.00',
    status: 'Calculated',
    settlementDay: '2026-12-05',
    invoiceRate: '34.5000',
    settlementRate: '35.0000',
    baseTry: '3450.00',
    settledTry: '3500.00',
    effect: 'Gain',
    difference: '50.00',
    completed: false,
    ...overrides,
  }
}

export const PENDING_LINE = exchangeLine({
  allocationId: 'e3000000-0000-4000-8000-000000000003', status: 'Pending', settlementRate: null, settledTry: null,
  effect: null, difference: null,
})

export const REVERSED_LINE = { ...exchangeLine({ allocationId: 'e4000000-0000-4000-8000-000000000004' }), reversedOn: '2026-12-07' }

export const CANDIDATE = {
  partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT, source: 'Receipt', gainTry: '50.00', lossTry: '0.00',
  netEffect: 'Gain', netTry: '50.00', lines: 1,
}

export function exchangeReport(overrides: Record<string, unknown> = {}) {
  return {
    companyId: COMPANY_A,
    from: EXCHANGE_FROM_DAY,
    to: EXCHANGE_TO_DAY,
    lines: [exchangeLine()],
    pending: [PENDING_LINE],
    reversed: [REVERSED_LINE],
    candidates: [CANDIDATE],
    gainTry: '50.00',
    lossTry: '0.00',
    ...overrides,
  }
}
