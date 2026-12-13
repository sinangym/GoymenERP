/**
 * Screen review UX-05: Purchasing and Manufacturing draw with the shared design tokens (ui/tokens.css), not their own
 * Georgia/green/cream palette. Their stylesheets carry no colour literal, no serif face and no legacy `--color-…`,
 * `--radius-…` or `--space-…` name (those names do not exist, so their fallback literal always won).
 */
import { describe, expect, it } from 'vitest'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as {
  readFileSync(path: string, encoding: 'utf8'): string
  readdirSync(path: string): string[]
}
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }

const tokens = fs.readFileSync(path.resolve(nodeProcess.cwd(), 'src/ui/tokens.css'), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '')
const NAMED_COLOUR = /:[^;{}]*\b(?:red|green|blue|white|black|orange|yellow|gr[ae]y|purple|pink|brown|navy|teal|silver|maroon|olive|lime|aqua|fuchsia|cyan|magenta|gold|beige|ivory|khaki|crimson|coral|salmon)\b/i
const sheets = ['purchasing', 'manufacturing'].flatMap((module) => {
  const dir = path.resolve(nodeProcess.cwd(), 'src', module)
  return fs.readdirSync(dir).filter((name) => name.endsWith('.module.css'))
    .map((name) => [`${module}/${name}`, fs.readFileSync(path.resolve(dir, name), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '')] as const)
})

describe('Purchasing and Manufacturing use the shared tokens (UX-05)', () => {
  it('finds the stylesheets', () => {
    expect(sheets.length).toBeGreaterThanOrEqual(7)
  })

  it.each(sheets)('%s has no colour literal (hex, rgb/hsl or named), serif face or legacy token name', (_name, css) => {
    expect(css).not.toMatch(/#[0-9a-fA-F]{3,8}\b/)
    expect(css).not.toMatch(/\brgba?\(|\bhsla?\(/)
    expect(css).not.toMatch(NAMED_COLOUR)
    expect(css).not.toMatch(/Georgia|serif/)
    expect(css).not.toMatch(/var\(--(?:color|radius|space)-/)
  })

  it.each(sheets)('%s names only tokens that exist', (_name, css) => {
    for (const [, name] of css.matchAll(/var\((--goy-ds-[a-z0-9-]+)/g)) expect(tokens).toContain(`${name}:`)
  })
})
