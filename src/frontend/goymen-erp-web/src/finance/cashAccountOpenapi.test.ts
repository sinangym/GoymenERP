/**
 * E-18: the cash account master screen is bound to the REAL HTTP contract — the routes it calls, the bodies it sends
 * and the members it decodes are pinned to the canonical OpenAPI document (`contracts/openapi/goymen-erp-v1.json`).
 * Not a live call.
 */

import { describe, expect, it } from 'vitest'
import {
  CASH_ACCOUNT_CANDIDATE_KEYS,
  CASH_ACCOUNT_COMMAND_RESULT_KEYS,
  CASH_ACCOUNT_ITEM_KEYS,
  CASH_ACCOUNT_PAGE_KEYS,
  CASH_ACCOUNT_STATE_CHANGES,
  CASH_ACCOUNT_STATUSES,
  CASH_ACCOUNT_VIEW_KEYS,
} from './cashAccountContract'
import {
  CASH_ACCOUNT_CURRENCY_CANDIDATES_PATH,
  CASH_ACCOUNT_MASTER_PATH,
  cashAccountCommandPath,
  type CashAccountCommand,
} from './cashAccountHttp'
import { caId } from './cashAccountFixtures'

interface Schema {
  readonly properties?: Record<string, unknown>
  readonly required?: readonly string[]
  readonly enum?: readonly (string | null)[]
}

interface Operation {
  readonly parameters?: readonly { readonly name: string; readonly in: string; readonly required?: boolean }[]
  readonly requestBody?: { readonly content?: { readonly 'application/json'?: { readonly schema?: { readonly $ref?: string } } } }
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

const ACCOUNT = caId(7)

function template(builtPath: string): string {
  return `/api/v1${builtPath}`.replace(ACCOUNT, '{accountId}')
}

function operation(method: 'get' | 'post', builtPath: string): Operation {
  const found = document.paths[template(builtPath)]?.[method]
  if (found === undefined) throw new Error(`OpenAPI has no ${method.toUpperCase()} ${template(builtPath)}`)
  return found
}

const ref = (name: string) => `#/components/schemas/${name}`
const members = (name: string) => Object.keys(document.components.schemas[name]?.properties ?? {}).sort()
const required = (name: string) => [...(document.components.schemas[name]?.required ?? [])].sort()
const sorted = (keys: readonly string[]) => [...keys].sort()

const COMMANDS: readonly CashAccountCommand[] = [
  { operation: 'propose', body: { displayName: 'Merkez kasa', currencyId: caId(9) } },
  { operation: 'passivation', accountId: ACCOUNT, body: { expectedVersion: '3' } },
  { operation: 'reactivation', accountId: ACCOUNT, body: { expectedVersion: '3' } },
]

describe('cash account client ↔ canonical OpenAPI', () => {
  it('reads only the routes the backend declares, decoding their exact schemas', () => {
    expect(operation('get', CASH_ACCOUNT_MASTER_PATH).responses?.['200']?.content?.['application/json']?.schema?.$ref)
      .toBe(ref('CashAccountMasterPage'))
    expect(operation('get', CASH_ACCOUNT_CURRENCY_CANDIDATES_PATH).responses?.['200']?.content?.['application/json']
      ?.schema?.$ref).toBe(ref('CashAccountCurrencyCandidates'))
  })

  it('sends each command to its declared route with the declared body and the Idempotency-Key header', () => {
    const bodies: Record<CashAccountCommand['operation'], string> = {
      propose: 'CashAccountProposeRequest',
      passivation: 'CashAccountStateChangeBody',
      reactivation: 'CashAccountStateChangeBody',
    }
    for (const command of COMMANDS) {
      const declared = operation('post', cashAccountCommandPath(command))
      expect(declared.requestBody?.content?.['application/json']?.schema?.$ref).toBe(ref(bodies[command.operation]))
      expect(sorted(Object.keys(command.body))).toEqual(members(bodies[command.operation]))
      expect(sorted(Object.keys(command.body))).toEqual(required(bodies[command.operation]))
      expect(declared.parameters?.some((p) => p.in === 'header' && p.name === 'Idempotency-Key')).toBe(true)
      for (const status of ['200', '409', '422']) {
        expect(declared.responses?.[status]?.content?.['application/json']?.schema?.$ref).toBe(ref('CashAccountCommandResult'))
      }
    }
  })

  it('decodes exactly the declared members of every response schema', () => {
    expect(sorted(CASH_ACCOUNT_PAGE_KEYS)).toEqual(members('CashAccountMasterPage'))
    expect(sorted(CASH_ACCOUNT_PAGE_KEYS)).toEqual(members('CashAccountCurrencyCandidates'))
    expect(sorted(CASH_ACCOUNT_ITEM_KEYS)).toEqual(members('CashAccountMasterItem'))
    expect(sorted(CASH_ACCOUNT_ITEM_KEYS)).toEqual(required('CashAccountMasterItem'))
    expect(sorted(CASH_ACCOUNT_VIEW_KEYS)).toEqual(members('CashAccountView'))
    expect(sorted(CASH_ACCOUNT_VIEW_KEYS)).toEqual(required('CashAccountView'))
    expect(sorted(CASH_ACCOUNT_CANDIDATE_KEYS)).toEqual(members('CashAccountCurrencyCandidate'))
    expect(sorted(CASH_ACCOUNT_COMMAND_RESULT_KEYS)).toEqual(members('CashAccountCommandResult'))
    expect(sorted(CASH_ACCOUNT_STATUSES)).toEqual(sorted((document.components.schemas.CashAccountStatus.enum ?? [])
      .filter((value): value is string => value !== null)))
    expect(sorted(CASH_ACCOUNT_STATE_CHANGES)).toEqual(sorted((document.components.schemas.CashAccountStateChange.enum ?? [])
      .filter((value): value is string => value !== null)))
  })
})
