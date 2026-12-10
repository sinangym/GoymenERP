// A-PG1 (docs/ui/premium-glass/05 §4.2–4.3): the Premium Glass material tokens exist in tokens.css at their L0
// (solid) values and the shell surfaces read them. Acceptance: with the defaults nothing changes on screen, so each
// surface's declarations, resolved against the L0 tokens, are pinned here to what they were before A-PG1.
import { describe, expect, it } from 'vitest'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
const read = (file: string) => fs.readFileSync(path.resolve(nodeProcess.cwd(), file), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '')

const tokens = new Map([...read('src/ui/tokens.css').matchAll(/(--goy-ds-[-\w]+)\s*:\s*([^;]+);/g)].map((m) => [m[1], m[2].trim()]))

const GLASS_TOKENS = [
  '--goy-ds-glass-l1-bg', '--goy-ds-glass-l2-bg', '--goy-ds-glass-l3-bg', '--goy-ds-glass-nav-bg',
  '--goy-ds-glass-nav-hover', '--goy-ds-glass-nav-active',
  '--goy-ds-glass-blur-1', '--goy-ds-glass-blur-2', '--goy-ds-glass-blur-3', '--goy-ds-glass-saturate',
  '--goy-ds-glass-backdrop-1', '--goy-ds-glass-backdrop-2', '--goy-ds-glass-backdrop-3',
  '--goy-ds-glass-border', '--goy-ds-glass-highlight', '--goy-ds-shadow-3', '--goy-ds-shadow-4',
]

/** Resolves `var(--goy-ds-*, fallback)` with the L0 tokens; `initial` is the guaranteed-invalid value (CSS
 * Variables §2.2), so the fallback applies. Other custom properties (--shell-*) are left as written. */
