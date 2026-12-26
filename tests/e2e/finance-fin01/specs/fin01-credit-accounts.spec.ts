/**
 * FIN-01 — the credit accounts workspace (/finans/krediler) against the REAL stack (Q-04, YOL-D93).
 *
 * Finance 1.41 publishes the route; publishing grants nothing. Only the disposable SENTETIK personas of
 * fin01.override.yml hold finance.credits.read / .propose (proposer) and .read / .approve (approver).
 *
 *   FIN01-CR-01 the proposer reaches the list; a contract proposed by the proposer is listed as pending and the
 *               proposer cannot approve it (own proposal);
 *   FIN01-CR-02 ANOTHER user approves it once on the screen; it becomes approved;
 *   FIN01-CR-03 an opening movement proposed by the proposer is approved by the other user on the screen and is
 *               listed once as the opening balance.
 *
 * The contract and the opening movement are proposed through the real API from inside the page (the same
 * endpoints the screen's forms call); the screen's own propose form is covered by the Vitest suite. The list,
 * the own-proposal refusal and both independent approvals happen on the screens. Only the Development identity
 * header is rewritten; nothing is fulfilled locally. All data is SENTETIK.
 */

import { expect, test, type BrowserContext, type Page, type Request, type Route } from '@playwright/test'
import { readEnvironment } from '../src/env.js'

const env = readEnvironment()
const CREDITS_ROUTE = '/finans/krediler'
const CONTRACT = `SENTETIK-KREDI-${Date.now()}`
const START_DATE = '2026-01-15'

let creditAccountId = ''

async function asActor(context: BrowserContext, actor: string): Promise<Set<Request>> {
  const rewritten = new Set<Request>()
  await context.route('**/api/v1/**', async (route: Route) => {
    rewritten.add(route.request())
    await route.fallback({ headers: { ...route.request().headers(), 'x-development-user': actor } })
  })
  return rewritten
}

function watchAnswers(page: Page): Request[] {
  const answered: Request[] = []
  page.on('requestfinished', (request) => {
    if (new URL(request.url()).pathname.startsWith('/api/v1/')) answered.push(request)
  })
  return answered
}

function expectEveryAnswerRewritten(answered: readonly Request[], rewritten: ReadonlySet<Request>) {
  const foreign = answered.filter((request) => !rewritten.has(request)).map((request) => request.url())
  expect(foreign, 'every API answer must belong to a request sent as the bound actor').toEqual([])
}

async function post(page: Page, path: string, body: unknown): Promise<{ status: number; body: Record<string, unknown> | null }> {
  return page.evaluate(async ({ path, body, companyId }) => {
    const response = await fetch(path, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'Idempotency-Key': crypto.randomUUID(),
        'X-Correlation-Id': crypto.randomUUID(),
        'X-Company-Id': companyId,
      },
      body: JSON.stringify(body),
    })
    const text = await response.text()
    return { status: response.status, body: text.length === 0 ? null : JSON.parse(text) as Record<string, unknown> }
  }, { path, body, companyId: env.seed.companyId })
}

function contractRow(page: Page) {
  return page.getByRole('table', { name: 'Kredi hesapları' }).getByRole('row', { name: new RegExp(CONTRACT) })
}

async function openContract(page: Page) {
  await page.goto(CREDITS_ROUTE)
  await expect(page.getByRole('heading', { level: 1, name: 'Krediler' })).toBeVisible()
  await expect(contractRow(page)).toHaveCount(1)
  await contractRow(page).getByRole('button', { name: 'İncele' }).click()
  await expect(page.getByRole('heading', { level: 2, name: new RegExp(CONTRACT) })).toBeVisible()
}

