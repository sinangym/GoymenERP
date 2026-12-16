/** SENTETIK wire bodies of the H-3 daily cash and bank report (`FinanceDailyTreasuryReportV1`). Not real data. */

import { CA_COMPANY, CA_CURRENCY, CA_OTHER_CURRENCY } from './cashAccountFixtures'

export const DR_DAY = '2026-12-14'
export const DR_BANK = 'bbbbbbbb-0000-4000-8000-0000000000d1'
export const DR_USD_BANK = 'bbbbbbbb-0000-4000-8000-0000000000d2'
export const DR_CASH = 'cccccccc-0000-4000-8000-0000000000d3'
export const DR_PARTY = '55555555-5555-4555-8555-5555555555d1'
export const DR_SOURCE = (n: number) => `eeeeeeee-0000-4000-8000-${String(n).padStart(12, '0')}`

export function movement(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    source: 'Receipt', sourceId: DR_SOURCE(1), direction: 'Incoming', amount: '125.50',
    documentNumber: 'SENTETIK-KT-0001', partyId: DR_PARTY,
    partyDisplay: { code: 'SENTETIK-C1', legalName: 'SENTETIK Müşteri A.Ş.', tradeName: null },
    description: 'SENTETIK tahsilat', ...overrides,
  }
}

export function reportAccount(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    kind: 'Bank', accountId: DR_BANK, displayName: 'SENTETIK A banka', currencyId: CA_CURRENCY,
    openingBalance: '950.00', incomingTotal: '0', outgoingTotal: '200.25', closingBalance: '749.75',
    movements: [movement({ source: 'TransferOut', sourceId: DR_SOURCE(2), direction: 'Outgoing', amount: '200.25',
      documentNumber: 'SENTETIK-VR-0001', partyId: null, partyDisplay: null, description: 'SENTETIK virman' })],
    ...overrides,
  }
}

export function total(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    kind: 'Bank', currencyId: CA_CURRENCY, accountCount: 1, openingBalance: '950.00', incomingTotal: '0',
    outgoingTotal: '200.25', closingBalance: '749.75', ...overrides,
  }
}

/** Two bank accounts (TRY, USD) and one TRY cash account; totals as the server would state them. */
export function reportBody(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    companyId: CA_COMPANY,
    businessDate: DR_DAY,
    accounts: [
      reportAccount(),
      reportAccount({ accountId: DR_USD_BANK, displayName: 'SENTETIK B döviz', currencyId: CA_OTHER_CURRENCY,
        openingBalance: '-10', incomingTotal: '0', outgoingTotal: '0', closingBalance: '-10', movements: [] }),
      reportAccount({ kind: 'Cash', accountId: DR_CASH, displayName: 'SENTETIK merkez kasa', openingBalance: '300',
        incomingTotal: '325.75', outgoingTotal: '0', closingBalance: '625.75',
        movements: [movement(), movement({ source: 'TransferIn', sourceId: DR_SOURCE(2), amount: '200.25',
          documentNumber: 'SENTETIK-VR-0001', partyId: null, partyDisplay: null, description: 'SENTETIK virman' })] }),
    ],
    kindTotals: [
      total(),
      total({ currencyId: CA_OTHER_CURRENCY, openingBalance: '-10', outgoingTotal: '0', closingBalance: '-10' }),
      total({ kind: 'Cash', openingBalance: '300', incomingTotal: '325.75', outgoingTotal: '0', closingBalance: '625.75' }),
    ],
    companyTotals: [
      total({ kind: null, accountCount: 2, openingBalance: '1250.00', incomingTotal: '325.75', outgoingTotal: '200.25',
        closingBalance: '1375.50' }),
      total({ kind: null, currencyId: CA_OTHER_CURRENCY, openingBalance: '-10', outgoingTotal: '0', closingBalance: '-10' }),
    ],
    ...overrides,
  }
}
