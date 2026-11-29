/**
 * The Manufacturing port is bound to the REAL HTTP contract, not to a fixture's shape.
 *
 * Business #66 5734735965: the screen must read and write the real `/api/v1/manufacturing`
 * endpoints. The component tests drive synthetic fixtures; this file pins those fixtures and
 * this module's decoder and request bodies to the canonical OpenAPI document the backend CI
 * regenerates (`contracts/openapi/goymen-erp-v1.json`, drift-checked on every PR). A backend
 * rename, a new required field or a changed path turns this red here instead of leaving the
 * screen silently decoding nothing.
 *
 * WHAT THIS IS NOT: a live call. The real round trip is the `mfg` browser suite.
 */

import { describe, expect, it } from 'vitest'
import {
  closeBody,
  decodeManufacturingOutputProductCandidates,
  decodeMassBalance,
  decodeOrder,
  decodeOrderList,
  decodePlan,
  decodeStockShortfall,
  decodeTechnicalSnapshot,
  FACT_KINDS,
  OUTPUT_CLASSES,
  OUTPUT_PIECE_COUNTINGS,
  outputCorrectionBody,
} from './contract'
import { MANUFACTURING_BASE } from './api'
import { decodePlanList } from './planListContract'
import { decodePlanRevisions } from './planRevisionContract'
import type { RevisePlanRequest } from './planCommandApi'
import { planPreviewInput } from './usePlanPreview'
import {
  cutToLengthSpec,
  massBalance,
  order,
  ORDER,
  orderList,
  orderSummary,
  parameterSnapshot,
  plan,
  plannedInput,
  planList,
  planRevision,
  planRevisions,
  planSummary,
  revisionInput,
  roll,
  ROLL_1,
  stockShortfall,
  technicalSnapshot,
} from './testHarness'

interface Schema {
  readonly properties?: Record<string, unknown>
  readonly required?: readonly string[]
}

/**
 * Read with Node's own `fs` (the test runner's process), not through a module import: the
 * canonical document lives at the repository root, outside the web package that Vite serves and
 * the web image copies, so neither an import nor the app's type set may reach it. Node 24 in CI.
 */
