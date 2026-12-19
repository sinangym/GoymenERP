/**
 * Arranges an open production order through the REAL Manufacturing API — the same authorized
 * routes, authority fence, idempotency record and audit a user's commands take — as the seed's
 * recorder. Nothing is written to SQL directly and nothing is fulfilled locally.
 *
 * Every plan and order id is new per case. The parent roll is the fixture's real Inventory label;
 * each plan re-reads its current candidate/version before saving, so no stale or invented version is used.
 */

import { randomUUID } from 'node:crypto'
import { expect, request, type APIRequestContext } from '@playwright/test'
import type { MfgEnvironment, MfgProcess, MfgRollSeed } from './env.js'

export interface ArrangedOrder {
  readonly orderId: string
  readonly rollId: string
  readonly version: number
}

interface ParentRollCandidate {
  readonly labelId: string
  readonly labelVersion: string
  readonly draftSelectable: boolean
}

interface ParentLabelDetail {
  readonly labelVersion: string
  readonly identity: {
    readonly productId: string
    readonly requiredDocuments: readonly string[]
  }
}

export async function apiAs(env: MfgEnvironment, actor: string): Promise<APIRequestContext> {
  return request.newContext({
    baseURL: env.apiBaseUrl,
    extraHTTPHeaders: {
      'X-Development-User': actor,
      'X-Company-Id': env.seed.companyId,
      'X-Correlation-Id': `mfg-ci-${randomUUID()}`,
    },
  })
}

/** A termin a week after today's Istanbul business day (the plan journey's TERMIN_LEAD_DAYS rule). */
function terminAhead(): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Istanbul', year: 'numeric', month: '2-digit', day: '2-digit' })
    .format(new Date(Date.now() + 7 * 24 * 60 * 60 * 1000))
}

async function post(api: APIRequestContext, path: string, body: unknown, status: number): Promise<Record<string, unknown>> {
  const response = await api.post(`/api/v1/manufacturing${path}`, {
    data: body,
    headers: { 'Idempotency-Key': randomUUID() },
  })
  expect(response.status(), `${path}: ${await response.text()}`).toBe(status)
  return (await response.json()) as Record<string, unknown>
}

export async function readParentRollCandidate(
  env: MfgEnvironment,
  roll: MfgRollSeed,
  actor = env.seed.recorderActor,
): Promise<ParentRollCandidate> {
  const api = await apiAs(env, actor)
  try {
    const response = await api.get('/api/v1/inventory/references/parent-rolls', {
      params: { q: roll.labelCode, limit: 25 },
    })
    const text = await response.text()
    expect(response.status(), text).toBe(200)
    const body = JSON.parse(text) as { items?: ParentRollCandidate[] }
    const candidate = body.items?.find((item) => item.labelId === roll.labelId)
    expect(candidate, 'fixture parent roll must be returned by the real Inventory candidate API').toBeDefined()
    expect(candidate?.draftSelectable).toBe(true)
    expect(candidate?.labelVersion).toMatch(/^[1-9][0-9]*$/)
    return candidate as ParentRollCandidate
  } finally {
    await api.dispose()
  }
}

/**
 * URT-D25: a paint-line plan is approved only with a paint product from Product's membership list and a Cari supplier,
 * read from the same catalog the plan form uses. MfgBrowserSeed lists SAC-1 and opens the "Boya tedarikcisi" supplier.
 */
async function paintProcessSpec(api: APIRequestContext): Promise<Record<string, unknown>> {
  const response = await api.get('/api/v1/manufacturing/references/paint-selections')
  const text = await response.text()
  expect(response.status(), text).toBe(200)
  const catalog = JSON.parse(text) as {
    products: Array<{ productId: string; productVersion: string; membershipVersion: string; sourceVersion: string; code: string }>
    suppliers: Array<{ partyId: string; companyAccountId: string; partyVersion: string; accountVersion: string; name: string }>
  }
  const products = catalog.products.filter((item) => item.code === 'SAC-1')
  const suppliers = catalog.suppliers.filter((item) => item.name.includes('Boya tedarikcisi'))
  expect(products).toHaveLength(1)
  expect(suppliers).toHaveLength(1)
  const [product] = products
  const [supplier] = suppliers
  return {
    packageCount: null, piecesPerPackage: null, pieceLengthMm: null, unitKg: null, perimeterMm: null,
    targetThicknessMm: null, paintDescription: null, paintColorCode: null,
    paintSelection: {
      productId: product.productId,
      productVersion: product.productVersion,
      membershipVersion: product.membershipVersion,
      productSourceVersion: product.sourceVersion,
      supplierPartyId: supplier.partyId,
      supplierCompanyAccountId: supplier.companyAccountId,
      supplierPartyVersion: supplier.partyVersion,
      supplierAccountVersion: supplier.accountVersion,
      colorId: null,
      colorVersion: null,
    },
  }
}

