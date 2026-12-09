/**
 * Test-only SENTETIK fixtures of the P2-f1b given instrument wire shapes (component and decoder evidence only).
 */

import { EXAMPLE_BANK, EXAMPLE_COMPANY, EXAMPLE_CURRENCY } from './contractExamples'

/** The harness's company, currency and bank account, so the register joins the same SENTETIK bank read. */
export const GIVEN_COMPANY = EXAMPLE_COMPANY
export const GIVEN_ID = 'd1000000-0000-4000-8000-000000000001'
export const GIVEN_CURRENCY = EXAMPLE_CURRENCY
export const GIVEN_BANK = EXAMPLE_BANK
export const GIVEN_PARTY = 'd5000000-0000-4000-8000-000000000005'
export const GIVEN_ACCOUNT = 'd6000000-0000-4000-8000-000000000006'

export function givenBody(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    id: GIVEN_ID,
    companyId: GIVEN_COMPANY,
    version: '1',
    kind: 'Cheque',
    status: 'Issued',
    partyId: GIVEN_PARTY,
    companyAccountId: GIVEN_ACCOUNT,
    bankAccountId: GIVEN_BANK,
    serialNumber: 'SENTETIK-VCEK-1',
    dueOn: '2026-11-30',
    issuedOn: '2026-10-01',
    currencyId: GIVEN_CURRENCY,
    amount: { disclosure: 'Visible', money: { amount: '1500.00', currencyId: GIVEN_CURRENCY } },
    description: null,
    statusChangedOn: '2026-10-01',
    issuedBy: 'SENTETIK-clerk',
    issuedAtUtc: '2026-10-01T09:00:00+00:00',
    ...overrides,
  }
}

export function givenMovementBody(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    version: '1',
    fromStatus: null,
    toStatus: 'Issued',
    occurredOn: '2026-10-01',
    note: null,
    recordedBy: 'SENTETIK-clerk',
    recordedAtUtc: '2026-10-01T09:00:00+00:00',
    ...overrides,
  }
}

export function givenDetailBody(
  instrument: Record<string, unknown> = givenBody(),
  availableActions: readonly string[] = ['Pay', 'Return', 'Cancel'],
  movements: readonly Record<string, unknown>[] = [givenMovementBody()],
): Record<string, unknown> {
  return { instrument, movements, availableActions }
}
