/**
 * IP-27 PR6 (Sinan, Issue #1189 comments 7739934987 item 3, 7740303026 and 7742649334): Settings 1.23 publishes its
 * staged screens and Counterparty 1.12 the account link workspace on the NORMAL host. Ayarlar has no suite of its own,
 * so the walk rides on the fin01 disposable personas. In a real browser over the real API and SQL:
 * - the proposer (policy prepare, company branding, the three template PREPARE names, account create + party read,
 *   purchasing order approval) opens the branding page, the three template prepare pages, the four policy pages, the
 *   purchasing subcontract tax page and the Cari link workspace, and NOT the template publish pages;
 * - the approver (policy prepare/publish/publish-critical, the three template PUBLISH names, sales order approval) opens
 *   the three template publish pages, the finance policy page and the sales subcontract tax page, and NOT the template
 *   prepare pages, the branding page or the Cari link workspace (item 4: each template duty is its own page);
 * - the allocation reader holds none of these names and sees every route as not found.
 * No Settings, Documents or Cari command is sent. The grants are the suite override's SENTETIK disposable roles; no real
 * role, Sinan role package (ROL-D30) or production user receives them; no real logo is uploaded (OPEN-019 stays open).
 */

import { expect, test, type BrowserContext, type Page, type Route } from '@playwright/test'
import { readEnvironment } from '../src/env.js'

const env = readEnvironment()
const API = /\/api\/v1\/(settings|documents|counterparty)\//

const TEMPLATE_PREPARE = ['/ayarlar/belge-sablonlari/satis/hazirla', '/ayarlar/belge-sablonlari/stok/hazirla',
  '/ayarlar/belge-sablonlari/lojistik/hazirla'] as const
const TEMPLATE_PUBLISH = ['/ayarlar/belge-sablonlari/satis/yayimla', '/ayarlar/belge-sablonlari/stok/yayimla',
  '/ayarlar/belge-sablonlari/lojistik/yayimla'] as const
const POLICIES = ['/ayarlar/finans-onay-politikalari', '/ayarlar/kasa-sayim-fark-politikalari', '/ayarlar/banka-kurumlari',
  '/ayarlar/teminat-oran-politikalari'] as const
const BRANDING = '/ayarlar/belge-kimligi'
const CARI_LINK = '/cari/sirkete-bagla'
const PURCHASING_TAX = '/ayarlar/alis-fason-vergi-varsayilani'
const SALES_TAX = '/ayarlar/satis-fason-vergi-varsayilani'

async function asActor(context: BrowserContext, actor: string) {
  await context.route('**/api/v1/**', async (route: Route) => {
    await route.fallback({ headers: { ...route.request().headers(), 'x-development-user': actor } })
  })
}

function watch(page: Page) {
  const seen = { refused: [] as string[], writes: [] as string[] }
  page.on('response', (response) => {
    const url = new URL(response.url())
    if (!API.test(url.pathname)) return
    if (response.request().method() !== 'GET') seen.writes.push(`${response.request().method()} ${url.pathname}`)
    if (response.status() === 403) seen.refused.push(`${response.status()} ${url.pathname}`)
  })
  return seen
}

async function expectOpen(page: Page, route: string) {
  await page.goto(route)
  await expect(page.locator('h1, h2').first()).toBeVisible({ timeout: 30_000 })
  await expect(page.locator('[data-state="not-found"]'), `${route} is published for this persona`).toHaveCount(0)
  await expect(page.locator('[data-state="forbidden"]'), `${route} is not refused for this persona`).toHaveCount(0)
}

async function expectNotFound(page: Page, route: string) {
  await page.goto(route)
  await expect(page.locator('[data-state="not-found"]'), `${route} stays closed for this persona`).toBeVisible({ timeout: 30_000 })
}

test.describe.serial('IP-27 Settings 1.23 and Cari link (real API, real SQL)', () => {
  test('IP27-SET-01 the proposer opens the maker pages and never a template publish page', async ({ page, context }) => {
    await asActor(context, env.seed.proposerActor)
    const seen = watch(page)
    for (const route of [BRANDING, ...TEMPLATE_PREPARE, ...POLICIES, PURCHASING_TAX, CARI_LINK]) await expectOpen(page, route)
    for (const route of TEMPLATE_PUBLISH) await expectNotFound(page, route)
    expect(seen.refused, 'no read of a published page is refused').toEqual([])
    expect(seen.writes, 'the walk sends no command').toEqual([])
  })

  test('IP27-SET-02 the approver opens the publish pages and never a template prepare page', async ({ page, context }) => {
    await asActor(context, env.seed.approverActor)
    const seen = watch(page)
    for (const route of [...TEMPLATE_PUBLISH, POLICIES[0], SALES_TAX]) await expectOpen(page, route)
    for (const route of [...TEMPLATE_PREPARE, BRANDING, CARI_LINK]) await expectNotFound(page, route)
    expect(seen.refused, 'no read of a published page is refused').toEqual([])
    expect(seen.writes, 'the walk sends no command').toEqual([])
  })

  test('IP27-SET-03 a persona without any of these names sees every page as not found and reads nothing', async ({ page, context }) => {
    await asActor(context, env.seed.readerActor)
    const reads: string[] = []
    page.on('request', (request) => {
      const path = new URL(request.url()).pathname
      if (/\/api\/v1\/(settings|documents)\//.test(path)) reads.push(path)
    })
    for (const route of [BRANDING, ...TEMPLATE_PREPARE, ...TEMPLATE_PUBLISH, ...POLICIES, PURCHASING_TAX, SALES_TAX, CARI_LINK]) {
      await expectNotFound(page, route)
    }
    expect(reads, 'a closed page never asks its owner').toEqual([])
  })
})
