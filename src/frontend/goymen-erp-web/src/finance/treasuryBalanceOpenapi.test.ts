/**
 * H-2 (FNS-D204): the treasury desk's balance read is bound to the REAL HTTP contract — the route it calls, its query
 * and the members it decodes are pinned to the canonical OpenAPI document (`contracts/openapi/goymen-erp-v1.json`).
 * Not a live call.
 */

import { describe, expect, it } from 'vitest'
import { TREASURY_ACCOUNT_KINDS_WIRE, TREASURY_BALANCE_KEYS } from './treasuryBalanceContract'
import { treasuryBalancePath } from './treasuryBalanceHttp'

interface Schema {
  readonly properties?: Record<string, unknown>
  readonly required?: readonly string[]
  readonly enum?: readonly (string | null)[]
}

interface Operation {
  readonly parameters?: readonly { readonly name: string; readonly in: string; readonly required?: boolean }[]
  readonly responses?: Record<string, { readonly content?: Record<string, { readonly schema?: { readonly $ref?: string } }> }>
}

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
const document = JSON.parse(
  fs.readFileSync(path.resolve(nodeProcess.cwd(), '../../../contracts/openapi/goymen-erp-v1.json'), 'utf8'),
) as {
  readonly paths: Record<string, Record<string, Operation>>
  readonly components: { readonly schemas: Record<string, Schema> }
}

const ACCOUNT = 'bbbbbbbb-0000-4000-8000-000000000007'
const TEMPLATE = '/api/v1/finance/treasury-balances/{kind}/{accountId}'
const sorted = (keys: readonly string[]) => [...keys].sort()

describe('treasury balance client ↔ canonical OpenAPI', () => {
  it('reads the declared GET route with its kind, account and optional throughDate', () => {
    for (const kind of ['bank', 'cash'] as const) {
      const built = treasuryBalancePath({ kind, accountId: ACCOUNT, throughDate: '2026-12-14' })
      expect(`/api/v1${built}`).toBe(`/api/v1/finance/treasury-balances/${kind}/${ACCOUNT}?throughDate=2026-12-14`)
      expect(`/api/v1${built.split('?')[0]}`.replace(`/${kind}/`, '/{kind}/').replace(ACCOUNT, '{accountId}')).toBe(TEMPLATE)
    }
    const operation = document.paths[TEMPLATE]?.get
    expect(operation).toBeDefined()
    expect(operation?.responses?.['200']?.content?.['application/json']?.schema?.$ref)
      .toBe('#/components/schemas/FinanceTreasuryBalanceResponseV1')
    const parameters = operation?.parameters ?? []
    expect(parameters.find((p) => p.name === 'kind')).toMatchObject({ in: 'path', required: true })
    expect(parameters.find((p) => p.name === 'accountId')).toMatchObject({ in: 'path', required: true })
    expect(parameters.find((p) => p.name === 'throughDate')?.in).toBe('query')
    expect(parameters.find((p) => p.name === 'throughDate')?.required).not.toBe(true)
    for (const status of ['403', '404', '503']) expect(operation?.responses?.[status]).toBeDefined()
  })

  it('decodes exactly the declared members and kinds', () => {
    const schema = document.components.schemas.FinanceTreasuryBalanceResponseV1
    expect(sorted(TREASURY_BALANCE_KEYS)).toEqual(sorted(Object.keys(schema?.properties ?? {})))
    expect(sorted(TREASURY_BALANCE_KEYS)).toEqual(sorted(schema?.required ?? []))
    expect(sorted(TREASURY_ACCOUNT_KINDS_WIRE)).toEqual(sorted((document.components.schemas.FinanceTreasuryAccountKindV1
      ?.enum ?? []).filter((value): value is string => value !== null)))
  })
})
