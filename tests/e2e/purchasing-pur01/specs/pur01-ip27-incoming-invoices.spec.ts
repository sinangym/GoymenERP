/**
 * IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Purchasing 1.28 publishes the incoming
 * invoice list and detail routes and their five controls on the NORMAL host. In a real browser over the real API and
 * SQL: the disposable creator (invoice read + price read + import/match/finalize) opens the list with its import
 * panel and the list reads its own endpoint; the disposable approver (invoice read + price read + variance approval
 * and commercial review) opens the list without the import panel; the reader (orders read only) sees the neutral
 * not-found block and asks the invoice owner nothing. The walk is read-only. The grants are the suite override's
 * SENTETIK disposable roles; no real role, Sinan role package (ROL-D30) or production user receives them.
 */

import { expect, test, type BrowserContext, type Page, type Request, type Route } from '@playwright/test'
import { readEnvironment } from '../src/env'

const env = readEnvironment()
const LIST_ROUTE = '/satinalma/faturalar'
const LIST_API = /\/api\/v1\/purchasing\/invoices(\?|$)/
const INVOICE_OWNER = /\/api\/v1\/purchasing\/(invoices|invoice-imports)(\/|\?|$)/
const HEADING = 'Alış faturaları'
const IMPORT_PANEL = 'Alış faturası dosyasını içe aktar'

async function asActor(context: BrowserContext, actor: string) {
  await context.route('**/api/v1/**', async (route: Route) => {
    await route.fallback({ headers: { ...route.request().headers(), 'x-development-user': actor } })
  })
}

function invoiceWrites(page: Page): Request[] {
  const writes: Request[] = []
  page.on('request', (request) => {
    if (INVOICE_OWNER.test(new URL(request.url()).pathname) && request.method() !== 'GET') writes.push(request)
  })
  return writes
}

async function openList(page: Page) {
  const answer = page.waitForResponse((response) => LIST_API.test(response.url()) && response.request().method() === 'GET')
  await page.goto(LIST_ROUTE)
  expect((await answer).status(), 'the list reads its own owner endpoint').toBe(200)
  await expect(page.getByRole('heading', { level: 1, name: HEADING, exact: true })).toBeVisible({ timeout: 30_000 })
  await expect(page.locator('[data-state="not-found"]')).toHaveCount(0)
}

test.describe.serial('IP-27 Purchasing 1.28 incoming invoices (real API, real SQL)', () => {
  test('IP27-PUR-01 the creator opens the published invoice list with its import panel', async ({ page, context }) => {
    await asActor(context, env.seed.creatorActor)
    const writes = invoiceWrites(page)
    await openList(page)
    await expect(page.getByRole('region', { name: IMPORT_PANEL, exact: true })).toBeVisible()
    expect(writes.map((request) => request.url()), 'opening the list sends no invoice command').toEqual([])
  })

  test('IP27-PUR-02 the approver opens the published invoice list without the import panel', async ({ page, context }) => {
    await asActor(context, env.seed.approverActor)
    const writes = invoiceWrites(page)
    await openList(page)
    await expect(page.getByRole('region', { name: IMPORT_PANEL, exact: true })).toHaveCount(0)
    expect(writes.map((request) => request.url()), 'opening the list sends no invoice command').toEqual([])
  })

  test('IP27-PUR-03 the order reader without the invoice names sees not found and reads nothing', async ({ page, context }) => {
    await asActor(context, env.seed.readerActor)
    const reads: string[] = []
    page.on('request', (request) => {
      const path = new URL(request.url()).pathname
      if (INVOICE_OWNER.test(path)) reads.push(path)
    })
    await page.goto(LIST_ROUTE)
    await expect(page.locator('[data-state="not-found"]')).toBeVisible({ timeout: 30_000 })
    await page.goto(`${LIST_ROUTE}/00000000-0000-4000-8000-000000000001`)
    await expect(page.locator('[data-state="not-found"]')).toBeVisible({ timeout: 30_000 })
    expect(reads, 'a closed route never asks the invoice owner').toEqual([])
  })
})
