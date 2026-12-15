/**
 * H-3 (FNS-D204): the daily report decoder fails closed — exact members, the verified company, the asked day, exact
 * decimal text (signed balances, unsigned totals and amounts), known kinds, sources and sides, and totals that belong to
 * the reported groups. Synthetic (SENTETIK) values only.
 */

import { describe, expect, it } from 'vitest'
import { CA_COMPANY, CA_OTHER_COMPANY } from './cashAccountFixtures'
import { decodeDailyTreasuryReport } from './dailyTreasuryReportContract'
import { DR_DAY, movement, reportAccount, reportBody, total } from './dailyTreasuryReportFixtures'

const withAccount = (overrides: Record<string, unknown>) =>
  reportBody({ accounts: [reportAccount(overrides)], kindTotals: [total()], companyTotals: [total({ kind: null })] })
const withMovement = (overrides: Record<string, unknown>) => withAccount({ movements: [movement(overrides)] })

describe('decodeDailyTreasuryReport', () => {
  it('keeps every figure as the server text and maps the kinds', () => {
    const decoded = decodeDailyTreasuryReport(reportBody(), CA_COMPANY, DR_DAY)
    expect(decoded.ok).toBe(true)
    if (!decoded.ok) return
    expect(decoded.value.accounts.map((account) => [account.kind, account.openingBalance, account.closingBalance]))
      .toEqual([['bank', '950.00', '749.75'], ['bank', '-10', '-10'], ['cash', '300', '625.75']])
    expect(decoded.value.accounts[2].movements[0]).toMatchObject({ source: 'Receipt', amount: '125.50',
      partyDisplay: { code: 'SENTETIK-C1' } })
    expect(decoded.value.companyTotals.map((item) => [item.kind, item.closingBalance])).toEqual([[null, '1375.50'], [null, '-10']])
  })

  it('accepts the server business day when no day was asked', () => {
    expect(decodeDailyTreasuryReport(reportBody({ businessDate: '2026-12-15' }), CA_COMPANY, null).ok).toBe(true)
  })

  it('accepts a report with no account and no total', () => {
    expect(decodeDailyTreasuryReport(reportBody({ accounts: [], kindTotals: [], companyTotals: [] }), CA_COMPANY, DR_DAY))
      .toMatchObject({ ok: true, value: { accounts: [] } })
  })

  it.each([
    ['a missing member', (() => { const value = reportBody(); delete value.companyTotals; return value })()],
    ['an extra member', reportBody({ grandTotal: '1' })],
    ['another company', reportBody({ companyId: CA_OTHER_COMPANY })],
    ['another day', reportBody({ businessDate: '2026-12-13' })],
    ['an impossible day', reportBody({ businessDate: '2026-02-30' })],
    ['an unknown kind', withAccount({ kind: 'Safe' })],
    ['a blank account name', withAccount({ displayName: ' ' })],
    ['a numeric opening balance', withAccount({ openingBalance: 950 })],
    ['a signed incoming total', withAccount({ incomingTotal: '-1' })],
    ['a comma closing balance', withAccount({ closingBalance: '749,75' })],
    ['an extra account member', withAccount({ total: '1' })],
    ['an unknown movement source', withMovement({ source: 'Adjustment' })],
    ['an unknown direction', withMovement({ direction: 'In' })],
    ['a zero movement amount', withMovement({ amount: '0' })],
    ['a signed movement amount', withMovement({ amount: '-1' })],
    ['a party display without a party', withMovement({ partyId: null })],
    ['a malformed party display', withMovement({ partyDisplay: { code: 'X' } })],
    ['a blank document number', withMovement({ documentNumber: '' })],
    ['a duplicated account', reportBody({ accounts: [reportAccount(), reportAccount()], kindTotals: [total()],
      companyTotals: [total({ kind: null })] })],
    ['a missing kind total', reportBody({ kindTotals: [total()] })],
    ['a kind total for no reported group', reportBody({
      accounts: [reportAccount()], kindTotals: [total(), total({ kind: 'Cash' })], companyTotals: [total({ kind: null })] })],
    ['a company total with a kind', reportBody({ accounts: [reportAccount()], kindTotals: [total()], companyTotals: [total()] })],
    ['a missing company total', reportBody({ accounts: [reportAccount()], kindTotals: [total()], companyTotals: [] })],
    ['a zero account count', reportBody({ accounts: [reportAccount()], kindTotals: [total({ accountCount: 0 })],
      companyTotals: [total({ kind: null })] })],
  ])('refuses %s', (_name, value) => {
    expect(decodeDailyTreasuryReport(value, CA_COMPANY, DR_DAY)).toEqual({ ok: false })
  })
})
