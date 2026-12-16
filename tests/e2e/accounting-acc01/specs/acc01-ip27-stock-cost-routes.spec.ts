/**
 * IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Accounting 1.24 publishes the ten stock cost
 * routes on the NORMAL host. In a real browser over the real API and SQL: the disposable preparer (reversal propose,
 * period and account plan reads, normal journal draft create/approve) opens the five maker routes and the invoiced
 * shipment approve route it holds, without a refused or failed Accounting read; the disposable approver (reversal
 * approve) opens the four checker routes and none of the maker routes; the ungranted web profile sees every route as
 * the neutral not-found block. The walk issues no Accounting command. The grants are the suite override's SENTETIK
 * disposable roles; no real role, Sinan role package (ROL-D30) or production user receives them.
 */

import { expect, test, type BrowserContext, type Page, type Response, type Route } from '@playwright/test'
import { readEnvironment } from '../src/env.js'

const env = readEnvironment()
const ACCOUNTING_API = /\/api\/v1\/accounting\//

const MAKER = [
  '/muhasebe/sevk-smm-hazirla',
  '/muhasebe/sevk-smm-ters-kayit',
  '/muhasebe/alis-maliyet-farki-hazirla',
  '/muhasebe/uretim-maliyet-farklari',
  '/muhasebe/fatura-satiri-smm',
] as const
const CHECKER = [
  '/muhasebe/sevk-smm-ters-kayit-onay',
  '/muhasebe/alis-maliyet-farki-onay',
  '/muhasebe/uretim-maliyet-farki-onay',
  '/muhasebe/fatura-satiri-smm-onay',
] as const
// Invoiced shipment cost approval is the normal journal draft approve purpose, which the disposable preparer holds.
const DRAFT_APPROVE = '/muhasebe/sevk-smm-onay'

async function asActor(context: BrowserContext, actor: string) {
  await context.route('**/api/v1/**', async (route: Route) => {
    await route.fallback({ headers: { ...route.request().headers(), 'x-development-user': actor } })
  })
}

interface Watch { readonly refused: string[]; readonly writes: string[] }

function watch(page: Page): Watch {
  const seen: Watch = { refused: [], writes: [] }
  page.on('response', (response: Response) => {
    const url = new URL(response.url())
    if (!ACCOUNTING_API.test(url.pathname)) return
    if (response.request().method() !== 'GET') seen.writes.push(`${response.request().method()} ${url.pathname}`)
    if (response.status() === 403 || response.status() >= 500) seen.refused.push(`${response.status()} ${url.pathname}`)
  })
  return seen
}

async function expectOpen(page: Page, route: string) {
  await page.goto(route)
  await expect(page.locator('h1').first()).toBeVisible({ timeout: 30_000 })
  await expect(page.locator('[data-state="not-found"]'), `${route} is published for this persona`).toHaveCount(0)
  await expect(page.locator('[data-state="forbidden"]'), `${route} is not refused for this persona`).toHaveCount(0)
}

async function expectNotFound(page: Page, route: string) {
  await page.goto(route)
  await expect(page.locator('[data-state="not-found"]'), `${route} stays closed for this persona`).toBeVisible({ timeout: 30_000 })
}

test.describe.serial('IP-27 Accounting 1.24 stock cost routes (real API, real SQL)', () => {
  test('IP27-ACC-01 the preparer opens the maker routes and not the reversal checker routes', async ({ page, context }) => {
    await asActor(context, env.seed.preparerActor)
    const seen = watch(page)
    for (const route of [...MAKER, DRAFT_APPROVE]) await expectOpen(page, route)
    for (const route of CHECKER) await expectNotFound(page, route)
    expect(seen.refused, 'no Accounting read of a published route is refused or failed').toEqual([])
    expect(seen.writes, 'the walk sends no Accounting command').toEqual([])
  })

  test('IP27-ACC-02 the approver opens the checker routes and not the maker routes', async ({ page, context }) => {
    await asActor(context, env.seed.approverActor)
    const seen = watch(page)
    for (const route of CHECKER) await expectOpen(page, route)
    for (const route of [...MAKER, DRAFT_APPROVE]) await expectNotFound(page, route)
    expect(seen.refused, 'no Accounting read of a published route is refused or failed').toEqual([])
    expect(seen.writes, 'the walk sends no Accounting command').toEqual([])
  })

  test('IP27-ACC-03 the ungranted profile sees every stock cost route as not found and reads nothing', async ({ browser }) => {
    const ungranted = await browser.newContext({ baseURL: env.unauthorizedBaseUrl })
    try {
      const page = await ungranted.newPage()
      const reads: string[] = []
      page.on('request', (request) => {
        const path = new URL(request.url()).pathname
        if (ACCOUNTING_API.test(path)) reads.push(path)
      })
      for (const route of [...MAKER, DRAFT_APPROVE, ...CHECKER]) await expectNotFound(page, route)
      expect(reads, 'a closed route never asks Accounting').toEqual([])
    } finally {
      await ungranted.close()
    }
  })
})
