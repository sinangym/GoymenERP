import { describe, expect, it } from 'vitest'
import {
  decodeControlAccount,
  decodeControlAccountList,
  decodeReconciliationReport,
  formatSignedDecimalTr,
} from './reconciliationContract'
import {
  approvedControlAccount,
  controlAccount,
  lateAcceptance,
  partyLine,
  reconciliationReport,
  RECON_BANK,
  RECON_COMPANY,
  RECON_LIRA,
  RECON_MAKER,
  stockDetail,
  stockLine,
} from './reconciliationTesting'

const decode = (body: unknown, asOf = '2026-11-30', company = RECON_COMPANY) => decodeReconciliationReport(body, asOf, company)
const without = (value: Record<string, unknown>, key: string) => Object.fromEntries(Object.entries(value).filter(([name]) => name !== key))

describe('reconciliation report decoder (OpenAPI AccountingSubledgerReconciliationReportV1, SENTETIK)', () => {
  it('keeps the server figures as text, untouched', () => {
    const report = decode(reconciliationReport())
    expect(report?.lines[0]).toMatchObject({ trialBalance: '1440', subledger: '1410', difference: '30', status: 'Difference' })
    expect(report?.lines[1].stockDetail?.compared.parts.map((part) => part.amount)).toEqual(['1000.004', '150', '50'])
    expect(report?.summary).toEqual({ equalCount: 1, differenceCount: 1, unavailableCount: 0 })
  })

  it('fails closed on a missing, extra or mistyped key at every level', () => {
    const body = reconciliationReport()
    expect(decode(without(body, 'receipt'))).toBeNull()
    expect(decode({ ...body, extra: 1 })).toBeNull()
    expect(decode(reconciliationReport([without(partyLine(), 'unavailableReason')]))).toBeNull()
    expect(decode(reconciliationReport([{ ...partyLine(), extra: null }]))).toBeNull()
    expect(decode(reconciliationReport([partyLine({ trialBalance: 1440 })]))).toBeNull()
    expect(decode(reconciliationReport([partyLine({ difference: '30,0' })]))).toBeNull()
    expect(decode(reconciliationReport([stockLine({ stockDetail: { ...stockDetail(), extra: 1 } })]))).toBeNull()
    expect(decode(reconciliationReport([stockLine({ stockDetail: stockDetail({ scale: 'two' }) })]))).toBeNull()
    expect(decode({ ...body, summary: { ...body.summary, equalCount: -1 } })).toBeNull()
    expect(decode({ ...body, receipt: { ...body.receipt, sourceVersion: 'sha256:abc' } })).toBeNull()
  })

  it('refuses another company, another date or a summary that disagrees with the lines', () => {
    const body = reconciliationReport()
    expect(decode(body, '2026-11-29')).toBeNull()
    expect(decode(body, '2026-11-30', RECON_MAKER)).toBeNull()
    expect(decode({ ...body, summary: { equalCount: 2, differenceCount: 0, unavailableCount: 0 } })).toBeNull()
  })

  it('refuses a status that contradicts its own figures, without recomputing them', () => {
    expect(decode(reconciliationReport([partyLine({ status: 'Equal' })]))).toBeNull()
    expect(decode(reconciliationReport([partyLine({ difference: '0' })]))).toBeNull()
    expect(decode(reconciliationReport([partyLine({ status: 'Unavailable', unavailableReason: 'subledger_read_denied' })]))).toBeNull()
    const unavailable = partyLine({ status: 'Unavailable', subledger: null, difference: null, unavailableReason: 'subledger_read_denied' })
    expect(decode(reconciliationReport([unavailable]))?.lines[0].unavailableReason).toBe('subledger_read_denied')
    expect(decode(reconciliationReport([{ ...unavailable, unavailableReason: null }]))).toBeNull()
  })

  it('binds the basis, scope and read moment to the line kind', () => {
    expect(decode(reconciliationReport([partyLine({ valuationBasis: 'Current' })]))).toBeNull()
    expect(decode(reconciliationReport([stockLine({ valuationBasis: 'AsOf' })]))).toBeNull()
    expect(decode(reconciliationReport([partyLine({ subledgerReadAtUtc: '2026-12-20T09:30:00+00:00' })]))).toBeNull()
    expect(decode(reconciliationReport([stockLine({ subledgerReadAtUtc: null })]))).toBeNull()
    expect(decode(reconciliationReport([partyLine({ subledgerKind: 'Bank' })]))).toBeNull()
    expect(decode(reconciliationReport([partyLine({ subledgerKind: 'Bank', scopeId: RECON_BANK })]))?.lines[0].scopeId).toBe(RECON_BANK)
    expect(decode(reconciliationReport([partyLine({ stockDetail: stockDetail() })]))).toBeNull()
  })

  it('reads an unreadable stock value with its known parts and the gap location, never a guessed total', () => {
    const gap = stockDetail({
      compared: { ...stockDetail().compared, status: 'Unavailable', exactTotal: null, unavailableCode: 'transfer_cost_missing',
        parts: [stockDetail().compared.parts[0], { part: 'InTransit', status: 'Unavailable', amount: null,
          unavailableCode: 'transfer_cost_missing', unavailableLocationId: RECON_BANK, unavailableProductId: null }] },
      roundedTotal: null, scale: null,
    })
    const line = stockLine({ status: 'Unavailable', subledger: null, difference: null,
      unavailableReason: 'subledger_read_unavailable', stockDetail: gap })
    expect(decode(reconciliationReport([line]))?.lines[0].stockDetail?.compared.parts[1].unavailableLocationId).toBe(RECON_BANK)
    expect(decode(reconciliationReport([stockLine({ stockDetail: stockDetail({ roundedTotal: '1200', scale: null }) })]))).toBeNull()
    expect(decode(reconciliationReport([stockLine({ stockDetail: stockDetail({ parallelValuations: [stockDetail().compared] }) })]))).toBeNull()
  })

  it('reads the party late-acceptance note (M1c) as null or a whole note, and fails closed otherwise', () => {
    expect(decode(reconciliationReport([partyLine()]))?.lines[0].lateAcceptance).toBeNull()
    expect(decode(reconciliationReport([partyLine({ lateAcceptance: lateAcceptance() })]))?.lines[0].lateAcceptance)
      .toEqual({ code: 'party_late_acceptance', itemCount: 2, amount: '30' })
    expect(decode(reconciliationReport([partyLine({ lateAcceptance: lateAcceptance({ itemCount: '3' }) })]))?.lines[0]
      .lateAcceptance?.itemCount).toBe(3)
    expect(decode(reconciliationReport([without(partyLine(), 'lateAcceptance')]))).toBeNull()
    for (const bad of [
      without(lateAcceptance(), 'amount'), { ...lateAcceptance(), extra: 1 }, lateAcceptance({ code: 'other' }),
      lateAcceptance({ itemCount: 0 }), lateAcceptance({ itemCount: 1.5 }), lateAcceptance({ amount: 30 }),
      lateAcceptance({ amount: '30,0' }), 'SENTETIK',
    ]) expect(decode(reconciliationReport([partyLine({ lateAcceptance: bad })]))).toBeNull()
    // Only a compared party line explains a difference.
    expect(decode(reconciliationReport([stockLine({ lateAcceptance: lateAcceptance() })]))).toBeNull()
    expect(decode(reconciliationReport([partyLine({ status: 'Unavailable', subledger: null, difference: null,
      unavailableReason: 'subledger_read_denied', lateAcceptance: lateAcceptance() })]))).toBeNull()
  })

  it('formats display text without changing a digit or the sign', () => {
    expect(formatSignedDecimalTr('-1234567.005')).toBe('-1.234.567,005')
    expect(formatSignedDecimalTr('0')).toBe('0')
    expect(formatSignedDecimalTr('1440')).toBe('1.440')
  })
})

