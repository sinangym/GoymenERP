/**
 * MFG plan create/reopen/edit — real Chromium, API and SQL-backed owner stores.
 *
 * The fixture records one real Inventory label through the public opening-count command. The page
 * discovers that label and its current version through Inventory's candidate endpoint, saves through
 * Manufacturing, closes the form, and reopens the stored plan through the plan read endpoint.
 */

import { randomUUID } from 'node:crypto'
import { expect, request, test, type APIRequestContext, type BrowserContext, type Page, type Request, type Response, type Route } from '@playwright/test'
import { apiAs, readOrder, readParentRollCandidate } from '../src/arrange.js'
import { readEnvironment, type MfgRollSeed } from '../src/env.js'

// URT-D2 (U2-d): the note the plan detail shows its own preparer instead of the approve and reject actions.
const SELF_APPROVAL_NOTE =
  'Bu sürümü siz hazırladınız; hazırlayan onaylayamaz veya reddedemez. Kararı başka bir kullanıcı vermelidir.'
const env = readEnvironment()
const OTHER_COMPANY = '10000000-0000-0000-0000-000000000002'
const PLAN_POST_RE = /\/api\/v1\/manufacturing\/plans$/
const PLAN_GET_RE = /\/api\/v1\/manufacturing\/plans\/[^/]+$/
const PLAN_LIST_RE = /\/api\/v1\/manufacturing\/plans(?:\?|$)/
const PLAN_APPROVAL_RE = /\/api\/v1\/manufacturing\/plans\/[^/]+\/approval$/
const PLAN_REVISION_RE = /\/api\/v1\/manufacturing\/plans\/[^/]+\/revision$/
const PLAN_REVISIONS_RE = /\/api\/v1\/manufacturing\/plans\/[^/]+\/revisions$/
const PLAN_PREVIEW_RE = /\/api\/v1\/manufacturing\/plans\/preview$/
const ORDER_POST_RE = /\/api\/v1\/manufacturing\/orders$/
const ORDER_GET_RE = /\/api\/v1\/manufacturing\/orders\/[^/]+$/
const CANDIDATES_RE = /\/api\/v1\/inventory\/references\/parent-rolls(?:\?|$)/
const IDENTITY_ME_RE = /\/api\/v1\/identity\/me$/
const PLAN_DUE_DATE_RE = /\/api\/v1\/manufacturing\/plans\/[^/]+\/due-date$/
const DAY_MS = 24 * 60 * 60 * 1000
/** The termin's distance from today's business day: any day not before it is accepted (URT-D66 (1), URT-D70). */
const TERMIN_LEAD_DAYS = 7
const PRODUCT_ACTOR = 'group-bootstrap-admin'
const SAC_GROUP_ID = '829e576d-c635-502a-97b8-9d5074c9d6a0'
const CUT_SHEET_FAMILY_ID = '075d01d5-c57c-44b9-903a-89c00e4db029'
const CUT_SHEET_TEMPLATE_ID = '57937348-393e-4982-a5a4-63eff8be40c9'
const KILOGRAM_UNIT_ID = 'c5ef643e-a6e8-51f3-89f2-8e68b00cb983'

/**
 * A termin TERMIN_LEAD_DAYS after today's Europe/Istanbul business day, as the server's calendar day. URT-D66 (2): a
 * plan without a termin is not approved; URT-D70: neither the approval nor the order opening accepts a termin before
 * today, so the journey enters one that stays valid across a midnight during the run.
 */
function terminAhead(): string {
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Europe/Istanbul',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(new Date(Date.now() + TERMIN_LEAD_DAYS * DAY_MS))
}

/** Enters the reopened plan's termin through its editor and waits for the server's answer and the fresh read. */
async function enterTermin(page: Page, planId: string): Promise<string> {
  const termin = terminAhead()
  await page.getByRole('button', { name: 'Termini değiştir', exact: true }).click()
  await page.getByLabel('Termin tarihi', { exact: true }).fill(termin)
  const saved = page.waitForResponse(
    (response) => PLAN_DUE_DATE_RE.test(response.url()) && response.url().includes(planId)
      && response.request().method() === 'POST',
  )
  await page.getByRole('button', { name: 'Termini kaydet', exact: true }).click()
  const answer = await saved
  expect(answer.status()).toBe(200)
  expect(answer.request().headers()['idempotency-key']).toMatch(/^[0-9a-f-]{36}$/)
  expect(answer.request().postDataJSON()).toMatchObject({ requestedDueDate: termin })
  await expect(page.getByText('Termin kaydedildi ve güncel plan yeniden okundu.', { exact: true })).toBeVisible()
  return termin
}

interface CandidateAnswer {
  readonly labelId: string
  readonly labelVersion: string
  readonly physicalKg: string
  readonly draftSelectable: boolean
}

const CANONICAL_PROCESSES = ['Slitting', 'ColdRolling', 'TubeProfile', 'Paint', 'CutToLength'] as const
type CanonicalProcess = (typeof CANONICAL_PROCESSES)[number]

const PROCESS_PREVIEW_CONTRACT: Readonly<Record<CanonicalProcess, {
  readonly formulas: readonly string[]
  readonly missingParameters: readonly string[]
}>> = {
  Slitting: {
    formulas: ['SLT-001…007', 'SLT-010'],
    // URT-D9: steel density (7850 kg/m³) ships in the approved Settings profile catalog, so it is no longer missing.
    missingParameters: [
      'lineSpeedMetresPerMinute', 'lines[0].bandWidthMm', 'lines[0].count', 'netUsableWidthMm',
    ],
  },
  ColdRolling: {
    formulas: ['CR-001…005'],
    missingParameters: ['scrapKg', 'targetThicknessMm'],
  },
  TubeProfile: {
    formulas: ['TUB-001…003', 'TUB-004'],
    missingParameters: [
      'lineSpeedMetresPerMinute', 'packageCount', 'pieceLengthMm', 'piecesPerPackage',
      'totalPieces', 'unitKg',
    ],
  },
  Paint: {
    formulas: ['PNT-001…004', 'PNT-005', 'PNT-006'],
    // URT-D9: the paint line's speed (20 m/min), film (80 µm), solids ratio (0,55), loss factor (1,10) and three
    // simultaneous profiles ship in the approved Settings profile catalog, so only the plan's own figures are missing.
    missingParameters: [
      'areaSquareMetres', 'packageCount', 'perimeterMm', 'pieces', 'piecesPerPackage', 'profileLengthMm',
    ],
  },
  CutToLength: {
    formulas: ['CUT-001…006'],
    missingParameters: ['lines[0].count', 'lines[0].targetLengthMm'],
  },
}

interface WorkCenterAnswer {
  readonly id: string
  readonly kind: CanonicalProcess
}

interface CutToLengthLineAnswer {
  readonly lineId: string
  readonly sequence: number
  readonly lengthMm: string
  readonly count: number
}

interface CutToLengthSpecAnswer {
  readonly lines: readonly CutToLengthLineAnswer[]
}

function displayedLengthPattern(lengthMm: string): RegExp {
  const [whole, fraction] = lengthMm.split('.')
  if (fraction === undefined) return new RegExp(`^${whole}(?:[.,]0+)? mm$`)
  const significant = fraction.replace(/0+$/, '')
  if (significant.length === 0) return new RegExp(`^${whole}(?:[.,]0+)? mm$`)
  return new RegExp(`^${whole}[.,]${significant}(?:0+)? mm$`)
}

async function expectCutToLengthRows(page: Page, expected: readonly CutToLengthLineAnswer[]) {
  const detail = page.getByRole('region', { name: 'Boy kesme ayrıntısı' })
  await expect(detail).toBeVisible()
  const rows = detail.getByRole('table').locator('tbody tr')
  await expect(rows).toHaveCount(expected.length)
  for (const [index, line] of expected.entries()) {
    await expect(rows.nth(index).getByRole('rowheader')).toHaveText(String(line.sequence))
    await expect(rows.nth(index).getByRole('cell').nth(0)).toHaveText(displayedLengthPattern(line.lengthMm))
    await expect(rows.nth(index).getByRole('cell').nth(1)).toHaveText(String(line.count))
  }
}

async function expectCutToLengthLines(page: Page) {
  const detail = page.getByRole('region', { name: 'Boy kesme ayrıntısı' })
  await expect(detail).toBeVisible()
  const rows = detail.getByRole('table').locator('tbody tr')
  await expect(rows).toHaveCount(2)
  await expect(rows.nth(0).getByRole('rowheader')).toHaveText('40')
  await expect(rows.nth(0).getByRole('cell').nth(0)).toHaveText(/^6000(?:[.,]0+)? mm$/)
  await expect(rows.nth(0).getByRole('cell').nth(1)).toHaveText('3')
  await expect(rows.nth(1).getByRole('rowheader')).toHaveText('-7')
  await expect(rows.nth(1).getByRole('cell').nth(0)).toHaveText(/^2500[.,]5 mm$/)
  await expect(rows.nth(1).getByRole('cell').nth(1)).toHaveText('2')
}

interface BrowserIdentityController {
  readonly rewritten: Set<Request>
  readonly current: () => { readonly actor: string; readonly sessionId: string }
  readonly set: (actor: string, sessionId: string) => void
}

interface BrowserIdentityAnswer {
  readonly userId: string
  readonly authenticationSessionBinding: string | null
}

const browserIdentities = new WeakMap<BrowserContext, () => { readonly actor: string; readonly sessionId: string }>()

function developmentIdentityHeaders(context: BrowserContext): Record<string, string> {
  const identity = browserIdentities.get(context)?.()
  if (identity === undefined) throw new Error('browser context has no registered Development identity')
  return {
    'x-development-user': identity.actor,
    'x-development-session': identity.sessionId,
  }
}

async function asSessionActor(
  context: BrowserContext,
  initialActor: string,
  initialSessionId = randomUUID(),
): Promise<BrowserIdentityController> {
  const rewritten = new Set<Request>()
  let identity: { actor: string; sessionId: string } = { actor: initialActor, sessionId: initialSessionId }
  browserIdentities.set(context, () => identity)
  await context.route('**/api/v1/**', async (route: Route) => {
    rewritten.add(route.request())
    await route.fallback({
      headers: {
        ...route.request().headers(),
        ...developmentIdentityHeaders(context),
      },
    })
  })
  return {
    rewritten,
    current: () => identity,
    set: (actor, sessionId) => { identity = { actor, sessionId } },
  }
}

async function asActor(context: BrowserContext, actor: string): Promise<Set<Request>> {
  return (await asSessionActor(context, actor)).rewritten
}

async function readBrowserIdentity(page: Page): Promise<{
  readonly answer: BrowserIdentityAnswer
  readonly sessionHeader: string | undefined
}> {
  const responsePromise = page.waitForResponse((response) =>
    IDENTITY_ME_RE.test(response.url()) && response.request().method() === 'GET')
  await page.evaluate(async () => {
    const response = await fetch('/api/v1/identity/me', { cache: 'no-store' })
    await response.arrayBuffer()
  })
  const response = await responsePromise
  expect(response.status()).toBe(200)
  const answer = await response.json() as BrowserIdentityAnswer
  expect(answer.userId).toMatch(/^[0-9a-f-]{36}$/i)
  expect(answer.authenticationSessionBinding).toMatch(/^v1\.[0-9a-f]{64}$/)
  return {
    answer,
    sessionHeader: response.request().headers()['x-development-session'],
  }
}

function watchAnswers(page: Page): Request[] {
  const answered: Request[] = []
  page.on('requestfinished', (request) => {
    if (new URL(request.url()).pathname.startsWith('/api/v1/')) answered.push(request)
  })
  return answered
}

function expectEveryAnswerRewritten(answered: readonly Request[], rewritten: ReadonlySet<Request>) {
  expect(answered.filter((request) => !rewritten.has(request)).map((request) => request.url())).toEqual([])
}

/**
 * URT-D2 (U2-d): a plan's preparer never approves it. The recorder prepared the plan; in the same tab the Development
 * identity becomes the separate SENTETIK plan approver (its own fresh session), the screen re-reads the plan and the
 * approver approves it; then the recorder's own session comes back and the screen re-reads the approved plan.
 */
