/**
 * IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Logistics 1.18 publishes the subcontract
 * delivery screens and the plan excess approval route on the NORMAL host. In a real browser over the real API and SQL:
 * every disposable persona holding the instruction read opens the subcontract list, which reads its own endpoint; only
 * the disposable preparer (who holds logistics.shipments.plan-excess.approve) opens the plan excess approval route; the
 * reader and the ungranted profile see it as the neutral not-found block. The walk issues no Logistics command. The
 * grants are the suite override's SENTETIK disposable roles; no real role, Sinan role package (ROL-D30) or production
 * user receives them.
 */

import { expect, test, type BrowserContext, type Page, type Route } from '@playwright/test'
import { readEnvironment } from '../src/env'

const env = readEnvironment()
const SUBCONTRACT_LIST = '/lojistik/fason-teslimler'
const PLAN_EXCESS_APPROVE = '/lojistik/plan-ustu-sevk-onay'
const LOGISTICS_API = /\/api\/v1\/logistics\//

async function asActor(context: BrowserContext, actor: string) {
  await context.route('**/api/v1/**', async (route: Route) => {
    await route.fallback({ headers: { ...route.request().headers(), 'x-development-user': actor } })
  })
}

function watch(page: Page) {
  const seen = { refused: [] as string[], writes: [] as string[] }
  page.on('response', (response) => {
    const url = new URL(response.url())
    if (!LOGISTICS_API.test(url.pathname)) return
    if (response.request().method() !== 'GET') seen.writes.push(`${response.request().method()} ${url.pathname}`)
    if (response.status() === 403 || response.status() >= 500) seen.refused.push(`${response.status()} ${url.pathname}`)
  })
  return seen
}

async function expectOpen(page: Page, route: string) {
  await page.goto(route)
  await expect(page.locator('h1').first()).toBeVisible({ timeout: 30_000 })
  await expect(page.locator('[data-state="not-found"]'), `${route} is published for this persona`).toHaveCount(0)
}

async function expectNotFound(page: Page, route: string) {
  await page.goto(route)
  await expect(page.locator('[data-state="not-found"]'), `${route} stays closed for this persona`).toBeVisible({ timeout: 30_000 })
}

test.describe.serial('IP-27 Logistics 1.18 subcontract and plan excess (real API, real SQL)', () => {
  test('IP27-LOG-01 the preparer opens the subcontract list and the plan excess approval', async ({ page, context }) => {
    await asActor(context, env.seed.preparerActor)
    const seen = watch(page)
    await expectOpen(page, SUBCONTRACT_LIST)
    await expectOpen(page, PLAN_EXCESS_APPROVE)
    expect(seen.refused, 'no Logistics read of a published route is refused or failed').toEqual([])
    expect(seen.writes, 'the walk sends no Logistics command').toEqual([])
  })

  test('IP27-LOG-02 the loader opens the subcontract list but not the plan excess approval', async ({ page, context }) => {
    await asActor(context, env.seed.loaderActor)
    const seen = watch(page)
    await expectOpen(page, SUBCONTRACT_LIST)
    await expectNotFound(page, PLAN_EXCESS_APPROVE)
    expect(seen.refused).toEqual([])
    expect(seen.writes).toEqual([])
  })

  test('IP27-LOG-03 the order reader opens the list only and never the plan excess approval', async ({ page, context }) => {
    await asActor(context, env.seed.readerActor)
    const seen = watch(page)
    await expectOpen(page, SUBCONTRACT_LIST)
    await expectNotFound(page, PLAN_EXCESS_APPROVE)
    expect(seen.refused).toEqual([])
    expect(seen.writes).toEqual([])
  })
})
