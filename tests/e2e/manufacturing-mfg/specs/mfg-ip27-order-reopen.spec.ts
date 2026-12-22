/**
 * IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Manufacturing 1.16 publishes the order reopen
 * control. In a real browser over the real host: the disposable closer (orders read + reopen + Accounting period read)
 * receives the published control in the shell snapshot of its context company; the order-only reader does not, and on
 * the reader's order detail the reopen section never renders. The walk issues no Manufacturing command. The grants are
 * the suite override's SENTETIK disposable roles; no real role, Sinan role package (ROL-D30) or production user
 * receives them. The reopen command itself is the owner's real-SQL acceptance.
 */

import { expect, test, type BrowserContext, type Page, type Route } from '@playwright/test'
import { readEnvironment } from '../src/env'

const env = readEnvironment()
const REOPEN = 'manufacturing.orders.reopen'

async function asActor(context: BrowserContext, actor: string) {
  await context.route('**/api/v1/**', async (route: Route) => {
    await route.fallback({ headers: { ...route.request().headers(), 'x-development-user': actor } })
  })
}

async function shellCapabilities(page: Page): Promise<string[]> {
  return page.evaluate(async (companyId) => {
    const response = await fetch('/api/v1/shell/capabilities', { headers: { 'X-Company-Id': companyId } })
    if (response.status !== 200) throw new Error(`shell capabilities ${response.status}`)
    return ((await response.json()) as { capabilities: string[] }).capabilities
  }, env.seed.companyId)
}

test.describe.serial('IP-27 Manufacturing 1.16 order reopen control (real API, real SQL)', () => {
  test('IP27-MFG-01 the closer receives the published reopen control in its company', async ({ page, context }) => {
    await asActor(context, env.seed.closerActor)
    await page.goto('/')
    expect(await shellCapabilities(page)).toContain(REOPEN)
  })

  test('IP27-MFG-02 the order-only reader does not, and its order detail renders no reopen section', async ({ page, context }) => {
    await asActor(context, env.seed.readerActor)
    const writes: string[] = []
    page.on('request', (request) => {
      if (new URL(request.url()).pathname.startsWith('/api/v1/manufacturing/') && request.method() !== 'GET') writes.push(request.url())
    })
    await page.goto('/')
    expect(await shellCapabilities(page)).not.toContain(REOPEN)
    await page.goto(`/uretim/emir/${env.seed.orderId}`)
    await expect(page.locator('h1').first()).toBeVisible({ timeout: 30_000 })
    await expect(page.getByRole('heading', { name: 'Emri yeniden aç', exact: true })).toHaveCount(0)
    expect(writes, 'the walk sends no Manufacturing command').toEqual([])
  })
})
