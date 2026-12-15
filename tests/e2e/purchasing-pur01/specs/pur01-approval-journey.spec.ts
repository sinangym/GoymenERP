import { expect, test, type Page } from '@playwright/test'
import { readEnvironment } from '../src/env'

const env = readEnvironment()
const {
  creatorActor, approverActor, readerActor, companyId, otherCompanyId, orderId, lineId,
  supplierPartyId, companyAccountId, productId, productVersion, productUnitId,
  productUnitProfileId, productUnitProfileVersion, productCode, productName,
} = env.seed
const ORDERS_PATH = '/api/v1/purchasing/orders'
const REQUESTS_PATH = '/api/v1/purchasing/requests'
const LIST_ROUTE = '/satinalma/siparisler'
const CREATE_ROUTE = `${LIST_ROUTE}/yeni`
const REQUEST_LIST_ROUTE = '/satinalma/talepler'
const REQUEST_CREATE_ROUTE = `${REQUEST_LIST_ROUTE}/yeni`
const DEVELOPMENT_USER_HEADER = 'X-Development-User'

interface OrderSummary {
  readonly id: string
  readonly companyId: string
  readonly status: 'Draft' | 'Approved' | 'Cancelled'
  readonly version: string
  readonly supplierPartyId: string
  readonly companyAccountId: string
  readonly effectiveOn: string
}

interface OrderDetail {
  readonly order: OrderSummary
  readonly lines: ReadonlyArray<{
    readonly lineId: string
    readonly productId: string
    readonly productVersion: string
    readonly unitId: string
    readonly ordered: string
  }>
}

interface ApprovalResponse {
  readonly detail: OrderDetail
  readonly isReplay: boolean
  readonly originalCorrelationId: string
}

interface RequestSummary {
  readonly id: string
  readonly companyId: string
  readonly status: 'Draft' | 'Submitted' | 'Approved' | 'Rejected' | 'Withdrawn'
  readonly version: string
  readonly effectiveOn: string
  /** A1-2 (plan API-02): the distinct sources of the lines. */
  readonly sourceKinds: readonly string[]
}

interface RequestDetail {
  readonly request: RequestSummary
  readonly lines: ReadonlyArray<{
    readonly lineId: string
    readonly productId: string
    readonly productVersion: string
    readonly unitId: string
    readonly quantity: string
    /** A1-2: null for a manual line (the P-01 form opens manual requests only). */
    readonly source: { readonly kind: string; readonly documentId: string; readonly documentLineId: string } | null
  }>
}

interface RequestWithdrawalDetail extends RequestDetail {
  readonly withdrawal: { readonly decidedBy: string; readonly decidedAtUtc: string; readonly reason: string } | null
  readonly submittedBy: string | null
}

interface RequestResponse {
  readonly detail: RequestDetail
  readonly isReplay: boolean
  readonly originalCorrelationId: string
}

async function signInAs(page: Page, actor: string): Promise<void> {
  await page.setExtraHTTPHeaders({ [DEVELOPMENT_USER_HEADER]: actor })
}

async function readOrder(page: Page, actor: string, targetOrderId = orderId, company = companyId): Promise<OrderDetail> {
  const response = await page.request.get(`${env.apiBaseUrl}${ORDERS_PATH}/${targetOrderId}`, {
    headers: { [DEVELOPMENT_USER_HEADER]: actor, 'X-Company-Id': company },
  })
  expect(response.status()).toBe(200)
  return (await response.json()) as OrderDetail
}

async function readOrders(page: Page, actor: string): Promise<readonly OrderSummary[]> {
  const response = await page.request.get(`${env.apiBaseUrl}${ORDERS_PATH}`, {
    headers: { [DEVELOPMENT_USER_HEADER]: actor, 'X-Company-Id': companyId },
  })
  expect(response.status()).toBe(200)
  const body = (await response.json()) as { readonly items: readonly OrderSummary[]; readonly nextCursor: string | null }
  expect(body.nextCursor).toBeNull()
  return body.items
}

async function readRequest(page: Page, actor: string, requestId: string, company = companyId): Promise<RequestDetail> {
  const response = await page.request.get(`${env.apiBaseUrl}${REQUESTS_PATH}/${requestId}`, {
    headers: { [DEVELOPMENT_USER_HEADER]: actor, 'X-Company-Id': company },
  })
  expect(response.status()).toBe(200)
  return (await response.json()) as RequestDetail
}

async function readRequests(page: Page, actor: string): Promise<readonly RequestSummary[]> {
  const response = await page.request.get(`${env.apiBaseUrl}${REQUESTS_PATH}`, {
    headers: { [DEVELOPMENT_USER_HEADER]: actor, 'X-Company-Id': companyId },
  })
  expect(response.status()).toBe(200)
  const body = (await response.json()) as { readonly items: readonly RequestSummary[]; readonly nextCursor: string | null }
  expect(body.nextCursor).toBeNull()
  return body.items
}

function seededRow(page: Page) {
  return page.getByRole('row').filter({ hasText: `…${orderId.slice(-8)}` })
}


