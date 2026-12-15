/**
 * H-3 (FNS-D204): the daily report read is bound to the REAL HTTP contract — the route it calls, its query and the members
 * and enums it decodes are pinned to the canonical OpenAPI document (`contracts/openapi/goymen-erp-v1.json`). Not a live call.
 */

import { describe, expect, it } from 'vitest'
import {
  DAILY_TREASURY_ACCOUNT_KEYS,
  DAILY_TREASURY_MOVEMENT_DIRECTIONS,
  DAILY_TREASURY_MOVEMENT_KEYS,
  DAILY_TREASURY_MOVEMENT_SOURCES,
  DAILY_TREASURY_REPORT_KEYS,
  DAILY_TREASURY_TOTAL_KEYS,
} from './dailyTreasuryReportContract'
import { dailyTreasuryReportPath } from './dailyTreasuryReportHttp'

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

const TEMPLATE = '/api/v1/finance/daily-treasury-report'
const sorted = (keys: readonly string[]) => [...keys].sort()
const members = (name: string) => {
  const schema = document.components.schemas[name]
  return { properties: sorted(Object.keys(schema?.properties ?? {})), required: sorted(schema?.required ?? []) }
}
const enumOf = (name: string) =>
  sorted((document.components.schemas[name]?.enum ?? []).filter((value): value is string => value !== null))

describe('daily treasury report client ↔ canonical OpenAPI', () => {
  it('reads the declared GET route with its optional businessDate', () => {
    expect(`/api/v1${dailyTreasuryReportPath(null)}`).toBe(TEMPLATE)
    expect(`/api/v1${dailyTreasuryReportPath('2026-12-14')}`).toBe(`${TEMPLATE}?businessDate=2026-12-14`)
    const operation = document.paths[TEMPLATE]?.get
    expect(operation).toBeDefined()
    expect(operation?.responses?.['200']?.content?.['application/json']?.schema?.$ref)
      .toBe('#/components/schemas/FinanceDailyTreasuryReportV1')
    const businessDate = (operation?.parameters ?? []).find((p) => p.name === 'businessDate')
    expect(businessDate?.in).toBe('query')
    expect(businessDate?.required).not.toBe(true)
    for (const status of ['400', '403', '422', '503']) expect(operation?.responses?.[status]).toBeDefined()
  })

  it('decodes exactly the declared members and enums', () => {
    for (const [schema, keys] of [
      ['FinanceDailyTreasuryReportV1', DAILY_TREASURY_REPORT_KEYS],
      ['FinanceDailyTreasuryAccountV1', DAILY_TREASURY_ACCOUNT_KEYS],
      ['FinanceDailyTreasuryMovementV1', DAILY_TREASURY_MOVEMENT_KEYS],
      ['FinanceDailyTreasuryTotalV1', DAILY_TREASURY_TOTAL_KEYS],
    ] as const) {
      expect(members(schema).properties, schema).toEqual(sorted(keys))
      expect(members(schema).required, schema).toEqual(sorted(keys))
    }
    expect(enumOf('FinanceDailyTreasuryMovementSourceV1')).toEqual(sorted(DAILY_TREASURY_MOVEMENT_SOURCES))
    expect(enumOf('FinanceDailyTreasuryMovementDirectionV1')).toEqual(sorted(DAILY_TREASURY_MOVEMENT_DIRECTIONS))
  })
})
