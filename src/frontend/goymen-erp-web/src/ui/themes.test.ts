// A-PG2 (docs/ui/premium-glass/05 §4.2): a theme file may only reassign --goy-ds-* tokens that tokens.css declares,
// only under its own :root[data-…] selector, and must fall back to the solid (L0) values whenever the user asks for
// less transparency, more contrast or forced colours, or the browser cannot blur. It styles no element.
import { describe, expect, it } from 'vitest'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
const read = (file: string) => fs.readFileSync(path.resolve(nodeProcess.cwd(), file), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '')

const declarations = (css: string) => new Map([...css.matchAll(/([-\w]+)\s*:\s*([^;{}]+);/g)].map((m) => [m[1], m[2].trim()]))
const L0 = declarations(read('src/ui/tokens.css'))
const glassCss = read('src/ui/themes/glass.css')

const SOFT = ":root[data-goy-glass='soft']"

/**
 * KLN-D135 (C-PG2; Sinan, EK5 12 Dec 2026, #1329): the lowest opacity of text-bearing glass per theme, measured for
 * tertiary text at 4.5:1 on the theme's worst background (docs/delivery/arastirma/goymen_butunlesik/10_… §2).
 * The product ships the light theme only; a dark or bordo theme block added later is held to its own row.
 */
const GLASS_MIN_ALPHA = { light: 0.73, dark: 0.59, bordo: 0.86 } as const
const TEXT_BEARING_GLASS = ['--goy-ds-glass-l1-bg', '--goy-ds-glass-l2-bg', '--goy-ds-glass-l3-bg', '--goy-ds-glass-nav-bg']

/**
 * A colour's opacity, read strictly: `rgb()/rgba()` with a number or percentage alpha, an opaque `rgb()`, or a hex with
 * or without alpha. Anything else (a variable, color-mix, a keyword) is NaN, so a threshold check on it fails instead
 * of passing as opaque (#1358 review).
 */
function colourAlpha(value: string): number {
  const text = value.trim()
  const hex = /^#([0-9a-f]{3,4}|[0-9a-f]{6}|[0-9a-f]{8})$/i.exec(text)
  if (hex !== null) {
    const digits = hex[1]
    if (digits.length === 3 || digits.length === 6) return 1
    const alpha = digits.length === 4 ? digits[3] + digits[3] : digits.slice(6)
    return parseInt(alpha, 16) / 255
  }
  const modern = /^rgba?\(\s*[\d.]+%?\s+[\d.]+%?\s+[\d.]+%?\s*(?:\/\s*([\d.]+)(%?))?\s*\)$/i.exec(text)
  const legacy = /^rgba?\(\s*[\d.]+%?\s*,\s*[\d.]+%?\s*,\s*[\d.]+%?\s*(?:,\s*([\d.]+)(%?))?\s*\)$/i.exec(text)
  const match = modern ?? legacy
  if (match === null) return Number.NaN
  if (match[1] === undefined) return 1
  return match[2] === '%' ? Number(match[1]) / 100 : Number(match[1])
}
const FALLBACK_AT_RULES = [
  '@media (prefers-reduced-transparency: reduce), (prefers-contrast: more), (forced-colors: active)',
  '@supports not (backdrop-filter: blur(1px))',
]

/** The top-level blocks: [prelude, body]. A body that holds a nested rule is returned with it. */
function blocks(css: string): readonly (readonly [string, string])[] {
  const out: [string, string][] = []
  let i = 0
  while (i < css.length) {
    const open = css.indexOf('{', i)
    if (open === -1) break
    let depth = 1
    let j = open
    while (depth > 0) {
      j += 1
      if (css[j] === '{') depth += 1
      if (css[j] === '}') depth -= 1
    }
    out.push([css.slice(i, open).trim(), css.slice(open + 1, j)])
    i = j + 1
  }
  return out
}

const top = blocks(glassCss)
const soft = declarations(top[0][1])

