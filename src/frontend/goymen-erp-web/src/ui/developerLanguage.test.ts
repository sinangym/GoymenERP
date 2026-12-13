/**
 * Screen review G2: screen text speaks the user's language. Terms that only make sense to the
 * people who built the client ("istemci sözleşmesi", "oturum bağlayıcısı") are not shown; the text
 * says what the user can do instead (refresh the page, sign in again). Test files are not screen text.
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
const sources = fs.readdirSync(root, { recursive: true })
  .filter((name) => /\.(ts|tsx)$/.test(name) && !/\.test\.tsx?$/.test(name) && !/Testing\.tsx?$/.test(name))

const DEVELOPER_TERMS = [/istemci sözleşme/i, /oturum bağlayıcı/i, /Uyumlu istemci/i, /uyumluluğu/i]

describe('Screen text has no developer terms (G2)', () => {
  it('finds the screen sources', () => {
    expect(sources.length).toBeGreaterThan(100)
  })

  it('no screen source names the client contract, its compatibility or the session binder', () => {
    const offenders = sources.flatMap((name) => {
      const text = fs.readFileSync(path.resolve(root, name), 'utf8')
      return DEVELOPER_TERMS.filter((term) => term.test(text)).map((term) => `${name}: ${term.source}`)
    })
    expect(offenders).toEqual([])
  })
})
