/**
 * "1.000" is one thousand to a person in Türkiye and one to a decimal reader. The order forms already refuse it as
 * ambiguous; every other typed kilogram, price, cost and measure must refuse it too instead of recording a thousandth.
 */

import { describe, expect, it } from 'vitest'
import { receiptQuantityInput } from './goodsReceiptContract'
import { buildGoodsReceiptBatchLabels, type GoodsReceiptBatchLabelDraft } from './goodsReceiptBatchContract'
import { unitCostInput } from './unitCostInput'
import { parseMeasure } from '../product/dimensionApi'
import { parseMoneyInput, parseQuantityInput } from '../product/priceLists/contract'
import { parseCapacityInput, parseSafetyBufferInput } from '../settings/workCenterCapacityContract'

const labelRow = (measuredQuantityKg: string): GoodsReceiptBatchLabelDraft =>
  ({ measuredQuantityKg, supplierLabelNumber: '', labelCode: '', pieceCount: '', heatNumber: '', coilNumber: '' })
const batchKg = (text: string): string | null => {
  const built = buildGoodsReceiptBatchLabels([labelRow(text)], false, () => 'identity')
  return built.ok ? built.labels[0].measuredQuantityKg : null
}
const measure = (text: string): string | null => {
  const parsed = parseMeasure('widthMm', text)
  return parsed.ok ? String(parsed.value) : null
}

const READERS: readonly (readonly [string, (text: string) => string | null])[] = [
  ['goods receipt quantity', receiptQuantityInput],
  ['bulk receipt label kg', batchKg],
  ['supplier return unit cost', unitCostInput],
  ['product measure', measure],
  ['price list price', parseMoneyInput],
  ['price list quantity', parseQuantityInput],
  ['work centre capacity', parseCapacityInput],
]

describe.each(READERS)('%s', (_name, read) => {
  it.each(['1.000', '12.500', '125.000', ' 42.000 '])('refuses %j instead of reading a thousandth of it', (text) => {
    expect(read(text)).toBeNull()
  })

  it('keeps the unambiguous forms: no separator, a decimal comma, or a point that cannot group thousands', () => {
    expect(read('12500')).toBe('12500')
    expect(read('12,5')).toBe('12.5')
    expect(read('12.5')).toBe('12.5')
    expect(Number(read('12,125'))).toBe(12.125)
    expect(Number(read('0.125'))).toBe(0.125)
  })
})

it('a safety buffer that groups thousands is refused as well', () => {
  expect(parseSafetyBufferInput('1.000')).toBeNull()
})