async function approveAsSeparateApprover(
  page: Page,
  identity: BrowserIdentityController,
  planId: string,
  onApproverScreen: (approved: Response) => Promise<void> = async () => {},
): Promise<Response> {
  const preparer = identity.current()
  identity.set(env.seed.approverActor, randomUUID())
  const approverRead = page.waitForResponse(
    (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(planId) && response.request().method() === 'GET',
  )
  await page.reload()
  expect((await approverRead).status()).toBe(200)
  const approvalResponse = page.waitForResponse(
    (response) => PLAN_APPROVAL_RE.test(response.url()) && response.request().method() === 'POST',
  )
  const approvedFreshRead = page.waitForResponse(
    (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(planId) && response.request().method() === 'GET',
  )
  await page.getByRole('button', { name: 'Planı onayla', exact: true }).click()
  const approved = await approvalResponse
  expect(approved.status()).toBe(200)
  expect((await approvedFreshRead).status()).toBe(200)
  await expect(page.getByText('Plan onaylandı ve güncel kayıt yeniden okundu.', { exact: true })).toBeVisible()
  await onApproverScreen(approved)
  identity.set(preparer.actor, preparer.sessionId)
  const preparerRead = page.waitForResponse(
    (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(planId) && response.request().method() === 'GET',
  )
  await page.reload()
  expect((await preparerRead).status()).toBe(200)
  await expect(page.getByText('Onaylı', { exact: true })).toBeVisible()
  return approved
}

function storedPlanInputRows(page: Page) {
  return page.getByRole('region', { name: 'Planlanan ana rulolar' })
}

/**
 * URT-D25: a paint-line plan names its paint product from Product's explicit company membership list and its supplier
 * from Cari; the form previews and saves only after both are chosen. MfgBrowserSeed puts SAC-1 on that list and opens
 * the SENTETIK "Boya tedarikcisi" supplier.
 */
async function choosePaintSelection(page: Page): Promise<void> {
  const product = page.getByRole('combobox', { name: 'Kullanılacak boya ürünü', exact: true })
  const productOption = product.locator('option', { hasText: 'SAC-1' })
  await expect(productOption).toHaveCount(1)
  await product.selectOption((await productOption.getAttribute('value'))!)
  const supplier = page.getByRole('combobox', { name: 'Boya tedarikçisi', exact: true })
  const supplierOption = supplier.locator('option', { hasText: 'Boya tedarikcisi' })
  await expect(supplierOption).toHaveCount(1)
  await supplier.selectOption((await supplierOption.getAttribute('value'))!)
}

async function openPlanForm(
  page: Page,
  roll: MfgRollSeed,
  workCenterId = env.seed.workCenterId,
): Promise<CandidateAnswer> {
  await page.goto('/uretim/emirler')
  await expect(page.getByRole('heading', { name: 'Üretim emirleri' })).toBeVisible()
  const createActions = page.getByRole('link', { name: 'Yeni üretim planı' })
  await expect(createActions).toHaveCount(1)
  await createActions.click()
  await expect(page.getByRole('heading', { name: 'Yeni taslak plan' })).toBeVisible()

  await page.getByRole('combobox', { name: 'İş merkezi' }).selectOption(workCenterId)
  await page.getByLabel('Etiket, ürün veya lot ara').fill(roll.labelCode)
  const candidatesAnswer = page.waitForResponse(
    (response) => CANDIDATES_RE.test(response.url()) && response.request().method() === 'GET',
  )
  await page.getByRole('button', { name: 'Ara', exact: true }).click()
  const response = await candidatesAnswer
  expect(response.status()).toBe(200)
  const candidates = (await response.json()) as { items: CandidateAnswer[] }
  const candidate = candidates.items.find((item) => item.labelId === roll.labelId)
  expect(candidate).toMatchObject({ labelId: roll.labelId, draftSelectable: true })
  expect(candidate?.labelVersion).toMatch(/^[1-9][0-9]*$/)
  expect(candidate?.physicalKg).toMatch(/^(?:0|[1-9][0-9]*)(?:\.[0-9]+)?$/)
  expect(Number(candidate?.physicalKg)).toBeGreaterThan(0)
  const plannedKg = candidate!.physicalKg

  const row = page.getByRole('row', { name: new RegExp(roll.labelCode) })
  await expect(row).toContainText(`${plannedKg} kg`)
  await row.getByRole('button', { name: 'Ekle', exact: true }).click()
  await page.getByRole('textbox', { name: `${roll.labelCode} planlanan kg` }).fill(plannedKg)
  return candidate as CandidateAnswer
}

async function readPlan(api: APIRequestContext, planId: string) {
  const response = await api.get(`/api/v1/manufacturing/plans/${planId}`)
  return { response, body: response.status() === 200 ? await response.json() as Record<string, unknown> : null }
}

async function readCanonicalWorkCenters(api: APIRequestContext): Promise<ReadonlyMap<CanonicalProcess, WorkCenterAnswer>> {
  const response = await api.get('/api/v1/organization/work-centers')
  expect(response.status()).toBe(200)
  const body = await response.json() as unknown
  expect(Array.isArray(body)).toBe(true)

  const result = new Map<CanonicalProcess, WorkCenterAnswer>()
  for (const process of CANONICAL_PROCESSES) {
    const row = (body as unknown[]).find((candidate) =>
      typeof candidate === 'object' && candidate !== null
        && (candidate as Record<string, unknown>).kind === process)
    if (typeof row !== 'object' || row === null) {
      throw new Error(`fixture must publish one ${process} work center`)
    }
    const id = (row as Record<string, unknown>).id
    if (typeof id !== 'string' || !/^[0-9a-f-]{36}$/.test(id)) {
      throw new Error(`fixture ${process} work center must publish a canonical id`)
    }
    result.set(process, { id, kind: process })
  }
  return result
}

test.describe('MFG plan create and reopen (real Inventory parent roll)', () => {
  test('M01.3: the real identity endpoint keeps F5 in one session and isolates A to B to A re-entry', async ({ page, context }) => {
    const firstSession = randomUUID()
    const otherActorSession = randomUUID()
    const reentrySession = randomUUID()
    const identity = await asSessionActor(context, env.seed.recorderActor, firstSession)
    const answered = watchAnswers(page)

    await page.goto('/uretim/emirler')
    const first = await readBrowserIdentity(page)
    expect(first.sessionHeader).toBe(firstSession)

    await page.reload()
    const refreshed = await readBrowserIdentity(page)
    expect(refreshed.sessionHeader).toBe(firstSession)
    expect(refreshed.answer).toEqual(first.answer)

    identity.set(env.seed.readerActor, otherActorSession)
    await page.reload()
    const otherActor = await readBrowserIdentity(page)
    expect(otherActor.sessionHeader).toBe(otherActorSession)
    expect(otherActor.answer.userId).not.toBe(first.answer.userId)
    expect(otherActor.answer.authenticationSessionBinding)
      .not.toBe(first.answer.authenticationSessionBinding)

    identity.set(env.seed.recorderActor, reentrySession)
    await page.reload()
    const reentered = await readBrowserIdentity(page)
    expect(reentered.sessionHeader).toBe(reentrySession)
    expect(reentered.answer.userId).toBe(first.answer.userId)
    expect(reentered.answer.authenticationSessionBinding)
      .not.toBe(first.answer.authenticationSessionBinding)
    expect(reentered.answer.authenticationSessionBinding)
      .not.toBe(otherActor.answer.authenticationSessionBinding)

    expectEveryAnswerRewritten(answered, identity.rewritten)
  })

  test('P02.1: a real cut-sheet nominal length stays exact and separate from cut lines through revision and reopen', async ({ page, context }) => {
    const rewritten = await asActor(context, env.seed.recorderActor)
    const answered = watchAnswers(page)
    const productApi = await apiAs(env, PRODUCT_ACTOR)
    const recorderApi = await apiAs(env, env.seed.recorderActor)
    const productName = `SENTETIK P02.1 ${randomUUID()} 3 mm x 248 mm x 2500,125 mm sac`
    const labelId = randomUUID()
    const labelCode = `SYN-P021-SHEET-${labelId.replaceAll('-', '')}`
    const cutLine = { lineId: randomUUID(), sequence: 13, lengthMm: '6000', count: 2 }

    try {
      const productCreated = await productApi.post('/api/v1/products', {
        data: {
          name: productName,
          groupId: SAC_GROUP_ID,
          familyId: CUT_SHEET_FAMILY_ID,
          references: {
            templateId: CUT_SHEET_TEMPLATE_ID,
            templateVersion: '1',
            attributes: {
              'thickness-mm': 3,
              'width-mm': 248,
              'length-mm': 2500.125,
              'steel-grade': 'S235JR',
              coating: 'uncoated',
            },
            units: { stock: KILOGRAM_UNIT_ID, sales: KILOGRAM_UNIT_ID },
          },
        },
        headers: { 'Idempotency-Key': randomUUID() },
      })
      const productCreatedText = await productCreated.text()
      expect(productCreated.status(), productCreatedText).toBe(201)
      const productDraft = JSON.parse(productCreatedText) as {
        card: { product: { id: string; lifecycle: string; version: string } }
      }
      expect(productDraft.card.product).toMatchObject({ lifecycle: 'Draft', version: '1' })

      const productActivated = await productApi.post(
        `/api/v1/products/${productDraft.card.product.id}/activation`,
        {
          data: { expectedVersion: productDraft.card.product.version },
          headers: { 'Idempotency-Key': randomUUID() },
        },
      )
      const productActivatedText = await productActivated.text()
      expect(productActivated.status(), productActivatedText).toBe(200)
      const activeProduct = JSON.parse(productActivatedText) as {
        card: {
          product: { id: string; lifecycle: string; version: string }
          references: { attributes: Record<string, unknown> }
        }
      }
      expect(activeProduct.card.product).toMatchObject({
        id: productDraft.card.product.id,
        lifecycle: 'Active',
        version: '2',
      })
      expect(activeProduct.card.references.attributes['length-mm']).toBe(2500.125)

      const opening = await recorderApi.post('/api/v1/inventory/opening-counts', {
        data: {
          countId: randomUUID(),
          locationId: env.seed.output.locationId,
          countedOn: '2026-09-18',
          sheetReference: `P02.1-${labelId}`,
          lines: [{
            lineId: randomUUID(),
            labelId,
            labelCode,
            lotId: randomUUID(),
            heatNumber: null,
            coilNumber: null,
            productId: activeProduct.card.product.id,
            productVersion: activeProduct.card.product.version,
            quantityKg: '1000',
          }],
        },
        headers: { 'Idempotency-Key': randomUUID() },
      })
      const openingText = await opening.text()
      expect(opening.status(), openingText).toBe(201)

      const candidates = await recorderApi.get('/api/v1/inventory/references/parent-rolls', {
        params: { q: labelCode, limit: 25 },
      })
      const candidatesText = await candidates.text()
      expect(candidates.status(), candidatesText).toBe(200)
      const candidate = (JSON.parse(candidatesText) as { items: CandidateAnswer[] }).items
        .find((item) => item.labelId === labelId)
      expect(candidate).toMatchObject({ labelId, physicalKg: '1000', draftSelectable: true })
      expect(candidate?.labelVersion).toMatch(/^[1-9][0-9]*$/)

      const workCenters = await readCanonicalWorkCenters(recorderApi)
      const cutToLength = workCenters.get('CutToLength')!
      const planId = randomUUID()
      const planInput = {
        parentRollId: labelId,
        plannedKg: '1000',
        expectedLabelVersion: candidate!.labelVersion,
      }
      const cutToLengthSpec = { lines: [cutLine] }
      const created = await recorderApi.post('/api/v1/manufacturing/plans', {
        data: {
          planId,
          workCenterId: cutToLength.id,
          inputs: [planInput],
          target: null,
          cutToLengthSpec,
        },
        headers: { 'Idempotency-Key': randomUUID() },
      })
      const createdText = await created.text()
      expect(created.status(), createdText).toBe(201)
      const createdPlan = JSON.parse(createdText) as {
        inputs: Array<{ technicalSnapshot: { lengthMm: string | null } }>
        cutToLengthSpec: CutToLengthSpecAnswer | null
      }
      expect(createdPlan.inputs[0].technicalSnapshot.lengthMm).toBe('2500.125')
      expect(createdPlan.cutToLengthSpec).toEqual(cutToLengthSpec)

      await page.goto(`/uretim/plan/${planId}`)
      await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
      const inputRegion = page.getByRole('region', { name: 'Planlanan ana rulolar' })
      await expect(inputRegion.getByText(/^Nominal ürün boyu:/))
        .toHaveText('Nominal ürün boyu: 2500.125 mm')
      const cutRegion = page.getByRole('region', { name: 'Boy kesme ayrıntısı' })
      await expect(cutRegion.getByText(/^6000(?:[.,]0+)? mm$/)).toBeVisible()
      await expect(cutRegion.getByText(/2500[.,]125/)).toHaveCount(0)

      const revised = await recorderApi.post(`/api/v1/manufacturing/plans/${planId}/revision`, {
        data: {
          expectedVersion: 1,
          workCenterId: cutToLength.id,
          inputs: [{ ...planInput, plannedKg: '900' }],
          target: null,
          cutToLengthSpec,
          reason: 'P02.1 snapshot korunumu',
        },
        headers: { 'Idempotency-Key': randomUUID() },
      })
      const revisedText = await revised.text()
      expect(revised.status(), revisedText).toBe(200)
      const revisedPlan = JSON.parse(revisedText) as {
        inputs: Array<{ technicalSnapshot: { lengthMm: string | null } }>
        cutToLengthSpec: CutToLengthSpecAnswer | null
      }
      expect(revisedPlan.inputs[0].technicalSnapshot.lengthMm).toBe('2500.125')
      expect(revisedPlan.cutToLengthSpec).toEqual(cutToLengthSpec)

      await page.reload()
      const reopenedInputs = page.getByRole('region', { name: 'Planlanan ana rulolar' })
      await expect(reopenedInputs.getByText(/^Nominal ürün boyu:/))
        .toHaveText('Nominal ürün boyu: 2500.125 mm')
      await expectCutToLengthRows(page, [cutLine])

      const freshPlan = await recorderApi.get(`/api/v1/manufacturing/plans/${planId}`)
      expect(freshPlan.status()).toBe(200)
      expect((await freshPlan.json()) as unknown).toMatchObject({
        version: 2,
        inputs: [{ technicalSnapshot: { lengthMm: '2500.125' } }],
        cutToLengthSpec,
      })
      const history = await recorderApi.get(`/api/v1/manufacturing/plans/${planId}/revisions`)
      expect(history.status()).toBe(200)
      const revisions = (await history.json()) as {
        revisions: Array<{
          revision: number
          inputs: Array<{ technicalSnapshot: { lengthMm: string | null } }>
          cutToLengthSpec: CutToLengthSpecAnswer | null
        }>
      }
      expect(revisions.revisions.map((entry) => entry.revision)).toEqual([0, 1])
      for (const entry of revisions.revisions) {
        expect(entry.inputs[0].technicalSnapshot.lengthMm).toBe('2500.125')
        expect(entry.cutToLengthSpec).toEqual(cutToLengthSpec)
      }
    } finally {
      await productApi.dispose()
      await recorderApi.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('each canonical process follows the same authorized save and fresh-reopen path', async ({ page, context }) => {
    const rewritten = await asActor(context, env.seed.recorderActor)
    const answered = watchAnswers(page)
    const api = await apiAs(env, env.seed.recorderActor)

    try {
      const workCenters = await readCanonicalWorkCenters(api)
      for (const process of CANONICAL_PROCESSES) {
        const workCenter = workCenters.get(process)!
        const candidate = await openPlanForm(page, env.seed.rolls.planCreate, workCenter.id)
        if (process === 'Paint') await choosePaintSelection(page)
        const sentPlan = page.waitForRequest((request) => PLAN_POST_RE.test(request.url()) && request.method() === 'POST')
        await page.getByRole('button', { name: 'Taslak planı kaydet', exact: true }).click()
        const sent = await sentPlan
        const body = sent.postDataJSON() as {
          planId: string
          workCenterId: string
          inputs: Array<{ parentRollId: string; expectedLabelVersion: string }>
        }
        expect(body).toMatchObject({
          workCenterId: workCenter.id,
          inputs: [{ parentRollId: candidate.labelId, expectedLabelVersion: candidate.labelVersion }],
        })
        await expect(page.getByRole('heading', { name: 'Taslak plan kaydedildi' })).toBeVisible()

        const freshRead = page.waitForResponse(
          (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(body.planId)
            && response.request().method() === 'GET',
        )
        await page.getByRole('link', { name: 'Formu kapat ve planı yeniden aç' }).click()
        expect((await freshRead).status()).toBe(200)
        await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
        await expect(page.locator('dt', { hasText: /^Proses$/ }).locator('..').getByText(process, { exact: true }))
          .toBeVisible()

        const stored = await readPlan(api, body.planId)
        expect(stored.response.status()).toBe(200)
        expect(stored.body).toMatchObject({
          planId: body.planId,
          companyId: env.seed.companyId,
          workCenterId: workCenter.id,
          process,
          status: 'Draft',
          version: 1,
        })
      }
    } finally {
      await api.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('the in-list action saves, reopens and approves the plan, then creates and opens its order', async ({ page, context }) => {
    const identity = await asSessionActor(context, env.seed.recorderActor)
    const rewritten = identity.rewritten
    const answered = watchAnswers(page)
    const candidate = await openPlanForm(page, env.seed.rolls.planCreate)

    const sentPlan = page.waitForRequest((request) => PLAN_POST_RE.test(request.url()) && request.method() === 'POST')
    await page.getByRole('button', { name: 'Taslak planı kaydet', exact: true }).click()
    const sent = await sentPlan
    const body = sent.postDataJSON() as {
      planId: string
      workCenterId: string
      inputs: Array<{ parentRollId: string; plannedKg: string; expectedLabelVersion: string }>
    }
    expect(sent.headers()['idempotency-key']).toMatch(/^[0-9a-f-]{36}$/)
    expect(body).toMatchObject({
      workCenterId: env.seed.workCenterId,
      inputs: [{
        parentRollId: candidate.labelId,
        plannedKg: '1000',
        expectedLabelVersion: candidate.labelVersion,
      }],
    })
    await expect(page.getByRole('heading', { name: 'Taslak plan kaydedildi' })).toBeVisible()
    await expect(page.getByText(body.planId, { exact: false })).toBeVisible()

    const freshRead = page.waitForResponse(
      (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(body.planId)
        && response.request().method() === 'GET',
    )
    await page.getByRole('link', { name: 'Formu kapat ve planı yeniden aç' }).click()
    expect((await freshRead).status()).toBe(200)
    expect(new URL(page.url()).pathname).toBe(`/uretim/plan/${body.planId}`)
    await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
    await expect(page.getByText(body.planId, { exact: true })).toBeVisible()
    await expect(storedPlanInputRows(page).getByRole('row', { name: new RegExp(`${candidate.labelId}.*1000`) }))
      .toBeVisible()

    const api = await apiAs(env, env.seed.recorderActor)
    try {
      const stored = await readPlan(api, body.planId)
      expect(stored.response.status()).toBe(200)
      expect(stored.body).toMatchObject({
        planId: body.planId,
        companyId: env.seed.companyId,
        status: 'Draft',
        workCenterId: env.seed.workCenterId,
        inputs: [{ parentRollId: candidate.labelId, plannedKg: '1000' }],
      })
    } finally {
      await api.dispose()
    }

    // URT-D66 (2), URT-D70: the plan is approved only with a termin that is not before today's business day.
    await enterTermin(page, body.planId)

    // URT-D2: the separate SENTETIK plan approver approves; the recorder resumes for the order.
    const approved = await approveAsSeparateApprover(page, identity, body.planId)
    expect(approved.request().headers()['idempotency-key']).toMatch(/^[0-9a-f-]{36}$/)
    expect(approved.request().postDataJSON()).toEqual({ expectedVersion: 1 })

    const orderResponse = page.waitForResponse(
      (response) => ORDER_POST_RE.test(response.url()) && response.request().method() === 'POST',
    )
    const orderFreshRead = page.waitForResponse(
      (response) => ORDER_GET_RE.test(response.url()) && response.request().method() === 'GET',
    )
    await page.getByRole('button', { name: 'Üretim emri oluştur', exact: true }).click()
    const created = await orderResponse
    expect(created.status()).toBe(201)
    expect(created.request().headers()['idempotency-key']).toMatch(/^[0-9a-f-]{36}$/)
    const orderBody = created.request().postDataJSON() as { orderId: string; planId: string }
    expect(orderBody.planId).toBe(body.planId)
    expect(orderBody.orderId).toMatch(/^[0-9a-f-]{36}$/)
    expect((await orderFreshRead).status()).toBe(200)
    expect(new URL(page.url()).pathname).toBe(`/uretim/emir/${orderBody.orderId}`)
    await expect(page.getByRole('heading', { name: 'Üretim emri' })).toBeVisible()
    await expect(page.getByText(orderBody.orderId, { exact: true })).toBeVisible()

    const verify = await apiAs(env, env.seed.recorderActor)
    try {
      const currentPlan = await readPlan(verify, body.planId)
      expect(currentPlan.response.status()).toBe(200)
      expect(currentPlan.body).toMatchObject({ planId: body.planId, status: 'Approved', version: 2 })
      expect(await readOrder(env, orderBody.orderId)).toMatchObject({
        orderId: orderBody.orderId,
        planId: body.planId,
        companyId: env.seed.companyId,
        status: 'Open',
        version: 1,
      })
    } finally {
      await verify.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('a saved plan whose screen was closed is found in the plan list, reopened, approved and ordered', async ({ page, context }) => {
    const identity = await asSessionActor(context, env.seed.recorderActor)
    const rewritten = identity.rewritten
    const answered = watchAnswers(page)
    const candidate = await openPlanForm(page, env.seed.rolls.planClosed)

    const sentPlan = page.waitForRequest((request) => PLAN_POST_RE.test(request.url()) && request.method() === 'POST')
    await page.getByRole('button', { name: 'Taslak planı kaydet', exact: true }).click()
    const body = (await sentPlan).postDataJSON() as { planId: string }
    await expect(page.getByRole('heading', { name: 'Taslak plan kaydedildi' })).toBeVisible()
    const reference = body.planId.slice(-8)

    // Close the screen: the user leaves for the order list, and the plan's URL is no longer in hand.
    await page.goto('/uretim/emirler')
    await expect(page.getByRole('heading', { name: 'Üretim emirleri' })).toBeVisible()

    // Find it again from the order list, through the plan list's own server read.
    const listAnswer = page.waitForResponse(
      (response) => PLAN_LIST_RE.test(response.url()) && response.request().method() === 'GET',
    )
    await page.getByRole('link', { name: 'Üretim planları', exact: true }).click()
    const list = await listAnswer
    expect(list.status()).toBe(200)
    expect(list.request().headers()['x-company-id']).toBe(env.seed.companyId)
    expect(new URL(page.url()).pathname).toBe('/uretim/planlar')
    await expect(page.getByRole('heading', { name: 'Üretim planları' })).toBeVisible()
    const listed = (await list.json()) as { plans: Array<Record<string, unknown>>; nextCursor: string | null }
    expect(listed.plans.find((row) => row.planId === body.planId)).toMatchObject({
      planId: body.planId,
      workCenterId: env.seed.workCenterId,
      status: 'Draft',
      version: 1,
      plannedRollCount: 1,
      plannedInputKg: '1000',
      approvedAtUtc: null,
    })
    const row = page.getByRole('row', { name: new RegExp(reference) })
    await expect(row).toContainText('Taslak')
    await expect(row).toContainText('1000')

    // Reopen from the list row: the existing plan detail reads the stored plan afresh.
    const reopened = page.waitForResponse(
      (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(body.planId)
        && response.request().method() === 'GET',
    )
    await row.getByRole('link', { name: new RegExp(reference) }).click()
    expect((await reopened).status()).toBe(200)
    expect(new URL(page.url()).pathname).toBe(`/uretim/plan/${body.planId}`)
    await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
    await expect(storedPlanInputRows(page).getByRole('row', { name: new RegExp(`${candidate.labelId}.*1000`) }))
      .toBeVisible()

    // Downstream: enter the termin (URT-D66 (2), URT-D70), approve, then create the order from the reopened plan.
    await enterTermin(page, body.planId)
    // URT-D2: the separate SENTETIK plan approver approves; the recorder resumes for the order.
    await approveAsSeparateApprover(page, identity, body.planId)

    const orderResponse = page.waitForResponse(
      (response) => ORDER_POST_RE.test(response.url()) && response.request().method() === 'POST',
    )
    await page.getByRole('button', { name: 'Üretim emri oluştur', exact: true }).click()
    const created = await orderResponse
    expect(created.status()).toBe(201)
    const orderBody = created.request().postDataJSON() as { orderId: string; planId: string }
    expect(orderBody.planId).toBe(body.planId)
    await expect(page.getByRole('heading', { name: 'Üretim emri' })).toBeVisible()

    // Back to the reopened plan, and from its own back link to the plan list: the list reads the server again and
    // the same plan now reads as approved; the Draft filter no longer shows it.
    await page.goBack()
    await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
    expect(new URL(page.url()).pathname).toBe(`/uretim/plan/${body.planId}`)
    const backToList = page.waitForResponse(
      (response) => PLAN_LIST_RE.test(response.url()) && response.request().method() === 'GET',
    )
    await page.getByRole('link', { name: '← Üretim planları', exact: true }).click()
    const relisted = await backToList
    expect(relisted.status()).toBe(200)
    expect(relisted.request().headers()['x-company-id']).toBe(env.seed.companyId)
    expect(new URL(page.url()).pathname).toBe('/uretim/planlar')
    await expect(page.getByRole('heading', { name: 'Üretim planları' })).toBeVisible()
    await expect(page.getByRole('row', { name: new RegExp(reference) })).toContainText('Onaylı')
    const draftsAnswer = page.waitForResponse(
      (response) => PLAN_LIST_RE.test(response.url()) && response.url().includes('status=Draft')
        && response.request().method() === 'GET',
    )
    await page.getByLabel('Durum').selectOption('Draft')
    const drafts = await draftsAnswer
    expect(drafts.status()).toBe(200)
    const draftPage = (await drafts.json()) as { plans: Array<{ planId: string }> }
    expect(draftPage.plans.some((plan) => plan.planId === body.planId)).toBe(false)
    await expect(page.getByRole('row', { name: new RegExp(reference) })).toHaveCount(0)

    const verify = await apiAs(env, env.seed.recorderActor)
    try {
      const currentPlan = await readPlan(verify, body.planId)
      expect(currentPlan.body).toMatchObject({ planId: body.planId, status: 'Approved', version: 2 })
      expect(await readOrder(env, orderBody.orderId)).toMatchObject({
        orderId: orderBody.orderId,
        planId: body.planId,
        companyId: env.seed.companyId,
        status: 'Open',
      })
      // The API list agrees with the screen: the approved plan is in this company's Approved page.
      const approvedList = await verify.get('/api/v1/manufacturing/plans?status=Approved&pageSize=100')
      expect(approvedList.status()).toBe(200)
      expect(((await approvedList.json()) as { plans: Array<{ planId: string }> }).plans.map((plan) => plan.planId))
        .toContain(body.planId)
    } finally {
      await verify.dispose()
    }

    const otherCompany = await request.newContext({
      baseURL: env.apiBaseUrl,
      extraHTTPHeaders: {
        'X-Development-User': env.seed.recorderActor,
        'X-Company-Id': OTHER_COMPANY,
        'X-Correlation-Id': `mfg-ci-${randomUUID()}`,
      },
    })
    try {
      // The recorder holds no grant in the other company: refused before anything is read.
      expect((await otherCompany.get('/api/v1/manufacturing/plans')).status()).toBe(403)
    } finally {
      await otherCompany.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('an undelivered save is replayed with the same key and creates one plan', async ({ page, context }) => {
    const rewritten = await asActor(context, env.seed.recorderActor)
    const answered = watchAnswers(page)
    await openPlanForm(page, env.seed.rolls.planReplay)

    let firstRequest: Request | null = null
    let firstStatus: number | null = null
    await page.route(PLAN_POST_RE, async (route) => {
      if (firstRequest !== null) return route.fallback()
      firstRequest = route.request()
      const response = await route.fetch({
        headers: { ...route.request().headers(), ...developmentIdentityHeaders(context) },
      })
      firstStatus = response.status()
      await route.abort('failed')
    })

    await page.getByRole('button', { name: 'Taslak planı kaydet', exact: true }).click()
    await expect(page.getByText('Sonuç belirsiz.', { exact: false })).toBeVisible()
    expect(firstStatus).toBe(201)
    const first = firstRequest as Request | null
    expect(first).not.toBeNull()
    const firstBody = first!.postDataJSON() as { planId: string }
    const firstKey = first!.headers()['idempotency-key']

    const replayed = page.waitForResponse(
      (response) => PLAN_POST_RE.test(response.url()) && response.request().method() === 'POST',
    )
    await page.getByRole('button', { name: 'Yeniden gönder', exact: true }).click()
    const replay = await replayed
    expect(replay.status()).toBe(201)
    expect(replay.headers()['idempotency-replayed']).toBe('true')
    expect(replay.request().headers()['idempotency-key']).toBe(firstKey)
    expect(replay.request().postDataJSON()).toEqual(first!.postDataJSON())
    await expect(page.getByText('Önceki kayıtlı sonuç yeniden gösterildi.', { exact: true })).toBeVisible()

    const api = await apiAs(env, env.seed.recorderActor)
    try {
      const stored = await readPlan(api, firstBody.planId)
      expect(stored.response.status()).toBe(200)
      expect(stored.body).toMatchObject({ planId: firstBody.planId, status: 'Draft', version: 1 })
    } finally {
      await api.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('ordered slitting lines survive committed response loss and reopen as a fixed specification', async ({ page, context }) => {
    const rewritten = await asActor(context, env.seed.recorderActor)
    const answered = watchAnswers(page)
    const candidate = await openPlanForm(page, env.seed.rolls.slittingSpec)
    const expectedSpec = {
      lines: [
        { bandWidthMm: '150.000', count: 4 },
        { bandWidthMm: '240.50', count: 3 },
      ],
      windingTargetKg: '2000.00',
    }

    await page.getByRole('checkbox', { name: 'Sıralı bant planı ekle' }).check()
    await page.getByLabel('Bant 1 genişliği mm').fill(expectedSpec.lines[0].bandWidthMm)
    await page.getByLabel('Bant 1 adedi').fill(String(expectedSpec.lines[0].count))
    await page.getByRole('button', { name: 'Bant satırı ekle', exact: true }).click()
    await page.getByLabel('Bant 2 genişliği mm').fill(expectedSpec.lines[1].bandWidthMm)
    await page.getByLabel('Bant 2 adedi').fill(String(expectedSpec.lines[1].count))
    const finalPreview = page.waitForResponse((response) => {
      if (!PLAN_PREVIEW_RE.test(response.url()) || response.request().method() !== 'POST') return false
      const body = response.request().postDataJSON() as { slittingSpec?: unknown }
      return JSON.stringify(body.slittingSpec) === JSON.stringify(expectedSpec)
    })
    await page.getByLabel('İsteğe bağlı sarım hedefi (kg)').fill(expectedSpec.windingTargetKg)
    const preview = await finalPreview
    expect(preview.status()).toBe(200)
    expect((preview.request().postDataJSON() as { slittingSpec: unknown }).slittingSpec).toEqual(expectedSpec)

    let committedRequest: Request | null = null
    let committedStatus: number | null = null
    await page.route(PLAN_POST_RE, async (route) => {
      if (committedRequest !== null) return route.fallback()
      committedRequest = route.request()
      const response = await route.fetch({
        headers: { ...route.request().headers(), ...developmentIdentityHeaders(context) },
      })
      committedStatus = response.status()
      await route.abort('failed')
    })

    await page.getByRole('button', { name: 'Taslak planı kaydet', exact: true }).click()
    await expect(page.getByText('Sonuç belirsiz.', { exact: false })).toBeVisible()
    expect(committedStatus).toBe(201)
    const first = committedRequest as Request | null
    expect(first).not.toBeNull()
    const firstBody = first!.postDataJSON() as {
      planId: string
      workCenterId: string
      inputs: Array<{ parentRollId: string; plannedKg: string; expectedLabelVersion: string }>
      slittingSpec: typeof expectedSpec
    }
    const firstKey = first!.headers()['idempotency-key']
    expect(firstBody).toMatchObject({
      workCenterId: env.seed.workCenterId,
      inputs: [{
        parentRollId: candidate.labelId,
        plannedKg: '1000',
        expectedLabelVersion: candidate.labelVersion,
      }],
      slittingSpec: expectedSpec,
    })
    expect(firstBody.slittingSpec).toEqual(
      (preview.request().postDataJSON() as { slittingSpec: typeof expectedSpec }).slittingSpec,
    )

    const replayed = page.waitForResponse(
      (response) => PLAN_POST_RE.test(response.url()) && response.request().method() === 'POST',
    )
    await page.getByRole('button', { name: 'Yeniden gönder', exact: true }).click()
    const replay = await replayed
    expect(replay.status()).toBe(201)
    expect(replay.headers()['idempotency-replayed']).toBe('true')
    expect(replay.request().headers()['idempotency-key']).toBe(firstKey)
    expect(replay.request().postDataJSON()).toEqual(first!.postDataJSON())
    await expect(page.getByText('Önceki kayıtlı sonuç yeniden gösterildi.', { exact: true })).toBeVisible()

    const api = await apiAs(env, env.seed.recorderActor)
    try {
      const stored = await readPlan(api, firstBody.planId)
      expect(stored.response.status()).toBe(200)
      expect(stored.body).toMatchObject({
        planId: firstBody.planId,
        status: 'Draft',
        version: 1,
        inputs: [{ parentRollId: candidate.labelId, plannedKg: '1000' }],
        slittingSpec: {
          lines: [{ bandWidthMm: '150', count: 4 }, { bandWidthMm: '240.5', count: 3 }],
          windingTargetKg: '2000',
        },
      })
    } finally {
      await api.dispose()
    }

    await page.goto('/uretim/emirler')
    const listAnswer = page.waitForResponse(
      (response) => PLAN_LIST_RE.test(response.url()) && response.request().method() === 'GET',
    )
    await page.getByRole('link', { name: 'Üretim planları', exact: true }).click()
    const listed = (await (await listAnswer).json()) as { plans: Array<{ planId: string }> }
    expect(listed.plans.filter((plan) => plan.planId === firstBody.planId)).toHaveLength(1)
    const reference = firstBody.planId.slice(-8)
    const freshRead = page.waitForResponse(
      (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(firstBody.planId)
        && response.request().method() === 'GET',
    )
    await page.getByRole('row', { name: new RegExp(reference) }).getByRole('link', { name: new RegExp(reference) }).click()
    expect((await freshRead).status()).toBe(200)
    await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
    const specHeading = page.getByRole('heading', { name: 'Dilme ayrıntısı' })
    const spec = specHeading.locator('..')
    const rows = spec.getByRole('row')
    await expect(rows.nth(1)).toContainText('150 mm')
    await expect(rows.nth(1)).toContainText('4')
    await expect(rows.nth(2)).toContainText('240.5 mm')
    await expect(rows.nth(2)).toContainText('3')
    await expect(spec.getByText('Sarım hedefi: 2000 kg', { exact: true })).toBeVisible()
    // AT-044 is answered (URT-D37, URT-D111): a slitting Draft is revised like any Draft, its raw kg capped by the
    // label's physical kg on the server, so the edit action is offered and the old "waits for a decision" note is gone.
    await expect(page.getByRole('button', { name: 'Planı düzenle', exact: true })).toBeVisible()
    await expect(page.getByText(/AT-044/)).toHaveCount(0)
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('AT-061 / AT-062: the form previews the typed content live through the server calculator and writes nothing', async ({ page, context }) => {
    const rewritten = await asActor(context, env.seed.recorderActor)
    const answered = watchAnswers(page)
    const api = await apiAs(env, env.seed.recorderActor)
    const roll = env.seed.rolls.planCreate
    try {
      const newestPlan = async () => {
        const response = await api.get('/api/v1/manufacturing/plans?pageSize=1')
        expect(response.status()).toBe(200)
        return ((await response.json()) as { plans: Array<{ planId: string }> }).plans[0]?.planId ?? null
      }
      const newestBefore = await newestPlan()

      // No "Hesapla" button: typing the planned kg is enough. The answer for the final content is awaited.
      const previewOf = (kg: string) => page.waitForResponse((response) =>
        PLAN_PREVIEW_RE.test(response.url()) && response.request().method() === 'POST'
          && (response.request().postDataJSON() as { inputs: Array<{ plannedKg: string }> }).inputs[0]?.plannedKg === kg)
      const firstPreview = previewOf('1000')
      const candidate = await openPlanForm(page, roll)
      const response = await firstPreview
      expect(response.status()).toBe(200)
      expect(response.request().headers()['idempotency-key']).toBeUndefined()
      const preview = (await response.json()) as Record<string, unknown>
      expect(preview).toMatchObject({
        calculatorVersion: 'GDC-PLAN-CALC/1',
        workCenterId: env.seed.workCenterId,
        plannedRollCount: 1,
        plannedInputKg: '1000',
        target: null,
        hasRefusal: false,
      })
      // URT-D9: density comes from the approved Settings profile (7850 kg/m³). Slitting line speed is entered on the
      // plan and the net usable width and band lines are not typed yet, so the engine names exactly those; nothing is
      // defaulted (OPEN-007 for what is still undecided).
      const missing = preview.missingParameters as string[]
      expect(missing).toEqual(['lineSpeedMetresPerMinute', 'lines[0].bandWidthMm', 'lines[0].count', 'netUsableWidthMm'])

      const panel = page.getByTestId('plan-preview')
      await expect(panel.getByText(/Önizleme güncel/)).toBeVisible()
      await expect(panel.getByText('1000 kg', { exact: true })).toBeVisible()
      await expect(panel.getByRole('list', { name: 'Eksik parametreler' })).toContainText('lineSpeedMetresPerMinute')
      await expect(panel.getByRole('list', { name: 'Eksik parametreler' })).not.toContainText('densityKgPerCubicMetre')
      await expect(panel).toContainText('varsayılan değer kullanmaz')

      // AT-062: an invalid content is refused with its reason and field; the earlier answer is not shown as current.
      const kg = page.getByRole('textbox', { name: `${roll.labelCode} planlanan kg` })
      const refusedPreview = previewOf('1000.0001')
      await kg.fill('1000.0001')
      const refused = await refusedPreview
      expect(refused.status()).toBe(422)
      expect((await refused.json()) as Record<string, unknown>).toMatchObject({
        code: 'manufacturing_mass_scale_exceeded',
        field: 'inputs.plannedKg',
      })
      await expect(panel.getByRole('alert')).toContainText('manufacturing_mass_scale_exceeded')
      await expect(panel.getByText(/Güncel değil/)).toBeVisible()
      await expect(panel.getByText(/Önizleme güncel/)).toHaveCount(0)

      // A preview is not a record: no plan appeared.
      expect(await newestPlan()).toBe(newestBefore)

      // Back to the valid content, then save: the server's calculation of the saved content is the preview.
      const againPreview = previewOf('1000')
      await kg.fill('1000')
      expect((await againPreview).status()).toBe(200)
      await expect(panel.getByText(/Önizleme güncel/)).toBeVisible()
      const sentPlan = page.waitForRequest((request) => PLAN_POST_RE.test(request.url()) && request.method() === 'POST')
      await page.getByRole('button', { name: 'Taslak planı kaydet', exact: true }).click()
      const body = (await sentPlan).postDataJSON() as {
        planId: string
        workCenterId: string
        inputs: Array<{ parentRollId: string; plannedKg: string; expectedLabelVersion: string }>
        target: null
      }
      await expect(page.getByRole('heading', { name: 'Taslak plan kaydedildi' })).toBeVisible()
      expect(body.inputs).toEqual([{ parentRollId: candidate.labelId, plannedKg: '1000', expectedLabelVersion: candidate.labelVersion }])
      const stored = await readPlan(api, body.planId)
      expect(stored.response.status()).toBe(200)
      const storedBody = stored.body as {
        workCenterId: string
        inputs: Array<{ parentRollId: string; plannedKg: string; commercialContext: null }>
        target: null
      }
      expect(storedBody.inputs).toMatchObject([{ parentRollId: candidate.labelId, plannedKg: '1000', commercialContext: null }])
      const ofSaved = await api.post('/api/v1/manufacturing/plans/preview', {
        data: {
          workCenterId: storedBody.workCenterId,
          inputs: storedBody.inputs.map((input) => ({
            parentRollId: input.parentRollId,
            plannedKg: input.plannedKg,
            expectedLabelVersion: candidate.labelVersion,
            commercialContext: input.commercialContext,
          })),
          target: storedBody.target,
        },
      })
      expect(ofSaved.status()).toBe(200)
      expect(await ofSaved.json()).toEqual(preview)
    } finally {
      await api.dispose()
    }

    // The preview is the plan save's grant: a reader is refused and learns nothing.
    const reader = await apiAs(env, env.seed.readerActor)
    try {
      const denied = await reader.post('/api/v1/manufacturing/plans/preview', {
        data: { workCenterId: env.seed.workCenterId, inputs: [], target: null },
      })
      expect(denied.status()).toBe(403)
    } finally {
      await reader.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('each canonical process previews through its server engine and names every still-unknown parameter', async ({ page, context }) => {
    const rewritten = await asActor(context, env.seed.recorderActor)
    const answered = watchAnswers(page)
    const api = await apiAs(env, env.seed.recorderActor)

    try {
      const workCenters = await readCanonicalWorkCenters(api)
      const newestPlan = async () => {
        const response = await api.get('/api/v1/manufacturing/plans?pageSize=1')
        expect(response.status()).toBe(200)
        return ((await response.json()) as { plans: Array<{ planId: string }> }).plans[0]?.planId ?? null
      }
      const newestBefore = await newestPlan()

      for (const process of CANONICAL_PROCESSES) {
        const workCenter = workCenters.get(process)!
        const previewAnswer = page.waitForResponse((response) => {
          if (!PLAN_PREVIEW_RE.test(response.url()) || response.request().method() !== 'POST') return false
          const request = response.request().postDataJSON() as {
            workCenterId?: string
            inputs?: Array<{ plannedKg?: string }>
          }
          return request.workCenterId === workCenter.id && request.inputs?.[0]?.plannedKg === '1000'
        })

        await openPlanForm(page, env.seed.rolls.planCreate, workCenter.id)
        if (process === 'Paint') await choosePaintSelection(page)
        const response = await previewAnswer
        expect(response.status()).toBe(200)
        const preview = await response.json() as {
          calculatorVersion: string
          process: string
          plannedRollCount: number
          plannedInputKg: string
          answers: Array<{ formula: string; outcome: string }>
          rolls: Array<{ answers: Array<{ formula: string; outcome: string }> }>
          missingParameters: string[]
          hasRefusal: boolean
        }
        const expected = PROCESS_PREVIEW_CONTRACT[process]
        const answers = [...preview.answers, ...preview.rolls.flatMap((roll) => roll.answers)]

        expect(preview).toMatchObject({
          calculatorVersion: 'GDC-PLAN-CALC/1',
          process,
          plannedRollCount: 1,
          plannedInputKg: '1000',
          missingParameters: expected.missingParameters,
          hasRefusal: false,
        })
        expect(answers.map((answer) => answer.formula)).toEqual(expected.formulas)
        expect(answers.every((answer) => answer.outcome === 'Unavailable')).toBe(true)

        const panel = page.getByTestId('plan-preview')
        await expect(panel.getByText(/Önizleme güncel/)).toBeVisible()
        await expect(panel.getByRole('list', { name: 'Eksik parametreler' }))
          .toContainText(expected.missingParameters[0])
        await expect(panel).toContainText('varsayılan değer kullanmaz')
      }

      // A preview is a read-only calculation for every process; the loop must not create a plan.
      expect(await newestPlan()).toBe(newestBefore)
    } finally {
      await api.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('permission and stale-label refusals write no plan, and a refusal replay is stable', async () => {
    const candidate = await readParentRollCandidate(env, env.seed.rolls.planRefusal)
    const refusedPlanId = randomUUID()
    const body = {
      planId: refusedPlanId,
      workCenterId: env.seed.workCenterId,
      inputs: [{
        parentRollId: candidate.labelId,
        plannedKg: '1000',
        expectedLabelVersion: candidate.labelVersion,
      }],
      target: null,
    }

    const reader = await apiAs(env, env.seed.readerActor)
    try {
      const denied = await reader.post('/api/v1/manufacturing/plans', {
        data: body,
        headers: { 'Idempotency-Key': randomUUID() },
      })
      expect(denied.status()).toBe(403)
    } finally {
      await reader.dispose()
    }

    const recorder = await apiAs(env, env.seed.recorderActor)
    try {
      const stale = {
        ...body,
        inputs: [{ ...body.inputs[0], expectedLabelVersion: String(Number(candidate.labelVersion) + 1) }],
      }
      const key = randomUUID()
      const first = await recorder.post('/api/v1/manufacturing/plans', {
        data: stale,
        headers: { 'Idempotency-Key': key },
      })
      expect(first.status()).toBe(409)
      expect((await first.json()) as Record<string, unknown>).toMatchObject({ code: 'inventory_label_version_conflict' })
      const replay = await recorder.post('/api/v1/manufacturing/plans', {
        data: stale,
        headers: { 'Idempotency-Key': key },
      })
      expect(replay.status()).toBe(409)
      expect(replay.headers()['idempotency-replayed']).toBe('true')
      expect((await replay.json()) as Record<string, unknown>).toMatchObject({ code: 'inventory_label_version_conflict' })
      expect((await readPlan(recorder, refusedPlanId)).response.status()).toBe(404)
    } finally {
      await recorder.dispose()
    }

    const otherCompany = await request.newContext({
      baseURL: env.apiBaseUrl,
      extraHTTPHeaders: {
        'X-Development-User': env.seed.recorderActor,
        'X-Company-Id': OTHER_COMPANY,
        'X-Correlation-Id': `mfg-ci-${randomUUID()}`,
      },
    })
    try {
      const hidden = await otherCompany.get(`/api/v1/manufacturing/plans/${refusedPlanId}`)
      expect(hidden.status()).toBe(403)
    } finally {
      await otherCompany.dispose()
    }
  })

  test('M01.2: a populated cut-to-length draft keeps its ordered lines through preview, unrelated edit and fresh reopen', async ({ page, context }) => {
    const rewritten = await asActor(context, env.seed.recorderActor)
    const answered = watchAnswers(page)
    const candidate = await readParentRollCandidate(env, env.seed.rolls.process.CutToLength)
    const api = await apiAs(env, env.seed.recorderActor)
    const planId = randomUUID()
    const lineA = randomUUID()
    const lineB = randomUUID()
    const requestedSpec: CutToLengthSpecAnswer = {
      lines: [
        { lineId: lineA, sequence: 40, lengthMm: '6000.000', count: 3 },
        { lineId: lineB, sequence: -7, lengthMm: '2500.5', count: 2 },
      ],
    }
    const storedSpec: CutToLengthSpecAnswer = {
      lines: [
        { lineId: lineA, sequence: 40, lengthMm: '6000', count: 3 },
        { lineId: lineB, sequence: -7, lengthMm: '2500.5', count: 2 },
      ],
    }

    try {
      const workCenters = await readCanonicalWorkCenters(api)
      const cutToLength = workCenters.get('CutToLength')!
      const createdResponse = await api.post('/api/v1/manufacturing/plans', {
        headers: { 'Idempotency-Key': randomUUID() },
        data: {
          planId,
          workCenterId: cutToLength.id,
          inputs: [{
            parentRollId: candidate.labelId,
            plannedKg: '1000',
            expectedLabelVersion: candidate.labelVersion,
          }],
          target: null,
          cutToLengthSpec: requestedSpec,
        },
      })
      const createdText = await createdResponse.text()
      expect(createdResponse.status(), createdText).toBe(201)
      const created = JSON.parse(createdText) as {
        process: string
        status: string
        version: number
        cutToLengthSpec: CutToLengthSpecAnswer | null
      }
      expect(created).toMatchObject({ process: 'CutToLength', status: 'Draft', version: 1 })
      expect(created.cutToLengthSpec).toEqual(storedSpec)

      const initialPlanRead = page.waitForResponse(
        (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(planId)
          && response.request().method() === 'GET',
      )
      const initialHistoryRead = page.waitForResponse(
        (response) => PLAN_REVISIONS_RE.test(response.url()) && response.url().includes(planId)
          && response.request().method() === 'GET',
      )
      await page.goto(`/uretim/plan/${planId}`)
      const [initialPlanResponse, initialHistoryResponse] = await Promise.all([initialPlanRead, initialHistoryRead])
      expect(initialPlanResponse.status()).toBe(200)
      expect(initialHistoryResponse.status()).toBe(200)
      expect(((await initialPlanResponse.json()) as { cutToLengthSpec: CutToLengthSpecAnswer | null }).cutToLengthSpec)
        .toEqual(storedSpec)
      expect(((await initialHistoryResponse.json()) as {
        revisions: Array<{ revision: number; cutToLengthSpec: CutToLengthSpecAnswer | null }>
      }).revisions).toMatchObject([{ revision: 0, cutToLengthSpec: storedSpec }])
      await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
      await expectCutToLengthLines(page)
      // URT-D2 (U2-d): the recorder prepared this Draft, so the screen withholds the approve action and says why.
      await expect(page.getByRole('button', { name: 'Planı onayla', exact: true })).toHaveCount(0)
      await expect(page.getByText(SELF_APPROVAL_NOTE, { exact: true })).toBeVisible()

      await page.getByRole('button', { name: 'Planı düzenle', exact: true }).click()
      await expect(page.getByRole('heading', { name: 'Taslak planı düzenle' })).toBeVisible()
      await page.getByRole('textbox', { name: 'Düzenleme gerekçesi' })
        .fill('Tarayıcı kabulü: planlanan kg güncellendi')
      const previewAnswer = page.waitForResponse((response) => {
        if (!PLAN_PREVIEW_RE.test(response.url()) || response.request().method() !== 'POST') return false
        const body = response.request().postDataJSON() as {
          inputs?: Array<{ plannedKg?: string }>
          cutToLengthSpec?: CutToLengthSpecAnswer
        }
        return body.inputs?.[0]?.plannedKg === '800'
      })
      await page.getByRole('textbox', { name: `${candidate.labelId} planlanan kg` }).fill('800')
      const preview = await previewAnswer
      expect(preview.status()).toBe(200)
      const previewRequest = preview.request().postDataJSON() as {
        inputs: Array<{ parentRollId: string; plannedKg: string; expectedLabelVersion: string }>
        cutToLengthSpec?: CutToLengthSpecAnswer
      }
      expect(previewRequest.inputs).toMatchObject([{
        parentRollId: candidate.labelId,
        plannedKg: '800',
        expectedLabelVersion: candidate.labelVersion,
      }])
      expect(previewRequest.cutToLengthSpec).toEqual(storedSpec)
      await expect(page.getByTestId('plan-preview').getByText(/Önizleme güncel/)).toBeVisible()

      const revisionAnswer = page.waitForResponse(
        (response) => PLAN_REVISION_RE.test(response.url()) && response.request().method() === 'POST',
      )
      const revisedPlanRead = page.waitForResponse(
        (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(planId)
          && response.request().method() === 'GET',
      )
      const revisedHistoryRead = page.waitForResponse(
        (response) => PLAN_REVISIONS_RE.test(response.url()) && response.url().includes(planId)
          && response.request().method() === 'GET',
      )
      await page.getByRole('button', { name: 'Değişikliği kaydet', exact: true }).click()
      const revision = await revisionAnswer
      expect(revision.status()).toBe(200)
      const revisionRequest = revision.request().postDataJSON() as {
        expectedVersion: number
        inputs: Array<{ parentRollId: string; plannedKg: string; expectedLabelVersion: string }>
        reason: string
        cutToLengthSpec?: CutToLengthSpecAnswer
      }
      expect(revisionRequest).toMatchObject({
        expectedVersion: 1,
        inputs: [{
          parentRollId: candidate.labelId,
          plannedKg: '800',
          expectedLabelVersion: candidate.labelVersion,
        }],
        reason: 'Tarayıcı kabulü: planlanan kg güncellendi',
      })
      expect(revisionRequest.cutToLengthSpec).toEqual(storedSpec)
      expect(((await revision.json()) as { cutToLengthSpec: CutToLengthSpecAnswer | null }).cutToLengthSpec)
        .toEqual(storedSpec)

      const [revisedPlanResponse, revisedHistoryResponse] = await Promise.all([revisedPlanRead, revisedHistoryRead])
      expect(revisedPlanResponse.status()).toBe(200)
      expect(revisedHistoryResponse.status()).toBe(200)
      expect(((await revisedPlanResponse.json()) as { cutToLengthSpec: CutToLengthSpecAnswer | null }).cutToLengthSpec)
        .toEqual(storedSpec)
      const revisedHistory = (await revisedHistoryResponse.json()) as {
        revisions: Array<{ revision: number; cutToLengthSpec: CutToLengthSpecAnswer | null }>
      }
      expect(revisedHistory.revisions.map((entry) => entry.revision)).toEqual([0, 1])
      expect(revisedHistory.revisions.map((entry) => entry.cutToLengthSpec)).toEqual([storedSpec, storedSpec])
      await expect(page.getByText('Plan güncellendi (sürüm 2); güncel kayıt ve geçmiş yeniden okundu.', { exact: true }))
        .toBeVisible()
      await expectCutToLengthLines(page)

      await page.goto('/uretim/emirler')
      const listAnswer = page.waitForResponse(
        (response) => PLAN_LIST_RE.test(response.url()) && response.request().method() === 'GET',
      )
      await page.getByRole('link', { name: 'Üretim planları', exact: true }).click()
      expect((await listAnswer).status()).toBe(200)
      const reference = planId.slice(-8)
      const reopenedPlanRead = page.waitForResponse(
        (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(planId)
          && response.request().method() === 'GET',
      )
      const reopenedHistoryRead = page.waitForResponse(
        (response) => PLAN_REVISIONS_RE.test(response.url()) && response.url().includes(planId)
          && response.request().method() === 'GET',
      )
      await page.getByRole('row', { name: new RegExp(reference) })
        .getByRole('link', { name: new RegExp(reference) }).click()
      const [reopenedPlanResponse, reopenedHistoryResponse] = await Promise.all([reopenedPlanRead, reopenedHistoryRead])
      expect(reopenedPlanResponse.status()).toBe(200)
      expect(reopenedHistoryResponse.status()).toBe(200)
      expect(((await reopenedPlanResponse.json()) as { cutToLengthSpec: CutToLengthSpecAnswer | null }).cutToLengthSpec)
        .toEqual(storedSpec)
      const reopenedHistory = (await reopenedHistoryResponse.json()) as {
        revisions: Array<{ cutToLengthSpec: CutToLengthSpecAnswer | null }>
      }
      expect(reopenedHistory.revisions.map((entry) => entry.cutToLengthSpec)).toEqual([storedSpec, storedSpec])
      await expectCutToLengthLines(page)
      // URT-D2 (U2-d): the recorder prepared this Draft, so the screen withholds the approve action and says why.
      await expect(page.getByRole('button', { name: 'Planı onayla', exact: true })).toHaveCount(0)
      await expect(page.getByText(SELF_APPROVAL_NOTE, { exact: true })).toBeVisible()
    } finally {
      await api.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('M01.3: authored cut lines keep identity, source order and frozen create/revise replays through reopen', async ({ page, context }) => {
    await page.setViewportSize({ width: 1440, height: 900 })
    const rewritten = await asActor(context, env.seed.recorderActor)
    const answered = watchAnswers(page)
    const api = await apiAs(env, env.seed.recorderActor)

    try {
      const workCenters = await readCanonicalWorkCenters(api)
      const cutToLength = workCenters.get('CutToLength')!

      // A stored legacy/null definition stays absent through edit and an unrelated revision.
      const legacyCandidate = await readParentRollCandidate(env, env.seed.rolls.planRefusal)
      const legacyPlanId = randomUUID()
      const legacyCreate = await api.post('/api/v1/manufacturing/plans', {
        headers: { 'Idempotency-Key': randomUUID() },
        data: {
          planId: legacyPlanId,
          workCenterId: cutToLength.id,
          inputs: [{
            parentRollId: legacyCandidate.labelId,
            plannedKg: '1000',
            expectedLabelVersion: legacyCandidate.labelVersion,
          }],
          target: null,
        },
      })
      expect(legacyCreate.status()).toBe(201)
      expect(((await legacyCreate.json()) as { cutToLengthSpec: CutToLengthSpecAnswer | null }).cutToLengthSpec)
        .toBeNull()
      await page.goto(`/uretim/plan/${legacyPlanId}`)
      await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
      await expect(page.getByRole('region', { name: 'Boy kesme ayrıntısı' })).toHaveCount(0)
      await page.getByRole('button', { name: 'Planı düzenle', exact: true }).click()
      await expect(page.getByRole('heading', { name: 'Taslak planı düzenle' })).toBeVisible()
      await expect(page.getByLabel(/Sıra no$/)).toHaveCount(0)
      await page.getByRole('textbox', { name: `${legacyCandidate.labelId} planlanan kg` }).fill('900')
      await page.getByRole('textbox', { name: 'Düzenleme gerekçesi' })
        .fill('Tarayıcı kabulü: eski kesim tanımı eklenmeden kg güncellendi')
      const legacyRevisionAnswer = page.waitForResponse(
        (response) => PLAN_REVISION_RE.test(response.url()) && response.request().method() === 'POST',
      )
      await page.getByRole('button', { name: 'Değişikliği kaydet', exact: true }).click()
      const legacyRevision = await legacyRevisionAnswer
      expect(legacyRevision.status()).toBe(200)
      const legacyRevisionBody = legacyRevision.request().postDataJSON() as Record<string, unknown>
      expect(legacyRevisionBody).not.toHaveProperty('cutToLengthSpec')
      expect(((await legacyRevision.json()) as { cutToLengthSpec: CutToLengthSpecAnswer | null }).cutToLengthSpec)
        .toBeNull()
      const storedLegacy = await readPlan(api, legacyPlanId)
      expect(storedLegacy.response.status()).toBe(200)
      expect(storedLegacy.body).toMatchObject({
        planId: legacyPlanId,
        version: 2,
        cutToLengthSpec: null,
      })
      await expect(page.getByRole('region', { name: 'Boy kesme ayrıntısı' })).toHaveCount(0)

      const legacyPreviewAnswer = page.waitForResponse((response) => {
        if (!PLAN_PREVIEW_RE.test(response.url()) || response.request().method() !== 'POST') return false
        const body = response.request().postDataJSON() as {
          workCenterId?: string
          inputs?: unknown[]
          cutToLengthSpec?: CutToLengthSpecAnswer | null
        }
        return body.workCenterId === cutToLength.id
          && body.inputs?.length === 1
          && (body.cutToLengthSpec ?? null) === null
      })
      const candidate = await openPlanForm(page, env.seed.rolls.process.CutToLength, cutToLength.id)
      const legacyPreview = await legacyPreviewAnswer
      expect(legacyPreview.status()).toBe(200)
      expect((legacyPreview.request().postDataJSON() as {
        cutToLengthSpec?: CutToLengthSpecAnswer | null
      }).cutToLengthSpec ?? null).toBeNull()
      await expect(page.getByLabel(/Sıra no$/)).toHaveCount(0)

      // An incomplete authored row is neither previewed nor saved and never becomes an implicit clear.
      const previewCountBeforeInvalid = [...rewritten].filter(
        (entry) => PLAN_PREVIEW_RE.test(entry.url()) && entry.method() === 'POST',
      ).length
      const createCountBeforeInvalid = [...rewritten].filter(
        (entry) => PLAN_POST_RE.test(entry.url()) && entry.method() === 'POST',
      ).length
      await page.getByRole('button', { name: /Kesim satırı ekle/i }).click()
      await expect(page.getByLabel(/Sıra no$/)).toHaveValue('')
      await page.getByLabel(/Sıra no$/).fill('40')
      await page.waitForTimeout(600)
      expect([...rewritten].filter(
        (entry) => PLAN_PREVIEW_RE.test(entry.url()) && entry.method() === 'POST',
      )).toHaveLength(previewCountBeforeInvalid)
      await page.getByRole('button', { name: 'Taslak planı kaydet', exact: true }).click()
      await expect(page.getByRole('alert').last()).toBeVisible()
      expect([...rewritten].filter(
        (entry) => PLAN_POST_RE.test(entry.url()) && entry.method() === 'POST',
      )).toHaveLength(createCountBeforeInvalid)

      // A present but invalid row is also neither previewed nor serialized as an implicit clear.
      await page.getByLabel(/Uzunluk \(mm\)$/).fill('6000.0000')
      await page.getByLabel(/Adet$/).fill('0')
      await page.waitForTimeout(600)
      expect([...rewritten].filter(
        (entry) => PLAN_PREVIEW_RE.test(entry.url()) && entry.method() === 'POST',
      )).toHaveLength(previewCountBeforeInvalid)
      await page.getByRole('button', { name: 'Taslak planı kaydet', exact: true }).click()
      await expect(page.getByRole('alert').last()).toBeVisible()
      expect([...rewritten].filter(
        (entry) => PLAN_POST_RE.test(entry.url()) && entry.method() === 'POST',
      )).toHaveLength(createCountBeforeInvalid)

      await page.getByLabel(/Uzunluk \(mm\)$/).fill('6000.000')
      await page.getByLabel(/Adet$/).fill('3')
      await page.getByRole('button', { name: /Kesim satırı ekle/i }).click()
      await expect(page.getByLabel(/Sıra no$/).nth(1)).toHaveValue('')
      await page.getByLabel(/Sıra no$/).nth(1).fill('-7')
      await page.getByLabel(/Uzunluk \(mm\)$/).nth(1).fill('2500.5')

      const beforeMovePreviewAnswer = page.waitForResponse((response) => {
        if (!PLAN_PREVIEW_RE.test(response.url()) || response.request().method() !== 'POST') return false
        const spec = (response.request().postDataJSON() as {
          cutToLengthSpec?: CutToLengthSpecAnswer
        }).cutToLengthSpec
        return spec?.lines.map((line) => line.sequence).join(',') === '40,-7'
          && spec.lines[1]?.count === 2
      })
      await page.getByLabel(/Adet$/).nth(1).fill('2')
      const beforeMovePreview = await beforeMovePreviewAnswer
      expect(beforeMovePreview.status()).toBe(200)
      const beforeMoveSpec = (beforeMovePreview.request().postDataJSON() as {
        cutToLengthSpec: CutToLengthSpecAnswer
      }).cutToLengthSpec

      const authoredPreviewAnswer = page.waitForResponse((response) => {
        if (!PLAN_PREVIEW_RE.test(response.url()) || response.request().method() !== 'POST') return false
        const spec = (response.request().postDataJSON() as {
          cutToLengthSpec?: CutToLengthSpecAnswer
        }).cutToLengthSpec
        return spec?.lines.map((line) => line.sequence).join(',') === '-7,40'
      })
      const moveSecondUp = page.getByRole('button', { name: /yukarı taşı/i }).last()
      await moveSecondUp.focus()
      await moveSecondUp.press('Enter')
      await expect(page.locator(':focus')).toHaveAccessibleName(/yukarı taşı/i)
      const authoredPreview = await authoredPreviewAnswer
      expect(authoredPreview.status()).toBe(200)
      const authoredSpec = (authoredPreview.request().postDataJSON() as {
        cutToLengthSpec: CutToLengthSpecAnswer
      }).cutToLengthSpec
      expect(authoredSpec.lines).toHaveLength(2)
      expect(authoredSpec.lines[0]).toMatchObject({ sequence: -7, count: 2 })
      expect(authoredSpec.lines[1]).toMatchObject({ sequence: 40, count: 3 })
      expect(Number(authoredSpec.lines[0].lengthMm)).toBe(2500.5)
      expect(Number(authoredSpec.lines[1].lengthMm)).toBe(6000)
      for (const line of authoredSpec.lines) {
        expect(line.lineId).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i)
        expect(line.lineId).toBe(beforeMoveSpec.lines.find((before) => before.sequence === line.sequence)?.lineId)
      }
      expect(new Set(authoredSpec.lines.map((line) => line.lineId)).size).toBe(2)
      await expect(page.getByTestId('plan-preview').getByText(/Önizleme güncel/)).toBeVisible()
      expect(await page.evaluate(() =>
        document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true)

      await page.setViewportSize({ width: 390, height: 844 })
      expect(await page.evaluate(() =>
        document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true)

      let committedCreate: Request | null = null
      let committedCreateStatus: number | null = null
      await page.route(PLAN_POST_RE, async (route) => {
        if (committedCreate !== null) return route.fallback()
        committedCreate = route.request()
        const response = await route.fetch({
          headers: { ...route.request().headers(), ...developmentIdentityHeaders(context) },
        })
        committedCreateStatus = response.status()
        await route.abort('failed')
      })

      await page.getByRole('button', { name: 'Taslak planı kaydet', exact: true }).click()
      await expect(page.getByText('Sonuç belirsiz.', { exact: false })).toBeVisible()
      expect(committedCreateStatus).toBe(201)
      const firstCreate = committedCreate as Request | null
      expect(firstCreate).not.toBeNull()
      const firstCreateBody = firstCreate!.postDataJSON() as {
        planId: string
        workCenterId: string
        inputs: Array<{ parentRollId: string; plannedKg: string; expectedLabelVersion: string }>
        cutToLengthSpec: CutToLengthSpecAnswer
      }
      const firstCreateKey = firstCreate!.headers()['idempotency-key']
      expect(firstCreateBody).toMatchObject({
        workCenterId: cutToLength.id,
        inputs: [{
          parentRollId: candidate.labelId,
          plannedKg: candidate.physicalKg,
          expectedLabelVersion: candidate.labelVersion,
        }],
      })
      expect(firstCreateBody.cutToLengthSpec).toEqual(authoredSpec)
      for (const field of [
        page.getByRole('combobox', { name: 'İş merkezi' }),
        page.getByRole('textbox', { name: `${env.seed.rolls.process.CutToLength.labelCode} planlanan kg` }),
        page.getByLabel(/Sıra no$/).nth(0),
        page.getByLabel(/Sıra no$/).nth(1),
        page.getByLabel(/Uzunluk \(mm\)$/).nth(0),
        page.getByLabel(/Uzunluk \(mm\)$/).nth(1),
        page.getByLabel(/Adet$/).nth(0),
        page.getByLabel(/Adet$/).nth(1),
      ]) {
        await expect(field).toBeDisabled()
      }

      // Reload proves that the pending-create snapshot, rather than current form state, owns the retry.
      await page.reload()
      await expect(page.getByText('Önceki gönderimin sonucu bilinmiyor.', { exact: true })).toBeVisible()
      const createReplayAnswer = page.waitForResponse(
        (response) => PLAN_POST_RE.test(response.url()) && response.request().method() === 'POST',
      )
      await page.getByRole('button', { name: 'Yeniden gönder', exact: true }).click()
      const createReplay = await createReplayAnswer
      expect(createReplay.status()).toBe(201)
      expect(createReplay.headers()['idempotency-replayed']).toBe('true')
      expect(createReplay.request().headers()['idempotency-key']).toBe(firstCreateKey)
      expect(createReplay.request().postData()).toBe(firstCreate!.postData())
      await expect(page.getByText('Önceki kayıtlı sonuç yeniden gösterildi.', { exact: true })).toBeVisible()

      const storedAfterCreate: CutToLengthSpecAnswer = {
        lines: authoredSpec.lines.map((line) => ({ ...line, lengthMm: String(Number(line.lengthMm)) })),
      }
      const storedCreate = await readPlan(api, firstCreateBody.planId)
      expect(storedCreate.response.status()).toBe(200)
      expect(storedCreate.body).toMatchObject({
        planId: firstCreateBody.planId,
        status: 'Draft',
        version: 1,
        cutToLengthSpec: storedAfterCreate,
      })

      const initialPlanRead = page.waitForResponse(
        (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(firstCreateBody.planId)
          && response.request().method() === 'GET',
      )
      const initialHistoryRead = page.waitForResponse(
        (response) => PLAN_REVISIONS_RE.test(response.url()) && response.url().includes(firstCreateBody.planId)
          && response.request().method() === 'GET',
      )
      await page.getByRole('link', { name: 'Formu kapat ve planı yeniden aç' }).click()
      expect((await initialPlanRead).status()).toBe(200)
      const initialHistoryResponse = await initialHistoryRead
      expect(initialHistoryResponse.status()).toBe(200)
      expect(((await initialHistoryResponse.json()) as {
        revisions: Array<{ revision: number; cutToLengthSpec: CutToLengthSpecAnswer | null }>
      }).revisions).toMatchObject([{ revision: 0, cutToLengthSpec: storedAfterCreate }])
      await expectCutToLengthRows(page, storedAfterCreate.lines)

      // At phone width the same stored definition is edited with keyboard-operable row movement.
      expect(await page.evaluate(() =>
        document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true)
      await page.getByRole('button', { name: 'Planı düzenle', exact: true }).click()
      await expect(page.getByRole('heading', { name: 'Taslak planı düzenle' })).toBeVisible()
      await expect(page.getByLabel(/Sıra no$/).nth(0)).toHaveValue('-7')
      await expect(page.getByLabel(/Sıra no$/).nth(1)).toHaveValue('40')
      await page.getByLabel(/Adet$/).nth(0).fill('5')
      await page.getByRole('textbox', { name: 'Düzenleme gerekçesi' })
        .fill('Tarayıcı kabulü: kesim satırları güncellendi')

      const editedPreviewAnswer = page.waitForResponse((response) => {
        if (!PLAN_PREVIEW_RE.test(response.url()) || response.request().method() !== 'POST') return false
        const spec = (response.request().postDataJSON() as {
          cutToLengthSpec?: CutToLengthSpecAnswer
        }).cutToLengthSpec
        return spec?.lines.map((line) => line.sequence).join(',') === '40,-7'
          && spec.lines[1]?.count === 5
      })
      const editMoveSecondUp = page.getByRole('button', { name: /yukarı taşı/i }).last()
      await editMoveSecondUp.focus()
      await editMoveSecondUp.press('Enter')
      await expect(page.locator(':focus')).toHaveAccessibleName(/yukarı taşı/i)
      const editedPreview = await editedPreviewAnswer
      expect(editedPreview.status()).toBe(200)
      const editedSpec = (editedPreview.request().postDataJSON() as {
        cutToLengthSpec: CutToLengthSpecAnswer
      }).cutToLengthSpec
      expect(editedSpec).toEqual({
        lines: [
          { ...storedAfterCreate.lines[1] },
          { ...storedAfterCreate.lines[0], count: 5 },
        ],
      })
      expect(await page.evaluate(() =>
        document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true)

      let committedRevision: Request | null = null
      let committedRevisionStatus: number | null = null
      await page.route(PLAN_REVISION_RE, async (route) => {
        if (committedRevision !== null) return route.fallback()
        committedRevision = route.request()
        const response = await route.fetch({
          headers: { ...route.request().headers(), ...developmentIdentityHeaders(context) },
        })
        committedRevisionStatus = response.status()
        await route.abort('failed')
      })

      await page.getByRole('button', { name: 'Değişikliği kaydet', exact: true }).click()
      await expect(page.getByText(
        'Düzenlemenin sonucu belirsiz. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.',
        { exact: true },
      )).toBeVisible()
      expect(committedRevisionStatus).toBe(200)
      const firstRevision = committedRevision as Request | null
      expect(firstRevision).not.toBeNull()
      const firstRevisionBody = firstRevision!.postDataJSON() as {
        expectedVersion: number
        reason: string
        cutToLengthSpec: CutToLengthSpecAnswer
      }
      const firstRevisionKey = firstRevision!.headers()['idempotency-key']
      expect(firstRevisionBody).toMatchObject({
        expectedVersion: 1,
        reason: 'Tarayıcı kabulü: kesim satırları güncellendi',
        cutToLengthSpec: editedSpec,
      })
      expect(firstRevisionBody.cutToLengthSpec).toEqual(editedSpec)
      await expect(page.getByLabel(/Sıra no$/)).toHaveCount(0)

      await page.reload()
      await expect(page.getByText(
        'Düzenlemenin sonucu belirsiz. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.',
        { exact: true },
      )).toBeVisible()
      const revisionReplayAnswer = page.waitForResponse(
        (response) => PLAN_REVISION_RE.test(response.url()) && response.request().method() === 'POST',
      )
      await page.getByRole('button', { name: 'Aynı isteği yeniden gönder', exact: true }).click()
      const revisionReplay = await revisionReplayAnswer
      expect(revisionReplay.status()).toBe(200)
      expect(revisionReplay.headers()['idempotency-replayed']).toBe('true')
      expect(revisionReplay.request().headers()['idempotency-key']).toBe(firstRevisionKey)
      expect(revisionReplay.request().postData()).toBe(firstRevision!.postData())
      await expect(page.getByText('Plan güncellendi (sürüm 2); güncel kayıt ve geçmiş yeniden okundu.', { exact: true }))
        .toBeVisible()
      await expectCutToLengthRows(page, editedSpec.lines)

      const historyRegion = page.getByRole('region', { name: 'Plan geçmişi' })
      const latestRevision = historyRegion.getByRole('listitem', { name: 'Revizyon 1' })
      await expect(latestRevision).toContainText(/Boy kesme/i)
      await expect(latestRevision).not.toContainText('Ana rulo sırası değişti.')

      const storedAfterRevision = await readPlan(api, firstCreateBody.planId)
      expect(storedAfterRevision.response.status()).toBe(200)
      expect(storedAfterRevision.body).toMatchObject({
        planId: firstCreateBody.planId,
        status: 'Draft',
        version: 2,
        cutToLengthSpec: editedSpec,
      })
      const storedHistoryResponse = await api.get('/api/v1/manufacturing/plans/' + firstCreateBody.planId + '/revisions')
      expect(storedHistoryResponse.status()).toBe(200)
      const storedHistory = (await storedHistoryResponse.json()) as {
        revisions: Array<{ revision: number; cutToLengthSpec: CutToLengthSpecAnswer | null }>
      }
      expect(storedHistory.revisions.map((entry) => entry.revision)).toEqual([0, 1])
      expect(storedHistory.revisions.map((entry) => entry.cutToLengthSpec)).toEqual([
        storedAfterCreate,
        editedSpec,
      ])

      // The authored cut definition never broadens the existing actor/company/version fences.
      const stale = await api.post('/api/v1/manufacturing/plans/' + firstCreateBody.planId + '/revision', {
        data: firstRevisionBody,
        headers: { 'Idempotency-Key': randomUUID() },
      })
      expect(stale.status()).toBe(409)
      expect((await stale.json()) as Record<string, unknown>).toMatchObject({ code: 'manufacturing_version_conflict' })

      const reader = await apiAs(env, env.seed.readerActor)
      try {
        const forbidden = await reader.post('/api/v1/manufacturing/plans/' + firstCreateBody.planId + '/revision', {
          data: { ...firstRevisionBody, expectedVersion: 2 },
          headers: { 'Idempotency-Key': randomUUID() },
        })
        expect(forbidden.status()).toBe(403)
      } finally {
        await reader.dispose()
      }

      const otherCompany = await request.newContext({
        baseURL: env.apiBaseUrl,
        extraHTTPHeaders: {
          'X-Development-User': env.seed.recorderActor,
          'X-Company-Id': OTHER_COMPANY,
          'X-Correlation-Id': 'mfg-ci-' + randomUUID(),
        },
      })
      try {
        const hidden = await otherCompany.post(
          '/api/v1/manufacturing/plans/' + firstCreateBody.planId + '/revision',
          {
            data: { ...firstRevisionBody, expectedVersion: 2 },
            headers: { 'Idempotency-Key': randomUUID() },
          },
        )
        expect(hidden.status()).toBe(403)
      } finally {
        await otherCompany.dispose()
      }

      const finalHistoryResponse = await api.get(
        '/api/v1/manufacturing/plans/' + firstCreateBody.planId + '/revisions',
      )
      expect(finalHistoryResponse.status()).toBe(200)
      expect(((await finalHistoryResponse.json()) as {
        revisions: Array<{ revision: number }>
      }).revisions.map((entry) => entry.revision)).toEqual([0, 1])

      await page.goto('/uretim/emirler')
      const listAnswer = page.waitForResponse(
        (response) => PLAN_LIST_RE.test(response.url()) && response.request().method() === 'GET',
      )
      await page.getByRole('link', { name: 'Üretim planları', exact: true }).click()
      expect((await listAnswer).status()).toBe(200)
      const reference = firstCreateBody.planId.slice(-8)
      await page.getByRole('row', { name: new RegExp(reference) })
        .getByRole('link', { name: new RegExp(reference) }).click()
      await expectCutToLengthRows(page, editedSpec.lines)
      expect(await page.evaluate(() =>
        document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true)
    } finally {
      await api.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('M01.3: a same-actor new server session cannot replay or replace the earlier session revision', async ({ page, context }) => {
    const firstSession = randomUUID()
    const nextSession = randomUUID()
    const identity = await asSessionActor(context, env.seed.recorderActor, firstSession)
    const rewritten = identity.rewritten
    const answered = watchAnswers(page)
    const api = await apiAs(env, env.seed.recorderActor)

    try {
      const workCenters = await readCanonicalWorkCenters(api)
      const cutToLength = workCenters.get('CutToLength')!
      const candidate = await readParentRollCandidate(env, env.seed.rolls.planRefusal)
      const planId = randomUUID()
      const initialSpec: CutToLengthSpecAnswer = {
        lines: [{ lineId: randomUUID(), sequence: 40, lengthMm: '6000.000', count: 3 }],
      }
      const created = await api.post('/api/v1/manufacturing/plans', {
        headers: { 'Idempotency-Key': randomUUID() },
        data: {
          planId,
          workCenterId: cutToLength.id,
          inputs: [{
            parentRollId: candidate.labelId,
            plannedKg: '1000',
            expectedLabelVersion: candidate.labelVersion,
          }],
          target: null,
          cutToLengthSpec: initialSpec,
        },
      })
      expect(created.status()).toBe(201)

      await page.goto(`/uretim/plan/${planId}`)
      await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
      const firstIdentity = await readBrowserIdentity(page)
      expect(firstIdentity.sessionHeader).toBe(firstSession)
      await page.getByRole('button', { name: 'Planı düzenle', exact: true }).click()
      await expect(page.getByRole('heading', { name: 'Taslak planı düzenle' })).toBeVisible()
      await page.getByLabel(/Adet$/).fill('4')
      await page.getByRole('textbox', { name: 'Düzenleme gerekçesi' })
        .fill('Tarayıcı kabulü: yanıt kaybından sonra bozuk bekleyen kayıt')
      await expect(page.getByTestId('plan-preview').getByText(/Önizleme güncel/)).toBeVisible()

      const revisionAttempts: Array<{ readonly key: string | undefined; readonly body: string | null }> = []
      let committedStatus: number | null = null
      await page.route(PLAN_REVISION_RE, async (route) => {
        const request = route.request()
        revisionAttempts.push({
          key: request.headers()['idempotency-key'],
          body: request.postData(),
        })
        if (revisionAttempts.length > 1) {
          // The acceptance failure is the second command attempt itself; never let it create another real revision.
          await route.abort('blockedbyclient')
          return
        }
        const response = await route.fetch({
          headers: { ...request.headers(), ...developmentIdentityHeaders(context) },
        })
        committedStatus = response.status()
        await route.abort('failed')
      })

      await page.getByRole('button', { name: 'Değişikliği kaydet', exact: true }).click()
      await expect(page.getByText(
        'Düzenlemenin sonucu belirsiz. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.',
        { exact: true },
      )).toBeVisible()
      expect(committedStatus).toBe(200)
      expect(revisionAttempts).toHaveLength(1)
      const firstAttempt = revisionAttempts[0]
      expect(firstAttempt.key).toMatch(/^[0-9a-f-]{36}$/i)
      expect(firstAttempt.body).not.toBeNull()

      const stored = await page.evaluate((currentPlanId) => {
        for (const name of Object.keys(sessionStorage)) {
          const value = sessionStorage.getItem(name)
          if (name.startsWith('goymen.manufacturing.plan-revise.v2:') && value?.includes(currentPlanId)) {
            return { name, value }
          }
        }
        return null
      }, planId)
      expect(stored).not.toBeNull()
      const pending = JSON.parse(stored!.value) as {
        companyId: string
        sessionBinding: string
        snapshot: { idempotencyKey: string; request: Record<string, unknown> }
      }
      expect(pending.sessionBinding).toBe(firstIdentity.answer.authenticationSessionBinding)
      expect(pending.snapshot.idempotencyKey).toBe(firstAttempt.key)
      expect(JSON.stringify(pending.snapshot.request)).toBe(firstAttempt.body)

      // The first command really moved the server to version 2. The same actor then signs in through a genuinely new
      // Development/Testing server session. Its binding is different, so the earlier session's durable evidence is
      // unreadable here; neither the newer GET nor the same actor id may authorize a fresh command.
      const committed = await readPlan(api, planId)
      expect(committed.response.status()).toBe(200)
      expect(committed.body).toMatchObject({
        planId,
        version: 2,
        cutToLengthSpec: { lines: [{ sequence: 40, count: 4 }] },
      })
      const freshRead = page.waitForResponse((response) =>
        PLAN_GET_RE.test(response.url())
          && response.url().endsWith(planId)
          && response.request().method() === 'GET')
      identity.set(env.seed.recorderActor, nextSession)
      await page.reload()
      const fresh = await freshRead
      expect(fresh.status()).toBe(200)
      expect((await fresh.json()) as Record<string, unknown>).toMatchObject({ planId, version: 2 })
      const reenteredIdentity = await readBrowserIdentity(page)
      expect(reenteredIdentity.sessionHeader).toBe(nextSession)
      expect(reenteredIdentity.answer.userId).toBe(firstIdentity.answer.userId)
      expect(reenteredIdentity.answer.authenticationSessionBinding)
        .not.toBe(firstIdentity.answer.authenticationSessionBinding)
      await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
      await expect(page.getByRole('button', { name: 'Aynı isteği yeniden gönder', exact: true }))
        .toHaveCount(0)
      expect(await page.evaluate((name) => sessionStorage.getItem(name), stored!.name)).toBe(stored!.value)

      // Exercise any mistakenly exposed edit path. A correct fail-closed implementation can hide or disable it; if it
      // is actionable, this deliberately valid change must still produce no second/new-key revision request.
      const edit = page.getByRole('button', { name: 'Planı düzenle', exact: true })
      if (await edit.count() > 0 && await edit.isEnabled()) {
        await edit.click()
        await expect(page.getByRole('heading', { name: 'Taslak planı düzenle' })).toBeVisible()
        await page.getByLabel(/Adet$/).fill('5')
        await page.getByRole('textbox', { name: 'Düzenleme gerekçesi' })
          .fill('Bozuk bekleyen kayıt varken yeni komut engellenmeli')
        await expect(page.getByTestId('plan-preview').getByText(/Önizleme güncel/)).toBeVisible()
        await page.getByRole('button', { name: 'Değişikliği kaydet', exact: true }).click()
      }
      await page.waitForTimeout(400)
      expect(revisionAttempts, 'another server session must not mint a new revision key').toEqual([
        firstAttempt,
      ])

      const history = await api.get(`/api/v1/manufacturing/plans/${planId}/revisions`)
      expect(history.status()).toBe(200)
      expect(((await history.json()) as { revisions: Array<{ revision: number }> }).revisions
        .map((entry) => entry.revision)).toEqual([0, 1])
    } finally {
      await api.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('a draft plan is edited, closed and reopened with its history, and the approval and order read the edit', async ({ page, context }) => {
    const identity = await asSessionActor(context, env.seed.recorderActor)
    const rewritten = identity.rewritten
    const answered = watchAnswers(page)
    const candidate = await openPlanForm(page, env.seed.rolls.planEdited)

    const sentPlan = page.waitForRequest((request) => PLAN_POST_RE.test(request.url()) && request.method() === 'POST')
    const createdAnswer = page.waitForResponse(
      (response) => PLAN_POST_RE.test(response.url()) && response.request().method() === 'POST',
    )
    await page.getByRole('button', { name: 'Taslak planı kaydet', exact: true }).click()
    const body = (await sentPlan).postDataJSON() as { planId: string }
    await expect(page.getByRole('heading', { name: 'Taslak plan kaydedildi' })).toBeVisible()

    const createdResponse = await createdAnswer
    expect(createdResponse.status()).toBe(201)
    const createdPlan = (await createdResponse.json()) as { inputs: Array<{ parentRollId: string; technicalSnapshot: unknown }> }
    expect(createdPlan.inputs).toHaveLength(1)
    expect(createdPlan.inputs[0].parentRollId).toBe(candidate.labelId)
    const createdTechnicalSnapshot = createdPlan.inputs[0].technicalSnapshot

    // Reopen: the plan and its history are both read from the server; the history has only the creation.
    const historyRead = page.waitForResponse(
      (response) => PLAN_REVISIONS_RE.test(response.url()) && response.request().method() === 'GET',
    )
    await page.getByRole('link', { name: 'Formu kapat ve planı yeniden aç' }).click()
    const initialHistoryResponse = await historyRead
    expect(initialHistoryResponse.status()).toBe(200)
    const initialHistory = (await initialHistoryResponse.json()) as {
      revisions: Array<{ recordedAtUtc: string; inputs: Array<{ technicalSnapshot: unknown }> }>
    }
    const capturedTechnicalSnapshot = initialHistory.revisions[0]?.inputs[0]?.technicalSnapshot
    // Exact released tuple used by MfgBrowserSeed.EnsureGenuineProductAsync:
    // Product.Infrastructure/Persistence/ProductInitialTechnicalDefinitionV1.cs (4A source release),
    // Settings.Application/ApprovedUnitProfileCatalog.cs + Contracts/V1/SettingsUnitIdentitiesV1.cs.
    // ManufacturingApiV1.VerifyPlanContentAsync selects UTC today; revision 0 records the creation time.
    const createdOnUtc = new Date(initialHistory.revisions[0].recordedAtUtc).toISOString().slice(0, 10)
    expect(capturedTechnicalSnapshot).toEqual({
      productId: env.seed.output.productId,
      productVersion: env.seed.output.productVersion,
      family: {
        familyId: '2ffdf417-c7b0-4cc5-8c58-40b5cd906c55',
        familyCode: 'hr-slit-coil',
        sourceRevision: 'issue66-5973142585-4A',
      },
      template: {
        templateId: 'ca5be23e-1f56-40c7-9e4a-6cdfc5e884b2',
        templateVersion: '1',
        templateCode: 'gdc-flat-coil-v1',
        sourceRevision: 'issue66-5973142585-4A',
      },
      thicknessMm: '1',
      widthMm: '1000',
      lengthMm: null,
      unitKg: {
        companyId: '10000000-0000-0000-0000-000000000001',
        unitId: 'c5ef643e-a6e8-51f3-89f2-8e68b00cb983',
        unitCode: 'kg',
        profileId: '4a790fdc-2a6b-5126-835f-d3a13d28b71c',
        profileVersion: '1',
      },
      effectiveOn: createdOnUtc,
    })
    expect(capturedTechnicalSnapshot).toEqual(createdTechnicalSnapshot)
    await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
    await expect(storedPlanInputRows(page).getByText(/^Nominal ürün boyu:/))
      .toHaveText('Nominal ürün boyu: kaydedilmemiş')
    await expect(page.getByText('Plan oluşturulduğundan beri düzenlenmedi.', { exact: true })).toBeVisible()

    // Edit: the planned kg and a target change, with a reason; the roll keeps its accepted label version.
    await page.getByRole('button', { name: 'Planı düzenle', exact: true }).click()
    await expect(page.getByRole('heading', { name: 'Taslak planı düzenle' })).toBeVisible()
    const kg = page.getByRole('textbox', { name: `${candidate.labelId} planlanan kg` })
    await expect(kg).toHaveValue('1000')
    await kg.fill('800')
    await page.getByLabel('Hedef türü').selectOption('GoodOutputMass')
    await page.getByLabel('Hedef kg').fill('750')
    await page.getByRole('textbox', { name: 'Düzenleme gerekçesi' }).fill('Tarayıcı kabulü: bobin kg düşürüldü')
    const revision = page.waitForResponse(
      (response) => PLAN_REVISION_RE.test(response.url()) && response.request().method() === 'POST',
    )
    const revisedRead = page.waitForResponse(
      (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(body.planId)
        && response.request().method() === 'GET',
    )
    await page.getByRole('button', { name: 'Değişikliği kaydet', exact: true }).click()
    const revised = await revision
    expect(revised.status()).toBe(200)
    const revisedPlan = (await revised.json()) as { inputs: Array<{ parentRollId: string; technicalSnapshot: unknown }> }
    expect(revisedPlan.inputs).toHaveLength(1)
    expect(revisedPlan.inputs[0].parentRollId).toBe(candidate.labelId)
    expect(revisedPlan.inputs[0].technicalSnapshot).toEqual(capturedTechnicalSnapshot)
    const key = revised.request().headers()['idempotency-key']
    expect(key).toMatch(/^[0-9a-f-]{36}$/)
    expect(revised.request().headers()['x-company-id']).toBe(env.seed.companyId)
    const edit = revised.request().postDataJSON() as Record<string, unknown>
    expect(edit).toEqual({
      expectedVersion: 1,
      workCenterId: env.seed.workCenterId,
      inputs: [{
        parentRollId: candidate.labelId,
        plannedKg: '800',
        expectedLabelVersion: candidate.labelVersion,
        commercialContext: null,
      }],
      target: { basis: 'GoodOutputMass', kg: '750' },
      reason: 'Tarayıcı kabulü: bobin kg düşürüldü',
    })
    const revisedPlanResponse = await revisedRead
    expect(revisedPlanResponse.status()).toBe(200)
    const freshPlan = (await revisedPlanResponse.json()) as { inputs: Array<{ parentRollId: string; technicalSnapshot: unknown }> }
    expect(freshPlan.inputs).toHaveLength(1)
    expect(freshPlan.inputs[0].parentRollId).toBe(candidate.labelId)
    expect(freshPlan.inputs[0].technicalSnapshot).toEqual(capturedTechnicalSnapshot)
    await expect(page.getByText('Plan güncellendi (sürüm 2); güncel kayıt ve geçmiş yeniden okundu.', { exact: true }))
      .toBeVisible()
    await expect(storedPlanInputRows(page).getByRole('row', { name: new RegExp(`${candidate.labelId}.*800`) }))
      .toBeVisible()

    // Close the screen and reopen it from the plan list: the list, the plan and the history all read the edit.
    await page.goto('/uretim/emirler')
    const listAnswer = page.waitForResponse(
      (response) => PLAN_LIST_RE.test(response.url()) && response.request().method() === 'GET',
    )
    await page.getByRole('link', { name: 'Üretim planları', exact: true }).click()
    const listed = (await (await listAnswer).json()) as { plans: Array<Record<string, unknown>> }
    expect(listed.plans.find((row) => row.planId === body.planId)).toMatchObject({
      version: 2,
      status: 'Draft',
      plannedRollCount: 1,
      plannedInputKg: '800',
      target: { basis: 'GoodOutputMass', kg: '750' },
    })
    const reference = body.planId.slice(-8)
    const reopenedHistory = page.waitForResponse(
      (response) => PLAN_REVISIONS_RE.test(response.url()) && response.request().method() === 'GET',
    )
    await page.getByRole('row', { name: new RegExp(reference) }).getByRole('link', { name: new RegExp(reference) }).click()
    const reopenedHistoryResponse = await reopenedHistory
    expect(reopenedHistoryResponse.status()).toBe(200)
    const reopenedRevisions = (await reopenedHistoryResponse.json()) as {
      revisions: Array<{ revision: number; inputs: Array<{ parentRollId: string; technicalSnapshot: unknown }> }>
    }
    expect(reopenedRevisions.revisions.map((entry) => entry.revision)).toEqual([0, 1])
    for (const entry of reopenedRevisions.revisions) {
      expect(entry.inputs).toHaveLength(1)
      expect(entry.inputs[0].parentRollId).toBe(candidate.labelId)
      expect(entry.inputs[0].technicalSnapshot).toEqual(capturedTechnicalSnapshot)
    }
    const history = page.getByRole('region', { name: 'Plan geçmişi' })
    const latest = history.getByRole('listitem', { name: 'Revizyon 1' })
    await expect(latest).toContainText('Gerekçe: Tarayıcı kabulü: bobin kg düşürüldü')
    await expect(latest).toContainText(`Ana rulo ${candidate.labelId}: 1000 kg → 800 kg`)
    await expect(latest).toContainText('Hedef: hedef yok → İyi ürün kütlesi 750 kg')
    await expect(history.getByRole('listitem', { name: 'Revizyon 0' })).toBeVisible()

    const api = await apiAs(env, env.seed.recorderActor)
    try {
      // The stored plan and its history are the edit.
      const storedPlan = (await readPlan(api, body.planId)).body
      if (storedPlan === null) throw new Error('The edited plan must reopen from the stored plan read.')
      expect(storedPlan).toMatchObject({
        planId: body.planId,
        status: 'Draft',
        version: 2,
        inputs: [{ parentRollId: candidate.labelId, plannedKg: '800' }],
        target: { basis: 'GoodOutputMass', kg: '750' },
      })
      const storedInputs = storedPlan.inputs as Array<{ technicalSnapshot: unknown }>
      expect(storedInputs).toHaveLength(1)
      expect(storedInputs[0].technicalSnapshot).toEqual(capturedTechnicalSnapshot)
      const revisions = await api.get(`/api/v1/manufacturing/plans/${body.planId}/revisions`)
      expect(revisions.status()).toBe(200)
      const stored = (await revisions.json()) as { revisions: Array<Record<string, unknown>> }
      expect(stored.revisions.map((entry) => entry.revision)).toEqual([0, 1])
      expect(stored.revisions[1]).toMatchObject({
        planVersion: 2,
        reason: 'Tarayıcı kabulü: bobin kg düşürüldü',
        inputs: [{
          parentRollId: candidate.labelId,
          plannedKg: '800',
          expectedLabelVersion: candidate.labelVersion,
        }],
      })
      for (const entry of stored.revisions) {
        const inputs = (entry as { inputs: Array<{ technicalSnapshot: unknown }> }).inputs
        expect(inputs).toHaveLength(1)
        expect(inputs[0].technicalSnapshot).toEqual(capturedTechnicalSnapshot)
      }

      // Idempotent replay: the browser's key and body again answer the stored result, no second revision.
      const replay = await api.post(`/api/v1/manufacturing/plans/${body.planId}/revision`, {
        data: edit,
        headers: { 'Idempotency-Key': key },
      })
      expect(replay.status()).toBe(200)
      expect(replay.headers()['idempotency-replayed']).toBe('true')
      // A stale version under a new key is 409 with both versions.
      const stale = await api.post(`/api/v1/manufacturing/plans/${body.planId}/revision`, {
        data: { ...edit, reason: 'eski sürüm' },
        headers: { 'Idempotency-Key': randomUUID() },
      })
      expect(stale.status()).toBe(409)
      expect(await stale.json()).toMatchObject({
        code: 'manufacturing_version_conflict',
        expectedVersion: '1',
        currentVersion: '2',
      })
    } finally {
      await api.dispose()
    }

    // The next steps read the edited plan: the termin leaves the plan version as it is (its own revision), the
    // approval names version 2 and the order snapshots 800 kg.
    await enterTermin(page, body.planId)
    // URT-D2: the separate SENTETIK plan approver approves; the recorder resumes for the order.
    const approval = await approveAsSeparateApprover(page, identity, body.planId)
    expect(approval.request().postDataJSON()).toEqual({ expectedVersion: 2 })
    await expect(page.getByText('Onaylı plan düzenlenmez', { exact: false })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Planı düzenle', exact: true })).toHaveCount(0)
    const orderResponse = page.waitForResponse(
      (response) => ORDER_POST_RE.test(response.url()) && response.request().method() === 'POST',
    )
    await page.getByRole('button', { name: 'Üretim emri oluştur', exact: true }).click()
    const created = await orderResponse
    expect(created.status()).toBe(201)
    const orderBody = created.request().postDataJSON() as { orderId: string }
    await expect(page.getByRole('heading', { name: 'Üretim emri' })).toBeVisible()

    const verify = await apiAs(env, env.seed.recorderActor)
    try {
      expect(await readOrder(env, orderBody.orderId)).toMatchObject({
        planId: body.planId,
        status: 'Open',
        target: { basis: 'GoodOutputMass', kg: '750' },
        rolls: [{ parentRollId: candidate.labelId, plannedKg: '800' }],
      })
      // Fail closed after the downstream effect: the approved plan (with its order) is not edited.
      const afterApproval = await verify.post(`/api/v1/manufacturing/plans/${body.planId}/revision`, {
        data: { ...edit, expectedVersion: 3, reason: 'onaydan sonra' },
        headers: { 'Idempotency-Key': randomUUID() },
      })
      expect(afterApproval.status()).toBe(422)
      expect(await afterApproval.json()).toMatchObject({ code: 'manufacturing_plan_not_draft' })
    } finally {
      await verify.dispose()
    }

    const otherCompany = await request.newContext({
      baseURL: env.apiBaseUrl,
      extraHTTPHeaders: {
        'X-Development-User': env.seed.recorderActor,
        'X-Company-Id': OTHER_COMPANY,
        'X-Correlation-Id': `mfg-ci-${randomUUID()}`,
      },
    })
    try {
      // The recorder holds no grant in the other company: the edit and the history are refused before any read.
      const foreign = await otherCompany.post(`/api/v1/manufacturing/plans/${body.planId}/revision`, {
        data: { ...edit, expectedVersion: 3 },
        headers: { 'Idempotency-Key': randomUUID() },
      })
      expect(foreign.status()).toBe(403)
      expect((await otherCompany.get(`/api/v1/manufacturing/plans/${body.planId}/revisions`)).status()).toBe(403)
    } finally {
      await otherCompany.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })
})

test.describe('AT-063 "Üretim planla" from an ST-01 stock row (real Inventory position and candidate reads)', () => {
  test('the row action opens the plan form with the roll preselected; the save revalidates it and the detail shows it', async ({ page, context }) => {
    const rewritten = await asActor(context, env.seed.recorderActor)
    const answered = watchAnswers(page)
    const roll = env.seed.rolls.planCreate

    // ST-01 filtered by the roll's code: the recorder's row menu offers the plan action beside the label reads only.
    const positions = page.waitForResponse((response) => new URL(response.url()).pathname === '/api/v1/inventory/positions'
      && new URL(response.url()).searchParams.get('q') === roll.labelCode && response.request().method() === 'GET')
    await page.goto(`/stok/pozisyonlar?etiket=${encodeURIComponent(roll.labelCode)}`)
    expect((await positions).status()).toBe(200)
    const row = page.locator(`tr[data-label-id="${roll.labelId}"]`)
    await expect(row).toBeVisible({ timeout: 30_000 })
    await row.getByRole('button', { name: `${roll.labelCode} işlemleri`, exact: true }).click()
    const menu = page.getByRole('list', { name: `${roll.labelCode} için işlemler`, exact: true })
    await expect(menu.getByRole('link')).toHaveText(['Etiket 360’ı aç', 'Etiket bas', 'Üretim planla', 'Etiket / lot soy ağacı'])

    // The action names the label; the form finds it through the SAME Inventory candidate read a manual search uses.
    const candidatesAnswer = page.waitForResponse(
      (response) => CANDIDATES_RE.test(response.url()) && response.request().method() === 'GET',
    )
    await menu.getByRole('link', { name: 'Üretim planla', exact: true }).click()
    await expect(page).toHaveURL(new RegExp(`/uretim/plan/yeni\\?etiket=${roll.labelId}&kod=`))
    const candidatesResponse = await candidatesAnswer
    expect(candidatesResponse.status()).toBe(200)
    expect(new URL(candidatesResponse.url()).searchParams.get('q')).toBe(roll.labelCode)
    const candidate = ((await candidatesResponse.json()) as { items: CandidateAnswer[] }).items
      .find((item) => item.labelId === roll.labelId)
    expect(candidate).toMatchObject({ labelId: roll.labelId, draftSelectable: true })
    await expect(page.getByRole('heading', { name: 'Yeni taslak plan' })).toBeVisible()
    await expect(page.getByText(`Stok pozisyonundan seçilen ana rulo eklendi: ${roll.labelCode}.`, { exact: false })).toBeVisible()

    await page.getByRole('combobox', { name: 'İş merkezi' }).selectOption(env.seed.workCenterId)
    await page.getByRole('textbox', { name: `${roll.labelCode} planlanan kg` }).fill('500')
    const sentPlan = page.waitForRequest((request) => PLAN_POST_RE.test(request.url()) && request.method() === 'POST')
    await page.getByRole('button', { name: 'Taslak planı kaydet', exact: true }).click()
    const body = (await sentPlan).postDataJSON() as {
      planId: string
      inputs: Array<{ parentRollId: string; plannedKg: string; expectedLabelVersion: string }>
    }
    expect(body.inputs).toEqual([
      { parentRollId: roll.labelId, plannedKg: '500', expectedLabelVersion: candidate!.labelVersion },
    ])
    await expect(page.getByRole('heading', { name: 'Taslak plan kaydedildi' })).toBeVisible()

    const freshRead = page.waitForResponse(
      (response) => PLAN_GET_RE.test(response.url()) && response.url().endsWith(body.planId)
        && response.request().method() === 'GET',
    )
    await page.getByRole('link', { name: 'Formu kapat ve planı yeniden aç' }).click()
    expect((await freshRead).status()).toBe(200)
    await expect(page.getByRole('heading', { name: 'Plan yeniden açıldı' })).toBeVisible()
    await expect(page.getByRole('rowheader', { name: roll.labelId, exact: true })).toBeVisible()

    const api = await apiAs(env, env.seed.recorderActor)
    try {
      const stored = await readPlan(api, body.planId)
      expect(stored.response.status()).toBe(200)
      expect(stored.body).toMatchObject({ planId: body.planId, status: 'Draft', inputs: [{ parentRollId: roll.labelId }] })
    } finally {
      await api.dispose()
    }
    expectEveryAnswerRewritten(answered, rewritten)
  })
})
