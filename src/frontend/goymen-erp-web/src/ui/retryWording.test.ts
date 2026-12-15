/**
 * Sinan 7708216129 (2): retry and duplicate-request texts do not speak of an "anahtar" (the
 * idempotency key). They say what the user does instead: use the retry button on this screen, do
 * not resend the form, do not refresh the page, so the work is not saved twice. The change goes
 * module by module; a module joins CLEARED_MODULES in the PR that rewrites its texts. Behaviour is
 * unchanged: the same key is still kept and resent. Test files are not screen text.
 */
import { describe, expect, it } from 'vitest'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as {
  readFileSync(path: string, encoding: 'utf8'): string
  readdirSync(path: string, options: { recursive: true }): string[]
}
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }

const root = path.resolve(nodeProcess.cwd(), 'src')
const CLEARED_MODULES = ['cari', 'inventory', 'manufacturing', 'settings', 'logistics', 'organization', 'product', 'work', 'accounting', 'ai', 'documents', 'reporting', 'purchasing', 'sales', 'finance'] as const
const KEY_WORD = /anahtar/i
/** Domain terms that use the word for something else (account mapping keys, the bank key of a statement import), not the idempotency key. */
const OTHER_MEANINGS = /eşleme anahtar|banka anahtar/gi

const screenSources = (module: string) => fs.readdirSync(path.resolve(root, module), { recursive: true })
  .filter((name) => /\.(ts|tsx)$/.test(name) && !/\.test\.tsx?$/.test(name) && !/Testing\.tsx?$/.test(name))

describe('Retry texts name the button, not the key (7708216129)', () => {
  it.each(CLEARED_MODULES)('finds the %s screen sources', (module) => {
    expect(screenSources(module).length).toBeGreaterThan(5)
  })

  it.each(CLEARED_MODULES)('no %s screen source says "anahtar"', (module) => {
    const offenders = screenSources(module).flatMap((name) =>
      fs.readFileSync(path.resolve(root, module, name), 'utf8').split('\n')
        .flatMap((line, index) => (KEY_WORD.test(line.replace(OTHER_MEANINGS, '')) ? [`${module}/${name}:${index + 1}`] : [])))
    expect(offenders).toEqual([])
  })
})
