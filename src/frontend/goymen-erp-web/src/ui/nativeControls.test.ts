// UX-03: the native-control base look is tokenized, scoped under the shell's main area, and never touches a control
// that has a class of its own.
import { describe, expect, it } from 'vitest'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
const read = (file: string) => fs.readFileSync(path.resolve(nodeProcess.cwd(), file), 'utf8')
const stripComments = (css: string) => css.replace(/\/\*[\s\S]*?\*\//g, '')

const css = stripComments(read('src/ui/nativeControls.module.css'))
const tokens = new Set([...stripComments(read('src/ui/tokens.css')).matchAll(/(--goy-ds-[-\w]+)\s*:/g)].map((m) => m[1]))
const shell = read('src/shell/AppShell.tsx')

describe('UX-03 native control base', () => {
  it('uses only defined --goy-ds-* tokens and no literal colour', () => {
    expect(css).not.toMatch(/#[0-9a-f]{3,8}\b/i)
    expect(css).not.toMatch(/rgba?\(/i)
    const used = [...css.matchAll(/var\((--[-\w]+)/g)].map((m) => m[1])
    expect(used.length).toBeGreaterThan(10)
    for (const name of used) expect(tokens.has(name), `${name} is not defined in tokens.css`).toBe(true)
  })

  it('every rule is scoped under .nativeBase and limited to class-less controls', () => {
    const selectors = [...css.matchAll(/([^{}]+)\{/g)].map((m) => m[1].replace(/\s+/g, ' ').trim())
    expect(selectors.length).toBeGreaterThan(0)
    for (const selector of selectors) {
      expect(selector, selector).toMatch(/^\.nativeBase :where\(/)
      expect(selector, selector).toContain(':where(:not([class]))')
    }
  })

  it('applies to plain select, textarea, text-like input and button; never to checkbox, radio or file', () => {
    const fieldRule = css.slice(0, css.indexOf('{'))
    for (const element of ['select', 'textarea', 'input']) expect(fieldRule).toContain(element)
    for (const excluded of ['checkbox', 'radio', 'file', 'range', 'color', 'hidden']) {
      expect(fieldRule).toContain(`[type='${excluded}']`)
    }
    expect(fieldRule).toMatch(/input:not\(/)
    const buttonRule = [...css.matchAll(/([^{}]+)\{/g)].map((m) => m[1]).find((s) => s.includes('button,'))
    expect(buttonRule).toContain('button')
    expect(buttonRule).toContain("input[type='submit']")
  })

  it('the shell puts it on the main content area', () => {
    expect(shell).toContain('className={`${styles.main} ${nativeStyles.nativeBase}`}')
  })
})