const nodeProcess = (globalThis as unknown as {
  readonly process: {
    readonly cwd: () => string
    readonly getBuiltinModule: (name: string) => unknown
  }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
// Vitest runs from the web package (`npm test` in src/frontend/goymen-erp-web).
const openapiText = fs.readFileSync(
  path.resolve(nodeProcess.cwd(), '../../../contracts/openapi/goymen-erp-v1.json'),
  'utf8',
)

const document = JSON.parse(openapiText) as {
  readonly paths: Record<string, Record<string, unknown>>
  readonly components: { readonly schemas: Record<string, Schema> }
}

function schema(name: string): Schema {
  const found = document.components.schemas[name]
  if (found === undefined) throw new Error(`OpenAPI has no schema ${name}`)
  return found
}

function names(name: string): string[] {
  return Object.keys(schema(name).properties ?? {}).sort()
}

/**
 * M01.2 cut-to-length: an additive property the fixtures and the edit request deliberately omit. It must be declared,
 * nullable to the given component schema and outside the required set, so a body or view without it stays valid.
 */
const CUT_TO_LENGTH = 'cutToLengthSpec'

/** Üretim U2-a: the plan-entered line speed, an additive optional member the existing request fixtures omit. */
const LINE_SPEED = 'lineSpeedMetresPerMinute'

/** Üretim U2-b1: the plan-entered process spec, an additive optional member the existing request fixtures omit. */
const PROCESS_SPEC = 'processSpec'

function withoutCutToLength(name: string): string[] {
  return names(name).filter((property) => property !== CUT_TO_LENGTH && property !== LINE_SPEED
    && property !== PROCESS_SPEC)
}

function expectOptionalCutToLength(name: string, component: string): void {
  expect(schema(name).properties?.[CUT_TO_LENGTH], name).toEqual({
    oneOf: [{ type: 'null' }, { $ref: `#/components/schemas/${component}` }],
  })
  expect(schema(name).required ?? [], name).not.toContain(CUT_TO_LENGTH)
}

function requestSchemaName(pathName: string): string {
  const operation = document.paths[pathName]?.post as {
    readonly requestBody?: {
      readonly content?: {
        readonly 'application/json'?: { readonly schema?: { readonly $ref?: string } }
      }
    }
  } | undefined
  const reference = operation?.requestBody?.content?.['application/json']?.schema?.$ref
  const prefix = '#/components/schemas/'
  if (reference === undefined || !reference.startsWith(prefix)) {
    throw new Error(`OpenAPI POST ${pathName} has no component request schema`)
  }
  return reference.slice(prefix.length)
}

const OUTPUT_PIECE_FIXTURE_KEYS = [
  'outputId', 'parentRollId', 'outputClass', 'declaredPieceCount', 'netPieceCount', 'netKg', 'theoreticalKgPerPiece',
  'realKgPerPiece', 'deviationKgPerPiece', 'deviationPercent', 'formulaVersion', 'deviationThresholdApplied',
] as const

describe('Manufacturing port ↔ canonical OpenAPI', () => {
  it('reads exactly the members of an output product candidate, the AK-7b piece counting among them', () => {
    const candidate = {
      productId: ROLL_1, productVersion: '12', code: 'PRD-12', name: 'SENTETIK', stockUnitCode: 'kg',
      pieceCounting: 'Counted',
    }
    expect(Object.keys(candidate).sort()).toEqual(names('ManufacturingOutputProductCandidateV1'))
    expect(decodeManufacturingOutputProductCandidates({ items: [candidate], searchWindowFull: false })?.items[0])
      .toEqual(candidate)
    expect(names('ManufacturingOutputProductCandidatesV1')).toEqual(['items', 'searchWindowFull'])
    // The four values are the backend's ManufacturingOutputPieceCountingV1 constants; the schema types it as a string.
    expect([...OUTPUT_PIECE_COUNTINGS]).toEqual(['Counted', 'NotCounted', 'SourceMissing', 'Unavailable'])
    expect(schema('ManufacturingOutputProductCandidateV1').properties?.pieceCounting).toMatchObject({ type: 'string' })
  })

  it('sends exactly the CorrectOutputRequestV1 members, the AK-7 piece count optional', () => {
    const body = outputCorrectionBody({
      idempotencyKey: 'k', outputId: ROLL_1, reversalId: ROLL_1, movementId: ROLL_1, expectedVersion: 3, labelId: ROLL_1,
      expectedLabelVersion: '7', kg: '5', reason: 'SENTETIK', occurredAtUtc: '2026-11-22T10:00:00.000Z', pieceCount: 2,
    })
    expect(Object.keys(body).sort()).toEqual(names('CorrectOutputRequestV1'))
    expect(schema('CorrectOutputRequestV1').required ?? []).not.toContain('pieceCount')
  })

  it('reads exactly the properties OrderViewV1 and its parts declare, all required', () => {
    const rollView = { ...roll(ROLL_1), commercialContext: null }
    expect(Object.keys(order({ cancellationReason: null, cancelledAtUtc: null, cancelledByUserId: null,
      dueDate: null, dueDateDiffersFromPlan: false, dueDateRevision: 0, outputLines: [], planDueDate: null,
      reopenings: [], outputPieces: [] })).sort()).toEqual(names('OrderViewV1'))
    // AK-7 (URT-D112): the counted output view has exactly the members the decoder reads, all required.
    expect(names('OutputPieceViewV1')).toEqual([...OUTPUT_PIECE_FIXTURE_KEYS].sort())
    expect([...(schema('OutputPieceViewV1').required ?? [])].sort()).toEqual([...OUTPUT_PIECE_FIXTURE_KEYS].sort())
    expect(Object.keys(rollView).sort()).toEqual(names('RollBalanceViewV1'))
    expect(Object.keys(order().remainingTarget).sort()).toEqual(names('RemainingTargetViewV1'))
    expect(['basis', 'kg']).toEqual(names('TargetViewV1'))
    expect([...(schema('OrderViewV1').required ?? [])].sort()).toEqual([
      'closedAtUtc', 'closedByUserId', 'companyId', 'costStatus', 'orderId', 'planId', 'process',
      'remainingTarget', 'rolls', 'status', 'target', 'version', 'workCenterId',
    ])
    for (const name of ['RemainingTargetViewV1', 'TargetViewV1']) {
      expect([...(schema(name).required ?? [])].sort()).toEqual(names(name))
    }
    expect([...(schema('RollBalanceViewV1').required ?? [])].sort()).toEqual(
      names('RollBalanceViewV1').filter((name) => name !== 'commercialContext'),
    )
    // The fixture the component tests use decodes, so the decoder reads these very names.
    expect(decodeOrder(order({ target: { basis: 'GoodOutputMass', kg: '900' } }))).not.toBeNull()
  })

  it('reads exactly the current PlanViewV1 properties and keeps additive legacy projections optional', () => {
    const inputView = { ...plannedInput(ROLL_1), commercialContext: null }
    expect(Object.keys(plan({ requiresReapproval: false, reapprovals: [] })).sort()).toEqual(names('PlanViewV1'))
    expect(Object.keys(inputView).sort()).toEqual(names('PlannedInputViewV1'))
    expect([...(schema('PlanViewV1').required ?? [])].sort()).toEqual(
      names('PlanViewV1').filter(
        (name) => name !== 'calculation' && name !== 'slittingSpec' && name !== CUT_TO_LENGTH
          && name !== 'parameterSnapshot' && name !== LINE_SPEED && name !== 'orderId' && name !== 'rejections'
          && name !== 'cancellation' && name !== PROCESS_SPEC && name !== 'preparedBy'
          && name !== 'salesOrderLink' && name !== 'salesOrderLinkRevision'
          && name !== 'requestedDueDate' && name !== 'dueDateRevision'
          && name !== 'requiresReapproval' && name !== 'reapprovals',
      ),
    )
    // F-010a (URT-D29): the termin is an optional nullable calendar day, never required.
    expect(schema('PlanViewV1').properties?.requestedDueDate).toMatchObject({ format: 'date' })
    // U2-d (URT-D2): the preparer is an optional nullable actor id, never required.
    expect(schema('PlanViewV1').properties?.preparedBy).toEqual({ type: ['null', 'string'] })
    // U2-b / API-16: the sales order link is optional and additive; its view has exactly the eight members the decoder reads.
    expect([...(schema('PlanSalesOrderLinkViewV1').required ?? [])].sort()).toEqual(names('PlanSalesOrderLinkViewV1'))
    expect(names('PlanSalesOrderLinkViewV1')).toEqual([
      'customerAccountId', 'customerPartyId', 'lineRevision', 'linkedAtUtc', 'linkedBy', 'productId', 'salesOrderId',
      'salesOrderLineId',
    ])
    expectOptionalCutToLength('PlanViewV1', 'CutToLengthSpecViewV1')
    expect([...(schema('PlannedInputViewV1').required ?? [])].sort()).toEqual(
      names('PlannedInputViewV1').filter(
        (name) => name !== 'technicalSnapshot' && name !== 'commercialContext',
      ),
    )
    expect(plan()).toMatchObject({ calculation: null, slittingSpec: null, cutToLengthSpec: null })
    // The server's current null, the legacy omission and stored ordered cut lines all decode.
    const { cutToLengthSpec: _omitted, ...legacyPlan } = plan()
    expect(decodePlan(legacyPlan)?.cutToLengthSpec).toBeNull()
    expect(decodePlan(plan())?.cutToLengthSpec).toBeNull()
    expect(decodePlan(plan({ process: 'CutToLength', cutToLengthSpec: cutToLengthSpec() }))?.cutToLengthSpec)
      .toEqual(cutToLengthSpec())
    expect(names('CutToLengthSpecViewV1')).toEqual(['lines'])
    expect(names('CutToLengthLineViewV1')).toEqual(['count', 'lengthMm', 'lineId', 'sequence'])
    expect(Object.keys(cutToLengthSpec().lines[0]).sort()).toEqual(names('CutToLengthLineViewV1'))
    expect(inputView).toMatchObject({ technicalSnapshot: null, commercialContext: null })
    // The fixture the screen tests use decodes, so the decoder reads these very names — and the
    // approved shape decodes too, which the Draft fixture alone would not show.
    expect(decodePlan(plan({ target: { basis: 'GoodOutputMass', kg: '900' } }))).not.toBeNull()
    expect(
      decodePlan(plan({
        status: 'Approved',
        version: 2,
        approvedByUserId: '99999999-9999-9999-9999-999999999999',
        approvedAtUtc: '2026-09-18T09:00:00.000Z',
      })),
    ).not.toBeNull()
  })

  it('reads the additive U1-b parameter snapshot exactly and refuses a snapshot on a draft', () => {
    expect(schema('PlanViewV1').properties?.parameterSnapshot).toEqual({
      oneOf: [{ type: 'null' }, { $ref: '#/components/schemas/PlanParameterSnapshotViewV1' }],
    })
    expect(Object.keys(parameterSnapshot()).sort()).toEqual(names('PlanParameterSnapshotViewV1'))
    expect(Object.keys(parameterSnapshot().values[0]).sort()).toEqual(names('PlanParameterValueViewV1'))
    const approved = {
      status: 'Approved',
      version: 2,
      approvedByUserId: '99999999-9999-9999-9999-999999999999',
      approvedAtUtc: '2026-11-02T09:00:00.000Z',
    }
    expect(decodePlan(plan({ ...approved, parameterSnapshot: parameterSnapshot() }))?.parameterSnapshot)
      .toEqual(parameterSnapshot())
    const { parameterSnapshot: _omitted, ...legacyPlan } = plan(approved)
    expect(decodePlan(legacyPlan)?.parameterSnapshot).toBeNull()
    expect(decodePlan(plan({ parameterSnapshot: parameterSnapshot() }))).toBeNull()
    for (const broken of [
      parameterSnapshot({ profileVersion: '1' }),
      parameterSnapshot({ source: 'Settings' }),
      parameterSnapshot({ selectedForDate: '2026-10-31' }),
      parameterSnapshot({ values: [] }),
      parameterSnapshot({ values: [{ key: 'a', unit: 'mm', number: '1.50', choice: null }] }),
      parameterSnapshot({ values: [{ key: 'a', unit: 'mm', number: '1', choice: 'x' }] }),
      parameterSnapshot({ extra: true }),
    ]) {
      expect(decodePlan(plan({ ...approved, parameterSnapshot: broken }))).toBeNull()
    }
  })

  it('declares the additive ordered slitting request and stored view without adding it to revisions', () => {
    // Üretim U2-a: the plan-entered net usable width is an additive optional member of both.
    expect(names('SlittingSpecRequestV1')).toEqual(['lines', 'netUsableWidthMm', 'windingTargetKg'])
    expect(names('SlittingSpecViewV1')).toEqual(['lines', 'netUsableWidthMm', 'windingTargetKg'])
    expect(schema('SlittingSpecViewV1').required ?? []).not.toContain('netUsableWidthMm')
    expect(schema('SavePlanRequestV1').properties).toHaveProperty(LINE_SPEED)
    expect(schema('RevisePlanRequestV1').properties).toHaveProperty(LINE_SPEED)
    // Üretim U2-b1: the process spec is an additive optional member of save, revision, preview, view and history.
    for (const name of ['SavePlanRequestV1', 'RevisePlanRequestV1', 'PlanPreviewRequestV1', 'PlanViewV1', 'PlanRevisionViewV1']) {
      expect(schema(name).properties, name).toHaveProperty(PROCESS_SPEC)
      expect(schema(name).required ?? [], name).not.toContain(PROCESS_SPEC)
    }
    const processSpecNames = ['packageCount', 'paintColorCode', 'paintDescription', 'paintSelection', 'perimeterMm', 'pieceLengthMm',
      'piecesPerPackage', 'targetThicknessMm', 'unitKg']
    expect(names('PlanProcessSpecRequestV1')).toEqual(processSpecNames)
    expect(names('PlanProcessSpecViewV1')).toEqual(processSpecNames)
    expect(names('SlitLineRequestV1')).toEqual(['bandWidthMm', 'count'])
    expect(names('SlitLineViewV1')).toEqual(['bandWidthMm', 'count'])
    expect(schema('SavePlanRequestV1').properties).toHaveProperty('slittingSpec')
    expect(schema('PlanPreviewRequestV1').properties).toHaveProperty('slittingSpec')
    expect(schema('PlanViewV1').properties).toHaveProperty('slittingSpec')
    expect(schema('RevisePlanRequestV1').properties).not.toHaveProperty('slittingSpec')
    expect(schema('PlanRevisionViewV1').properties).not.toHaveProperty('slittingSpec')
  })

  it('declares the exact strict inventory request schema for each realization route', () => {
    const root = MANUFACTURING_BASE.replace(/^.*\/api\/v1/, '/api/v1')
    const base = `${root}/orders/{orderId}`
    const requests = [
      {
        kind: 'input-issues',
        schemaName: 'IssueInventoryInputRequestV1',
        properties: ['expectedVersion', 'issueId', 'kg', 'movementId', 'occurredAtUtc', 'parentRollId'],
        optional: ['pieceCount'],
      },
      {
        kind: 'input-returns',
        schemaName: 'ReturnInventoryInputRequestV1',
        properties: [
          'expectedParentLabelVersion',
          'expectedVersion',
          'kg',
          'movementId',
          'occurredAtUtc',
          'parentRollId',
          'returnId',
        ],
        optional: ['sourceIssueMovementId', 'pieceCount'],
      },
      {
        kind: 'outputs',
        schemaName: 'DeclareInventoryOutputRequestV1',
        properties: [
          'coilNumber',
          'custodianId',
          'custodianKind',
          'expectedParentLabelVersion',
          'expectedProductVersion',
          'expectedVersion',
          'heatNumber',
          'initialBlock',
          'kg',
          'labelCode',
          'labelId',
          'locationId',
          'lotId',
          'movementId',
          'occurredAtUtc',
          'outputClass',
          'outputId',
          'ownerId',
          'ownerKind',
          'parentRollId',
          'productId',
          'requiredDocuments',
        ],
        // URT-S16 (BS-14): the usable remnant's label classification is an additive optional member.
        // AK-7 (URT-D112): the counted pieces are an additive optional member.
        optional: ['outputLine', 'pieceCount', 'remnantClassification'],
      },
    ] as const

    for (const request of requests) {
      const optional: readonly string[] = 'optional' in request ? request.optional : []
      expect(requestSchemaName(`${base}/${request.kind}`), request.kind).toBe(request.schemaName)
      expect(names(request.schemaName), request.schemaName).toEqual([...request.properties, ...optional].sort())
      expect([...(schema(request.schemaName).required ?? [])].sort(), request.schemaName).toEqual(
        [...request.properties].sort(),
      )
    }
    // Counted input and return quantities are optional; legacy kg-only bodies remain valid.
    for (const name of ['IssueInventoryInputRequestV1', 'ReturnInventoryInputRequestV1']) {
      expect(schema(name).properties?.pieceCount, name).toEqual({
        pattern: String.raw`^-?(?:0|[1-9]\\d*)$`, type: ['null', 'integer', 'string'], format: 'int32',
      })
    }
    expect(schema('DeclareInventoryOutputRequestV1').properties?.remnantClassification)
      .toMatchObject({ type: ['null', 'string'] })
  })

  it('reads the SAT-D318 stock shortfall exactly as declared: an optional member of the input issue 409 only', () => {
    const name = 'ManufacturingStockShortfallViewV1'
    const problemName = 'ManufacturingInputIssueConflictProblemContract'
    const issueId = 'f0000000-0000-4000-8000-000000000001'
    const fixture = stockShortfall(issueId, '900.5', '480.25')
    expect(Object.keys(fixture).sort()).toEqual(names(name))
    expect([...(schema(name).required ?? [])].sort()).toEqual(names(name))
    // SINAN-CEVAP (8) question 5: the usable kilograms are declared beside the requested ones; reserved stay out.
    expect(names(name)).toContain('availableKg')
    expect(names(name)).not.toContain('reservedKg')
    expect(names(name)).not.toContain('freePhysicalKg')
    expect(schema(name).properties?.locationId).toEqual({ type: ['null', 'string'], format: 'uuid' })
    expect(schema(name).properties?.requestedKg).toEqual({ type: 'string' })
    expect(schema(name).properties?.availableKg).toEqual({ type: 'string' })
    // Optional and nullable: absent on every other code, on a replay and from an older server.
    expect(schema(problemName).properties?.stockShortfall).toEqual({
      oneOf: [{ type: 'null' }, { $ref: `#/components/schemas/${name}` }],
    })
    expect(schema(problemName).required ?? []).not.toContain('stockShortfall')
    const root = MANUFACTURING_BASE.replace(/^.*\/api\/v1/, '/api/v1')
    const conflict = (document.paths[`${root}/orders/{orderId}/input-issues`]?.post as
      | {
          readonly responses?: Record<string, {
            readonly content?: Record<string, { readonly schema?: { readonly $ref?: string } }>
            readonly 'x-erp-problem-codes'?: readonly string[]
          }>
        }
      | undefined)?.responses?.['409']
    expect(conflict?.content?.['application/problem+json']?.schema?.$ref).toBe(`#/components/schemas/${problemName}`)
    expect(conflict?.['x-erp-problem-codes']).toContain('inventory_manufacturing_physical_stock_insufficient')
    // The other realization routes keep the shared problem: only the input issue names a shortfall.
    for (const kind of ['input-returns', 'outputs']) {
      expect(JSON.stringify(document.paths[`${root}/orders/{orderId}/${kind}`]), kind).not.toContain(problemName)
    }
    expect(decodeStockShortfall(fixture, { orderId: ORDER, issueId, labelId: ROLL_1, kg: '900.5' })).toEqual(fixture)
    expect(decodeStockShortfall(stockShortfall(issueId, '900.5', '0', { locationId: null }),
      { orderId: ORDER, issueId, labelId: ROLL_1, kg: '900.5' })?.locationId).toBeNull()
  })

  it('calls routes the API declares: the order read, the plan read and one POST per fact kind', () => {
    const root = MANUFACTURING_BASE.replace(/^.*\/api\/v1/, '/api/v1')
    expect(document.paths[`${root}/plans/{planId}`]).toHaveProperty('get')
    const base = `${root}/orders/{orderId}`
    expect(document.paths[base]).toHaveProperty('get')
    for (const kind of FACT_KINDS) {
      expect(document.paths[`${base}/${kind}`], kind).toHaveProperty('post')
    }
  })

  it('reads exactly the properties MassBalanceViewV1 (GDC-BAL/1) and its parts declare, all required', () => {
    const view = massBalance()
    const line = view.rolls[0]
    expect(Object.keys(view).sort()).toEqual(names('MassBalanceViewV1'))
    expect(Object.keys(line).sort()).toEqual(names('RollMassBalanceViewV1'))
    expect(Object.keys(line.difference).sort()).toEqual(names('MassDifferenceViewV1'))
    expect(Object.keys(line.scrapPercent).sort()).toEqual(names('EngineAnswerViewV1'))
    for (const name of ['MassBalanceViewV1', 'RollMassBalanceViewV1', 'MassDifferenceViewV1', 'EngineAnswerViewV1']) {
      expect([...(schema(name).required ?? [])].sort()).toEqual(names(name))
    }
    expect(decodeMassBalance(view)).not.toBeNull()
    const base = `${MANUFACTURING_BASE.replace(/^.*\/api\/v1/, '/api/v1')}/orders/{orderId}`
    expect(document.paths[`${base}/mass-balance`]).toHaveProperty('get')
  })

  it('reads exactly the properties OrderListViewV1 and OrderSummaryViewV1 declare, all required', () => {
    const page = orderList([orderSummary()], 'CURSOR-1')
    expect(Object.keys(page).sort()).toEqual(names('OrderListViewV1'))
    expect(Object.keys(page.orders[0] as object).sort()).toEqual(names('OrderSummaryViewV1'))
    for (const name of ['OrderListViewV1', 'OrderSummaryViewV1']) {
      expect([...(schema(name).required ?? [])].sort()).toEqual(names(name))
    }
    expect(decodeOrderList(page)).not.toBeNull()
  })

  it('sends exactly the property the close request declares, and calls the list and close routes', () => {
    expect(Object.keys(closeBody({ idempotencyKey: 'k', expectedVersion: 1 })).sort()).toEqual(
      names('CloseOrderRequestV1'),
    )
    const orders = `${MANUFACTURING_BASE.replace(/^.*\/api\/v1/, '/api/v1')}/orders`
    expect(document.paths[orders]).toHaveProperty('get')
    expect(document.paths[`${orders}/{orderId}/close`]).toHaveProperty('post')
  })

  it('reads exactly the properties PlanListViewV1 and PlanSummaryViewV1 declare, all required, on the list route', () => {
    const page = planList([planSummary()], 'CURSOR-1')
    expect(Object.keys(page).sort()).toEqual(names('PlanListViewV1'))
    expect(Object.keys(page.plans[0] as object).sort()).toEqual(names('PlanSummaryViewV1'))
    expect([...(schema('PlanListViewV1').required ?? [])].sort()).toEqual(names('PlanListViewV1'))
    // Üretim U2-a: the cancellation time is additive and optional; everything else is required.
    expect([...(schema('PlanSummaryViewV1').required ?? [])].sort())
      .toEqual(names('PlanSummaryViewV1').filter((name) => name !== 'cancelledAtUtc'))
    expect(decodePlanList(planList([planSummary({
      status: 'Cancelled', version: 2, cancelledAtUtc: '2026-11-02T10:00:00.000Z',
    })]))).not.toBeNull()
    expect(decodePlanList(planList([planSummary({ status: 'Cancelled', version: 2 })]))).toBeNull()
    // Both statuses decode from the fixture the screen tests use, so the decoder reads these very names.
    expect(decodePlanList(page)).not.toBeNull()
    expect(
      decodePlanList(planList([planSummary({ status: 'Approved', version: 2, approvedAtUtc: '2026-09-18T10:00:00.000Z' })])),
    ).not.toBeNull()
    const plans = `${MANUFACTURING_BASE.replace(/^.*\/api\/v1/, '/api/v1')}/plans`
    const operation = document.paths[plans]?.get as
      | {
          readonly operationId?: string
          readonly responses?: Record<string, { readonly content?: Record<string, { readonly schema?: { readonly $ref?: string } }> }>
        }
      | undefined
    expect(operation?.operationId).toBe('ListManufacturingPlansV1')
    expect(operation?.responses?.['200']?.content?.['application/json']?.schema?.$ref).toBe(
      '#/components/schemas/PlanListViewV1',
    )
    // The save stays a POST on the same path: the list is the path's GET, not a replacement.
    expect(document.paths[plans]).toHaveProperty('post')
  })

  // MFG-PLAN-EDIT: the edit command and the history read. These two operations are added by the module; the canonical
  // document is regenerated by the central writer, so these cases are red until that round lands (by design: the
  // screen must not call a route the canonical contract does not declare).
  it('sends exactly the properties RevisePlanRequestV1 declares, on the revision route', () => {
    const request: RevisePlanRequest = {
      expectedVersion: 1,
      workCenterId: 'd0000000-0000-4000-8000-000000000003',
      inputs: [{
        parentRollId: ROLL_1,
        plannedKg: '800',
        expectedLabelVersion: '7',
        commercialContext: null,
      }],
      target: { basis: 'GoodOutputMass', kg: '700' },
      reason: 'Gerekçe',
    }
    const plans = `${MANUFACTURING_BASE.replace(/^.*\/api\/v1/, '/api/v1')}/plans`
    expect(requestSchemaName(`${plans}/{planId}/revision`)).toBe('RevisePlanRequestV1')
    expect(Object.keys(request).sort()).toEqual(withoutCutToLength('RevisePlanRequestV1'))
    expect([...(schema('RevisePlanRequestV1').required ?? [])].sort()).toEqual(withoutCutToLength('RevisePlanRequestV1'))
    expectOptionalCutToLength('RevisePlanRequestV1', 'CutToLengthSpecRequestV1')
    expect(Object.keys(request.inputs[0]).sort()).toEqual(names('PlannedInputRequestV1'))
    expect(Object.keys(request.target ?? {}).sort()).toEqual(names('TargetRequestV1'))
    // A plan carrying cut lines sends the member; its lines are exactly CutToLengthLineRequestV1.
    const cutRequest: RevisePlanRequest = { ...request, cutToLengthSpec: { lines: cutToLengthSpec().lines } }
    expect(Object.keys(cutRequest).sort()).toEqual(names('RevisePlanRequestV1').filter((property) => property !== LINE_SPEED
      && property !== PROCESS_SPEC))
    expect(Object.keys(cutRequest.cutToLengthSpec ?? {}).sort()).toEqual(names('CutToLengthSpecRequestV1'))
    expect(Object.keys(cutRequest.cutToLengthSpec?.lines[0] ?? {}).sort()).toEqual(names('CutToLengthLineRequestV1'))
  })

  it('sends exactly the properties PlanPreviewRequestV1 declares, the cut lines optional and nullable', () => {
    const plans = `${MANUFACTURING_BASE.replace(/^.*\/api\/v1/, '/api/v1')}/plans`
    expect(requestSchemaName(`${plans}/preview`)).toBe('PlanPreviewRequestV1')
    expect([...(schema('PlanPreviewRequestV1').required ?? [])].sort()).toEqual(['inputs', 'target', 'workCenterId'])
    expectOptionalCutToLength('PlanPreviewRequestV1', 'CutToLengthSpecRequestV1')
    // The preview and the revision declare the very same cut-line member.
    expect(schema('PlanPreviewRequestV1').properties?.[CUT_TO_LENGTH])
      .toEqual(schema('RevisePlanRequestV1').properties?.[CUT_TO_LENGTH])

    const rows = [{
      parentRollId: ROLL_1,
      label: 'LBL-0001',
      labelVersion: '7',
      commercialContext: null,
      plannedKg: '800',
    }]
    const workCenterId = 'd0000000-0000-4000-8000-000000000003'
    const legacy = planPreviewInput(workCenterId, rows, '', '')
    const cut = planPreviewInput(workCenterId, rows, '', '', undefined, { lines: cutToLengthSpec().lines })
    if (legacy.type !== 'ready' || cut.type !== 'ready') throw new Error('the preview content is not ready')
    // Legacy: exactly the required members, no cut member at all.
    expect(Object.keys(legacy.request).sort()).toEqual(['inputs', 'target', 'workCenterId'])
    // A cut plan's edit preview: every declared member except the slitting one an edit never sends.
    expect(Object.keys(cut.request).sort())
      .toEqual(names('PlanPreviewRequestV1').filter((property) => property !== 'slittingSpec' && property !== LINE_SPEED
        && property !== PROCESS_SPEC))
    expect(Object.keys(cut.request.inputs[0]).sort()).toEqual(names('PlannedInputRequestV1'))
    expect(Object.keys(cut.request.cutToLengthSpec ?? {}).sort()).toEqual(names('CutToLengthSpecRequestV1'))
    expect(Object.keys(cut.request.cutToLengthSpec?.lines[0] ?? {}).sort()).toEqual(names('CutToLengthLineRequestV1'))
  })

  it('reads exactly the properties PlanRevisionListViewV1 and its parts declare, all required, on the history route', () => {
    const history = planRevisions([
      planRevision(),
      planRevision({
        revision: 1,
        planVersion: 2,
        reason: 'Gerekçe',
        revisedBy: 'actor',
        inputs: [revisionInput(ROLL_1, '800', '7', null, technicalSnapshot())],
      }),
    ])
    expect(Object.keys(history).sort()).toEqual(names('PlanRevisionListViewV1'))
    expect(Object.keys(history.revisions[0] as object).sort()).toEqual(names('PlanRevisionViewV1'))
    expect(Object.keys(revisionInput(ROLL_1)).sort()).toEqual(names('PlanRevisionInputViewV1'))
    expect([...(schema('PlanRevisionListViewV1').required ?? [])].sort()).toEqual(names('PlanRevisionListViewV1'))
    expect([...(schema('PlanRevisionViewV1').required ?? [])].sort()).toEqual(withoutCutToLength('PlanRevisionViewV1'))
    expectOptionalCutToLength('PlanRevisionViewV1', 'CutToLengthSpecViewV1')
    expect([...(schema('PlanRevisionInputViewV1').required ?? [])].sort()).toEqual(
      ['parentRollId', 'plannedKg', 'expectedLabelVersion'].sort(),
    )
    expect(schema('PlanRevisionInputViewV1').properties).toHaveProperty('technicalSnapshot')
    expect(decodePlanRevisions(history)).not.toBeNull()
    // The real serialized shapes: explicit null (above), stored lines, and the legacy omitted member.
    expect(decodePlanRevisions(planRevisions([planRevision({ cutToLengthSpec: cutToLengthSpec() })]))
      ?.revisions[0].cutToLengthSpec).toEqual(cutToLengthSpec())
    const { cutToLengthSpec: _omitted, ...legacyRevision } = planRevision()
    expect(decodePlanRevisions(planRevisions([legacyRevision]))?.revisions[0].cutToLengthSpec).toBeNull()
    const plans = `${MANUFACTURING_BASE.replace(/^.*\/api\/v1/, '/api/v1')}/plans`
    const operation = document.paths[`${plans}/{planId}/revisions`]?.get as { readonly operationId?: string } | undefined
    expect(operation?.operationId).toBe('ListManufacturingPlanRevisionsV1')
    expect((document.paths[`${plans}/{planId}/revision`]?.post as { readonly operationId?: string } | undefined)
      ?.operationId).toBe('ReviseManufacturingPlanV1')
    // F-010a (URT-D29): the termin command the detail screen sends.
    expect((document.paths[`${plans}/{planId}/due-date`]?.post as { readonly operationId?: string } | undefined)
      ?.operationId).toBe('ChangeManufacturingPlanDueDateV1')
  })

  it('reads exactly the properties CapturedPlanTechnicalSnapshotViewV1 declares, lengthMm required and nullable text', () => {
    const name = 'CapturedPlanTechnicalSnapshotViewV1'
    for (const reference of ['PlannedInputViewV1', 'PlanRevisionInputViewV1']) {
      expect(JSON.stringify(schema(reference).properties?.technicalSnapshot), reference).toContain(
        `#/components/schemas/${name}`,
      )
    }
    expect(Object.keys(technicalSnapshot()).sort()).toEqual(names(name))
    expect([...(schema(name).required ?? [])].sort()).toEqual(names(name))
    expect(schema(name).properties?.lengthMm).toEqual({ type: ['null', 'string'] })
    // Both real serialized values decode: a captured nominal length kept as text, and the explicit null.
    expect(decodeTechnicalSnapshot(technicalSnapshot({ lengthMm: '2500.125' }))?.lengthMm).toBe('2500.125')
    expect(decodeTechnicalSnapshot(technicalSnapshot())?.lengthMm).toBeNull()
  })

  it('knows the five output classes by the server names the domain uses', () => {
    // The dictionary is typed `additionalProperties: string`; the names are the domain's enum.
    expect(schema('RollBalanceViewV1').properties?.outputsKg).toMatchObject({ additionalProperties: { type: 'string' } })
    expect([...OUTPUT_CLASSES]).toEqual(['GoodProduct', 'SecondQuality', 'UsableRemnant', 'Scrap', 'ProcessLoss'])
  })
})
