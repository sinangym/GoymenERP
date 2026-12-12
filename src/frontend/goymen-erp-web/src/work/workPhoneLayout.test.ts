/**
 * K-4 (SINAN-CEVAP #1189, 12 Dec 2026): Onaylarım fits a phone. jsdom does not lay out, so the real check is the
 * browser measurement in the PR; this guards that every K-4 hook keeps its rules inside the shell's phone
 * breakpoint (767px, `shell/AppShell.module.css`) and that its touch targets stay 44px there.
 */
import { describe, expect, it } from 'vitest'

// The repo's way to read a source file in a test (see sales/invoiceFinalizationContract.test.ts): Vitest does not
// hand CSS text to a `?raw` import here.
const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
const css = fs.readFileSync(path.resolve(nodeProcess.cwd(), 'src/work/Work.module.css'), 'utf8')

function phoneBlocks(source: string): string {
  const blocks: string[] = []
  const opener = /@media \(max-width: 767px\) \{/g
  for (const match of source.matchAll(opener)) {
    let depth = 1
    let at = match.index + match[0].length
    const start = at
    while (depth > 0 && at < source.length) {
      if (source[at] === '{') depth += 1
      if (source[at] === '}') depth -= 1
      at += 1
    }
    blocks.push(source.slice(start, at - 1))
  }
  return blocks.join('\n')
}

describe('Work.module.css phone rules (K-4)', () => {
  const phone = phoneBlocks(css)

  it.each(['.inboxTable', '.inboxPage a', '.queuePage > a', '.decisionBack', '.decisionForm textarea', '.decisionForm .actions'])(
    'keeps %s inside the 767px phone block', (selector) => {
      expect(phone).toContain(selector)
    })

  it('makes the touch targets 44px only on a phone', () => {
    expect(phone.match(/min-height: 44px/g)?.length ?? 0).toBeGreaterThanOrEqual(5)
    const desktop = css.replace(/@media \(max-width: 767px\) \{[\s\S]*?\n\}\n/g, '')
    expect(desktop).not.toContain('min-height: 44px')
  })
})
