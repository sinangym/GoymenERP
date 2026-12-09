/**
 * UX-01/02 — a user never reads a decision id ("SAT-D216", "OPEN-010", "KLN-D88") or a raw permission name on screen.
 * Decision ids belong in code comments only. Every exported value of every text module (`*Text.ts`, `*text.ts`,
 * `*TextV2.ts`) is walked: strings are checked, objects and arrays are entered, and plain text functions are called with
 * placeholder arguments so templated words are checked as well.
 */
import { describe, expect, it } from 'vitest'
import { inboxPermissionText } from '../work/workInboxText'

const modules = import.meta.glob(
  ['../**/*[Tt]ext.ts', '../**/*[Tt]extV2.ts', '!../**/*.test.ts'],
  { eager: true },
) as Record<string, Record<string, unknown>>

const DECISION_ID =
  /\b(?:[A-ZÇĞİÖŞÜ]{2,6}-D\d+[a-z]?|OPEN-\d+[A-Z]?|ASSUMPTION-[A-Z0-9]+(?:-[A-Z0-9]+)*|DELEGE-[A-Z0-9]+|DEC-[A-Z]+-\d+|AT-\d+)\b/u

const MAX_DEPTH = 6
const PLACEHOLDERS = ['SENTETIK-1', 'SENTETIK-2', 'SENTETIK-3'] as const

/** Hooks and components are not text: calling them outside React says nothing about the words. */
const isTextFunction = (name: string) => !/^use[A-Z]/.test(name) && !/^[A-Z][a-z]/.test(name)

function collect(value: unknown, path: string, depth: number, found: string[]): void {
  if (depth > MAX_DEPTH) return
  if (typeof value === 'string') {
    if (DECISION_ID.test(value)) found.push(`${path}: ${value}`)
    return
  }
  if (typeof value === 'function') {
    if (!isTextFunction(value.name)) return
    let result: unknown
    try {
      result = (value as (...args: unknown[]) => unknown)(...PLACEHOLDERS)
    } catch {
      return
    }
    collect(result, `${path}()`, depth + 1, found)
    return
  }
  if (value !== null && typeof value === 'object') {
    for (const [key, item] of Object.entries(value)) collect(item, `${path}.${key}`, depth + 1, found)
  }
}

describe('user text carries no decision id', () => {
  it('finds the text modules', () => {
    expect(Object.keys(modules).length).toBeGreaterThan(100)
  })

  it('no exported user text names a decision id', () => {
    const found: string[] = []
    for (const [file, module] of Object.entries(modules)) {
      for (const [name, value] of Object.entries(module)) collect(value, `${file}#${name}`, 0, found)
    }
    expect(found).toEqual([])
  })

  it('the escalation permission is shown by its words, not by its raw name', () => {
    expect(inboxPermissionText('work.approvals.escalate')).toBe('Onay yükseltme yetkisi')
  })

  it('the rule catches the forms it is meant to catch', () => {
    const probe = (text: string) => {
      const found: string[] = []
      collect({ text }, 'probe', 0, found)
      return found.length
    }
    expect(probe('Kural (SAT-D216) gereği')).toBe(1)
    expect(probe('politika açık, OPEN-010')).toBe(1)
    expect(probe('Karar KIM-D34’teki değer')).toBe(1)
    expect(probe('gönderimi (DEC-INT-001; elle)')).toBe(1)
    expect(probe('geçmişi silmez (AT-007).')).toBe(1)
    expect(probe('Gün.ay.yıl (17.11.2026)')).toBe(0)
    expect(probe('KDV %0 istisna kodu')).toBe(0)
  })
})
