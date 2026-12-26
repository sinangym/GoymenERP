/** Synthetic decoder sources. These do not claim endpoint, SQL, grant or browser acceptance. */
import { describe, expect, it } from 'vitest'
import { OPENING_COST_FILE_SOURCE, decodeOpeningCostFilePreview } from './openingCostFile'

const line = (lineNumber: number, over: Record<string, unknown> = {}) => ({ lineNumber, mikroStockCode: `MK-${lineNumber}`, stockClass: null,
  locationCode: 'DEPO-1', quantityKg: '10.000', unitCostPerKg: '5', basis: 'SENTETIK', ...over })
const preview = (over: Record<string, unknown> = {}) => ({ fileId: '11111111-1111-5111-8111-111111111111', sha256: 'a'.repeat(64),
  lineCount: 2, acceptable: true, lines: [line(2), line(3)], issues: [], sourceVersion: OPENING_COST_FILE_SOURCE, ...over })

describe('Z-05 opening cost file preview decoder', () => {
  it('accepts an all-clean file and a file whose faulty lines are only listed as issues', () => {
    expect(decodeOpeningCostFilePreview(preview())?.lines).toHaveLength(2)
    expect(decodeOpeningCostFilePreview(preview({ acceptable: false, lines: [line(2)],
      issues: [{ lineNumber: 3, field: 'unitCostPerKg', code: 'inventory_opening_cost_file_unit_cost_invalid' }] }))?.issues).toHaveLength(1)
  })

  it('fails closed on an acceptable flag that disagrees, a refused line also accepted, disorder, a zero-free kg or an extra key', () => {
    expect(decodeOpeningCostFilePreview(preview({ acceptable: false }))).toBeNull()
    expect(decodeOpeningCostFilePreview(preview({ acceptable: false,
      issues: [{ lineNumber: 2, field: 'basis', code: 'inventory_opening_cost_file_value_required' }] }))).toBeNull()
    expect(decodeOpeningCostFilePreview(preview({ lines: [line(3), line(2)] }))).toBeNull()
    expect(decodeOpeningCostFilePreview(preview({ lines: [line(2, { quantityKg: '10' })] }))).toBeNull()
    expect(decodeOpeningCostFilePreview(preview({ extra: 1 }))).toBeNull()
    expect(decodeOpeningCostFilePreview(preview({ sourceVersion: 'other' }))).toBeNull()
    expect(decodeOpeningCostFilePreview(preview({ lines: [line(2, { lineNumber: 1 })] }))).toBeNull()
  })
})
