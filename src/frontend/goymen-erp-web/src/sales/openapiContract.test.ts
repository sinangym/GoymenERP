/**
 * TEK-08: the Sales screens are bound to the REAL HTTP contract, not only to the pinned examples.
 *
 * The component tests drive the pinned JSON examples in ./examples through the strict decoders. This file pins those
 * examples, the request bodies this module sends and every route it calls to the canonical OpenAPI document the backend
 * CI regenerates (`contracts/openapi/goymen-erp-v1.json`, drift-checked on every PR). A backend rename, a new required
 * member or a moved route turns this red here instead of the screen silently decoding nothing.
 *
 * WHAT THIS IS NOT: a live call. The real round trip is the `s04` browser suite. The Manufacturing lane's
 * `openapiContract.test.ts` is the pattern.
 */

import { describe, expect, it } from 'vitest'
import contactInformationResponse from './examples/contact-information-response.json'
import createRequest from './examples/create-request.json'
import createResponse from './examples/create-response.json'
import currenciesResponse from './examples/currencies-response.json'
import detailResponse from './examples/detail-response.json'
import listResponse from './examples/list-response.json'
import revisionsResponse from './examples/revisions-response.json'
import statusResponse from './examples/status-response.json'
import totalsResponse from './examples/totals-response.json'
import riskCheckResponse from './examples/risk-check-response.json'
import {
  SALES_REFERENCE_SALES_OWNERS_PATH,
  salesDraftHeaderPath,
  salesDraftHeaderRevisionPath,
  type HeaderRevisionRequest,
} from './headerRevision'
import {
  SALES_DRAFT_PATH,
  salesDraftCancellationImpactPath,
  salesDraftCancellationPath,
  salesDraftCommandPath,
  salesDraftCommercialRevisionPath,
  salesDraftDeliveryProgressPath,
  salesDraftDeliverySchedulePath,
  salesDraftDeliverySchedulesPath,
  salesDraftDetailPath,
  salesDraftLineClosurePath,
  salesDraftSourcePlanPath,
  salesDraftLoadingProgressPath,
  salesDraftPriceFloorExceptionApprovalPath,
  salesDraftQuantityRevisionPath,
  salesDraftRevisionsPath,
  type DraftStateCommand,
} from './contract'
import {
  SALES_REFERENCE_ACCOUNTS_PATH,
  SALES_REFERENCE_CONTACT_INFORMATION_PATH,
  SALES_REFERENCE_CURRENCIES_PATH,
  SALES_REFERENCE_PRODUCTS_PATH,
} from './api'
import { salesDraftLinePriceReferencesPath, salesDraftLinePricingPath } from './linePricing'
import { salesDraftPdfPath } from './orderPdf'
import { salesDraftStatusPath } from './orderStatus'
import { salesDraftTotalsPath } from './orderTotals'
import { salesDraftRiskCheckPath } from './riskCheck'
import { validateOrderDraft, type OrderDraftFormValues, type OrderDraftOptions } from './orderDraftForm'
import {
  REMAINDER_KIND,
  remainderChangesPath,
  remainderDecisionPath,
  type RemainderChangeRequest,
  type RemainderDecisionRequest,
} from './remainderChange'

interface Schema {
  readonly properties?: Record<string, unknown>
  readonly required?: readonly string[]
}

interface Operation {
  readonly requestBody?: { readonly content?: { readonly 'application/json'?: { readonly schema?: { readonly $ref?: string } } } }
  readonly responses?: Record<string, { readonly content?: { readonly 'application/json'?: { readonly schema?: unknown } } }>
}

/**
 * Read with Node's own `fs` (the test runner's process), not through a module import: the canonical document lives at the
 * repository root, outside the web package Vite serves. Vitest runs from the web package.
 */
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

const API_PREFIX = '/api/v1'
const REF_PREFIX = '#/components/schemas/'

function schema(name: string): Schema {
  const found = document.components.schemas[name]
  if (found === undefined) throw new Error(`OpenAPI has no schema ${name}`)
  return found
}

/** A route the client builds, turned back into the template OpenAPI names (`{id}`, `{lineId}`, `{changeNo}`). */
function template(builtPath: string): string {
  return `${API_PREFIX}${builtPath}`
    .replace(/\/ID(?=\/|$)/g, '/{id}')
    .replace(/\/LINE(?=\/|$)/g, '/{lineId}')
    .replace(/\/7(?=\/|$)/g, '/{changeNo}')
}

function operation(method: 'get' | 'post', builtPath: string): Operation {
  const route = template(builtPath)
  const found = document.paths[route]?.[method]
  if (found === undefined) throw new Error(`OpenAPI has no ${method.toUpperCase()} ${route}`)
  return found
}