describe('control account decoder (OpenAPI AccountingSubledgerControlAccountViewV1, SENTETIK)', () => {
  it('decodes a prepared and an approved row', () => {
    expect(decodeControlAccount(controlAccount())?.pendingIsActive).toBe(true)
    expect(decodeControlAccount(approvedControlAccount())?.isActive).toBe(true)
    expect(decodeControlAccountList({ items: [controlAccount(), approvedControlAccount({ id: 'e0422000-0000-4000-8000-0000000000c2' })] }))
      .toHaveLength(2)
  })

  it('fails closed on shape, pending and approval contradictions', () => {
    expect(decodeControlAccount(without(controlAccount(), 'approvedRequestedByUserId'))).toBeNull()
    expect(decodeControlAccount({ ...controlAccount(), extra: 1 })).toBeNull()
    expect(decodeControlAccount(controlAccount({ version: 1 }))).toBeNull()
    expect(decodeControlAccount(controlAccount({ version: '0' }))).toBeNull()
    expect(decodeControlAccount(controlAccount({ requestedByUserId: null }))).toBeNull()
    expect(decodeControlAccount(controlAccount({ pendingIsActive: false }))).toBeNull()
    expect(decodeControlAccount(controlAccount({ isActive: true, pendingIsActive: null, requestedByUserId: null, requestedAtUtc: null }))).toBeNull()
    expect(decodeControlAccount(approvedControlAccount({ approvedByUserId: RECON_MAKER }))).toBeNull()
    expect(decodeControlAccount(controlAccount({ subledgerKind: 'Cash' }))).toBeNull()
    expect(decodeControlAccount(controlAccount({ currencyId: RECON_LIRA }))?.currencyId).toBe(RECON_LIRA)
    expect(decodeControlAccountList({ items: [controlAccount(), controlAccount()] })).toBeNull()
    expect(decodeControlAccountList({ items: [], next: null })).toBeNull()
  })
})
