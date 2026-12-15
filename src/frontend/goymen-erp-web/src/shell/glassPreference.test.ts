// A-PG4: the glass switch's saved choice (SINAN-CEVAP #1189, 10 Dec 2026: visible to everyone; on by default since
// SINAN-CEVAP #1189 7699096055 md.4, 14 Dec 2026, and the user can turn it off).
import { afterEach, describe, expect, it, vi } from 'vitest'
import { GLASS_PREFERENCE_KEY, applyGlassPreference, readGlassPreference, writeGlassPreference } from './glassPreference'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }

afterEach(() => {
  vi.restoreAllMocks()
  window.localStorage.clear()
  document.documentElement.removeAttribute('data-goy-glass')
})

describe('A-PG4 glass preference', () => {
  it('uses the key goy.ui.glass and reads soft (the default) unless the saved value is exactly off', () => {
    expect(GLASS_PREFERENCE_KEY).toBe('goy.ui.glass')
    expect(readGlassPreference()).toBe('soft')
    for (const [saved, expected] of [['soft', 'soft'], ['off', 'off'], ['OFF', 'soft'], ['premium', 'soft'], ['', 'soft']] as const) {
      window.localStorage.setItem(GLASS_PREFERENCE_KEY, saved)
      expect(readGlassPreference(), saved).toBe(expected)
    }
  })

  it('reads the default soft when the storage cannot be read', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new Error('blocked') })
    expect(readGlassPreference()).toBe('soft')
  })

  it('sets data-goy-glass only for soft', () => {
    applyGlassPreference('soft')
    expect(document.documentElement.getAttribute('data-goy-glass')).toBe('soft')
    applyGlassPreference('off')
    expect(document.documentElement.hasAttribute('data-goy-glass')).toBe(false)
  })

  it('saves and applies the choice, and still applies it when the storage refuses the write', () => {
    writeGlassPreference('soft')
    expect(window.localStorage.getItem(GLASS_PREFERENCE_KEY)).toBe('soft')
    expect(document.documentElement.getAttribute('data-goy-glass')).toBe('soft')
    writeGlassPreference('off')
    expect(window.localStorage.getItem(GLASS_PREFERENCE_KEY)).toBe('off')
    expect(document.documentElement.hasAttribute('data-goy-glass')).toBe(false)
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('full') })
    writeGlassPreference('soft')
    expect(document.documentElement.getAttribute('data-goy-glass')).toBe('soft')
  })

  it('is applied in main.tsx before the first render, so a saved choice never flashes solid first', () => {
    const main = fs.readFileSync(path.resolve(nodeProcess.cwd(), 'src/main.tsx'), 'utf8')
    const apply = main.indexOf('applyGlassPreference(readGlassPreference())')
    expect(apply).toBeGreaterThan(-1)
    expect(apply).toBeLessThan(main.indexOf('createRoot('))
  })
})