/** An approved plan of one 1000 kg parent roll and its open order at the named Organization work center. */
export async function arrangeOpenOrder(
  env: MfgEnvironment,
  roll: MfgRollSeed,
  workCenterId = env.seed.workCenterId,
  process?: MfgProcess,
): Promise<ArrangedOrder> {
  const api = await apiAs(env, env.seed.recorderActor)
  try {
    const candidate = await readParentRollCandidate(env, roll)
    const rollId = candidate.labelId
    const planId = randomUUID()
    const plan = await post(api, '/plans', {
      planId,
      workCenterId,
      inputs: [{ parentRollId: rollId, plannedKg: '1000', expectedLabelVersion: candidate.labelVersion }],
      target: null,
      ...(process === 'Paint' ? { processSpec: await paintProcessSpec(api) } : {}),
    }, 201)
    // URT-D66 / URT-D70: a plan is approved only with a termin not before the Istanbul business day; the recorder keeps it.
    await post(api, `/plans/${planId}/due-date`, {
      expectedVersion: plan.version,
      expectedDueDateRevision: plan.dueDateRevision,
      requestedDueDate: terminAhead(),
    }, 200)
    // URT-D2 (U2-d): the recorder prepared the plan, so a separate actor approves it; the order is the recorder's again.
    const approver = await apiAs(env, env.seed.approverActor)
    try {
      await post(approver, `/plans/${planId}/approval`, { expectedVersion: 1 }, 200)
    } finally {
      await approver.dispose()
    }
    const orderId = randomUUID()
    const order = await post(api, '/orders', { orderId, planId }, 201)
    return { orderId, rollId, version: order.version as number }
  } finally {
    await api.dispose()
  }
}

/** Issues physical parent-roll stock through the strict Manufacturing/Inventory realization route. */
export async function issueThroughApi(
  env: MfgEnvironment,
  arranged: ArrangedOrder,
  expectedVersion: number,
  kg: string,
  occurredAtUtc = new Date().toISOString(),
) {
  const api = await apiAs(env, env.seed.recorderActor)
  try {
    return await post(api, `/orders/${arranged.orderId}/input-issues`, {
      issueId: randomUUID(),
      movementId: randomUUID(),
      expectedVersion,
      parentRollId: arranged.rollId,
      kg,
      occurredAtUtc,
    }, 200)
  } finally {
    await api.dispose()
  }
}

/**
 * Declares an output through the real API (MFG-ORD): the close case needs an order whose roll
 * accounts for part, then all, of what it issued — the decided rule, arranged through the product's
 * own routes and never in SQL.
 */
export async function declareThroughApi(
  env: MfgEnvironment,
  arranged: ArrangedOrder,
  expectedVersion: number,
  outputClass: string,
  kg: string,
): Promise<Record<string, unknown>> {
  const api = await apiAs(env, env.seed.recorderActor)
  try {
    const detailResponse = await api.get(`/api/v1/inventory/labels/${arranged.rollId}/detail`)
    const detailText = await detailResponse.text()
    expect(detailResponse.status(), detailText).toBe(200)
    const detail = JSON.parse(detailText) as ParentLabelDetail
    expect(detail.labelVersion).toMatch(/^[1-9][0-9]*$/)
    expect(detail.identity.productId).toBe(env.seed.output.productId)
    expect(detail.identity.requiredDocuments).toEqual(env.seed.output.requiredDocuments)
    const outputId = randomUUID()
    const movementId = randomUUID()
    const lotId = randomUUID()
    const labelId = randomUUID()
    return await post(api, `/orders/${arranged.orderId}/outputs`, {
      outputId,
      expectedVersion,
      parentRollId: arranged.rollId,
      expectedParentLabelVersion: detail.labelVersion,
      outputClass,
      productId: env.seed.output.productId,
      expectedProductVersion: env.seed.output.productVersion,
      lotId,
      labelId,
      labelCode: `SYN-MFG-OUT-${labelId.replaceAll('-', '')}`,
      heatNumber: null,
      coilNumber: null,
      requiredDocuments: env.seed.output.requiredDocuments,
      ownerKind: env.seed.output.ownerKind,
      ownerId: env.seed.output.ownerId,
      custodianKind: env.seed.output.custodianKind,
      custodianId: env.seed.output.custodianId,
      locationId: env.seed.output.locationId,
      initialBlock: env.seed.output.initialBlock,
      movementId,
      kg,
      occurredAtUtc: new Date().toISOString(),
    }, 200)
  } finally {
    await api.dispose()
  }
}

/** The order's GDC-BAL/1 read (BAL slice 2) as the server answers it now: the panel's own source. */
export async function readMassBalance(env: MfgEnvironment, orderId: string): Promise<Record<string, unknown>> {
  const api = await apiAs(env, env.seed.recorderActor)
  try {
    const response = await api.get(`/api/v1/manufacturing/orders/${orderId}/mass-balance`)
    expect(response.status()).toBe(200)
    return (await response.json()) as Record<string, unknown>
  } finally {
    await api.dispose()
  }
}

/** The order as the server reads it now, for post-conditions the screen does not show. */
export async function readOrder(env: MfgEnvironment, orderId: string): Promise<Record<string, unknown>> {
  const api = await apiAs(env, env.seed.recorderActor)
  try {
    const response = await api.get(`/api/v1/manufacturing/orders/${orderId}`)
    expect(response.status()).toBe(200)
    return (await response.json()) as Record<string, unknown>
  } finally {
    await api.dispose()
  }
}
