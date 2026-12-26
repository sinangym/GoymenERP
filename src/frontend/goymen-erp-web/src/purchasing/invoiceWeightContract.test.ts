import { describe, expect, it } from 'vitest'
import { decodeInvoiceWeightCommand, decodeInvoiceWeights, decodePendingInvoiceWeights, weightText } from './invoiceWeightContract'
import { INVOICE_WEIGHT_PROBLEM, INVOICE_WEIGHT_TEXT, invoiceWeightStepText } from './invoiceWeightText'
import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import { invoiceWeightsFixture, pendingWeightFixture, returnWeightFixture, weightShareFixture, weightStepFixture } from './invoiceWeightFixtures.testSupport'

const decode = (share: object) => decodeInvoiceWeights({ invoiceId: id(1), invoiceVersion: '3', shares: [share] }, id(1))
describe('ALS-D162 invoice weight decoder (SENTETIK)', () => {
  it('reads shares with and without an order', () => {
    expect(decodeInvoiceWeights(invoiceWeightsFixture(), id(1))).toEqual(invoiceWeightsFixture())
    const unordered = weightShareFixture({ goodsAcceptanceLineId: id(9) })
    expect(decode(unordered)?.shares).toEqual([unordered])
    // Two lines of one receipt without an order are two shares; the same line twice is not.
    const shares = [unordered, weightShareFixture({ goodsAcceptanceLineId: id(8) })]
    expect(decodeInvoiceWeights({ ...invoiceWeightsFixture(), shares }, id(1))?.shares).toHaveLength(2)
    expect(decodeInvoiceWeights({ ...invoiceWeightsFixture(), shares: [unordered, unordered] }, id(1))).toBeNull()
  })
  it.each(Object.keys(weightShareFixture()))('refuses a share without %s', (key) => {
    const { [key as 'state']: _, ...rest } = weightShareFixture()
    expect(decode(rest)).toBeNull()
  })
  it.each([{ extra: 1 }, { state: 'Unknown' }, { basis: 'Average' }, { receiptKg: 12000 }, { shareKg: '01' }, { equalShareKg: '1,5' }, { goodsAcceptanceLineId: '' },
    { version: '1' }, { canDecide: true }, { suggestDifferent: null }, { blockedCode: '' }, { state: 'Decided', blockedCode: 'SENTETIK' }, { steps: [{ ...weightStepFixture(), kind: 'Delete' }], version: '1' },
    { steps: [{ ...weightStepFixture(), sameWeight: null }], version: '1' }, { steps: [{ ...weightStepFixture(), stepNo: 2 }], version: '1' }])('refuses %o', (change) => {
    expect(decode({ ...weightShareFixture(), ...change })).toBeNull()
  })
  it('reads the returns whose weight nobody recorded and refuses an inexact or repeated one', () => {
    const item = returnWeightFixture(), decided = returnWeightFixture({ adjustmentId: id(71), version: '1', state: 'Decided', returnedKg: '120',
      steps: [weightStepFixture({ kind: 'Answer', sameWeight: false })] })
    expect(decode(weightShareFixture({ returns: [item, decided] }))?.shares[0]?.returns).toEqual([item, decided])
    expect(decode(weightShareFixture({ returns: [item, item] }))).toBeNull()
    for (const change of [{ extra: 1 }, { adjustmentId: '' }, { version: '1' }, { state: 'NotAsked' }, { state: 'Decided' }, { quantity: 1 }, { returnedKg: undefined },
      { canDecide: true }, { blockedCode: 'SENTETIK' }]) expect(decode({ ...weightShareFixture(), returns: [{ ...item, ...change }] })).toBeNull()
  })
  it('reads why an answer has to be given again', () => {
    expect(decode({ ...weightShareFixture(), blockedCode: 'SENTETIK' })).not.toBeNull()
  })
  it('reads the waiting weights and refuses a repeated or inexact one', () => {
    const items = [pendingWeightFixture(), pendingWeightFixture({ goodsAcceptanceLineId: id(9), ownEntry: true, blockedCode: 'SENTETIK' })]
    expect(decodePendingInvoiceWeights({ truncated: true, items })).toEqual({ truncated: true, items })
    expect(decodePendingInvoiceWeights({ truncated: false, items: [items[0], items[0]] })).toBeNull()
    for (const change of [{ extra: 1 }, { lineNo: 0 }, { officialNumber: '' }, { ownEntry: null }, { enteredAtUtc: 'dün' }, { blockedCode: undefined }, { adjustmentId: '' }, { adjustmentId: undefined }])
      expect(decodePendingInvoiceWeights({ truncated: false, items: [{ ...items[0], ...change }] })).toBeNull()
  })
  it('refuses another invoice and a replay flag that differs from the header', () => {
    expect(decodeInvoiceWeights(invoiceWeightsFixture(), id(2))).toBeNull()
    const body = { weights: invoiceWeightsFixture(), isReplay: true, originalCorrelationId: 'SENTETIK' }
    expect(decodeInvoiceWeightCommand(body, id(1), true)).toEqual(body)
    expect(decodeInvoiceWeightCommand(body, id(1), false)).toBeNull()
  })
  it.each([['', null], [' 3410,125 ', '3410.125'], ['3400', '3400'], ['3400.500', '3400.5'], ['12,500', '12.5'], ['12.500', undefined], ['0', undefined], ['1.2345', undefined], ['-1', undefined], ['1.000,5', '1000.5'], ['üç', undefined]])(
    'reads the typed weight %j as %j', (typed, text) => { expect(weightText(typed)).toBe(text) })
  it('names every weight and the way out in words', () => {
    expect(invoiceWeightStepText({ ...weightStepFixture(), documentKg: '3400.5', scaleKg: '3390', source: 'Document' })).toBe('Farklı ağırlıkta, belge 3400,5 kg, kantar 3390 kg, geçerli: belge')
    expect(INVOICE_WEIGHT_PROBLEM.purchasing_invoice_weight_used_by_return_invoice).toContain('Önce o iade faturasını iptal edin')
    // No way out is promised while a final return invoice cannot be cancelled.
    expect(INVOICE_WEIGHT_PROBLEM.purchasing_invoice_weight_used_by_final_return_invoice).toContain('iptal akışı gelene kadar kilo düzeltmesi bekler')
    expect(INVOICE_WEIGHT_PROBLEM.purchasing_invoice_weight_used_by_final_return_invoice).not.toContain('iptal edin')
    expect(INVOICE_WEIGHT_TEXT.share(2, '1', '4')).toBe('Fatura satırı 2: kabul edilen miktar 4, bu faturadaki miktar 1')
  })
})
