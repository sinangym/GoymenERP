/**
 * IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Finance 1.38 publishes nine formerly
 * staged declarations on the NORMAL host. This walk proves, in a real browser over the real API and SQL, that
 * each published screen opens for the disposable persona holding exactly its permission set, reads its own
 * owner endpoint, shows only the controls that persona holds (maker/checker stay apart) and stays the neutral
 * not-found block for a persona without it. The grants are the suite override's SENTETIK disposable roles;
 * no real role, Sinan role package or production user receives them (grant stays a human gate, ROL-D30).
 * The walk issues no Finance command: it is read-only, every request is a GET.
 */

import { expect, test, type BrowserContext, type Page, type Request, type Route } from '@playwright/test'
import { readEnvironment } from '../src/env.js'

const env = readEnvironment()

interface Screen {
  readonly route: string
  readonly heading: string
  readonly api: RegExp
}

const CREDITS: Screen = { route: '/finans/krediler', heading: 'Krediler', api: /\/api\/v1\/finance\/credit-accounts(\?|$)/ }
const OFFICIAL_RECORD: Screen = {
  route: '/finans/resmi-satis-faturalari', heading: 'Resmî satış faturaları', api: /\/api\/v1\/finance\/official-sales-invoices(\?|$)/,
}
const OFFICIAL_APPROVE: Screen = {
  route: '/finans/resmi-satis-faturasi-onaylari', heading: 'Resmî satış faturaları', api: /\/api\/v1\/finance\/official-sales-invoices(\?|$)/,
}
const BOOK_VALUE_PREPARE: Screen = {
  route: '/finans/doviz-defter-degeri-hazirla', heading: 'Döviz bozdurma defter değeri', api: /\/api\/v1\/finance\/cash-exchanges\/book-values(\?|$)/,
}
const BOOK_VALUE_APPROVE: Screen = {
  route: '/finans/doviz-defter-degeri-onaylari', heading: 'Döviz bozdurma defter değeri', api: /\/api\/v1\/finance\/cash-exchanges\/book-values(\?|$)/,
}
const PARTY_BALANCE_TRANSFER = { route: '/finans/cari-bakiye-devri', heading: 'Cari bakiye devri' }

/** Binds `actor` to every API request of this context. */
async function asActor(context: BrowserContext, actor: string) {
  await context.route('**/api/v1/**', async (route: Route) => {
    await route.fallback({ headers: { ...route.request().headers(), 'x-development-user': actor } })
  })
}

function financeWrites(page: Page): Request[] {
  const writes: Request[] = []
  page.on('request', (request) => {
    if (new URL(request.url()).pathname.startsWith('/api/v1/finance/') && request.method() !== 'GET') writes.push(request)
  })
  return writes
}

async function expectScreenReads(page: Page, screen: Screen) {
  const answer = page.waitForResponse((response) => screen.api.test(response.url()) && response.request().method() === 'GET')
  await page.goto(screen.route)
  expect((await answer).status(), `${screen.route} reads its own owner endpoint`).toBe(200)
  await expect(page.getByRole('heading', { level: 1, name: screen.heading, exact: true })).toBeVisible({ timeout: 30_000 })
  await expect(page.locator('[data-state="not-found"]')).toHaveCount(0)
}

async function expectNotFound(page: Page, route: string) {
  await page.goto(route)
  await expect(page.locator('[data-state="not-found"]')).toBeVisible({ timeout: 30_000 })
}

test.describe.serial('IP-27 Finance 1.38 published screens (real API, real SQL)', () => {
  test('IP27-FIN-01 the proposer opens the credit, official invoice record, book value prepare and balance transfer screens only', async ({ page, context }) => {
    await asActor(context, env.seed.proposerActor)
    const writes = financeWrites(page)

    await expectScreenReads(page, CREDITS)
    await expect(page.getByRole('button', { name: 'Kredi sözleşmesi öner', exact: true })).toBeVisible()

    await expectScreenReads(page, OFFICIAL_RECORD)
    await expect(page.getByRole('button', { name: 'Resmî fatura kaydet', exact: true })).toBeVisible()

    await expectScreenReads(page, BOOK_VALUE_PREPARE)

    await page.goto(PARTY_BALANCE_TRANSFER.route)
    await expect(page.getByRole('heading', { name: PARTY_BALANCE_TRANSFER.heading, exact: true }).first()).toBeVisible({ timeout: 30_000 })
    await expect(page.locator('[data-state="not-found"]')).toHaveCount(0)
    await expect(page.locator('[data-state="forbidden"]')).toHaveCount(0)

    // The checker's routes are not the maker's.
    await expectNotFound(page, OFFICIAL_APPROVE.route)
    await expectNotFound(page, BOOK_VALUE_APPROVE.route)
    expect(writes.map((request) => request.url()), 'the walk sends no Finance command').toEqual([])
  })

  test('IP27-FIN-02 the approver opens the credit list without the propose control and the two approval routes', async ({ page, context }) => {
    await asActor(context, env.seed.approverActor)
    const writes = financeWrites(page)

    await expectScreenReads(page, CREDITS)
    await expect(page.getByRole('button', { name: 'Kredi sözleşmesi öner', exact: true })).toHaveCount(0)

    await expectScreenReads(page, OFFICIAL_APPROVE)
    await expect(page.getByRole('button', { name: 'Resmî fatura kaydet', exact: true })).toHaveCount(0)

    await expectScreenReads(page, BOOK_VALUE_APPROVE)

    // The maker's routes are not the checker's.
    await expectNotFound(page, OFFICIAL_RECORD.route)
    await expectNotFound(page, BOOK_VALUE_PREPARE.route)
    await expectNotFound(page, PARTY_BALANCE_TRANSFER.route)
    expect(writes.map((request) => request.url()), 'the walk sends no Finance command').toEqual([])
  })

  test('IP27-FIN-03 a persona without any IP-27 name sees every published route as not found and reads nothing', async ({ page, context }) => {
    await asActor(context, env.seed.readerActor)
    const reads: string[] = []
    page.on('request', (request) => {
      const path = new URL(request.url()).pathname
      if (/\/api\/v1\/finance\/(credit-accounts|official-sales-invoices|cash-exchanges|party-balance-transfers)/.test(path)) reads.push(path)
    })
    for (const route of [CREDITS.route, OFFICIAL_RECORD.route, OFFICIAL_APPROVE.route, BOOK_VALUE_PREPARE.route,
      BOOK_VALUE_APPROVE.route, PARTY_BALANCE_TRANSFER.route]) {
      await expectNotFound(page, route)
    }
    expect(reads, 'a closed route never asks its owner').toEqual([])
  })
})
