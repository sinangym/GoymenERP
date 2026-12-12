/**
 * K-4 (SINAN-CEVAP #1189, 12 Dec 2026): Onaylarım fits a phone. jsdom does not lay out, so the real check is the
 * browser measurement in the PRs (#1332, #1334); this guards the stylesheet: every K-4 touch target keeps a 44px
 * rule inside the shell's phone breakpoint (`shell/AppShell.module.css`), and no 44px rule reaches the desktop.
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
  .replace(/\r\n/g, '\n')
  .replace(/\/\*[\s\S]*?\*\//g, '')

const PHONE = /@media\s*\(\s*max-width:\s*767(?:\.\d+)?px\s*\)\s*\{/g
const TARGET = /min-(?:height|block-size)\s*:\s*44px/

interface Block { readonly start: number; readonly end: number; readonly body: string }

/** The phone media blocks, matched by braces so nested rules stay inside. */
function phoneBlocks(source: string): Block[] {
  const blocks: Block[] = []
  for (const match of source.matchAll(PHONE)) {
    let depth = 1
    let at = match.index + match[0].length
    const bodyStart = at
    while (depth > 0 && at < source.length) {
      if (source[at] === '{') depth += 1
      if (source[at] === '}') depth -= 1
      at += 1
    }
    blocks.push({ start: match.index, end: at, body: source.slice(bodyStart, at - 1) })
  }
  return blocks
}

/** A selector list split on its top-level commas only: `:is(a, b)` or `:has(a, b)` stays one selector. */
function splitSelectors(list: string): string[] {
  const parts: string[] = []
  let depth = 0
  let start = 0
  for (let at = 0; at < list.length; at += 1) {
    if (list[at] === '(') depth += 1
    if (list[at] === ')') depth -= 1
    if (list[at] === ',' && depth === 0) {
      parts.push(list.slice(start, at))
      start = at + 1
    }
  }
  parts.push(list.slice(start))
  return parts
}

/** `selector { declarations }` rules of a block, the selector list split on its top-level commas. */
function rules(body: string): { readonly selectors: string[]; readonly declarations: string }[] {
  return [...body.matchAll(/([^{}]+)\{([^{}]*)\}/g)].map((rule) => ({
    selectors: splitSelectors(rule[1]).map((one) => one.trim().replace(/\s+/g, ' ')),
    declarations: rule[2],
  }))
}

describe('Work.module.css phone rules (K-4)', () => {
  const blocks = phoneBlocks(css)
  const phoneRules = blocks.flatMap((block) => rules(block.body))

  it.each([
    '.inboxPage a', '.inboxPage button', '.queuePage > a', '.decisionBack', '.queuePage .card .actions a',
    '.queuePage .card .actions button', '.queuePage .filterCheck', '.decisionForm textarea', '.decisionForm select',
    '.decisionForm .actions > *', '.decisionForm button', ".decisionForm label:has(> input[type='checkbox'])",
  ])('gives %s a 44px touch target on a phone', (selector) => {
    const own = phoneRules.filter((rule) => rule.selectors.includes(selector))
    expect(own.some((rule) => TARGET.test(rule.declarations))).toBe(true)
  })

  it.each(['.inboxTable', '.inboxTable tbody', '.inboxTable tr', '.inboxTable td'])(
    'stacks the Onaylarım table into cards on a phone: %s is a block (#1332)', (selector) => {
      const own = phoneRules.filter((rule) => rule.selectors.includes(selector))
      expect(own.some((rule) => /display\s*:\s*block/.test(rule.declarations))).toBe(true)
    })

  it('names each Onaylarım card cell by its column on a phone (#1332)', () => {
    const label = phoneRules.filter((rule) => rule.selectors.includes('.inboxTable td::before'))
    expect(label.some((rule) => /content\s*:\s*attr\(data-label\)/.test(rule.declarations))).toBe(true)
  })

  it('keeps the queue checkbox row out of the `:has()` rule a browser may drop whole', () => {
    const row = phoneRules.filter((rule) => rule.selectors.includes('.queuePage .filterCheck'))
    expect(row.length).toBeGreaterThan(0)
    for (const rule of row) expect(rule.selectors.some((one) => one.includes(':has('))).toBe(false)
  })

  it('reaches the desktop with no 44px rule', () => {
    let desktop = css
    for (const block of [...blocks].reverse()) desktop = desktop.slice(0, block.start) + desktop.slice(block.end)
    expect(blocks.length).toBeGreaterThan(0)
    expect(desktop).not.toMatch(TARGET)
  })
})
