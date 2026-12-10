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
const tokenCss = stripComments(read('src/ui/tokens.css'))

/** Splits on commas that are not inside parentheses. */
function splitTopLevel(text: string): string[] {
  const parts: string[] = []
  let depth = 0
  let start = 0
  for (let i = 0; i < text.length; i += 1) {
    if (text[i] === '(') depth += 1
    else if (text[i] === ')') depth -= 1
    else if (text[i] === ',' && depth === 0) {
      parts.push(text.slice(start, i).trim())
      start = i + 1
    }
  }
  parts.push(text.slice(start).trim())
  return parts
}

/** The contents of consecutive `:where(...)` groups, or null when anything else is left over. */
function whereGroups(text: string): string[] | null {
  const groups: string[] = []
  let rest = text.trim()
  while (rest.length > 0) {
    if (!rest.startsWith(':where(')) return null
    let depth = 0
    let end = -1
    for (let i = ':where'.length; i < rest.length; i += 1) {
      if (rest[i] === '(') depth += 1
      else if (rest[i] === ')') {
        depth -= 1
        if (depth === 0) {
          end = i
          break
        }
      }
    }
    if (end < 0) return null
    groups.push(rest.slice(':where('.length, end).trim())
    rest = rest.slice(end + 1).trim()
  }
  return groups
}

describe('UX-03 native control base', () => {
  it('uses only defined --goy-ds-* tokens and no literal colour', () => {
    expect(css).not.toMatch(/#[0-9a-f]{3,8}\b/i)
    expect(css).not.toMatch(/rgba?\(/i)
    const used = [...css.matchAll(/var\((--[-\w]+)/g)].map((m) => m[1])
    expect(used.length).toBeGreaterThan(10)
    for (const name of used) expect(tokens.has(name), `${name} is not defined in tokens.css`).toBe(true)
  })

  it('every selector is .nativeBase followed only by :where(...) groups, one of them the class-less test', () => {
    // Split each rule prelude on top-level commas so a second, unscoped selector in a list cannot hide.
    const preludes = [...css.matchAll(/([^{}]+)\{/g)].map((m) => m[1].replace(/\s+/g, ' ').trim())
    const parts = preludes.flatMap(splitTopLevel)
    expect(parts.length).toBe(preludes.length)
    for (const part of parts) {
      expect(part, part).toMatch(/^\.nativeBase :where\(/)
      const groups = whereGroups(part.slice('.nativeBase '.length))
      expect(groups, `${part}: something outside :where adds weight`).not.toBeNull()
      expect(groups!.some((g) => g.startsWith(':not([class])')), part).toBe(true)
    }
  })

  it('no rule styles checkbox, radio, file, range, colour or hidden inputs', () => {
    const preludes = [...css.matchAll(/([^{}]+)\{/g)].map((m) => m[1].replace(/\s+/g, ' ').trim())
    for (const prelude of preludes) {
      const elements = splitTopLevel(whereGroups(prelude.slice('.nativeBase '.length))![0])
      for (const element of elements.filter((e) => e === 'input' || e.startsWith('input:'))) {
        for (const excluded of ['checkbox', 'radio', 'file', 'range', 'color', 'hidden']) {
          expect(element, prelude).toContain(`[type='${excluded}']`)
        }
      }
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

  it('gives class-less links the accent colour, visited included, and class-less headings descending sizes', () => {
    const rule = (selector: string) => {
      const match = [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)].find((m) => m[1].replace(/\s+/g, ' ').trim() === selector)
      expect(match, selector).toBeDefined()
      return match![2]
    }
    expect(rule('.nativeBase :where(a[href]):where(:not([class]))')).toContain('var(--goy-ds-color-accent-text)')
    expect(rule('.nativeBase :where(a[href]):where(:not([class]):visited)')).toContain('var(--goy-ds-color-accent-text)')
    const size = (level: string) => rule(`.nativeBase :where(${level}):where(:not([class]))`).match(/font-size:\s*var\((--[-\w]+)\)/)![1]
    expect([size('h1'), size('h2'), size('h3')]).toEqual(['--goy-ds-font-size-h1', '--goy-ds-font-size-h2', '--goy-ds-font-size-h3'])
    const rem = (name: string) => Number(tokenCss.match(new RegExp(`${name}:\\s*([\\d.]+)rem`))![1])
    expect(rem('--goy-ds-font-size-h1')).toBeGreaterThan(rem('--goy-ds-font-size-h2'))
    expect(rem('--goy-ds-font-size-h2')).toBeGreaterThan(rem('--goy-ds-font-size-h3'))
  })

  it('the shell puts it on the main content area', () => {
    expect(shell).toContain('className={`${styles.main} ${nativeStyles.nativeBase}`}')
  })
})