test.describe.serial('FIN-01 credit accounts (real API, real SQL)', () => {
  test('FIN01-CR-01 the proposer lists the pending contract and cannot approve its own proposal', async ({ page, context }) => {
    const rewritten = await asActor(context, env.seed.proposerActor)
    const answered = watchAnswers(page)

    await page.goto(CREDITS_ROUTE)
    await expect(page.getByRole('heading', { level: 1, name: 'Krediler' })).toBeVisible()
    await page.getByRole('button', { name: 'Kredi sözleşmesi öner' }).click()
    const currency = page.getByLabel('Para birimi', { exact: true })
    const currencyId = await currency.locator('option').filter({ hasText: /TRY/ }).first().getAttribute('value')
    expect(currencyId).toMatch(/^[0-9a-f-]{36}$/)

    const proposed = await post(page, '/api/v1/finance/credit-accounts', {
      group: 'Cash',
      lenderName: 'SENTETIK Banka',
      contractReference: CONTRACT,
      currencyId,
      principalAmount: '1000.00',
      startDate: START_DATE,
      installments: [
        { sequence: 1, dueDate: '2026-02-15', installment: '1000.00', principal: '1000.00', interest: '0.00', bsmv: '0.00', kkdf: '0.00' },
      ],
      profile: {
        lenderPartyId: env.seed.partyId,
        lenderCompanyPartyAccountId: env.seed.companyAccountId,
        sourceDocument: { reference: `${CONTRACT}-BELGE`, documentDate: START_DATE, revision: '1' },
        planNature: 'Installments',
        cash: { kind: 'Installment', maturityDate: '2026-02-15' },
      },
    })
    expect(proposed.status, JSON.stringify(proposed.body)).toBe(200)
    const resource = proposed.body?.resource as { id?: string; status?: string } | null | undefined
    expect(resource?.status).toBe('Proposed')
    creditAccountId = String(resource?.id ?? '')
    expect(creditAccountId).toMatch(/^[0-9a-f-]{36}$/)

    await openContract(page)
    await expect(page.getByRole('heading', { level: 2, name: `${CONTRACT} · Onay bekliyor` })).toBeVisible()
    await expect(page.getByText('Kendi önerinizi onaylayamaz veya reddedemezsiniz.')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Onayla' })).toHaveCount(0)
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('FIN01-CR-02 another user approves the contract once on the screen', async ({ page, context }) => {
    expect(creditAccountId).not.toBe('')
    const rewritten = await asActor(context, env.seed.approverActor)
    const answered = watchAnswers(page)

    await openContract(page)
    await expect(page.getByRole('button', { name: 'Kredi sözleşmesi öner' })).toHaveCount(0)
    await page.getByRole('button', { name: 'Onayla' }).click()
    await expect(page.getByRole('status').filter({ hasText: 'İşlem kaydedildi.' })).toBeVisible()
    await expect(page.getByRole('heading', { level: 2, name: `${CONTRACT} · Onaylandı` })).toBeVisible()
    await expect(page.getByRole('heading', { level: 3, name: 'Gerçek kredi hareketleri' })).toBeVisible()
    expectEveryAnswerRewritten(answered, rewritten)
  })

  test('FIN01-CR-03 the opening movement is approved by the other user and listed once', async ({ page, context }) => {
    expect(creditAccountId).not.toBe('')
    const proposerContext = await context.browser()!.newContext()
    const proposerPage = await proposerContext.newPage()
    await asActor(proposerContext, env.seed.proposerActor)
    await openContract(proposerPage)
    const account = await proposerPage.evaluate(async ({ id, companyId }) => {
      const response = await fetch(`/api/v1/finance/credit-accounts/${id}`, { headers: { 'X-Company-Id': companyId } })
      return { status: response.status, body: await response.json() as { version: string } }
    }, { id: creditAccountId, companyId: env.seed.companyId })
    expect(account.status).toBe(200)

    const opening = await post(proposerPage, '/api/v1/finance/credit-movements', {
      creditAccountId,
      expectedCreditVersion: account.body.version,
      kind: 'OpeningBalance',
      sourceDocument: { reference: `${CONTRACT}-ACILIS`, documentDate: START_DATE, revision: '1' },
      transactionDate: START_DATE,
      accountingDate: START_DATE,
      components: [{ kind: 'principal', amount: '1000.00', functionalAmount: null }],
      bankEffect: null,
      replacesOpeningMovementId: null,
      expectedOpeningMovementVersion: null,
      reason: 'SENTETIK açılış',
    })
    expect(opening.status, JSON.stringify(opening.body)).toBe(200)
    expect((opening.body?.resource as { status?: string } | null | undefined)?.status).toBe('Proposed')
    await proposerContext.close()

    const rewritten = await asActor(context, env.seed.approverActor)
    const answered = watchAnswers(page)
    await openContract(page)
    const movements = page.getByRole('region', { name: 'Gerçek kredi hareketleri' })
    await expect(movements.getByText('Açılış bakiyesi')).toHaveCount(1)
    await movements.getByRole('button', { name: 'Onayla' }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Hareket kaydedildi.' })).toBeVisible()
    await expect(movements.getByRole('button', { name: 'Onayla' })).toHaveCount(0)
    await expect(movements.getByText('Açılış bakiyesi')).toHaveCount(1)
    expectEveryAnswerRewritten(answered, rewritten)
  })
})