function resolve(value: string): string {
  let out = value
  for (let guard = 0; guard < 20; guard += 1) {
    const match = /var\((--goy-ds-[-\w]+)\s*(?:,\s*)?/.exec(out)
    if (match === null) break
    let depth = 1
    let end = match.index + 4
    while (depth > 0 && end < out.length) {
      end += 1
      if (out[end] === '(') depth += 1
      if (out[end] === ')') depth -= 1
    }
    const inner = out.slice(match.index + 4, end)
    const comma = inner.indexOf(',')
    const name = (comma === -1 ? inner : inner.slice(0, comma)).trim()
    const fallback = comma === -1 ? null : inner.slice(comma + 1).trim()
    const token = tokens.get(name)
    const replacement = token === undefined || token === 'initial' ? fallback : token
    if (replacement === null) throw new Error(`${name} has no value and no fallback`)
    out = out.slice(0, match.index) + replacement + out.slice(end + 1)
  }
  return out.replace(/\s+/g, ' ').trim()
}

/** The declarations of every top-level rule whose selector list names exactly this selector, merged in source order
 * (a later rule wins, as in the cascade). Rules inside an at-rule are indented and not read here. */
function rule(file: string, selector: string): Map<string, string> {
  const css = read(file)
  const merged = new Map<string, string>()
  for (const match of css.matchAll(/(?:^|\n)([^\s{}][^{}]*)\{([^{}]*)\}/g)) {
    const selectors = match[1].split(',').map((part) => part.trim())
    if (!selectors.includes(selector)) continue
    for (const declaration of match[2].matchAll(/([-\w]+)\s*:\s*([^;]+);/g)) merged.set(declaration[1], declaration[2].trim())
  }
  if (merged.size === 0) throw new Error(`${selector} not found in ${file}`)
  return merged
}

const EMPTY_HIGHLIGHT = '0 0 #0000'

// [file, selector, property, the value before A-PG1 (resolved), or null when the property did not exist]
const SURFACES: readonly (readonly [string, string, string, string | null])[] = [
  ['src/shell/AppShell.module.css', '.toolbar', 'background', '#ffffff'],
  ['src/shell/AppShell.module.css', '.toolbar', 'border-bottom', '1px solid var(--shell-border)'],
  ['src/shell/AppShell.module.css', '.sidebar', 'background', 'var(--shell-navy)'],
  ['src/shell/AppShell.module.css', '.navLink:hover', 'background', 'var(--shell-nav-hover)'],
  ['src/shell/AppShell.module.css', '.navLinkActive', 'background', 'var(--shell-nav-active)'],
  ['src/shell/AppShell.module.css', '.closeButton:hover', 'background', 'var(--shell-nav-hover)'],
  ['src/shell/AppShell.module.css', '.collapseButton:hover', 'background', 'var(--shell-nav-hover)'],
  ['src/shell/AppShell.module.css', '.newMenuList', 'background', '#ffffff'],
  ['src/shell/AppShell.module.css', '.newMenuList', 'border', '1px solid var(--shell-border)'],
  ['src/shell/AppShell.module.css', '.newMenuList', 'box-shadow', `${EMPTY_HIGHLIGHT}, 0 1px 2px rgba(20, 25, 32, 0.06)`],
  ['src/shell/AppShell.module.css', '.newMenuList', 'backdrop-filter', null],
  // A-PG4: the user menu's popover (the glass switch) is an L2 surface, like the new-record menu.
  ['src/shell/AppShell.module.css', '.userMenuPanel', 'background', '#ffffff'],
  ['src/shell/AppShell.module.css', '.userMenuPanel', 'border', '1px solid var(--shell-border)'],
  ['src/shell/AppShell.module.css', '.userMenuPanel', 'box-shadow', `${EMPTY_HIGHLIGHT}, 0 1px 2px rgba(20, 25, 32, 0.06)`],
  ['src/shell/AppShell.module.css', '.userMenuPanel', 'backdrop-filter', null],
  ['src/ui/primitives.module.css', '.helpTipBubble', 'background', '#ffffff'],
  ['src/ui/primitives.module.css', '.helpTipBubble', 'border', '1px solid #e1e4e9'],
  ['src/ui/primitives.module.css', '.helpTipBubble', 'box-shadow', `${EMPTY_HIGHLIGHT}, 0 1px 2px rgba(20, 25, 32, 0.06)`],
  ['src/ui/primitives.module.css', '.helpTipBubble', 'backdrop-filter', null],
  ['src/shell/SettingsCategoryPage.module.css', '.link', 'background', '#ffffff'],
  ['src/shell/SettingsCategoryPage.module.css', '.link', 'border', '1px solid #e1e4e9'],
  ['src/shell/SettingsCategoryPage.module.css', '.link', 'box-shadow', EMPTY_HIGHLIGHT],
  ['src/shell/commandPalette/CommandPalette.module.css', '.dialog', 'background', '#ffffff'],
  ['src/shell/commandPalette/CommandPalette.module.css', '.dialog', 'border', '1px solid #d0d5dd'],
  ['src/shell/commandPalette/CommandPalette.module.css', '.dialog', 'box-shadow', `${EMPTY_HIGHLIGHT}, 0 16px 40px rgb(15 23 42 / 25%)`],
  ['src/shell/commandPalette/CommandPalette.module.css', '.dialog', 'backdrop-filter', null],
  ['src/shell/SwitchConfirmDialog.module.css', '.dialog', 'background', '#ffffff'],
  ['src/shell/SwitchConfirmDialog.module.css', '.dialog', 'border', '1px solid #d5dbe6'],
  ['src/shell/SwitchConfirmDialog.module.css', '.dialog', 'box-shadow', `${EMPTY_HIGHLIGHT}, 0 12px 32px rgba(15, 31, 61, 0.25)`],
  ['src/shell/SwitchConfirmDialog.module.css', '.dialog', 'backdrop-filter', null],
]

describe('A-PG1 Premium Glass material tokens', () => {
  it('declares every material token in tokens.css with its solid (L0) default', () => {
    for (const name of GLASS_TOKENS) expect(tokens.has(name), name).toBe(true)
    expect(['--goy-ds-glass-l1-bg', '--goy-ds-glass-l2-bg', '--goy-ds-glass-l3-bg'].map((n) => tokens.get(n))).toEqual(['#ffffff', '#ffffff', '#ffffff'])
    expect(['--goy-ds-glass-blur-1', '--goy-ds-glass-blur-2', '--goy-ds-glass-blur-3'].map((n) => tokens.get(n))).toEqual(['0px', '0px', '0px'])
    expect(tokens.get('--goy-ds-glass-saturate')).toBe('100%')
    // `none`, not `blur(0px)`: a backdrop filter of any value makes a containing block and a compositor layer.
    expect(['--goy-ds-glass-backdrop-1', '--goy-ds-glass-backdrop-2', '--goy-ds-glass-backdrop-3'].map((n) => tokens.get(n))).toEqual(['none', 'none', 'none'])
    expect(tokens.get('--goy-ds-glass-highlight')).toBe(EMPTY_HIGHLIGHT)
    for (const name of ['--goy-ds-glass-nav-bg', '--goy-ds-glass-nav-hover', '--goy-ds-glass-nav-active', '--goy-ds-glass-border', '--goy-ds-shadow-3', '--goy-ds-shadow-4']) expect(tokens.get(name), name).toBe('initial')
  })

  it.each(SURFACES)('%s %s: %s looks as before with the defaults', (file, selector, property, before) => {
    const declared = rule(file, selector).get(property)
    if (before === null) {
      // A new property is only ever a glass token that is `none` at L0.
      expect(declared).toBeDefined()
      expect(resolve(declared as string)).toBe('none')
      return
    }
    expect(declared, `${selector} ${property}`).toBeDefined()
    expect(resolve(declared as string)).toBe(before)
  })

  it('each surface reads a glass token for what the theme will change', () => {
    for (const [file, selector, property] of SURFACES) {
      const declared = rule(file, selector).get(property) ?? ''
      expect(declared, `${selector} ${property}`).toMatch(/var\(--goy-ds-(glass-|shadow-[34])/)
    }
  })
})
