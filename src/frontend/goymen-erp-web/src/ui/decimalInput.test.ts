import { describe, expect, it } from 'vitest'
import { decimalFieldInput, isAmbiguousDecimalInput, parseDecimalInput, parseQuantityInput } from './decimalInput'
import { parseDecimalInput as salesDecimal, parseQuantityInput as salesQuantity } from '../sales/wirePrimitives'

/** proje kuralı: "12.000" silently became 12. Turkish writing is read as written; the one ambiguous shape is refused. */
describe('the shared number-input reader', () => {
  it.each([
    ['12000', '12000'], ['12000,5', '12000.5'], ['12000,50', '12000.5'], ['12.000,50', '12000.5'], ['1.234.567,8', '1234567.8'],
    ['1234.5', '1234.5'], ['0,25', '0.25'], [' 0042 ', '42'], ['0', '0'], ['1234.567', '1234.567'],
    // proje kuralı: a whole part of zero cannot be thousands, so a thickness below one is read as written.
    ['0.125', '0.125'], ['0,125', '0.125'], ['0.500', '0.5'], ['00.125', '0.125'], ['1.5', '1.5'], ['2,00', '2'],
  ])('reads %s as %s', (typed, wire) => {
    expect(parseDecimalInput(typed)).toEqual({ ok: true, value: wire })
  })

  it.each(['12.000', '1.250', '999.999', '1.234.567', '12.000.000', '012.000'])('refuses %s as ambiguous: it is never read as a smaller number', (typed) => {
    expect(parseDecimalInput(typed)).toEqual({ ok: false, error: 'ambiguous-separator' })
    expect(isAmbiguousDecimalInput(typed)).toBe(true)
    expect(decimalFieldInput(typed, { maxIntegerDigits: 15, maxFractionDigits: 3, allowZero: false })).toBeNull()
  })

  it.each(['', '  ', '-1', '1e3', '12,000.5', '12.00,5', '1.2345,6', '12,', ',5', '1 000', '12.000,', '0.500,5', '012.000,5'])('refuses %j as invalid', (typed) => {
    const parsed = parseDecimalInput(typed)
    expect(parsed.ok).toBe(false)
    expect(isAmbiguousDecimalInput(typed)).toBe(false)
  })

  it('keeps every digit as text, never through a JS number', () => {
    expect(parseDecimalInput('12345678901234567890,123')).toEqual({ ok: true, value: '12345678901234567890.123' })
  })

  it('applies each field\'s own bounds and the zero rule', () => {
    const bounds = { maxIntegerDigits: 4, maxFractionDigits: 2, allowZero: false }
    expect(decimalFieldInput('1.234,56', bounds)).toBe('1234.56')
    expect(decimalFieldInput('12345', bounds)).toBeNull()
    expect(decimalFieldInput('1,234', bounds)).toBeNull()
    // The field's scale counts the digits as typed: a third digit on a scale-2 field is refused, even a zero.
    expect(decimalFieldInput('1,230', bounds)).toBeNull()
    expect(decimalFieldInput('1,20', bounds)).toBe('1.2')
    expect(decimalFieldInput('0', bounds)).toBeNull()
    expect(decimalFieldInput('0', { ...bounds, allowZero: true })).toBe('0')
    expect(parseQuantityInput('0,0')).toEqual({ ok: false, error: 'not-positive' })
  })

  it('is the very reader the Sales screens use, not a copy', () => {
    expect(salesDecimal).toBe(parseDecimalInput)
    expect(salesQuantity).toBe(parseQuantityInput)
  })
})
