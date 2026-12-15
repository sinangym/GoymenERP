/**
 * hubvogal H-9: the draft READ carries the server's per-unit quantity totals. The decoder takes them exactly — one entry per
 * order unit the lines use, each once, the quantity as the server's exact text — and fails the whole detail on anything else.
 * Absent stays absent (a command answer). SENTETIK.
 */

import { describe, expect, it } from 'vitest'
import detailResponseRaw from './examples/detail-response.json?raw'
import { decodeDraftDetail } from './contract'

const DRAFT = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa'
const KG = '44444444-4444-4444-4444-444444444444'
const total = { unitId: KG, unitCode: 'kg', dimensionCode: 'weight', isKilogram: true, quantity: '1000' }

function body(extra: Record<string, unknown>): Record<string, unknown> {
  return { ...(JSON.parse(detailResponseRaw) as Record<string, unknown>), ...extra }
}

describe('H-9 per-unit quantity totals', () => {
  it('takes the server totals exactly and leaves them absent when the server sends none', () => {
    expect(decodeDraftDetail(body({ quantityTotals: [total] }), DRAFT)?.quantityTotals).toEqual([total])
    expect(decodeDraftDetail(body({}), DRAFT)?.quantityTotals).toBeUndefined()
  })

  it.each([
    ['null', null],
    ['missing the used unit', []],
    ['a unit no line uses', [total, { ...total, unitId: '99999999-9999-4999-8999-999999999999' }]],
    ['the same unit twice', [total, total]],
    ['a negative quantity', [{ ...total, quantity: '-1' }]],
    ['a localized quantity', [{ ...total, quantity: '1.000,5' }]],
    ['an extra key', [{ ...total, converted: '1' }]],
    ['a non-boolean kilogram flag', [{ ...total, isKilogram: 'true' }]],
  ])('fails the whole detail on %s', (_, quantityTotals) => {
    expect(decodeDraftDetail(body({ quantityTotals }), DRAFT)).toBeNull()
  })
})
