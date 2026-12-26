/**
 * Birleşim koruması (Peşin Adım 1 + 2A): the credit panel decoder knows exactly the fields the published contract
 * (`contracts/openapi/goymen-erp-v1.json`, generated from the server's `PartyCreditPanelView`) declares — both
 * `workingTerms` (Peşin müşteri kuralı) and `pendingCashReceipts` (2A), in the server's order. A server answer is built
 * from the generated schema itself (no hand-written fixture), so a field the server adds or drops makes this test red
 * before the screen says "Beklenmeyen yanıt". SENTETIK.
 */
import { describe, expect, it } from 'vitest'
import { CREDIT_PANEL_VIEW_FIELDS, decodeCreditPanel } from './CreditPanelContract'

interface Schema {
  readonly $ref?: string
  readonly type?: string | readonly string[]
  readonly format?: string
  readonly required?: readonly string[]
  readonly properties?: Record<string, Schema>
  readonly items?: Schema
  readonly enum?: readonly (string | null)[]
  readonly oneOf?: readonly Schema[]
}

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
const document = JSON.parse(
  fs.readFileSync(path.resolve(nodeProcess.cwd(), '../../../contracts/openapi/goymen-erp-v1.json'), 'utf8'),
) as {
  readonly paths: Record<string, Record<string, { readonly responses: Record<string, { readonly content?: Record<string, { readonly schema?: Schema }> }> }>>
  readonly components: { readonly schemas: Record<string, Schema> }
}

const ROUTE = '/api/v1/finance/party-credit-panel/parties/{partyId}/accounts/{companyAccountId}'
const COMPANY = '11111111-1111-4111-8111-111111111111'
const PARTY = '22222222-2222-4222-8222-222222222222'
const ACCOUNT = '33333333-3333-4333-8333-333333333333'
const TRY = '44444444-4444-4444-8444-444444444444'

function schema(name: string): Schema {
  const found = document.components.schemas[name]
  if (found === undefined) throw new Error(`OpenAPI schema ${name} is missing`)
  return found
}

const refName = (ref: string) => ref.replace('#/components/schemas/', '')

/** The server's Available answer for a figure / the working terms, shaped by the generated schema's own field list. */
function figureFromSchema(name: string): Record<string, unknown> {
  const fields = Object.keys(schema(name).properties ?? {})
  const values: Record<string, unknown> = {
    state: 'Available',
    amounts: [{ currencyId: TRY, amount: '100000' }],
    reasonCode: null,
    terms: 'Cash',
    revision: '1',
  }
  return Object.fromEntries(fields.map(field => {
    if (!(field in values)) throw new Error(`${name}.${field} has no synthetic value`)
    return [field, values[field]]
  }))
}

function serverAnswer(): Record<string, unknown> {
  const view = schema('PartyCreditPanelView')
  const answer: Record<string, unknown> = {}
  for (const [field, property] of Object.entries(view.properties ?? {})) {
    if (field === 'companyId') answer[field] = COMPANY
    else if (field === 'partyId') answer[field] = PARTY
    else if (field === 'companyAccountId') answer[field] = ACCOUNT
    else if (field === 'asOf') answer[field] = '2026-12-22'
    else if (property.$ref !== undefined) answer[field] = figureFromSchema(refName(property.$ref))
    else throw new Error(`PartyCreditPanelView.${field} has no synthetic value`)
  }
  return answer
}

describe('credit panel decoder ↔ generated OpenAPI (Peşin Adım 1 + 2A birleşimi)', () => {
  it('the panel route answers PartyCreditPanelView', () => {
    const ok = document.paths[ROUTE]?.get?.responses['200']?.content?.['application/json']?.schema
    expect(ok?.$ref).toBe('#/components/schemas/PartyCreditPanelView')
  })

  it('the decoder field list is the schema field list, in the server order', () => {
    const view = schema('PartyCreditPanelView')
    expect(view.required).toEqual([...CREDIT_PANEL_VIEW_FIELDS])
    expect(Object.keys(view.properties ?? {}).sort()).toEqual([...CREDIT_PANEL_VIEW_FIELDS].sort())
    expect(CREDIT_PANEL_VIEW_FIELDS).toContain('workingTerms')
    expect(CREDIT_PANEL_VIEW_FIELDS).toContain('pendingCashReceipts')
  })

  it('decodes an answer with exactly the schema fields and refuses one missing workingTerms or pendingCashReceipts', () => {
    const answer = serverAnswer()
    const decoded = decodeCreditPanel(answer, COMPANY, PARTY, ACCOUNT)
    expect(decoded.ok).toBe(true)
    if (!decoded.ok) return
    expect(decoded.value.workingTerms).toEqual({ state: 'Available', terms: 'Cash', revision: '1', reasonCode: null })
    expect(decoded.value.pendingCashReceipts).toEqual(
      { state: 'Available', amounts: [{ currencyId: TRY, amount: '100000' }], reasonCode: null })
    const { workingTerms: _terms, ...withoutTerms } = answer
    expect(decodeCreditPanel(withoutTerms, COMPANY, PARTY, ACCOUNT).ok).toBe(false)
    const { pendingCashReceipts: _pending, ...withoutPending } = answer
    expect(decodeCreditPanel(withoutPending, COMPANY, PARTY, ACCOUNT).ok).toBe(false)
  })
})
