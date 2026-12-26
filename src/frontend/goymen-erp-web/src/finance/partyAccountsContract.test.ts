/**
 * B-05 / M-03: the strict party-account decoders — exact keys, the asked company and account, unique keys, a side
 * without items sums to zero, withheld items are an empty list, and no mixed disclosure. FX-A: each currency's net and
 * the TL total carry a side that agrees with the amount, and the TL total is withheld exactly when the amounts are.
 * SENTETIK ids only.
 */

import { describe, expect, it } from 'vitest'
import {
  decodePartyAccount,
  decodePartyAccountAnswer,
  decodePartyAccountList,
  decodePartyAccountListAnswer,
} from './partyAccountsContract'
import { LEDGER_ACCOUNT, LEDGER_PARTY, LEDGER_TRY, LEDGER_USD } from './partyLedgerFixtures'
import { COMPANY_A, COMPANY_B } from './testHarness'

const ITEM = 'c9000000-0000-4000-8000-000000000009'
const SOURCE = 'ca000000-0000-4000-8000-00000000000a'
const OTHER_ACCOUNT = 'cb000000-0000-4000-8000-00000000000b'

const money = (amount: string, currencyId = LEDGER_TRY) => ({ amount, currencyId })
const visible = (amount: string, currencyId = LEDGER_TRY) => ({ disclosure: 'Visible', money: money(amount, currencyId) })
const redacted = { disclosure: 'Redacted', money: null }

function openCurrency(patch: Record<string, unknown> = {}) {
  return {
    currencyId: LEDGER_TRY,
    receivableCount: 2,
    openReceivable: money('800.05'),
    payableCount: 0,
    openPayable: money('0'),
    net: { side: 'Debit', amount: money('800.05') },
    ...patch,
  }
}

const DAY = '2026-12-09'
const tryTotal = (patch: Record<string, unknown> = {}) =>
  ({ state: 'Calculated', rateDay: DAY, side: 'Debit', amount: money('800.05'), ...patch })
const unavailable = { state: 'Unavailable', rateDay: DAY, side: null, amount: null }
const withheldTotal = { state: 'Withheld', rateDay: DAY, side: null, amount: null }

function summary(patch: Record<string, unknown> = {}) {
  return { partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT, currencies: [openCurrency()], tryEquivalent: tryTotal(),
    ...patch }
}

function list(accounts: unknown[] = [summary()], companyId = COMPANY_A) {
  return { companyId, accounts }
}

function balanceCurrency(withheld = false) {
  const amount = withheld ? redacted : visible('1000.00')
  return {
    currencyId: LEDGER_TRY,
    debitTotal: amount,
    creditTotal: withheld ? redacted : visible('400.00'),
    balance: withheld ? { side: null, amount: redacted } : { side: 'Debit', amount: visible('600.00') },
    openReceivable: amount,
    openPayable: withheld ? redacted : visible('400.00'),
  }
}

function item(patch: Record<string, unknown> = {}) {
  return {
    openItemId: ITEM,
    direction: 'Receivable',
    sourceId: SOURCE,
    currencyId: LEDGER_TRY,
    dueOn: '2026-10-10',
    originalAmount: money('1000.00'),
    outstandingAmount: money('600.00'),
    ...patch,
  }
}

function view(patch: Record<string, unknown> = {}) {
  return {
    companyId: COMPANY_A,
    partyId: LEDGER_PARTY,
    companyAccountId: LEDGER_ACCOUNT,
    currencies: [balanceCurrency()],
    openItemsDisclosure: 'Visible',
    openItems: [item()],
    tryEquivalent: tryTotal({ amount: money('600.00') }),
    pendingApprovalReceipts: [],
    pendingApprovalReceiptsTruncated: false,
    ...patch,
  }
}