describe('A-PG2 themes/glass.css', () => {
  it('has the soft rule, then exactly the two solid fall-backs, each holding only the soft selector', () => {
    expect(top.map(([prelude]) => prelude.replace(/\s+/g, ' '))).toEqual([SOFT, ...FALLBACK_AT_RULES])
    for (const [, body] of top.slice(1)) expect(blocks(body).map(([prelude]) => prelude)).toEqual([SOFT])
  })

  it('reassigns only --goy-ds-* tokens that tokens.css declares; no url, no !important, no element style', () => {
    expect(glassCss).not.toMatch(/url\(|!important|@import|@font-face|@keyframes|transition|animation/i)
    for (const name of soft.keys()) {
      expect(name).toMatch(/^--goy-ds-[a-z0-9-]+$/)
      expect(L0.has(name), `${name} is not declared in tokens.css`).toBe(true)
    }
    expect(soft.size).toBeGreaterThan(10)
  })

  it('every fall-back puts every reassigned token back to its exact L0 value', () => {
    for (const [prelude, body] of top.slice(1)) {
      const fallback = declarations(blocks(body)[0][1])
      expect([...fallback.keys()].sort(), prelude).toEqual([...soft.keys()].sort())
      for (const [name, value] of fallback) expect(value, `${prelude} ${name}`).toBe(L0.get(name))
    }
  })

  it('keeps text-bearing glass at the light theme threshold (KLN-D135: .73) and the soft levels .88 / .78 / .73', () => {
    const alpha = (name: string) => Number(/\/\s*([\d.]+)\s*\)$/.exec(soft.get(name) ?? '')?.[1])
    expect(['--goy-ds-glass-l1-bg', '--goy-ds-glass-l2-bg', '--goy-ds-glass-l3-bg'].map(alpha)).toEqual([0.88, 0.78, 0.73])
    for (const name of TEXT_BEARING_GLASS) {
      expect(alpha(name), name).toBeGreaterThanOrEqual(GLASS_MIN_ALPHA.light)
    }
    expect(['--goy-ds-glass-blur-1', '--goy-ds-glass-blur-2', '--goy-ds-glass-blur-3'].map((n) => soft.get(n))).toEqual(['8px', '14px', '20px'])
    expect(soft.get('--goy-ds-glass-saturate')).toBe('160%')
  })

  it('blurs live only on the small floating surfaces (popover/menu, palette, dialog)', () => {
    expect(soft.get('--goy-ds-glass-backdrop-1')).toBe('none')
    expect(soft.get('--goy-ds-glass-backdrop-2')).toMatch(/^blur\(var\(--goy-ds-glass-blur-2\)\)/)
    expect(soft.get('--goy-ds-glass-backdrop-3')).toMatch(/^blur\(var\(--goy-ds-glass-blur-3\)\)/)
    // Every rule of the docked surfaces (the sidebar in all its modes, the drawer, the top bar), at-rules included,
    // and the hub cards: no backdrop filter at all (#1301 review).
    const shell = read('src/shell/AppShell.module.css')
    for (const [, selector, body] of shell.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
      // `\w*` also catches .sidebarCollapsed, .sidebarFoot and the like (#1302 review); the sidebar's own items too.
      if (/\.(sidebar\w*|drawer|toolbar|nav|navList|navLink\w*|topLink\w*|groupButton|groupList)\b/.test(selector)) {
        expect(body, selector.trim()).not.toMatch(/backdrop-filter/)
      }
    }
    expect(read('src/shell/SettingsCategoryPage.module.css')).not.toMatch(/backdrop-filter/)
    // The command palette is an L2 surface (05 §3); the switch-company dialog L3.
    const palette = read('src/shell/commandPalette/CommandPalette.module.css')
    expect(palette).toMatch(/background: var\(--goy-ds-glass-l2-bg\)/)
    expect(palette).toMatch(/backdrop-filter: var\(--goy-ds-glass-backdrop-2\)/)
    expect(read('src/shell/SwitchConfirmDialog.module.css')).toMatch(/backdrop-filter: var\(--goy-ds-glass-backdrop-3\)/)
  })

  it('every read of a token whose L0 value is `initial` carries a fallback, so L0 never drops a declaration (#1299 review)', () => {
    const initialTokens = [...L0].filter(([, value]) => value === 'initial').map(([name]) => name)
    expect(initialTokens.length).toBeGreaterThan(0)
    const files = (fs as unknown as { readdirSync(dir: string, options: { recursive: true }): string[] })
      .readdirSync(path.resolve(nodeProcess.cwd(), 'src'), { recursive: true })
      .filter((file) => file.endsWith('.css'))
    const sources = files.map((file) => [file, read(`src/${file}`)] as const)
    let reads = 0
    for (const [file, raw] of sources) {
      for (const name of initialTokens) {
        for (const match of raw.matchAll(new RegExp(`var\\(${name}\\s*([,)])`, 'g'))) {
          reads += 1
          expect(match[1], `${file}: var(${name}) has no fallback`).toBe(',')
        }
      }
    }
    expect(reads).toBeGreaterThan(5)
  })

  it('only the shell frame reads glass tokens: tables, form controls, state/conflict/trace views and warnings stay solid (#1301 review)', () => {
    const READERS = [
      'shell/AppShell.module.css',
      'shell/SettingsCategoryPage.module.css',
      'shell/SwitchConfirmDialog.module.css',
      'shell/commandPalette/CommandPalette.module.css',
      'ui/primitives.module.css',
      'ui/themes/glass.css',
      'ui/tokens.css',
    ]
    const files = (fs as unknown as { readdirSync(dir: string, options: { recursive: true }): string[] })
      .readdirSync(path.resolve(nodeProcess.cwd(), 'src'), { recursive: true })
      .filter((file) => file.endsWith('.css'))
      .map((file) => file.split('\\').join('/'))
    const readers = files.filter((file) => /--goy-ds-glass-|--goy-ds-shadow-[34]/.test(read(`src/${file}`))).sort()
    expect(readers).toEqual([...READERS].sort())
    // In the shared primitives only the help bubble (a popover) reads glass; the status, conflict and trace views,
    // buttons and fields do not.
    const primitives = read('src/ui/primitives.module.css')
    for (const [, selector, body] of primitives.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
      if (/--goy-ds-glass-|--goy-ds-shadow-[34]/.test(body)) expect(selector.trim()).toBe('.helpTipBubble')
    }
  })
})

