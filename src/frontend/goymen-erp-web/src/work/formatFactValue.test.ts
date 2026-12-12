import { describe, expect, it } from 'vitest'
import { formatFactValue, formatInstant } from './workText'

describe('formatFactValue (screen review G7)', () => {
  it.each(['2026-11-28T09:00:00.0000001Z', '2026-11-28T09:00:00Z', '2026-11-28T09:00Z', '2026-11-28T12:00:00+03:00'])(
    'reads the instant %s as the rest of Onaylarım does', (value) => {
      expect(formatFactValue(value)).toBe(formatInstant(value))
      expect(formatFactValue(value)).not.toContain('T')
    })

  it.each(['2026-11-28', '9007199254740993', 'SENTETIK 2026-11-28T09:00:00Z notu', '2026-11-28T09:00:00', 'Rev.0', ''])(
    'shows any other value unchanged: %s', (value) => {
      expect(formatFactValue(value)).toBe(value)
    })
})