describe('party account list decoder (M-03)', () => {
  it('accepts the server list and an empty one', () => {
    expect(decodePartyAccountList(list(), COMPANY_A)).toEqual({ ok: true, value: list() })
    expect(decodePartyAccountList(list([]), COMPANY_A)).toEqual({ ok: true, value: list([]) })
    const twoCurrencies = list([summary({
      currencies: [openCurrency(), openCurrency({
        currencyId: LEDGER_USD, receivableCount: 0, openReceivable: money('0', LEDGER_USD), payableCount: 1,
        openPayable: money('75.25', LEDGER_USD), net: { side: 'Credit', amount: money('75.25', LEDGER_USD) },
      })],
      tryEquivalent: unavailable,
    })])
    expect(decodePartyAccountList(twoCurrencies, COMPANY_A).ok).toBe(true)
    const zero = list([summary({
      currencies: [openCurrency({ payableCount: 1, openPayable: money('800.05'), net: { side: 'Zero', amount: money('0') } })],
      tryEquivalent: tryTotal({ side: 'Zero', amount: money('0.00') }),
    })])
    expect(decodePartyAccountList(zero, COMPANY_A).ok).toBe(true)
    expect(decodePartyAccountList(list([summary({ tryEquivalent: { ...unavailable, rateDay: null } })]), COMPANY_A).ok)
      .toBe(true)
  })

  it.each([
    ['another company', list(undefined, COMPANY_B)],
    ['an extra field', { ...list(), total: '800.05' }],
    ['a duplicated account', list([summary(), summary()])],
    ['an account without currencies', list([summary({ currencies: [] })])],
    ['a duplicated currency', list([summary({ currencies: [openCurrency(), openCurrency()] })])],
    ['a currency without items', list([summary({
      companyAccountId: OTHER_ACCOUNT, currencies: [openCurrency({ receivableCount: 0, openReceivable: money('0') })],
    })])],
    ['an amount on a side without items', list([summary({ currencies: [openCurrency({ openPayable: money('5') })] })])],
    ['a money in another currency', list([summary({
      currencies: [openCurrency({ openReceivable: money('800.05', LEDGER_USD) })],
    })])],
    ['a localized amount', list([summary({ currencies: [openCurrency({ openReceivable: money('800,05') })] })])],
    ['a fractional count', list([summary({ currencies: [openCurrency({ receivableCount: 1.5 })] })])],
    ['a currency without its net', list([summary({ currencies: [{ ...openCurrency(), net: undefined }] })])],
    ['a zero net with a debit side', list([summary({
      currencies: [openCurrency({ net: { side: 'Debit', amount: money('0') } })],
    })])],
    ['a non-zero net with a zero side', list([summary({
      currencies: [openCurrency({ net: { side: 'Zero', amount: money('1') } })],
    })])],
    ['a net in another currency', list([summary({
      currencies: [openCurrency({ net: { side: 'Debit', amount: money('800.05', LEDGER_USD) } })],
    })])],
    ['a net with an unknown side', list([summary({
      currencies: [openCurrency({ net: { side: 'Borc', amount: money('800.05') } })],
    })])],
    ['an account without a TL total', list([{ partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT,
      currencies: [openCurrency()] }])],
    ['a withheld TL total in the list', list([summary({ tryEquivalent: withheldTotal })])],
    ['a calculated TL total without a rate day', list([summary({ tryEquivalent: tryTotal({ rateDay: null }) })])],
    ['an unavailable TL total with an amount', list([summary({
      tryEquivalent: { ...unavailable, side: 'Debit', amount: money('1') },
    })])],
    ['a TL total with a bad rate day', list([summary({ tryEquivalent: tryTotal({ rateDay: '09.12.2026' }) })])],
    ['a TL total with an unknown state', list([summary({ tryEquivalent: tryTotal({ state: 'Estimated' }) })])],
    ['a TL total whose side disagrees with its amount', list([summary({
      tryEquivalent: tryTotal({ side: 'Zero' }),
    })])],
  ])('refuses %s', (_name, value) => {
    expect(decodePartyAccountList(value, COMPANY_A).ok).toBe(false)
  })

  it('reads the stated refusal marker and nothing else as a refusal', () => {
    expect(decodePartyAccountListAnswer({ partyAccountsRefusal: 'TooManyOpenItems' }, COMPANY_A))
      .toEqual({ ok: true, value: { kind: 'refused', refusal: 'TooManyOpenItems' } })
    expect(decodePartyAccountListAnswer({ partyAccountsRefusal: 'Other' }, COMPANY_A).ok).toBe(false)
    expect(decodePartyAccountListAnswer(list(), COMPANY_A)).toEqual({ ok: true, value: { kind: 'list', list: list() } })
  })
})

