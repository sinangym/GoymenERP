import { describe, expect, it } from 'vitest'
import { parseMeasure } from './dimensionApi'
import { measureFieldText } from './technicalForm'
import { decimalInputText, decimalFieldInput } from '../ui/decimalInput'
import { parseCapacityInput } from '../settings/workCenterCapacityContract'

/** proje kuralı: a wrong measure is a wrong kg/m. Dimensions, technical millimetres and capacity use the shared reader. */
describe('product dimensions (parseMeasure)', () => {
  it.each([['0.125', 0.125], ['0,125', 0.125], ['1.5', 1.5], ['2,00', 2], ['1.234,5', 1234.5], ['1250', 1250]])('reads %s as %s', (typed, value) => {
    expect(parseMeasure('thicknessMm', typed)).toEqual({ ok: true, value })
  })

  it.each(['1.250', '12.000', '1.234.567', '0.500,5'])('refuses %s instead of reading it a thousand times smaller', (typed) => {
    expect(parseMeasure('widthMm', typed)).toEqual({ ok: false })
  })

  it.each([1.125, 0.125, 1250, 12.5])('a stored %s fills its field the Turkish way and saves unchanged as the same value', (stored) => {
    const field = decimalInputText(String(stored))
    expect(parseMeasure('thicknessMm', field)).toEqual({ ok: true, value: stored })
  })
})

describe('technical millimetre attributes', () => {
  it.each([1.125, 0.125, 1250])('a stored %s is shown the Turkish way and reads back as the same value', (stored) => {
    const field = measureFieldText(stored)
    expect(field).not.toContain('.')
    expect(Number(decimalFieldInput(field, { maxIntegerDigits: 15, maxFractionDigits: 3, allowZero: false }))).toBe(stored)
  })

  it('keeps a typed text as typed', () => {
    expect(measureFieldText('1,25')).toBe('1,25')
    expect(measureFieldText(undefined)).toBe('')
  })
})

describe('work center capacity', () => {
  it('reads Turkish writing and refuses the ambiguous thousands dot', () => {
    expect(parseCapacityInput('1250,5')).toBe('1250.5')
    expect(parseCapacityInput('1.250,5')).toBe('1250.5')
    expect(parseCapacityInput('12000')).toBe('12000')
    expect(parseCapacityInput('12.000')).toBeNull()
    expect(parseCapacityInput('1.250')).toBeNull()
  })
})
