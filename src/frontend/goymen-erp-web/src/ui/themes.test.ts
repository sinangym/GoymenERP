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

  it('keeps text-bearing glass at least .72 opaque and the soft levels .88 / .78 / .72', () => {
    const alpha = (name: string) => Number(/\/\s*([\d.]+)\s*\)$/.exec(soft.get(name) ?? '')?.[1])
    expect(['--goy-ds-glass-l1-bg', '--goy-ds-glass-l2-bg', '--goy-ds-glass-l3-bg'].map(alpha)).toEqual([0.88, 0.78, 0.72])
    for (const name of ['--goy-ds-glass-l1-bg', '--goy-ds-glass-l2-bg', '--goy-ds-glass-l3-bg', '--goy-ds-glass-nav-bg']) {
      expect(alpha(name), name).toBeGreaterThanOrEqual(0.72)
    }
    expect(['--goy-ds-glass-blur-1', '--goy-ds-glass-blur-2', '--goy-ds-glass-blur-3'].map((n) => soft.get(n))).toEqual(['8px', '14px', '20px'])
    expect(soft.get('--goy-ds-glass-saturate')).toBe('160%')
  })

  it('blurs live only on the small floating surfaces (popover/menu, palette, dialog)', () => {
    expect(soft.get('--goy-ds-glass-backdrop-1')).toBe('none')
    expect(soft.get('--goy-ds-glass-backdrop-2')).toMatch(/^blur\(var\(--goy-ds-glass-blur-2\)\)/)
    expect(soft.get('--goy-ds-glass-backdrop-3')).toMatch(/^blur\(var\(--goy-ds-glass-blur-3\)\)/)
    // The docked sidebar, the top bar and the cards read no backdrop token at all.
    const shell = read('src/shell/AppShell.module.css')
    for (const selector of ['.sidebar', '.toolbar']) {
      const at = shell.search(new RegExp(`(^|\\n)\\${selector} \\{`))
      expect(shell.slice(at, shell.indexOf('}', at))).not.toMatch(/backdrop-filter/)
    }
    expect(read('src/shell/SettingsCategoryPage.module.css')).not.toMatch(/backdrop-filter/)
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

  it('leaves the solid-only surfaces alone: tables, form controls and the state/conflict/trace views read no glass token', () => {
    for (const file of ['src/ui/dataTable.module.css', 'src/ui/nativeControls.module.css', 'src/ui/SearchPicker.module.css', 'src/shell/StateBlock.module.css']) {
      expect(read(file), file).not.toMatch(/--goy-ds-glass-|--goy-ds-shadow-[34]/)
    }
  })
})