test('P01 saves one real Product-backed request, closes the form, reopens the same record and submits it; fences hold', async ({ page }) => {
  await signInAs(page, creatorActor)
  const before = await readRequests(page, creatorActor)

  await page.goto(REQUEST_LIST_ROUTE)
  await expect(page.getByRole('heading', { level: 1, name: 'Satın alma talepleri' })).toBeVisible({ timeout: 30_000 })
  await page.getByRole('link', { name: 'Yeni talep', exact: true }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Yeni satın alma talebi' })).toBeVisible()

  await page.getByLabel('İş tarihi').fill('2026-09-18')
  await page.getByLabel('Ürün ara').fill(productCode)
  const candidateAnswer = page.waitForResponse((response) => {
    const url = new URL(response.url())
    return response.request().method() === 'GET' && url.pathname === '/api/v1/purchasing/references/products'
  })
  await page.getByRole('button', { name: 'Ara', exact: true }).click()
  const candidates = await candidateAnswer
  expect(candidates.status()).toBe(200)
  expect(await candidates.json()).toMatchObject({
    items: [{
      productId, productVersion, code: productCode, name: productName, unitId: productUnitId,
      profileId: productUnitProfileId, profileVersion: productUnitProfileVersion,
    }],
  })
  await page.getByLabel('Ürün 1').selectOption(productId)
  await page.getByLabel('Miktar').fill('7')

  const createAnswer = page.waitForResponse((response) =>
    response.request().method() === 'POST' && new URL(response.url()).pathname === REQUESTS_PATH)
  await page.getByRole('button', { name: 'Taslak talebi kaydet' }).click()
  const createResponse = await createAnswer
  expect(createResponse.status()).toBe(201)
  const created = (await createResponse.json()) as RequestResponse
  const requestId = created.detail.request.id
  const draftVersion = created.detail.request.version
  expect(createResponse.headers()['location']).toContain(`${REQUESTS_PATH}/${requestId}`)
  expect(created.isReplay).toBe(false)
  expect(/^[1-9]\d*$/.test(draftVersion)).toBe(true)
  expect(created.detail.request).toMatchObject({
    id: requestId, companyId, status: 'Draft', version: draftVersion, effectiveOn: '2026-09-18',
  })
  expect(created.detail.lines).toHaveLength(1)
  expect(created.detail.lines[0]).toMatchObject({
    productId, productVersion, unitId: productUnitId, quantity: '7',
  })
  // A1-2 (plan API-02): the P-01 form opens a manual request — no line source, the summary names only Manual.
  expect(created.detail.lines[0].source).toBeNull()
  expect(created.detail.request.sourceKinds).toEqual(['Manual'])
  await expect(page.getByRole('heading', { level: 1, name: 'Satın alma talebi kaydedildi' })).toBeVisible()

  await page.getByRole('link', { name: 'Listeye dön ve formu kapat' }).click()
  const createdRow = page.getByRole('row').filter({ hasText: `…${requestId.slice(-8)}` })
  await expect(createdRow).toContainText('Taslak')
  await expect(createdRow).toContainText('Manuel')
  const afterCreate = await readRequests(page, creatorActor)
  expect(afterCreate).toHaveLength(before.length + 1)
  expect(afterCreate.filter((item) => item.id === requestId)).toHaveLength(1)

  await createdRow.getByRole('link', { name: `…${requestId.slice(-8)}` }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Satın alma talebi' })).toBeVisible()
  await expect(page.getByText(requestId, { exact: true })).toBeVisible()
  const reopened = await readRequest(page, creatorActor, requestId)
  expect(reopened.request).toMatchObject({ id: requestId, status: 'Draft', version: draftVersion })
  expect(reopened.lines[0]).toMatchObject({ productId, productVersion, unitId: productUnitId, quantity: '7' })

  const submissionPath = `${REQUESTS_PATH}/${requestId}/submission`
  const submitAnswer = page.waitForResponse((response) =>
    response.request().method() === 'POST' && new URL(response.url()).pathname === submissionPath)
  await page.getByRole('button', { name: 'Gönder', exact: true }).click()
  const submitResponse = await submitAnswer
  expect(submitResponse.status()).toBe(200)
  const submitted = (await submitResponse.json()) as RequestResponse
  const submittedVersion = (BigInt(draftVersion) + 1n).toString()
  expect([submitted.detail.request.id, submitted.detail.request.status, submitted.detail.request.version])
    .toEqual([requestId, 'Submitted', submittedVersion])
  await expect(page.getByText('Talep gönderildi ve yeniden okundu.')).toBeVisible()
  await expect(page.getByText('Gönderildi', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Gönder', exact: true })).toHaveCount(0)
  const afterSubmit = await readRequest(page, creatorActor, requestId)
  expect([afterSubmit.request.id, afterSubmit.request.status, afterSubmit.request.version])
    .toEqual([requestId, 'Submitted', submittedVersion])

  await signInAs(page, readerActor)
  const readerCapabilities = await page.request.get(`${env.apiBaseUrl}/api/v1/shell/capabilities`, {
    headers: { [DEVELOPMENT_USER_HEADER]: readerActor, 'X-Company-Id': companyId },
  })
  expect(readerCapabilities.status()).toBe(200)
  const snapshot = (await readerCapabilities.json()) as { readonly capabilities?: unknown }
  const published = Array.isArray(snapshot.capabilities) ? snapshot.capabilities as string[] : []
  expect(published).toContain('purchasing.requests.list')
  expect(published).toContain('purchasing.requests.detail')
  expect(published).not.toContain('purchasing.requests.create')
  expect(published).not.toContain('purchasing.requests.submit')
  expect(published).not.toContain('purchasing.requests.approve')

  await page.goto(REQUEST_LIST_ROUTE)
  const readerRow = page.getByRole('row').filter({ hasText: `…${requestId.slice(-8)}` })
  await expect(readerRow).toContainText('Gönderildi')
  await expect(page.getByRole('link', { name: 'Yeni talep', exact: true })).toHaveCount(0)
  await readerRow.getByRole('link', { name: `…${requestId.slice(-8)}` }).click()
  await expect(page.getByText(requestId, { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Gönder', exact: true })).toHaveCount(0)

  const denied = await page.request.post(`${env.apiBaseUrl}${submissionPath}`, {
    headers: {
      [DEVELOPMENT_USER_HEADER]: readerActor, 'X-Company-Id': companyId,
      'Idempotency-Key': 'browser-suite:pur01:reader-submit-denied', 'Content-Type': 'application/json',
    },
    data: { expectedVersion: submittedVersion },
  })
  expect(denied.status()).toBe(403)
  const afterDenied = await readRequest(page, readerActor, requestId)
  expect([afterDenied.request.status, afterDenied.request.version]).toEqual(['Submitted', submittedVersion])

  const elsewhere = await page.request.get(`${env.apiBaseUrl}${REQUESTS_PATH}/${requestId}`, {
    headers: { [DEVELOPMENT_USER_HEADER]: creatorActor, 'X-Company-Id': otherCompanyId },
  })
  expect([403, 404]).toContain(elsewhere.status())

  // A1-1 (ALS-D2 / ALS-D16): an order is opened only for an APPROVED request. The Submitted request is refused first,
  // the creator's own approval call is refused, and the disposable approver approves it at the submitted version.
  const linkedLine = {
    lineId: '7b1c0f2e-0000-4a00-8000-000000000098', productId,
    expectedProductVersion: productVersion, unitId: productUnitId, quantity: '5',
    sourceRequestLineId: created.detail.lines[0].lineId,
  }
  const notYetApproved = await page.request.post(`${env.apiBaseUrl}${ORDERS_PATH}`, {
    headers: {
      [DEVELOPMENT_USER_HEADER]: creatorActor, 'X-Company-Id': companyId,
      'Idempotency-Key': `browser-suite:pur01:source-order-before-approval:${requestId}`, 'Content-Type': 'application/json',
    },
    data: { supplierPartyId, companyAccountId, sourceRequestId: requestId, effectiveOn: '2026-09-18', lines: [linkedLine] },
  })
  expect(notYetApproved.status()).toBe(409)
  expect(((await notYetApproved.json()) as { code?: string }).code).toBe('purchasing_request_state')

  const approvalPath = `${REQUESTS_PATH}/${requestId}/approval`
  const makerApproval = await page.request.post(`${env.apiBaseUrl}${approvalPath}`, {
    headers: {
      [DEVELOPMENT_USER_HEADER]: creatorActor, 'X-Company-Id': companyId,
      'Idempotency-Key': `browser-suite:pur01:maker-request-approval:${requestId}`, 'Content-Type': 'application/json',
    },
    data: { expectedVersion: submittedVersion },
  })
  // #900 review P3: this 403 is the permission fence — the creator does not hold purchasing.requests.approve — and it
  // answers before maker ≠ checker is measured. No disposable actor both holds the decision name and made a request, so
  // the same-actor 409 (purchasing_request_same_actor) is proved by the Purchasing unit, HTTP and real-SQL tests.
  expect(makerApproval.status()).toBe(403)

  const requestApproval = await page.request.post(`${env.apiBaseUrl}${approvalPath}`, {
    headers: {
      [DEVELOPMENT_USER_HEADER]: approverActor, 'X-Company-Id': companyId,
      'Idempotency-Key': `browser-suite:pur01:request-approval:${requestId}`, 'Content-Type': 'application/json',
    },
    data: { expectedVersion: submittedVersion },
  })
  expect(requestApproval.status()).toBe(200)
  const approvedRequest = (await requestApproval.json()) as RequestResponse
  const approvedVersion = (BigInt(submittedVersion) + 1n).toString()
  expect([approvedRequest.detail.request.id, approvedRequest.detail.request.status, approvedRequest.detail.request.version])
    .toEqual([requestId, 'Approved', approvedVersion])

  const linkedOrderCreate = await page.request.post(`${env.apiBaseUrl}${ORDERS_PATH}`, {
    headers: {
      [DEVELOPMENT_USER_HEADER]: creatorActor, 'X-Company-Id': companyId,
      'Idempotency-Key': `browser-suite:pur01:source-order:${requestId}`, 'Content-Type': 'application/json',
    },
    data: { supplierPartyId, companyAccountId, sourceRequestId: requestId, effectiveOn: '2026-09-18', lines: [linkedLine] },
  })
  expect(linkedOrderCreate.status()).toBe(201)
  const linkedOrder = (await linkedOrderCreate.json()) as ApprovalResponse
  const linkedOrderId = linkedOrder.detail.order.id
  const linkedOrderVersion = linkedOrder.detail.order.version
  expect(linkedOrder.detail.order).toMatchObject({ id: linkedOrderId, status: 'Draft' })

  const linkedApproval = await page.request.post(`${env.apiBaseUrl}${ORDERS_PATH}/${linkedOrderId}/approval`, {
    headers: {
      [DEVELOPMENT_USER_HEADER]: approverActor, 'X-Company-Id': companyId,
      'Idempotency-Key': `browser-suite:pur01:source-order-approval:${requestId}`,
      'Content-Type': 'application/json',
    },
    data: { expectedVersion: linkedOrderVersion },
  })
  expect(linkedApproval.status()).toBe(200)

  await signInAs(page, readerActor)
  // Close the request and reopen the actual linked order before traversing its source.
  await page.goto(`${LIST_ROUTE}/${linkedOrderId}`)
  await expect(page.getByText(linkedOrderId, { exact: true })).toBeVisible()
  const storedBeforeReturn = await readOrder(page, readerActor, linkedOrderId)
  const sourceRead = page.waitForResponse((response) =>
    response.request().method() === 'GET' && new URL(response.url()).pathname === `${REQUESTS_PATH}/${requestId}`)
  await page.getByRole('link', { name: requestId, exact: true }).click()
  const sourceResponse = await sourceRead
  expect(sourceResponse.status()).toBe(200)
  expect((await sourceResponse.json() as RequestDetail).request).toMatchObject({ id: requestId, companyId })
  await expect(page.getByRole('heading', { level: 1, name: 'Satın alma talebi' })).toBeVisible()
  await expect(page.getByText(requestId, { exact: true })).toBeVisible()
  const returnLink = page.getByRole('link', { name: 'Kaynak siparişe dön', exact: true })
  await expect(returnLink).toHaveAttribute('href', `${LIST_ROUTE}/${linkedOrderId}`)
  const returnedOrderRead = page.waitForResponse((response) =>
    response.request().method() === 'GET' && new URL(response.url()).pathname === `${ORDERS_PATH}/${linkedOrderId}`)
  await returnLink.click()
  const returnedOrderResponse = await returnedOrderRead
  expect(returnedOrderResponse.status()).toBe(200)
  const returnedOrder = await returnedOrderResponse.json() as OrderDetail
  expect(returnedOrder.order).toMatchObject({
    id: linkedOrderId, companyId, status: 'Approved', version: storedBeforeReturn.order.version,
  })
  await expect(page.getByRole('heading', { level: 1, name: 'Satın alma siparişi' })).toBeVisible()
  await expect(page.getByText(linkedOrderId, { exact: true })).toBeVisible()
  await expect(page.getByText('Onaylandı', { exact: true })).toBeVisible()
  expect((await readOrder(page, readerActor, linkedOrderId)).order).toEqual(storedBeforeReturn.order)

  // A direct entry has no bound source order; navigation must not guess one.
  await page.goto(`${REQUEST_LIST_ROUTE}/${requestId}`)
  await expect(page.getByText(requestId, { exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Kaynak siparişe dön', exact: true })).toHaveCount(0)
})


test('P04 creates one real order, closes the form, reopens that record and uses it in approval; create fences hold', async ({ page }) => {
  await signInAs(page, creatorActor)
  const before = await readOrders(page, creatorActor)
  expect(before.filter((item) => item.id === orderId)).toHaveLength(1)

  await page.goto(LIST_ROUTE)
  await expect(page.getByRole('heading', { level: 1, name: 'Satın alma siparişleri' })).toBeVisible({ timeout: 30_000 })
  await page.getByRole('link', { name: 'Yeni', exact: true }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Yeni satın alma siparişi' })).toBeVisible()

  await page.getByLabel('Tedarikçi cari hesabı').selectOption(`${supplierPartyId}|${companyAccountId}`)
  await page.getByLabel('İş tarihi').fill('2026-09-18')
  await page.getByLabel('Ürün ara').fill(productCode)
  const candidateAnswer = page.waitForResponse((response) => {
    const url = new URL(response.url())
    return response.request().method() === 'GET' && url.pathname === '/api/v1/purchasing/references/products'
  })
  await page.getByRole('group', { name: 'Sipariş satırı' }).getByRole('button', { name: 'Ara' }).click()
  const candidates = await candidateAnswer
  expect(candidates.status()).toBe(200)
  expect(await candidates.json()).toMatchObject({
    items: [{
      productId, productVersion, code: productCode, name: productName, unitId: productUnitId,
      profileId: productUnitProfileId, profileVersion: productUnitProfileVersion,
    }],
  })
  await page.getByLabel('Ürün ve alış birimi').selectOption(productId)
  await page.getByLabel('Miktar').fill('5')

  const createAnswer = page.waitForResponse((response) =>
    response.request().method() === 'POST' && new URL(response.url()).pathname === ORDERS_PATH)
  await page.getByRole('button', { name: 'Taslak siparişi kaydet' }).click()
  const createResponse = await createAnswer
  expect(createResponse.status()).toBe(201)
  const created = (await createResponse.json()) as ApprovalResponse
  const createdId = created.detail.order.id
  const createdVersion = created.detail.order.version
  expect(createResponse.headers()['location']).toContain(`${ORDERS_PATH}/${createdId}`)
  expect(created.isReplay).toBe(false)
  expect(/^[1-9]\d*$/.test(createdVersion)).toBe(true)
  expect(created.detail.order).toMatchObject({
    id: createdId, companyId, status: 'Draft', version: createdVersion, supplierPartyId, companyAccountId,
    effectiveOn: '2026-09-18',
  })
  expect(created.detail.lines).toHaveLength(1)
  expect(created.detail.lines[0]).toMatchObject({
    productId, productVersion, unitId: productUnitId, ordered: '5',
  })
  await expect(page.getByRole('heading', { level: 1, name: 'Satın alma siparişi kaydedildi' })).toBeVisible()

  await page.getByRole('link', { name: 'Listeye dön ve formu kapat' }).click()
  const createdRow = page.getByRole('row').filter({ hasText: `…${createdId.slice(-8)}` })
  await expect(createdRow).toContainText('Taslak')
  const afterCreate = await readOrders(page, creatorActor)
  expect(afterCreate).toHaveLength(before.length + 1)
  expect(afterCreate.filter((item) => item.id === createdId)).toHaveLength(1)
  expect(afterCreate.filter((item) => item.id === orderId)).toHaveLength(1)

  await createdRow.getByRole('link', { name: `…${createdId.slice(-8)}` }).click()
  await expect(page.getByText(createdId, { exact: true })).toBeVisible()
  const reopened = await readOrder(page, creatorActor, createdId)
  expect(reopened.order).toMatchObject({ id: createdId, status: 'Draft', version: createdVersion, supplierPartyId, companyAccountId })
  expect(reopened.lines[0]).toMatchObject({ productId, productVersion, unitId: productUnitId, ordered: '5' })

  await signInAs(page, approverActor)
  await page.goto(`${LIST_ROUTE}/${createdId}`)
  await expect(page.getByText(createdId, { exact: true })).toBeVisible()
  const approvalAnswer = page.waitForResponse((response) =>
    response.request().method() === 'POST' && new URL(response.url()).pathname === `${ORDERS_PATH}/${createdId}/approval`)
  await page.getByRole('button', { name: 'Onayla' }).click()
  expect((await approvalAnswer).status()).toBe(200)
  const approved = await readOrder(page, approverActor, createdId)
  expect([approved.order.id, approved.order.status, approved.order.version])
    .toEqual([createdId, 'Approved', (BigInt(createdVersion) + 1n).toString()])
  expect(await readOrders(page, approverActor)).toHaveLength(before.length + 1)

  await signInAs(page, readerActor)
  const readerCapabilities = await page.request.get(`${env.apiBaseUrl}/api/v1/shell/capabilities`, {
    headers: { [DEVELOPMENT_USER_HEADER]: readerActor, 'X-Company-Id': companyId },
  })
  expect(readerCapabilities.status()).toBe(200)
  const readerSnapshot = (await readerCapabilities.json()) as { readonly capabilities?: unknown }
  const readerPublished = Array.isArray(readerSnapshot.capabilities)
    ? readerSnapshot.capabilities as string[]
    : []
  expect(readerPublished).toContain('purchasing.orders.list')
  expect(readerPublished).toContain('purchasing.orders.detail')
  expect(readerPublished).not.toContain('purchasing.orders.create')

  await page.goto(LIST_ROUTE)
  await expect(page.getByRole('heading', { level: 1, name: 'Satın alma siparişleri' })).toBeVisible({ timeout: 30_000 })
  await expect(page.getByRole('link', { name: 'Yeni', exact: true })).toHaveCount(0)
  let deniedUiPosts = 0
  page.on('request', (request) => {
    if (request.method() === 'POST' && new URL(request.url()).pathname === ORDERS_PATH) deniedUiPosts += 1
  })
  await page.goto(CREATE_ROUTE)
  const refusedCreate = page.locator('[data-state="not-found"]')
  await expect(refusedCreate).toBeVisible({ timeout: 30_000 })
  await expect(refusedCreate).toContainText('Bulunamadı')
  await expect(page.getByRole('heading', { level: 1, name: 'Yeni satın alma siparişi' })).toHaveCount(0)
  expect(deniedUiPosts).toBe(0)

  const deniedRequest = {
    supplierPartyId, companyAccountId, sourceRequestId: null, effectiveOn: '2026-09-18',
    lines: [{
      lineId: '7b1c0f2e-0000-4a00-8000-000000000099', productId,
      expectedProductVersion: productVersion, unitId: productUnitId, quantity: '1', sourceRequestLineId: null,
    }],
  }
  const denied = await page.request.post(`${env.apiBaseUrl}${ORDERS_PATH}`, {
    headers: {
      [DEVELOPMENT_USER_HEADER]: readerActor, 'X-Company-Id': companyId,
      'Idempotency-Key': 'browser-suite:pur01:reader-create-denied', 'Content-Type': 'application/json',
    },
    data: deniedRequest,
  })
  expect(denied.status()).toBe(403)
  // The creator also holds its role in the other company, so the create is authorized there and reaches the
  // supplier check: GDC's supplier account is not that company's, which PurchasingService.RequireSupplierAsync
  // answers 409 account_state with invalid_reference on both references — never an order.
  const otherCompanyOrderIds = async (): Promise<readonly string[]> => {
    const response = await page.request.get(`${env.apiBaseUrl}${ORDERS_PATH}`, {
      headers: { [DEVELOPMENT_USER_HEADER]: creatorActor, 'X-Company-Id': otherCompanyId },
    })
    expect(response.status()).toBe(200)
    const body = (await response.json()) as { readonly items: readonly OrderSummary[]; readonly nextCursor: string | null }
    expect(body.nextCursor).toBeNull()
    expect(body.items.every((item) => item.companyId === otherCompanyId)).toBe(true)
    return body.items.map((item) => item.id)
  }
  const otherBefore = await otherCompanyOrderIds()
  const elsewhere = await page.request.post(`${env.apiBaseUrl}${ORDERS_PATH}`, {
    headers: {
      [DEVELOPMENT_USER_HEADER]: creatorActor, 'X-Company-Id': otherCompanyId,
      'Idempotency-Key': 'browser-suite:pur01:other-company-create-denied', 'Content-Type': 'application/json',
    },
    data: deniedRequest,
  })
  expect(elsewhere.status()).toBe(409)
  const refusal = (await elsewhere.json()) as Record<string, unknown>
  expect(refusal.code).toBe('account_state')
  expect(refusal.errors).toEqual([
    { field: 'supplierPartyId', code: 'invalid_reference' },
    { field: 'companyAccountId', code: 'invalid_reference' },
  ])
  // A refusal is not a command answer: it carries no order and is not a replay.
  expect(refusal).not.toHaveProperty('order')
  expect(refusal).not.toHaveProperty('isReplay')
  // Nothing was written in either company.
  expect(await otherCompanyOrderIds()).toEqual(otherBefore)
  expect(await readOrders(page, readerActor)).toHaveLength(before.length + 1)
})

test('PUR01 approves through the real API, reopens the same record and replays the same command; reader and company fences hold', async ({ page }) => {
  await signInAs(page, approverActor)
  const before = await readOrder(page, approverActor)
  expect([before.order.id, before.order.status, before.order.version]).toEqual([orderId, 'Draft', '2'])
  expect(before.lines.map((line) => line.lineId)).toEqual([lineId])

  await page.goto(LIST_ROUTE)
  await expect(page.getByRole('heading', { level: 1, name: 'Satın alma siparişleri' })).toBeVisible({ timeout: 30_000 })
  await expect(seededRow(page)).toContainText('Taslak')
  await seededRow(page).getByRole('link', { name: `…${orderId.slice(-8)}` }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Satın alma siparişi' })).toBeVisible({ timeout: 30_000 })
  await expect(page.getByText(orderId, { exact: true })).toBeVisible()
  await expect(page.getByText('Taslak', { exact: true })).toBeVisible()

  let withheldStatus: number | null = null
  const approvalPath = `${ORDERS_PATH}/${orderId}/approval`
  await page.route(`**${approvalPath}`, async (route) => {
    if (route.request().method() !== 'POST' || withheldStatus !== null) return route.fallback()
    const response = await route.fetch({
      headers: { ...route.request().headers(), [DEVELOPMENT_USER_HEADER.toLowerCase()]: approverActor },
    })
    withheldStatus = response.status()
    await route.abort('failed')
  })

  await page.getByRole('button', { name: 'Onayla' }).click()
  await expect(page.getByText('Sonuç bilinmiyor. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.')).toBeVisible()
  expect(withheldStatus, 'the first approval reached and committed in the real API').toBe(200)

  const committed = await readOrder(page, approverActor)
  const committedVersion = (BigInt(before.order.version) + 1n).toString()
  expect([committed.order.id, committed.order.status, committed.order.version]).toEqual([orderId, 'Approved', committedVersion])

  await page.goto(LIST_ROUTE)
  await expect(seededRow(page)).toContainText('Onaylandı')
  await seededRow(page).getByRole('link', { name: `…${orderId.slice(-8)}` }).click()
  await expect(page.getByText(orderId, { exact: true })).toBeVisible()
  await expect(page.getByText('Onaylandı', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Aynı onayı yeniden gönder' })).toBeVisible()

  const replayAnswer = page.waitForResponse((response) =>
    response.request().method() === 'POST' && new URL(response.url()).pathname === approvalPath)
  await page.getByRole('button', { name: 'Aynı onayı yeniden gönder' }).click()
  const replay = await replayAnswer
  expect(replay.status()).toBe(200)
  expect(replay.headers()['idempotency-replayed']).toBe('true')
  const replayBody = (await replay.json()) as ApprovalResponse
  expect(replayBody.isReplay).toBe(true)
  expect([replayBody.detail.order.id, replayBody.detail.order.status, replayBody.detail.order.version])
    .toEqual([orderId, 'Approved', committedVersion])
  await expect(page.getByText('Önceki onay yanıtı yeniden gösterildi.')).toBeVisible()

  await page.goto(LIST_ROUTE)
  await seededRow(page).getByRole('link', { name: `…${orderId.slice(-8)}` }).click()
  await expect(page.getByText(orderId, { exact: true })).toBeVisible()
  await expect(page.getByText('Onaylandı', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Onayla' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Aynı onayı yeniden gönder' })).toHaveCount(0)
  const afterReplay = await readOrder(page, approverActor)
  expect([afterReplay.order.status, afterReplay.order.version]).toEqual(['Approved', committedVersion])

  await signInAs(page, readerActor)
  await page.goto(LIST_ROUTE)
  await expect(seededRow(page)).toContainText('Onaylandı')
  await seededRow(page).getByRole('link', { name: `…${orderId.slice(-8)}` }).click()
  await expect(page.getByText(orderId, { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Onayla' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Aynı onayı yeniden gönder' })).toHaveCount(0)

  const denied = await page.request.post(`${env.apiBaseUrl}${approvalPath}`, {
    headers: {
      [DEVELOPMENT_USER_HEADER]: readerActor,
      'X-Company-Id': companyId,
      'X-Correlation-Id': 'browser-suite-pur01-reader-denied',
      'Idempotency-Key': 'browser-suite:pur01:reader-denied',
      'Content-Type': 'application/json',
    },
    data: { expectedVersion: committedVersion },
  })
  expect(denied.status()).toBe(403)
  const afterDenied = await readOrder(page, readerActor)
  expect([afterDenied.order.status, afterDenied.order.version]).toEqual(['Approved', committedVersion])

  const elsewhere = await page.request.get(`${env.apiBaseUrl}${ORDERS_PATH}/${orderId}`, {
    headers: { [DEVELOPMENT_USER_HEADER]: approverActor, 'X-Company-Id': otherCompanyId },
  })
  expect([403, 404]).toContain(elsewhere.status())
  const capabilities = await page.request.get(`${env.apiBaseUrl}/api/v1/shell/capabilities`, {
    headers: { [DEVELOPMENT_USER_HEADER]: approverActor, 'X-Company-Id': otherCompanyId },
  })
  if (capabilities.status() === 200) {
    const snapshot = (await capabilities.json()) as { readonly capabilities?: unknown }
    const published = Array.isArray(snapshot.capabilities) ? snapshot.capabilities as string[] : []
    expect(published.filter((id) => id.startsWith('purchasing.'))).toEqual([])
  } else {
    expect([403, 404]).toContain(capabilities.status())
  }
})


test('P01-WD the creator-submitter withdraws its own submitted request from the detail with a reason; other actors are fenced (A1-1b)', async ({ page }) => {
  // A1-1b (plan API-01b, ALS-D46, ALS-D47): only the preparer or the submitter withdraws a still Submitted request, with a reason; the result is
  // Withdrawn, a separate outcome from Rejected. The creator prepares and submits; it alone holds purchasing.requests.withdraw.
  await signInAs(page, creatorActor)
  const creatorHeaders = { [DEVELOPMENT_USER_HEADER]: creatorActor, 'X-Company-Id': companyId, 'Content-Type': 'application/json' }
  const create = await page.request.post(`${env.apiBaseUrl}${REQUESTS_PATH}`, {
    headers: { ...creatorHeaders, 'Idempotency-Key': 'browser-suite:pur01:withdrawal-request-create' },
    data: {
      effectiveOn: '2026-09-18',
      lines: [{
        lineId: '7b1c0f2e-0000-4a00-8000-0000000000a1', productId, expectedProductVersion: productVersion,
        unitId: productUnitId, quantity: '3',
      }],
    },
  })
  expect(create.status()).toBe(201)
  const draft = (await create.json()) as RequestResponse
  const requestId = draft.detail.request.id
  const submit = await page.request.post(`${env.apiBaseUrl}${REQUESTS_PATH}/${requestId}/submission`, {
    headers: { ...creatorHeaders, 'Idempotency-Key': `browser-suite:pur01:withdrawal-request-submit:${requestId}` },
    data: { expectedVersion: draft.detail.request.version },
  })
  expect(submit.status()).toBe(200)
  const submittedVersion = ((await submit.json()) as RequestResponse).detail.request.version
  const withdrawalPath = `${REQUESTS_PATH}/${requestId}/withdrawal`

  // Neither the approver nor the reader holds the withdrawal name: both are refused at the permission fence.
  for (const [actor, key] of [[approverActor, 'approver'], [readerActor, 'reader']] as const) {
    const denied = await page.request.post(`${env.apiBaseUrl}${withdrawalPath}`, {
      headers: {
        [DEVELOPMENT_USER_HEADER]: actor, 'X-Company-Id': companyId, 'Content-Type': 'application/json',
        'Idempotency-Key': `browser-suite:pur01:${key}-withdrawal-denied:${requestId}`,
      },
      data: { expectedVersion: submittedVersion, reason: 'SENTETIK browser-suite:pur01 başkası' },
    })
    expect(denied.status()).toBe(403)
  }
  expect((await readRequest(page, creatorActor, requestId)).request).toMatchObject({ status: 'Submitted', version: submittedVersion })

  // The creator (preparer and submitter) opens the request detail and withdraws it through the real control.
  await page.goto(`${REQUEST_LIST_ROUTE}/${requestId}`)
  await expect(page.getByText(requestId, { exact: true })).toBeVisible({ timeout: 30_000 })
  await expect(page.getByRole('heading', { level: 2, name: 'Talebi geri çek' })).toBeVisible()
  await page.getByRole('button', { name: 'Geri çek', exact: true }).click()
  await expect(page.getByText('Geri çekme gerekçesi boş olamaz.')).toBeVisible()
  const reason = 'SENTETIK browser-suite:pur01 yanlış ürün seçildi'
  await page.getByLabel('Geri çekme gerekçesi').fill(reason)
  const withdrawAnswer = page.waitForResponse((response) =>
    response.request().method() === 'POST' && new URL(response.url()).pathname === withdrawalPath)
  await page.getByRole('button', { name: 'Geri çek', exact: true }).click()
  const withdrawResponse = await withdrawAnswer
  expect(withdrawResponse.status()).toBe(200)
  const withdrawn = (await withdrawResponse.json()) as { readonly detail: RequestWithdrawalDetail; readonly isReplay: boolean }
  const withdrawnVersion = (BigInt(submittedVersion) + 1n).toString()
  expect([withdrawn.detail.request.id, withdrawn.detail.request.status, withdrawn.detail.request.version, withdrawn.isReplay])
    .toEqual([requestId, 'Withdrawn', withdrawnVersion, false])
  expect(withdrawn.detail.withdrawal?.reason).toBe(reason)
  expect(withdrawn.detail.withdrawal?.decidedBy).toBe(withdrawn.detail.submittedBy)
  await expect(page.getByText('Talep geri çekildi ve yeniden okundu.')).toBeVisible()
  await expect(page.getByText('Geri çekildi', { exact: true })).toBeVisible()
  await expect(page.getByText(reason, { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Geri çek', exact: true })).toHaveCount(0)

  // The same key and body replay the first answer; nothing new is written.
  const sent = withdrawResponse.request()
  const replay = await page.request.post(`${env.apiBaseUrl}${withdrawalPath}`, {
    headers: { ...creatorHeaders, 'Idempotency-Key': sent.headers()['idempotency-key'] ?? '' },
    data: sent.postDataJSON() as unknown,
  })
  expect(replay.status()).toBe(200)
  expect(replay.headers()['idempotency-replayed']).toBe('true')
  expect(((await replay.json()) as RequestResponse).detail.request.version).toBe(withdrawnVersion)

  // A withdrawn request is closed: the manager's decision no longer applies.
  const lateApproval = await page.request.post(`${env.apiBaseUrl}${REQUESTS_PATH}/${requestId}/approval`, {
    headers: {
      [DEVELOPMENT_USER_HEADER]: approverActor, 'X-Company-Id': companyId, 'Content-Type': 'application/json',
      'Idempotency-Key': `browser-suite:pur01:withdrawn-request-approval:${requestId}`,
    },
    data: { expectedVersion: withdrawnVersion },
  })
  expect(lateApproval.status()).toBe(409)
  expect(((await lateApproval.json()) as { code?: string }).code).toBe('purchasing_request_decision_state')
  expect((await readRequest(page, readerActor, requestId)).request).toMatchObject({ status: 'Withdrawn', version: withdrawnVersion })

  await page.goto(REQUEST_LIST_ROUTE)
  await expect(page.getByRole('row').filter({ hasText: `…${requestId.slice(-8)}` })).toContainText('Geri çekildi')
})

test('PO-CANCEL the approver cancels an approved order\'s whole unaccepted remainder from the detail with a reason; other actors are fenced (A1-3)', async ({ page }) => {
  // A1-3 (plan API-10/UI-05; No.161 §2): the whole not-yet-accepted remainder of an APPROVED order is cancelled with a reason;
  // the future supply falls to zero, nothing physical happens. Only the disposable approver holds purchasing.orders.cancel.
  const creatorHeaders = { [DEVELOPMENT_USER_HEADER]: creatorActor, 'X-Company-Id': companyId, 'Content-Type': 'application/json' }
  const create = await page.request.post(`${env.apiBaseUrl}${ORDERS_PATH}`, {
    headers: { ...creatorHeaders, 'Idempotency-Key': 'browser-suite:pur01:cancellation-order-create' },
    data: {
      supplierPartyId, companyAccountId, sourceRequestId: null, effectiveOn: '2026-09-18',
      lines: [{
        lineId: '7b1c0f2e-0000-4a00-8000-0000000000c1', productId, expectedProductVersion: productVersion,
        unitId: productUnitId, quantity: '4', sourceRequestLineId: null,
      }],
    },
  })
  expect(create.status()).toBe(201)
  const draft = (await create.json()) as ApprovalResponse
  const cancelOrderId = draft.detail.order.id
  const approve = await page.request.post(`${env.apiBaseUrl}${ORDERS_PATH}/${cancelOrderId}/approval`, {
    headers: {
      [DEVELOPMENT_USER_HEADER]: approverActor, 'X-Company-Id': companyId, 'Content-Type': 'application/json',
      'Idempotency-Key': `browser-suite:pur01:cancellation-order-approve:${cancelOrderId}`,
    },
    data: { expectedVersion: draft.detail.order.version },
  })
  expect(approve.status()).toBe(200)
  const approvedVersion = ((await approve.json()) as ApprovalResponse).detail.order.version
  const cancellationPath = `${ORDERS_PATH}/${cancelOrderId}/cancellation`

  // Neither the creator nor the reader holds the cancellation name: both are refused at the permission fence, preview included.
  for (const [actor, key] of [[creatorActor, 'creator'], [readerActor, 'reader']] as const) {
    const headers = { [DEVELOPMENT_USER_HEADER]: actor, 'X-Company-Id': companyId }
    const denied = await page.request.post(`${env.apiBaseUrl}${cancellationPath}`, {
      headers: { ...headers, 'Content-Type': 'application/json', 'Idempotency-Key': `browser-suite:pur01:${key}-cancellation-denied:${cancelOrderId}` },
      data: { expectedVersion: approvedVersion, reason: 'SENTETIK browser-suite:pur01 başkası' },
    })
    expect(denied.status()).toBe(403)
    const preview = await page.request.get(`${env.apiBaseUrl}${ORDERS_PATH}/${cancelOrderId}/cancel-impact`, { headers })
    expect(preview.status()).toBe(403)
  }
  expect((await readOrder(page, readerActor, cancelOrderId)).order).toMatchObject({ status: 'Approved', version: approvedVersion })

  // The approver opens the order detail, reads the impact preview and cancels through the real control.
  await signInAs(page, approverActor)
  await page.goto(`${LIST_ROUTE}/${cancelOrderId}`)
  await expect(page.getByText(cancelOrderId, { exact: true })).toBeVisible({ timeout: 30_000 })
  await expect(page.getByRole('heading', { level: 2, name: 'Kabul edilmemiş kalanı iptal et' })).toBeVisible()
  const impact = page.getByRole('table', { name: 'İptal edilecek kalan, satır bazında' })
  await expect(impact.getByRole('row').nth(1)).toContainText('4')
  await page.getByRole('button', { name: 'Kalanı iptal et', exact: true }).click()
  await expect(page.getByText('İptal gerekçesi boş olamaz.')).toBeVisible()
  const reason = 'SENTETIK browser-suite:pur01 tedarikçi kalanı gönderemiyor'
  await page.getByLabel('İptal gerekçesi').fill(reason)
  const cancelAnswer = page.waitForResponse((response) =>
    response.request().method() === 'POST' && new URL(response.url()).pathname === cancellationPath)
  await page.getByRole('button', { name: 'Kalanı iptal et', exact: true }).click()
  const cancelResponse = await cancelAnswer
  expect(cancelResponse.status()).toBe(200)
  const cancelled = (await cancelResponse.json()) as {
    readonly detail: OrderDetail & {
      readonly cancellation: { readonly cancelledBy: string; readonly reason: string } | null
      readonly lines: ReadonlyArray<{ readonly accepted: string; readonly cancelled: string; readonly remaining: string }>
    }
    readonly isReplay: boolean
  }
  const cancelledVersion = (BigInt(approvedVersion) + 1n).toString()
  expect([cancelled.detail.order.id, cancelled.detail.order.status, cancelled.detail.order.version, cancelled.isReplay])
    .toEqual([cancelOrderId, 'Cancelled', cancelledVersion, false])
  expect([cancelled.detail.lines[0].accepted, cancelled.detail.lines[0].cancelled, cancelled.detail.lines[0].remaining]).toEqual(['0', '4', '0'])
  expect([cancelled.detail.cancellation?.cancelledBy, cancelled.detail.cancellation?.reason]).toEqual([approverActor, reason])
  await expect(page.getByText('Siparişin kabul edilmemiş kalanı iptal edildi ve kayıt yeniden okundu.')).toBeVisible()
  await expect(page.getByTestId('purchase-order-cancellation-facts')).toContainText(reason)
  await expect(page.getByRole('button', { name: 'Kalanı iptal et', exact: true })).toHaveCount(0)

  // The same key and body replay the first answer; a second cancellation is refused as a state, not recorded twice.
  const sent = cancelResponse.request()
  const approverHeaders = { [DEVELOPMENT_USER_HEADER]: approverActor, 'X-Company-Id': companyId, 'Content-Type': 'application/json' }
  const replay = await page.request.post(`${env.apiBaseUrl}${cancellationPath}`, {
    headers: { ...approverHeaders, 'Idempotency-Key': sent.headers()['idempotency-key'] ?? '' },
    data: sent.postDataJSON() as unknown,
  })
  expect(replay.status()).toBe(200)
  expect(replay.headers()['idempotency-replayed']).toBe('true')
  const again = await page.request.post(`${env.apiBaseUrl}${cancellationPath}`, {
    headers: { ...approverHeaders, 'Idempotency-Key': `browser-suite:pur01:cancellation-again:${cancelOrderId}` },
    data: { expectedVersion: cancelledVersion, reason },
  })
  expect(again.status()).toBe(409)
  expect(((await again.json()) as { code?: string }).code).toBe('purchasing_order_state')
  expect((await readOrder(page, readerActor, cancelOrderId)).order).toMatchObject({ status: 'Cancelled', version: cancelledVersion })

  await page.goto(`${LIST_ROUTE}?status=Cancelled`)
  await expect(page.getByRole('row').filter({ hasText: `…${cancelOrderId.slice(-8)}` })).toContainText('Kalanı iptal edildi')
})
