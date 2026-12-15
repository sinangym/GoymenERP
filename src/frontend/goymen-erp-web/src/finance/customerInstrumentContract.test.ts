/**
 * DEC-FIN-016 wire decoders — fail closed on every shape the server does not send. SENTETIK fixtures.
 */

import { describe, expect, it } from 'vitest'
import {
  decodeCustomerInstrument,
  decodeCustomerInstrumentCommandResult,
  decodeCustomerInstrumentDetail,
  decodeCustomerInstrumentPage,
} from './customerInstrumentContract'
import {
  INSTRUMENT_BANK,
  INSTRUMENT_COMPANY,
  INSTRUMENT_CURRENCY,
  INSTRUMENT_SOURCE,
  SUPPLIER_ACCOUNT,
  SUPPLIER_PARTY,
  instrumentBody,
  instrumentPageBody,
  instrumentTotalBody,
} from './customerInstrumentFixtures'
import { STATUS_LABEL } from './customerInstrumentText'

describe('customer instrument decoders', () => {
  it('decodes the server shape and binds it to the verified company', () => {
    const decoded = decodeCustomerInstrument(instrumentBody(), INSTRUMENT_COMPANY)
    expect(decoded.ok && decoded.value.amount).toEqual({
      disclosure: 'Visible', money: { amount: '1000.00', currencyId: INSTRUMENT_CURRENCY },
    })
    expect(decodeCustomerInstrument(instrumentBody(), 'bbbbbbbb-0000-4000-8000-000000000002').ok).toBe(false)
  })

  it('refuses a redacted amount with digits, an unknown member, a cheque without a bank and disagreeing state facts', () => {
    const refused = [
      instrumentBody({ amount: { disclosure: 'Redacted', money: { amount: '1000.00', currencyId: INSTRUMENT_CURRENCY } } }),
      instrumentBody({ amount: { disclosure: 'Visible', money: { amount: '1000.00', currencyId: INSTRUMENT_BANK } } }),
      { ...instrumentBody(), extra: true },
      instrumentBody({ bankName: null }),
      instrumentBody({ status: 'Collected' }),
      instrumentBody({ status: 'AtBankForCollection' }),
      instrumentBody({ collectionSourceId: INSTRUMENT_SOURCE }),
      instrumentBody({ status: 'Endorsed' }),
      instrumentBody({ dueOn: '2026-02-30' }),
    ]
    for (const body of refused) expect(decodeCustomerInstrument(body, INSTRUMENT_COMPANY).ok).toBe(false)
    // P2-f2: an instrument whose receivable the opening closed is collected as a bank inflow, without a collection source.
    expect(decodeCustomerInstrument(instrumentBody({ status: 'Collected', treasuryAccountId: INSTRUMENT_BANK }),
      INSTRUMENT_COMPANY).ok).toBe(true)
    expect(decodeCustomerInstrument(instrumentBody({
      kind: 'PromissoryNote', bankName: null, status: 'Protested',
    }), INSTRUMENT_COMPANY).ok).toBe(true)
    expect(decodeCustomerInstrument(instrumentBody({
      status: 'Collected', treasuryAccountId: INSTRUMENT_BANK, collectionSourceId: INSTRUMENT_SOURCE,
      amount: { disclosure: 'Redacted', money: null },
    }), INSTRUMENT_COMPANY).ok).toBe(true)
  })

  it('decodes a detail with its movements and only known next actions', () => {
    const detail = {
      instrument: instrumentBody(),
      movements: [{
        version: '1', fromStatus: null, toStatus: 'InPortfolio', occurredOn: '2026-09-20', treasuryAccountId: null,
        collectionSourceId: null, note: null, recordedBy: 'SENTETIK-clerk', recordedAtUtc: '2026-09-20T09:00:00+00:00',
      }],
      availableActions: ['DepositForCollection', 'Collect'],
    }
    const decoded = decodeCustomerInstrumentDetail(detail, INSTRUMENT_COMPANY)
    expect(decoded.ok && decoded.value.availableActions).toEqual(['DepositForCollection', 'Collect'])
    expect(decodeCustomerInstrumentDetail({ ...detail, availableActions: ['Endorse', 'SettleEndorsement'] },
      INSTRUMENT_COMPANY).ok).toBe(true)
    expect(decodeCustomerInstrumentDetail({ ...detail, availableActions: ['Collateral'] }, INSTRUMENT_COMPANY).ok).toBe(false)
    expect(decodeCustomerInstrumentPage(instrumentPageBody(INSTRUMENT_COMPANY), INSTRUMENT_COMPANY).ok).toBe(true)
  })

  it('H-4: decodes the server footer exactly and refuses a page without it or with a footer it would not send', () => {
    const decoded = decodeCustomerInstrumentPage(instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()],
      [instrumentTotalBody({ count: 51, amount: { disclosure: 'Visible', money: { amount: '51000.00', currencyId: INSTRUMENT_CURRENCY } } })]),
    INSTRUMENT_COMPANY)
    expect(decoded.ok && decoded.value.totals).toEqual([{
      currencyId: INSTRUMENT_CURRENCY, count: 51,
      amount: { disclosure: 'Visible', money: { amount: '51000.00', currencyId: INSTRUMENT_CURRENCY } },
      remaining: { disclosure: 'Visible', money: { amount: '1000.00', currencyId: INSTRUMENT_CURRENCY } },
    }])
    // An empty filtered page has no footer line; a withheld footer amount carries no digits.
    expect(decodeCustomerInstrumentPage(instrumentPageBody(INSTRUMENT_COMPANY, [], []), INSTRUMENT_COMPANY).ok).toBe(true)
    expect(decodeCustomerInstrumentPage(instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()],
      [instrumentTotalBody({ amount: { disclosure: 'Redacted', money: null }, remaining: { disclosure: 'Redacted', money: null } })]), INSTRUMENT_COMPANY).ok).toBe(true)
    // md.2: the remaining sum may be a real zero, or Unavailable when the server's rule could not answer.
    const zero = decodeCustomerInstrumentPage(instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({
      remaining: { disclosure: 'Visible', money: { amount: '0.00', currencyId: INSTRUMENT_CURRENCY } } })]), INSTRUMENT_COMPANY)
    expect(zero.ok && zero.value.totals[0].remaining).toEqual({
      disclosure: 'Visible', money: { amount: '0.00', currencyId: INSTRUMENT_CURRENCY } })
    expect(decodeCustomerInstrumentPage(instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({
      remaining: { disclosure: 'Unavailable', money: null } })]), INSTRUMENT_COMPANY).ok).toBe(true)

    const other = 'c9000000-0000-4000-8000-000000000009'
    const refused: unknown[] = [
      { companyId: INSTRUMENT_COMPANY, items: [instrumentBody()], nextCursor: null },
      { ...instrumentPageBody(INSTRUMENT_COMPANY), extra: true },
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [{ ...instrumentTotalBody(), extra: 1 }]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [{ currencyId: INSTRUMENT_CURRENCY, count: 1 }]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({ count: 0 })]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({ count: 1.5 })]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({ count: '1' })]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({ currencyId: '00000000-0000-0000-0000-000000000000' })]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody(), instrumentTotalBody()]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({
        amount: { disclosure: 'Visible', money: { amount: '1000.00', currencyId: other } } })]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({
        amount: { disclosure: 'Redacted', money: { amount: '1000.00', currencyId: INSTRUMENT_CURRENCY } } })]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({
        amount: { disclosure: 'Visible', money: { amount: 1000, currencyId: INSTRUMENT_CURRENCY } } })]),
      // md.2: a footer line without its remaining sum, a negative one, another currency's, or one the grant disagrees with.
      (() => { const { remaining: _dropped, ...rest } = instrumentTotalBody(); return instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [rest]) })(),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({
        remaining: { disclosure: 'Visible', money: { amount: '-1.00', currencyId: INSTRUMENT_CURRENCY } } })]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({
        remaining: { disclosure: 'Visible', money: { amount: '1.00', currencyId: other } } })]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({ remaining: { disclosure: 'Redacted', money: null } })]),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [instrumentTotalBody({ amount: { disclosure: 'Redacted', money: null } })]),
      // A listed row whose currency has no footer line.
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], []),
      instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], null as unknown as Record<string, unknown>[]),
    ]
    for (const body of refused) expect(decodeCustomerInstrumentPage(body, INSTRUMENT_COMPANY).ok).toBe(false)

    // #1377 review P2-2: an opening reversal is listed without a footer line of its own (it is in no footer figure).
    const reversal = instrumentBody({ status: 'OpeningReversed' })
    expect(decodeCustomerInstrumentPage(instrumentPageBody(INSTRUMENT_COMPANY, [reversal], []), INSTRUMENT_COMPANY).ok).toBe(true)
    expect(decodeCustomerInstrumentPage(instrumentPageBody(INSTRUMENT_COMPANY, [reversal, instrumentBody()], []),
      INSTRUMENT_COMPANY).ok).toBe(false)
  })

  it('P2-e3 / P2-e3c: a settled dishonoured instrument decodes with its label, may keep its endorsee, and refuses a bank', () => {
    const settled = decodeCustomerInstrument(instrumentBody({ status: 'DishonouredSettled' }), INSTRUMENT_COMPANY)
    expect(settled.ok && settled.value.status).toBe('DishonouredSettled')
    expect(STATUS_LABEL.DishonouredSettled).toBe('Karşılıksız evrak alacağı tahsil edildi (riskten çıktı)')
    // #1365 review B P1-1: an instrument whose receivable the opening closed and that came back from an endorsement keeps
    // its endorsee when its re-opened receivable settles it (CK_CustomerInstruments_State admits it).
    const endorsed = decodeCustomerInstrument(instrumentBody({ status: 'DishonouredSettled', endorseePartyId: SUPPLIER_PARTY,
      endorseeCompanyAccountId: SUPPLIER_ACCOUNT }), INSTRUMENT_COMPANY)
    expect(endorsed.ok && endorsed.value.endorseeCompanyAccountId).toBe(SUPPLIER_ACCOUNT)
    // Still refused: a bank or a collection source, half an endorsee, or the instrument's own account as its endorsee.
    expect(decodeCustomerInstrument(instrumentBody({ status: 'DishonouredSettled', treasuryAccountId: INSTRUMENT_BANK }),
      INSTRUMENT_COMPANY).ok).toBe(false)
    expect(decodeCustomerInstrument(instrumentBody({ status: 'DishonouredSettled', collectionSourceId: SUPPLIER_PARTY }),
      INSTRUMENT_COMPANY).ok).toBe(false)
    expect(decodeCustomerInstrument(instrumentBody({ status: 'DishonouredSettled', endorseePartyId: SUPPLIER_PARTY }),
      INSTRUMENT_COMPANY).ok).toBe(false)
    expect(decodeCustomerInstrument(instrumentBody({ status: 'DishonouredSettled', endorseePartyId: SUPPLIER_PARTY,
      endorseeCompanyAccountId: 'c6000000-0000-4000-8000-000000000006' }), INSTRUMENT_COMPANY).ok).toBe(false)
  })

  it('P2-f1a: an endorsed instrument names its supplier account, and only an endorsed one may', () => {
    const endorsee = { endorseePartyId: SUPPLIER_PARTY, endorseeCompanyAccountId: SUPPLIER_ACCOUNT }
    for (const status of ['Endorsed', 'EndorsementSettled', 'Bounced', 'ReturnedToCustomer']) {
      const decoded = decodeCustomerInstrument(instrumentBody({ status, ...endorsee }), INSTRUMENT_COMPANY)
      expect(decoded.ok && decoded.value.endorseeCompanyAccountId).toBe(SUPPLIER_ACCOUNT)
    }
    const refused = [
      instrumentBody({ status: 'EndorsementSettled' }),
      instrumentBody({ status: 'Endorsed', endorseePartyId: SUPPLIER_PARTY }),
      instrumentBody({ status: 'Endorsed', endorseeCompanyAccountId: SUPPLIER_ACCOUNT }),
      instrumentBody({ status: 'Endorsed', endorseePartyId: SUPPLIER_PARTY,
        endorseeCompanyAccountId: 'c6000000-0000-4000-8000-000000000006' }),
      instrumentBody({ status: 'InPortfolio', ...endorsee }),
      instrumentBody({ status: 'AtBankForCollection', treasuryAccountId: INSTRUMENT_BANK, ...endorsee }),
      instrumentBody({ status: 'Endorsed', endorseePartyId: 'not-a-uuid', endorseeCompanyAccountId: SUPPLIER_ACCOUNT }),
      instrumentBody({ status: 'Endorsed', treasuryAccountId: INSTRUMENT_BANK, ...endorsee }),
      (({ endorseePartyId: _omitted, ...rest }) => rest)(instrumentBody()),
    ]
    for (const body of refused) expect(decodeCustomerInstrument(body, INSTRUMENT_COMPANY).ok).toBe(false)
  })

  it('a command result carries a resource only when it succeeded', () => {
    const common = { isReplay: false, originalCorrelationId: 'SENTETIK-1', issues: [] }
    expect(decodeCustomerInstrumentCommandResult({ outcome: 'Succeeded', resource: instrumentBody(), ...common },
      INSTRUMENT_COMPANY).ok).toBe(true)
    expect(decodeCustomerInstrumentCommandResult({ outcome: 'Succeeded', resource: null, ...common },
      INSTRUMENT_COMPANY).ok).toBe(false)
    expect(decodeCustomerInstrumentCommandResult({
      outcome: 'ValidationFailed', resource: null, ...common, issues: [{ field: 'serialNumber', code: 'instrument_duplicate' }],
    }, INSTRUMENT_COMPANY).ok).toBe(true)
    expect(decodeCustomerInstrumentCommandResult({ outcome: 'Denied', resource: instrumentBody(), ...common },
      INSTRUMENT_COMPANY).ok).toBe(false)
    expect(decodeCustomerInstrumentCommandResult({ outcome: 'Succeeded', resource: instrumentBody(), ...common,
      isReplay: true, originalCorrelationId: '' }, INSTRUMENT_COMPANY).ok).toBe(false)
  })
})
