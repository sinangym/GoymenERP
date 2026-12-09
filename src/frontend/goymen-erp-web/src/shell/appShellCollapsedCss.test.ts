// Menü dilimi 6c: in the narrow rail the group lists are removed (display: none), so their links are never invisible
// tab stops; only the fail-closed note is visually hidden and still read by assistive technology.
import { describe, expect, it } from 'vitest'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
const css = fs.readFileSync(path.resolve(nodeProcess.cwd(), 'src/shell/AppShell.module.css'), 'utf8')
  .replace(/\/\*[\s\S]*?\*\//g, '')

/** The declarations of every rule whose selector list names `selector`. */
function declarationsFor(selector: string): string[] {
  return [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)]
    .filter((m) => m[1].split(',').map((s) => s.trim()).includes(selector))
    .map((m) => m[2])
}

describe('collapsed sidebar CSS', () => {
  it('removes the group lists from layout, focus order and the accessibility tree', () => {
    const rules = declarationsFor('.sidebarCollapsed .groupList')
    expect(rules.length).toBeGreaterThan(0)
    expect(rules.some((d) => /display:\s*none/.test(d))).toBe(true)
    expect(rules.some((d) => /clip-path/.test(d))).toBe(false)
  })

  it('keeps the fail-closed note readable: visually hidden, never display: none', () => {
    const rules = declarationsFor('.sidebarCollapsed .navEmpty')
    expect(rules.length).toBeGreaterThan(0)
    expect(rules.some((d) => /clip-path/.test(d))).toBe(true)
    expect(rules.some((d) => /display:\s*none/.test(d))).toBe(false)
  })
})
