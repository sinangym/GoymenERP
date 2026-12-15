import { describe, expect, it } from 'vitest'
import {
  decodeCashAccountCommandResult,
  decodeCashAccountCurrencyCandidates,
  decodeCashAccountMasterPage,
  decodeCashAccountView,
} from './cashAccountContract'
import {
  account,
  CA_COMPANY,
  CA_CURRENCY,
  CA_OTHER_COMPANY,
  caId,
  candidates,
  commandResult,
  item,
  masterPage,
} from './cashAccountFixtures'

// SENTETIK decoder evidence (NOT_ENV): exact member sets, the verified company and the view's own invariants.

describe('decodeCashAccountView', () => {
  it('decodes each state the server describes', () => {
    for (const raw of [
      account({ status: 'Proposed', isActive: false }),
      account(),
      account({ status: 'Rejected', isActive: false, rejectionReason: 'Mükerrer' }),
      account({ status: 'Passive', isActive: false }),
      account({ pendingChange: 'Passivation' }),
      account({ status: 'Passive', isActive: false, pendingChange: 'Reactivation' }),
    ]) {
      expect(decodeCashAccountView(raw, CA_COMPANY)).not.toBeNull()
    }
  })

  it('refuses a missing, extra or mistyped member and another company', () => {
    const { version: _dropped, ...missing } = account()
    expect(decodeCashAccountView(missing, CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView({ ...account(), balance: '0' }, CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ companyId: CA_OTHER_COMPANY }), CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ id: '00000000-0000-0000-0000-000000000000' }), CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ displayName: '  ' }), CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ isActive: 'true' }), CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ status: 'Closed' }), CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ pendingChange: 'Closure' }), CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ version: 3 }), CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ version: '0' }), CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ rejectionReason: '' }), CA_COMPANY)).toBeNull()
  })

  it('refuses an incoherent view: active only when approved, a change only from its own state', () => {
    expect(decodeCashAccountView(account({ isActive: false }), CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ status: 'Passive', isActive: true }), CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ pendingChange: 'Reactivation' }), CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ status: 'Passive', isActive: false, pendingChange: 'Passivation' }),
      CA_COMPANY)).toBeNull()
    expect(decodeCashAccountView(account({ rejectionReason: 'Neden' }), CA_COMPANY)).toBeNull()
  })
})

describe('decodeCashAccountMasterPage', () => {
  it('keeps the server order and the ownership flags', () => {
    const decoded = decodeCashAccountMasterPage(masterPage([
      item(account({ id: caId(2), status: 'Proposed', isActive: false }), true),
      item(account({ pendingChange: 'Passivation' }), false, true),
    ]), CA_COMPANY)
    expect(decoded.ok && decoded.value.items.map((row) => [row.account.id, row.isOwnProposal, row.isOwnPendingChange]))
      .toEqual([[caId(2), true, false], [caId(1), false, true]])
  })

  it('refuses another company, a duplicate account, an extra member and own-change without a change', () => {
    expect(decodeCashAccountMasterPage(masterPage([item()], CA_OTHER_COMPANY), CA_COMPANY).ok).toBe(false)
    expect(decodeCashAccountMasterPage(masterPage([item(), item()]), CA_COMPANY).ok).toBe(false)
    expect(decodeCashAccountMasterPage({ ...masterPage(), nextCursor: null }, CA_COMPANY).ok).toBe(false)
    expect(decodeCashAccountMasterPage(masterPage([{ ...item(), extra: true }]), CA_COMPANY).ok).toBe(false)
    expect(decodeCashAccountMasterPage(masterPage([item(account(), false, true)]), CA_COMPANY).ok).toBe(false)
    expect(decodeCashAccountMasterPage(masterPage([{ account: account(), isOwnProposal: 'no', isOwnPendingChange: false }]),
      CA_COMPANY).ok).toBe(false)
  })
})

describe('decodeCashAccountCurrencyCandidates', () => {
  it('keeps the candidates as given and an empty list as no candidates', () => {
    const decoded = decodeCashAccountCurrencyCandidates(candidates(), CA_COMPANY)
    expect(decoded.ok && decoded.value.items.map((row) => row.code)).toEqual(['TRY', 'USD'])
    expect(decodeCashAccountCurrencyCandidates(candidates([]), CA_COMPANY).ok).toBe(true)
  })

  it('refuses another company, a duplicate currency and a missing label', () => {
    expect(decodeCashAccountCurrencyCandidates(candidates(undefined, CA_OTHER_COMPANY), CA_COMPANY).ok).toBe(false)
    const twice = { currencyId: CA_CURRENCY, code: 'TRY', displayLabel: 'Türk lirası' }
    expect(decodeCashAccountCurrencyCandidates(candidates([twice, twice]), CA_COMPANY).ok).toBe(false)
    expect(decodeCashAccountCurrencyCandidates(candidates([{ currencyId: CA_CURRENCY, code: 'TRY' }]), CA_COMPANY).ok)
      .toBe(false)
  })
})

describe('decodeCashAccountCommandResult', () => {
  it('decodes a success with its account and a refusal without one', () => {
    expect(decodeCashAccountCommandResult(commandResult(account()), CA_COMPANY).ok).toBe(true)
    const refused = decodeCashAccountCommandResult(commandResult(null, {
      issues: [{ field: 'balance', code: 'cash_account_balance_not_zero' }],
    }), CA_COMPANY)
    expect(refused.ok && refused.value.issues[0].code).toBe('cash_account_balance_not_zero')
  })

  it('refuses a success without a valid account, a refusal with one and a replay without its correlation', () => {
    expect(decodeCashAccountCommandResult(commandResult(null, { outcome: 'Succeeded' }), CA_COMPANY).ok).toBe(false)
    expect(decodeCashAccountCommandResult(commandResult(account(), { outcome: 'Denied' }), CA_COMPANY).ok).toBe(false)
    expect(decodeCashAccountCommandResult(commandResult(account({ companyId: CA_OTHER_COMPANY })), CA_COMPANY).ok)
      .toBe(false)
    expect(decodeCashAccountCommandResult(commandResult(account(), { isReplay: true }), CA_COMPANY).ok).toBe(false)
    expect(decodeCashAccountCommandResult(commandResult(account(), { outcome: 'Done' }), CA_COMPANY).ok).toBe(false)
    expect(decodeCashAccountCommandResult({ ...commandResult(account()), extra: 1 }, CA_COMPANY).ok).toBe(false)
  })
})
