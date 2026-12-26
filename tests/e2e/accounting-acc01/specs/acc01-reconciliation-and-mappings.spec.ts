/**
 * ACC-01, second part — Muhasebe › Mutabakat and Muhasebe › Hesap eşlemeleri against the REAL stack.
 *
 * Runs after the first file on the same disposable database (one worker). The grants are the suite override's synthetic
 * ones; no real role receives them. The preparer holds the approve names ON PURPOSE: the four-eyes rule must still hold.
 *
 *   ACC01-11 the preparer prepares a control-account row and gets no approve control for it; the server refuses the
 *            preparer's own approval; the approver approves it; after a reload it is active and the report reads it;
 *   ACC01-12 the preparer prepares a mapping version and cannot activate it; the approver activates it; after a reload it
 *            is the active version;
 *   ACC01-13 the ungranted profile gets neither screen and sends no Accounting request.
 */

import { randomUUID } from 'node:crypto'
import { expect, test, type BrowserContext, type Page, type Route } from '@playwright/test'
import { apiAs } from '../src/arrange.js'
import { readEnvironment } from '../src/env.js'

const env = readEnvironment()

async function asActor(context: BrowserContext, actor: string): Promise<void> {
  await context.route('**/api/v1/**', (route: Route) =>
    route.fallback({ headers: { ...route.request().headers(), 'x-development-user': actor } }))
}

async function open(page: Page, path: string, title: string): Promise<void> {
  await page.goto(path)
  await expect(page.getByRole('heading', { level: 1, name: title, exact: true })).toBeVisible({ timeout: 30_000 })
}

/** The accounts of the company's approved plan, as the mapping screen's own read gives them. */
async function planAccounts(page: Page): Promise<readonly { accountId: string; code: string; name: string }[]> {
  const answer = page.waitForResponse((response) =>
    response.request().method() === 'GET' && response.url().endsWith('/api/v1/accounting/posting-account-mappings/workspace'))
  await open(page, '/muhasebe/hesap-eslemeleri', 'Hesap eşlemeleri')
  const read = await answer
  expect(read.status()).toBe(200)
  return ((await read.json()) as { accounts: { accountId: string; code: string; name: string }[] }).accounts
}

