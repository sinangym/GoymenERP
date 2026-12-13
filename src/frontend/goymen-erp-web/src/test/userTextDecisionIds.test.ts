/**
 * UX-01/02 — a user never reads a decision id ("SAT-D216", "OPEN-010", "KLN-D88"), an internal screen code ("ST-05-OPENING",
 * "P-01", "P2-B-OPENING-BATCH") or a raw permission name on screen. Ids and codes belong in code comments only. Every exported value of every text module (`*Text.ts`, `*text.ts`,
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

/** Internal screen codes: "ST-04", "P-01-DETAIL", "P2-C-CARI-OPENING". */
const SCREEN_CODE = /\b[A-Z]{1,3}\d?-(?:\d{2}|[A-Z]-[A-Z]+)(?:-[A-Z0-9]+)*\b/u

const isInternalCode = (text: string) => DECISION_ID.test(text) || SCREEN_CODE.test(text)

const MAX_DEPTH = 6
const PLACEHOLDERS = ['SENTETIK-1', 'SENTETIK-2', 'SENTETIK-3'] as const

/** Hooks and components are not text: calling them outside React says nothing about the words. */
const isTextFunction = (name: string) => !/^use[A-Z]/.test(name) && !/^[A-Z][a-z]/.test(name)

function collect(value: unknown, path: string, depth: number, found: string[]): void {
  if (depth > MAX_DEPTH) return
  if (typeof value === 'string') {
    if (isInternalCode(value)) found.push(`${path}: ${value}`)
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

/** Component sources, read as text: words written straight into JSX (`<p>ST-02</p>`) are user text too. */
const components = import.meta.glob(['../**/*.tsx', '!../**/*.test.tsx'], { eager: true, query: '?raw', import: 'default' }) as
  Record<string, string>

/** Literal JSX text: one line between a tag's `>` and a closing tag (`>ST-02</p>`); code and comments never end in `</`. */
const jsxTexts = (source: string) => [...source.matchAll(/>([^<>{}\n]{1,120})<\//g)].map((match) => match[1].trim()).filter(Boolean)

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

  it('no component writes a decision id or a screen code straight into JSX', () => {
    expect(Object.keys(components).length).toBeGreaterThan(100)
    const found = Object.entries(components).flatMap(([file, source]) =>
      jsxTexts(source).filter((text) => SCREEN_CODE.test(text) || DECISION_ID.test(text)).map((text) => `${file}: ${text}`))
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
    expect(probe('ST-05-OPENING')).toBe(1)
    expect(probe('P-01-DETAIL')).toBe(1)
    expect(probe('P2-C-CARI-OPENING')).toBe(1)
    expect(probe('SENTETIK-1 numaralı belge')).toBe(0)
    expect(probe('UTF-8 dosya')).toBe(0)
    expect(probe('ISO-8601 tarih')).toBe(0)
    expect(jsxTexts('<p className={styles.eyebrow}>ST-02</p><h1>{code}</h1>')).toEqual(['ST-02'])
  })
})
