import { describe, expect, it } from 'vitest'
import { ambiguousDecimalHint, isAmbiguousDecimalText, toSystemDecimalText } from './decimalEntryText'
import { NUMBER_ENTRY_TEXT } from './numberEntryText'

describe('YOL-D268 decimal entry text', () => {
  it('finds the ambiguous shape and nothing else', () => {
    for (const text of ['12.500', '1.000', '999.999', '1.250.000', ' 12.500 ']) expect(isAmbiguousDecimalText(text)).toBe(true)
    for (const text of ['12500', '12.5', '12.50', '12.3450', '1250.500', '12,500', '.500', '1.25.000']) {
      expect(isAmbiguousDecimalText(text)).toBe(false)
    }
  })

  it('writes the system form with one trailing zero, the same value', () => {
    expect(toSystemDecimalText('843.996')).toBe('843.9960')
    expect(toSystemDecimalText('1047.228')).toBe('1047.228')
    expect(toSystemDecimalText('12.5')).toBe('12.5')
    expect(toSystemDecimalText('12500')).toBe('12500')
  })

  it('builds the example from the value', () => {
    expect(ambiguousDecimalHint('843.996')).toBe(`${NUMBER_ENTRY_TEXT.ambiguous} 843 virgül 996 için 843,996 yazın.`)
    expect(ambiguousDecimalHint('1.250.000')).toBe(NUMBER_ENTRY_TEXT.ambiguous)
  })
})