test.describe.serial('ACC-01 reconciliation and account mappings (real API, real SQL)', () => {
  let controlCode = ''

  test('ACC01-11 a control account is prepared by one person and approved by another', async ({ page, context, browser, baseURL }) => {
    await asActor(context, env.seed.preparerActor)
    const accounts = await planAccounts(page)
    expect(accounts.length).toBeGreaterThan(0)
    const account = accounts[0]
    controlCode = account.code

    await open(page, '/muhasebe/mutabakat', 'Mutabakat')
    await page.getByRole('button', { name: 'Kontrol hesapları', exact: true }).click()
    await page.getByLabel('Muhasebe hesabı kimliği', { exact: true }).fill(account.accountId)
    const created = page.waitForResponse((response) => response.request().method() === 'POST' && response.url().includes('/api/v1/accounting/'))
    await page.getByRole('button', { name: 'Hazırla', exact: true }).click()
    const createdAnswer = await created
    expect(createdAnswer.ok(), await createdAnswer.text()).toBe(true)
    const row = page.getByRole('row').filter({ has: page.getByRole('cell', { name: account.code, exact: true }) })
    await expect(row).toContainText('Etkinleştirme onay bekliyor')
    await expect(row).toContainText('Bu isteği siz hazırladınız; başka bir yetkili onaylar.')
    await expect(row.getByRole('button', { name: 'Onayla', exact: true })).toHaveCount(0)

    const other = await browser.newContext({ baseURL })
    try {
      await asActor(other, env.seed.approverActor)
      const approver = await other.newPage()
      await open(approver, '/muhasebe/mutabakat', 'Mutabakat')
      await approver.getByRole('button', { name: 'Kontrol hesapları', exact: true }).click()
      await expect(approver.getByRole('button', { name: 'Hazırla', exact: true })).toHaveCount(0)
      const waiting = approver.getByRole('row').filter({ has: approver.getByRole('cell', { name: account.code, exact: true }) })
      const approved = approver.waitForRequest((request) => request.method() === 'POST' && request.url().includes('/api/v1/accounting/'))
      // The preparer's own approval goes first, straight to the API: the grant is there, the server still refuses it.
      await approver.route('**/api/v1/accounting/**', async (route) => {
        if (route.request().method() !== 'POST') return route.fallback()
        const own = await apiAs(env, env.seed.preparerActor, env.seed.companyId)
        try {
          const refused = await own.post(new URL(route.request().url()).pathname, {
            data: route.request().postDataJSON() as Record<string, unknown>,
            headers: { 'Idempotency-Key': `acc01-own-${randomUUID()}` },
          })
          expect(refused.status(), await refused.text()).toBe(403)
        } finally {
          await own.dispose()
        }
        await route.fallback()
      })
      await waiting.getByRole('button', { name: 'Onayla', exact: true }).click()
      await approved
      await expect(approver.getByText('İşlem kaydedildi.', { exact: true })).toBeVisible()
      await expect(waiting).toContainText('Bekleyen istek yok')
    } finally {
      await other.close()
    }

    await open(page, '/muhasebe/mutabakat', 'Mutabakat')
    await page.getByRole('button', { name: 'Kontrol hesapları', exact: true }).click()
    await expect(row).toContainText('Etkin')
    await expect(row).toContainText('Bekleyen istek yok')

    await page.getByRole('button', { name: 'Fark raporu', exact: true }).click()
    await page.getByLabel('Mutabakat tarihi', { exact: true }).fill(env.seed.normalOccurredOn)
    await page.getByRole('button', { name: 'Raporu getir', exact: true }).click()
    const report = page.getByRole('table', { name: 'Mizan ile alt defter karşılaştırması' })
    await expect(report).toBeVisible({ timeout: 30_000 })
    await expect(report).toContainText(controlCode)
  })

  test('ACC01-12 a mapping version is prepared by one person and activated by another', async ({ page, context, browser, baseURL }) => {
    await asActor(context, env.seed.preparerActor)
    const accounts = await planAccounts(page)
    const form = page.getByRole('group', { name: 'Yeni sürüm hazırla', exact: true })
    await form.getByLabel('Ticari mal', { exact: false }).last().selectOption(accounts[0].accountId)
    await form.getByLabel('Mamul', { exact: false }).last().selectOption(accounts[0].accountId)
    await form.getByLabel('Geçerlilik başlangıcı', { exact: true }).fill(env.seed.normalOccurredOn)
    const prepared = page.waitForResponse((response) => response.request().method() === 'POST' && response.url().includes('/api/v1/accounting/'))
    await form.getByRole('button', { name: 'Yeni sürüm hazırla', exact: true }).click()
    const preparedAnswer = await prepared
    expect(preparedAnswer.ok(), await preparedAnswer.text()).toBe(true)
    await expect(page.getByText('Eşleme işlemi kaydedildi.', { exact: true })).toBeVisible()
    await expect(page.getByText('Hazırladığınız sürümü siz etkinleştiremezsiniz.', { exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Bu sürümü etkinleştir', exact: true })).toHaveCount(0)

    const other = await browser.newContext({ baseURL })
    try {
      await asActor(other, env.seed.approverActor)
      const approver = await other.newPage()
      await open(approver, '/muhasebe/hesap-eslemeleri', 'Hesap eşlemeleri')
      await approver.getByRole('button', { name: 'Bu sürümü etkinleştir', exact: true }).click()
      await expect(approver.getByText('Eşleme işlemi kaydedildi.', { exact: true })).toBeVisible()
    } finally {
      await other.close()
    }

    await open(page, '/muhasebe/hesap-eslemeleri', 'Hesap eşlemeleri')
    await expect(page.getByText('Onay bekleyen sürüm yok.', { exact: true })).toBeVisible()
    await expect(page.getByText('Etkin eşleme sürümü yok.', { exact: true })).toHaveCount(0)
    await expect(page.getByRole('table', { name: 'Hesap eşlemeleri', exact: true })).toContainText(accounts[0].code)
  })

  test('ACC01-13 the ungranted profile gets neither screen', async ({ browser }) => {
    const other = await browser.newContext({ baseURL: env.unauthorizedBaseUrl })
    try {
      const page = await other.newPage()
      let accounting = 0
      page.on('request', (request) => { if (request.url().includes('/api/v1/accounting/')) accounting += 1 })
      for (const route of ['/muhasebe/mutabakat', '/muhasebe/hesap-eslemeleri']) {
        await page.goto(route)
        await expect(page.locator('[data-state="not-found"]')).toBeVisible({ timeout: 30_000 })
      }
      expect(accounting).toBe(0)
    } finally {
      await other.close()
    }
  })
})