describe('party account view decoder (M-03)', () => {
  it('accepts a visible view, an empty one and a withheld one', () => {
    expect(decodePartyAccount(view(), COMPANY_A, LEDGER_PARTY, LEDGER_ACCOUNT)).toEqual({ ok: true, value: view() })
    expect(decodePartyAccount(view({ openItems: [], currencies: [] }), COMPANY_A, LEDGER_PARTY, LEDGER_ACCOUNT).ok)
      .toBe(true)
    expect(decodePartyAccount(view({ openItems: [item({ dueOn: null, direction: 'Payable' })] }), COMPANY_A,
      LEDGER_PARTY, LEDGER_ACCOUNT).ok).toBe(true)
    const withheld = view({ currencies: [balanceCurrency(true)], openItemsDisclosure: 'Redacted', openItems: [],
      tryEquivalent: withheldTotal })
    expect(decodePartyAccount(withheld, COMPANY_A, LEDGER_PARTY, LEDGER_ACCOUNT).ok).toBe(true)
    expect(decodePartyAccount(view({ tryEquivalent: unavailable }), COMPANY_A, LEDGER_PARTY, LEDGER_ACCOUNT).ok)
      .toBe(true)
  })

  // FNS-D241: recorded cash receipts waiting for the second person, apart from the balance.
  const pendingReceipt = (patch: Record<string, unknown> = {}) => ({
    sourceId: LEDGER_PARTY.replace(/.$/, 'f'), documentNumber: 'SNT-000004', occurredOn: '2026-12-22', amount: money('250.00'), ...patch,
  })
  it('accepts the pending cash receipts and refuses a malformed, duplicated or withheld-but-listed one', () => {
    const decoded = decodePartyAccount(view({ pendingApprovalReceipts: [pendingReceipt(), pendingReceipt({ sourceId: OTHER_ACCOUNT,
      documentNumber: null })] }), COMPANY_A, LEDGER_PARTY, LEDGER_ACCOUNT)
    expect(decoded.ok && decoded.value.pendingApprovalReceipts.map((receipt) => receipt.documentNumber)).toEqual(['SNT-000004', null])
    for (const bad of [
      view({ pendingApprovalReceipts: [pendingReceipt(), pendingReceipt()] }),
      view({ pendingApprovalReceipts: [{ ...pendingReceipt(), status: 'Pending' }] }),
      view({ pendingApprovalReceipts: [pendingReceipt({ occurredOn: '22.12.2026' })] }),
      view({ pendingApprovalReceipts: [pendingReceipt({ documentNumber: ' ' })] }),
      view({ pendingApprovalReceipts: null }),
      view({ pendingApprovalReceiptsTruncated: 'yes' }),
      view({ currencies: [balanceCurrency(true)], openItemsDisclosure: 'Redacted', openItems: [], tryEquivalent: withheldTotal,
        pendingApprovalReceiptsTruncated: true }),
      { ...view(), pendingApprovalReceipts: undefined },
      view({ currencies: [balanceCurrency(true)], openItemsDisclosure: 'Redacted', openItems: [], tryEquivalent: withheldTotal,
        pendingApprovalReceipts: [pendingReceipt()] }),
    ]) expect(decodePartyAccount(bad, COMPANY_A, LEDGER_PARTY, LEDGER_ACCOUNT).ok).toBe(false)
  })

  it.each([
    ['another company', view({ companyId: COMPANY_B })],
    ['another account than asked', view({ companyAccountId: OTHER_ACCOUNT })],
    ['an extra field', { ...view(), balance: '600.00' }],
    ['withheld items that are still listed', view({ currencies: [], openItemsDisclosure: 'Redacted' })],
    ['a summary disclosed differently from the items', view({ openItemsDisclosure: 'Redacted', openItems: [] })],
    ['an unknown disclosure', view({ currencies: [], openItemsDisclosure: 'Partial', openItems: [] })],
    ['an unknown direction', view({ openItems: [item({ direction: 'Both' })] })],
    ['a bad due date', view({ openItems: [item({ dueOn: '10.10.2026' })] })],
    ['an item money in another currency', view({ openItems: [item({ outstandingAmount: money('600.00', LEDGER_USD) })] })],
    ['a duplicated item', view({ openItems: [item(), item()] })],
    ['an item with an extra field', view({ openItems: [{ ...item(), status: 'Open' }] })],
    ['a view without a TL total', { ...view(), tryEquivalent: undefined }],
    ['a withheld TL total beside visible amounts', view({ tryEquivalent: withheldTotal })],
    ['a TL total beside withheld amounts', view({
      currencies: [balanceCurrency(true)], openItemsDisclosure: 'Redacted', openItems: [],
    })],
  ])('refuses %s', (_name, value) => {
    expect(decodePartyAccount(value, COMPANY_A, LEDGER_PARTY, LEDGER_ACCOUNT).ok).toBe(false)
  })

  it('reads both stated refusals as markers', () => {
    for (const refusal of ['TooManyOpenItems', 'TooManyFacts'] as const) {
      expect(decodePartyAccountAnswer({ partyAccountRefusal: refusal }, COMPANY_A, LEDGER_PARTY, LEDGER_ACCOUNT))
        .toEqual({ ok: true, value: { kind: 'refused', refusal } })
    }
    expect(decodePartyAccountAnswer({ partyAccountRefusal: 'Invalid' }, COMPANY_A, LEDGER_PARTY, LEDGER_ACCOUNT).ok)
      .toBe(false)
  })
})