describe('C-PG2 per-theme glass threshold (KLN-D135)', () => {
  const themeFiles = (fs as unknown as { readdirSync(dir: string): string[] })
    .readdirSync(path.resolve(nodeProcess.cwd(), 'src/ui/themes'))
    .filter((file) => file.endsWith('.css'))

  it('every themed glass block keeps its text-bearing surfaces at or above that theme\'s threshold', () => {
    for (const file of themeFiles) {
      const css = read(`src/ui/themes/${file}`)
      // Every innermost rule (an @media/@supports wrapper is passed through), with every theme its selector list names:
      // quoted or not, with or without a case flag, one or several. A rule naming several themes is held to the
      // strictest of their thresholds. Fail-closed (#1379 review): a theme selector this test cannot read (another
      // operator such as ~=, or a nested `&` rule whose theme sits in the outer rule) fails instead of being skipped.
      for (const [, prelude, body] of css.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
        expect(prelude.includes('&'), `${file}: nested rule '${prelude.trim()}' is not read by this check`).toBe(false)
        const named = prelude.match(/data-goy-theme/g)?.length ?? 0
        const themes = [...prelude.matchAll(/data-goy-theme\s*=\s*(['"]?)([\w-]+)\1(?:\s+[iIsS])?\s*\]/g)]
          .map((match) => match[2])
        expect(themes.length, `${file}: theme selector not read in '${prelude.trim()}'`).toBe(named)
        if (themes.length === 0) continue
        for (const theme of themes) {
          expect(Object.keys(GLASS_MIN_ALPHA), `${file}: theme '${theme}' has no KLN-D135 threshold`).toContain(theme)
        }
        const minimum = Math.max(...themes.map((theme) => GLASS_MIN_ALPHA[theme as keyof typeof GLASS_MIN_ALPHA]))
        const tokens = declarations(body)
        for (const name of TEXT_BEARING_GLASS) {
          const value = tokens.get(name)
          if (value === undefined) continue
          expect(colourAlpha(value), `${file} ${themes.join(',')} ${name}: ${value}`).toBeGreaterThanOrEqual(minimum)
        }
      }
    }
    // Today only the light theme exists (glass.css has no data-goy-theme block); its surfaces are held by the A-PG2
    // test above. This rule bites the moment a dark or bordo theme block is added.
  })

  it('reads a colour\'s opacity strictly and fails on anything it cannot read (#1358 review)', () => {
    expect(colourAlpha('rgb(120 20 40 / 0.86)')).toBe(0.86)
    expect(colourAlpha('rgb(120 20 40 / 86%)')).toBe(0.86)
    expect(colourAlpha('rgba(120, 20, 40, 0.8)')).toBe(0.8)
    expect(colourAlpha('rgb(120, 20, 40)')).toBe(1)
    expect(colourAlpha('#7a1428')).toBe(1)
    expect(colourAlpha('#7a1428cc')).toBeCloseTo(0.8, 2)
    expect(Number.isNaN(colourAlpha('color-mix(in srgb, red 80%, transparent)'))).toBe(true)
    expect(Number.isNaN(colourAlpha('var(--goy-ds-color-surface)'))).toBe(true)
  })
})