function requestSchema(builtPath: string): string {
  const reference = operation('post', builtPath).requestBody?.content?.['application/json']?.schema?.$ref
  if (reference === undefined || !reference.startsWith(REF_PREFIX)) throw new Error(`POST ${template(builtPath)} has no component body`)
  return reference.slice(REF_PREFIX.length)
}

/** Every member the example carries is declared, and every member the schema requires is in the example. */
function expectFits(example: object, schemaName: string): void {
  const declared = Object.keys(schema(schemaName).properties ?? {})
  const keys = Object.keys(example)
  expect(keys.filter((key) => !declared.includes(key)), `${schemaName}: undeclared members`).toEqual([])
  expect((schema(schemaName).required ?? []).filter((key) => !keys.includes(key)), `${schemaName}: missing required members`).toEqual([])
}

const COMMANDS: readonly DraftStateCommand[] = ['submission', 'approval', 'rejection', 'withdrawal', 'customer-acceptance']

describe('Sales client ↔ canonical OpenAPI', () => {
  it('calls only routes the backend declares, with the method it uses', () => {
    const reads = [
      SALES_DRAFT_PATH,
      salesDraftDetailPath('ID'),
      salesDraftRevisionsPath('ID'),
      salesDraftDeliverySchedulesPath('ID'),
      salesDraftDeliveryProgressPath('ID'),
      salesDraftLoadingProgressPath('ID'),
      salesDraftStatusPath('ID'),
      salesDraftTotalsPath('ID'),
      // MOD-01 / API-06: the customer risk card.
      salesDraftRiskCheckPath('ID'),
      salesDraftCancellationImpactPath('ID'),
      salesDraftCancellationPath('ID'),
      salesDraftLinePricingPath('ID'),
      salesDraftLinePriceReferencesPath('ID', 'LINE'),
      remainderChangesPath('ID'),
      salesDraftPdfPath('ID'),
      SALES_REFERENCE_ACCOUNTS_PATH,
      SALES_REFERENCE_CURRENCIES_PATH,
      SALES_REFERENCE_CONTACT_INFORMATION_PATH,
      SALES_REFERENCE_PRODUCTS_PATH,
      // API-04: the revisable header and the SAT-D27 sales-owner list.
      salesDraftHeaderPath('ID'),
      SALES_REFERENCE_SALES_OWNERS_PATH,
      // API-11: the order's source plan.
      salesDraftSourcePlanPath('ID'),
    ]
    const writes = [
      SALES_DRAFT_PATH,
      salesDraftCommercialRevisionPath('ID'),
      salesDraftPriceFloorExceptionApprovalPath('ID'),
      salesDraftQuantityRevisionPath('ID'),
      salesDraftHeaderRevisionPath('ID'),
      salesDraftDeliverySchedulePath('ID'),
      salesDraftCancellationPath('ID'),
      salesDraftLineClosurePath('ID'),
      salesDraftSourcePlanPath('ID'),
      remainderChangesPath('ID'),
      remainderDecisionPath('ID', 7, 'approval'),
      remainderDecisionPath('ID', 7, 'rejection'),
      ...COMMANDS.map((command) => salesDraftCommandPath('ID', command)),
    ]
    for (const route of reads) expect(() => operation('get', route), route).not.toThrow()
    for (const route of writes) expect(() => operation('post', route), route).not.toThrow()
  })

  it('sends each command body as the component schema the backend reads', () => {
    expect(requestSchema(SALES_DRAFT_PATH)).toBe('CreateSalesOrderDraftRequest')
    expectFits(createRequest, 'CreateSalesOrderDraftRequest')
    expect(requestSchema(salesDraftCancellationPath('ID'))).toBe('SalesDraftCancelRequest')
    expectFits({ expectedVersion: '4', reason: 'r', impactToken: 'a'.repeat(64) }, 'SalesDraftCancelRequest')
    expect(requestSchema(salesDraftQuantityRevisionPath('ID'))).toBe('SalesDraftQuantityRevisionRequest')
    // API-04: the whole header as the client sends it, every member present.
    expect(requestSchema(salesDraftHeaderRevisionPath('ID'))).toBe('SalesDraftHeaderRevisionRequest')
    const header: HeaderRevisionRequest = {
      expectedVersion: '4', reason: 'r', partyId: 'p', companyAccountId: 'a', currencyId: 'c', deliveryAddress: null, contact: null,
      salesOwnerUserId: null, dueTerms: { instalments: [{ sequenceNo: 1, basis: 'ShipmentDate', daysAfter: 30, sharePercent: '100' }] },
    }
    expectFits(header, 'SalesDraftHeaderRevisionRequest')
    expectFits(header.dueTerms!.instalments[0]!, 'SalesDueInstalmentV1')
    expect(requestSchema(salesDraftDeliverySchedulePath('ID'))).toBe('SalesDraftDeliveryScheduleRequest')
    expect(requestSchema(salesDraftCommercialRevisionPath('ID'))).toBe('SalesDraftCommercialRevisionRequest')
    expect(requestSchema(salesDraftPriceFloorExceptionApprovalPath('ID'))).toBe('SalesDraftPriceFloorExceptionApprovalRequest')
    expectFits({ expectedVersion: '3', lines: [] }, 'SalesDraftPriceFloorExceptionApprovalRequest')
    // SAT-D17: the line closure's strict body — no reason member (SAT-D215).
    expect(requestSchema(salesDraftLineClosurePath('ID'))).toBe('SalesDraftLineClosureRequest')
    expectFits({ expectedVersion: '4', lineId: '66666666-6666-6666-6666-666666666666', shipped: '980' }, 'SalesDraftLineClosureRequest')
    expect(requestSchema(salesDraftSourcePlanPath('ID'))).toBe('SalesDraftSourcePlanRequest')
    expectFits(
      {
        expectedVersion: '4',
        confirmLinkedSupply: true,
        lines: [{ lineId: '66666666-6666-6666-6666-666666666666', production: '600', purchasing: '0', subcontract: '0' }],
      },
      'SalesDraftSourcePlanRequest',
    )
    expect(requestSchema(remainderChangesPath('ID'))).toBe('SalesDraftRemainderChangeRequest')
    expect(requestSchema(remainderDecisionPath('ID', 7, 'approval'))).toBe('SalesDraftRemainderDecisionRequest')
    expect(requestSchema(remainderDecisionPath('ID', 7, 'rejection'))).toBe('SalesDraftRemainderDecisionRequest')
    // The remainder-change and decision bodies are typed as the client sends them, so a drift on either side fails here.
    const revise: RemainderChangeRequest = { expectedVersion: '5', lineId: 'LINE', kind: REMAINDER_KIND.revise, quantity: '12.5', reason: 'r' }
    const cancel: RemainderChangeRequest = { expectedVersion: '5', lineId: 'LINE', kind: REMAINDER_KIND.cancel, quantity: null, reason: 'r' }
    expectFits(revise, 'SalesDraftRemainderChangeRequest')
    expectFits(cancel, 'SalesDraftRemainderChangeRequest')
    const approval: RemainderDecisionRequest = { expectedVersion: '6', reason: null }
    const rejection: RemainderDecisionRequest = { expectedVersion: '6', reason: 'r' }
    expectFits(approval, 'SalesDraftRemainderDecisionRequest')
    expectFits(rejection, 'SalesDraftRemainderDecisionRequest')
    for (const command of COMMANDS) {
      expect(requestSchema(salesDraftCommandPath('ID', command)), command).toBe('SalesDraftStateCommandRequest')
    }
    expectFits({ expectedVersion: '4' }, 'SalesDraftStateCommandRequest')
    expectFits({ expectedVersion: '4', reason: 'r' }, 'SalesDraftStateCommandRequest')
  })

  it('UI-14: the create body the form builds WITH line prices fits the create and line schemas the backend reads', () => {
    const example = createRequest.lines[0]
    const options: OrderDraftOptions = {
      accounts: [{ partyId: createRequest.partyId, companyAccountId: createRequest.companyAccountId, label: 'Cari' }],
      currencies: [{ currencyId: createRequest.currencyId, label: 'TRY' }],
      products: [{
        productId: example.productId, productVersion: example.expectedProductVersion, code: 'P', name: 'P', label: 'P',
        orderUnits: [{ unitId: example.orderUnitId, code: 'kg', label: 'kg', profileId: example.orderUnitId, profileVersion: '1' }],
      }],
    }
    const values: OrderDraftFormValues = {
      partyId: createRequest.partyId, companyAccountId: createRequest.companyAccountId, businessDate: createRequest.businessDate,
      currencyId: createRequest.currencyId, requestedDeliveryDate: '', note: '', deliveryAddressId: '', contactId: '',
      // SAT-D123: a mixed plan typed at create — the create body carries it as `SalesDueTermsV1`.
      instalments: [
        { key: 'r1', basis: 'OrderDate', daysAfter: '30', sharePercent: '40' },
        { key: 'r2', basis: 'ShipmentDate', daysAfter: '60', sharePercent: '60' },
      ],
      lines: [{
        lineId: example.lineId, productId: example.productId, quantityText: example.quantity, orderUnitId: example.orderUnitId,
        requestedDeliveryDate: '', note: '', slices: null,
        unitPriceText: '1250,5', priceUnitId: example.orderUnitId, discountPercentText: '12,5', certificateRequest: 'NotSpecified',
      }],
    }
    const built = validateOrderDraft(values, options, null, true)
    expect(built.ok).toBe(true)
    if (!built.ok) return
    expectFits(built.payload, 'CreateSalesOrderDraftRequest')
    for (const line of [...built.payload.lines, ...createRequest.lines]) expectFits(line, 'SalesOrderDraftLineRequest')
    // The three price members are declared as nullable decimal TEXT and a uuid — never a JSON number.
    const line = schema('SalesOrderDraftLineRequest').properties as Record<string, { readonly type?: readonly string[]; readonly format?: string }>
    expect(line.unitPrice.type).toEqual(['null', 'string'])
    expect(line.discountPercent.type).toEqual(['null', 'string'])
    expect([line.priceUnitId.type, line.priceUnitId.format]).toEqual([['null', 'string'], 'uuid'])
    expect(built.payload.lines[0]).toMatchObject({ unitPrice: '1250.5', priceUnitId: example.orderUnitId, discountPercent: '12.5' })
    expectFits(built.payload.dueTerms!, 'SalesDueTermsV1')
    for (const instalment of built.payload.dueTerms!.instalments) expectFits(instalment, 'SalesDueInstalmentV1')
    const dueTerms = schema('CreateSalesOrderDraftRequest').properties as Record<string, { readonly oneOf?: readonly { readonly $ref?: string }[] }>
    expect(dueTerms.dueTerms.oneOf?.map((entry) => entry.$ref ?? null)).toEqual([null, '#/components/schemas/SalesDueTermsV1'])
  })

  it('pins every example the component tests decode to the schema the server answers with', () => {
    expectFits(detailResponse, 'SalesOrderDraftDetailView')
    expectFits(detailResponse.draft, 'SalesOrderDraftSummaryView')
    expectFits(detailResponse.approval, 'SalesDraftApprovalV1')
    expectFits(detailResponse.customerAcceptance, 'SalesDraftCustomerAcceptanceV1')
    for (const line of detailResponse.lines) expectFits(line, 'SalesOrderDraftLineDetail')
    expectFits(createResponse, 'SalesOrderDraftResponse')
    expectFits(listResponse, 'SalesOrderDraftListResponse')
    for (const item of listResponse.items) expectFits(item, 'SalesOrderDraftSummaryView')
    expectFits(revisionsResponse, 'SalesOrderDraftRevisionsResponse')
    expectFits(currenciesResponse, 'SalesCurrencyOptionsV1')
    expectFits(contactInformationResponse, 'SalesContactInformationOptionsV1')
    expectFits(statusResponse, 'SalesOrderDraftStatusResponse')
    expectFits(statusResponse.lifecycle, 'SalesDraftStatusAxisV1')
    expectFits(statusResponse.invoicing, 'SalesDraftInvoicingAxisV1')
    expectFits(statusResponse.customerAcceptance, 'SalesDraftCustomerAcceptanceAxisV1')
    expectFits(statusResponse.realization, 'SalesDraftRealizationAxisV1')
    expectFits(statusResponse.realization.tolerance, 'SalesDraftDeliveryToleranceV1')
    for (const line of statusResponse.realization.lines) expectFits(line, 'SalesDraftLineRealizationV1')
    expectFits(totalsResponse, 'SalesOrderDraftTotalsResponse')
    expectFits(totalsResponse.totals, 'SalesDraftDocumentTotalsV1')
    for (const line of totalsResponse.lines) expectFits(line, 'SalesDraftLineTotalV1')
    expectFits(riskCheckResponse, 'SalesOrderDraftRiskCheckResponse')
    for (const reason of riskCheckResponse.reasons) expectFits(reason, 'SalesDraftRiskReasonV1')
    expectFits(riskCheckResponse.inLocalCurrency, 'SalesDraftRiskTotalsV1')
    for (const figure of [...riskCheckResponse.components, riskCheckResponse.thisOrder, riskCheckResponse.creditLimit,
      riskCheckResponse.collateral]) {
      expectFits(figure, 'SalesDraftRiskFigureV1')
      for (const amount of figure.amounts ?? []) expectFits(amount, 'SalesDraftRiskAmountV1')
    }
    // The amount disclosure is the shared price disclosure, never a risk-only spelling.
    expect((schema('SalesOrderDraftRiskCheckResponse').properties as Record<string, { readonly $ref?: string }>).amountDisclosure.$ref)
      .toBe('#/components/schemas/SalesPriceDisclosure')
  })

  it('answers the detail read as the plain view or the opted-in party-display view, and nothing else', () => {
    const answer = operation('get', salesDraftDetailPath('ID')).responses?.['200']?.content?.['application/json']?.schema as {
      readonly anyOf?: readonly { readonly $ref: string }[]
    }
    expect((answer.anyOf ?? []).map((entry) => entry.$ref.slice(REF_PREFIX.length)).sort())
      .toEqual(['SalesOrderDraftDetailView', 'SalesOrderDraftReadDetailViewV1'])
    expect(Object.keys(schema('SalesOrderDraftReadDetailViewV1').properties ?? {})).toContain('partyDisplay')
  })
})
