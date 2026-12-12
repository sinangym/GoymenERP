/**
 * B2c-3 (SINAN-CEVAP #1189 7567469098 item 2, 7592231410) service (HZM) line invoicing on S-08, SENTETIK consumer tests
 * (NOT_ENV) in the real shell. Proves: the strict decoders (candidates, and an invoice line with no dispatch facts); a shares-only
 * body is unchanged; filtered to a customer, the service lines are listed with the server's remaining quantity proposed; a chosen
 * quantity (typed with a comma) goes out canonical in a service-only or a mixed draft; a bad quantity is refused locally; a 409
 * `service_line_over_invoiced` is explained and both lists are read again; the read states are the shared StateBlock's.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import candidatesResponse from './examples/invoice-candidates-response.json'
import { SALES_CAPABILITY, SALES_INVOICE_WRITE_CAPABILITY } from './capabilities'
import { DISPATCH_TEXT } from './dispatchText'
import { createSalesInvoiceBody } from './invoiceDraftApi'
import { INVOICE_DRAFT_CREATE_TEXT as CT, INVOICE_SERVICE_LINE_TEXT as ST, invoiceNotReadyReasonText } from './invoiceDraftText'
import { decodeSalesInvoiceDetail } from './invoiceFinalizationContract'
import { decodeInvoiceServiceLineCandidates } from './invoiceServiceLineContract'
import { resetPendingPoolAttempts } from './pendingPoolAttempts'
import { COMPANY_A, installPoolFetch, json, type PoolCall } from './poolFixtures'
import { renderPool } from './poolTestHarness'
import { INVOICE_ID, INVOICE_NO, invoiceDetail } from './invoiceTestData'

afterEach(() => {
  cleanup()
  resetPendingPoolAttempts()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

const ACCOUNT = '44444444-4444-4444-8444-444444444444'
const SHARE_1 = 'f9f9f9f9-0000-4000-8000-000000000001'
const SHARE_2 = 'f9f9f9f9-0000-4000-8000-000000000003'
const ORDER = 'e3000000-0000-4000-8000-000000000001'
const LINE_1 = 'e3000000-0000-4000-8000-0000000000a1'
const LINE_2 = 'e3000000-0000-4000-8000-0000000000a2'
const PRODUCT = 'e3000000-0000-4000-8000-0000000000b1'
const UNIT = 'e3000000-0000-4000-8000-0000000000c1'
const READ = [SALES_CAPABILITY.dispatchesList, SALES_CAPABILITY.invoiceCandidatesList, SALES_CAPABILITY.draftsDetail]
const WRITE = [...READ, SALES_INVOICE_WRITE_CAPABILITY]
const FILTERED = `/satis/faturaya-hazir?cari=${ACCOUNT}`

type Json = Record<string, unknown>
const clone = <V,>(value: V): V => JSON.parse(JSON.stringify(value)) as V

const serviceItem = (over: Json = {}): Json => ({
  salesOrderId: ORDER,
  salesOrderNo: 'SS-2026-000010',
  salesOrderLineId: LINE_1,
  lineNo: 2,
  productId: PRODUCT,
  productCode: 'HZM-001',
  productName: 'Örnek hizmet',
  unitId: UNIT,
  unitCode: 'kg',
  ordered: '10',
  invoiced: '4',
  remaining: '6',
  ...over,
})
const serviceLines = (items: Json[] = [serviceItem(), serviceItem({ salesOrderLineId: LINE_2, lineNo: 3, invoiced: '0', remaining: '1.5' })],
  nextCursor: string | null = null): Json => ({ items, nextCursor })

/** The sample with its first group made invoiceable (a due date and an invoice type, nothing unresolved). */
function invoiceable(): Json {
  const body = clone(candidatesResponse) as unknown as { groups: Json[] }
  const group = body.groups[0] as { key: Json } & Json
  group.key.dueDate = '2026-11-30'
  group.key.invoiceType = 'SATIS'
  group.dueDateMissing = false
  group.unresolvedKeyParts = []
  group.invoiceable = true
  return body as unknown as Json
}

const created = (over: Json = {}) => invoiceDetail({ state: 'Draft', version: '1', match: null, companyAccountId: ACCOUNT, ...over })
const problem = (status: number, body: Json = {}) =>
  json({ status, title: 'Problem', ...body }, status, { 'Content-Type': 'application/problem+json' })

const isCandidates = (call: PoolCall) => call.url.includes('/sales/invoice-candidates')
const isServiceLines = (call: PoolCall) => call.method === 'GET' && call.url.includes('/sales/invoices/service-line-candidates')
const isCreate = (call: PoolCall) => call.method === 'POST' && /\/sales\/invoices$/.test(call.url)
const isInvoiceRead = (call: PoolCall) => call.method === 'GET' && call.url.includes(`/sales/invoices/${INVOICE_ID}`)

function serve(
  create: (call: PoolCall, index: number) => Response,
  services: () => Response = () => json(serviceLines()),
  capabilities = WRITE,
) {
  let creates = 0
  return installPoolFetch((call) => {
    if (isServiceLines(call)) return services()
    if (isCandidates(call)) return json(invoiceable())
    if (isCreate(call)) return create(call, creates++)
    if (isInvoiceRead(call)) return json(created())
    throw new Error(`unexpected ${call.method} ${call.url}`)
  }, capabilities)
}

/** The service section once the shipment groups are shown (the page renders it in the loaded layout from then on). */
async function serviceSection() {
  await screen.findByRole('region', { name: DISPATCH_TEXT.candidates.group(1) })
  return screen.findByTestId('sales-invoice-service-lines')
}

describe('B2c-3 service line contract', () => {
  it('decodes the candidates strictly: exact keys, canonical decimals, each order line once', () => {
    expect(decodeInvoiceServiceLineCandidates(serviceLines())?.items.map((item) => item.remaining)).toEqual(['6', '1.5'])
    expect(decodeInvoiceServiceLineCandidates({ ...serviceLines(), extra: 1 })).toBeNull()
    // The server's cursor: a non-empty opaque string or null on the last page; the old `hasMore` shape is refused.
    expect(decodeInvoiceServiceLineCandidates(serviceLines([serviceItem()], 'SENTETIK-next'))?.nextCursor).toBe('SENTETIK-next')
    expect(decodeInvoiceServiceLineCandidates(serviceLines([serviceItem()], ''))).toBeNull()
    expect(decodeInvoiceServiceLineCandidates({ items: [serviceItem()], hasMore: false })).toBeNull()
    const { nextCursor: _nextCursor, ...withoutCursor } = serviceLines() as { nextCursor: unknown } & Json
    expect(decodeInvoiceServiceLineCandidates(withoutCursor)).toBeNull()
    expect(decodeInvoiceServiceLineCandidates(serviceLines([{ ...serviceItem(), price: '1' }]))).toBeNull()
    expect(decodeInvoiceServiceLineCandidates(serviceLines([serviceItem(), serviceItem()]))).toBeNull()
    expect(decodeInvoiceServiceLineCandidates(serviceLines([serviceItem({ remaining: '0' })]))).toBeNull()
    expect(decodeInvoiceServiceLineCandidates(serviceLines([serviceItem({ remaining: '1.50' })]))).toBeNull()
    expect(decodeInvoiceServiceLineCandidates(serviceLines([serviceItem({ invoiced: null })]))).toBeNull()
    expect(decodeInvoiceServiceLineCandidates(serviceLines([serviceItem({ lineNo: '2' })]))).toBeNull()
    // The product and unit as the order line recorded them are required text (what the person picks by).
    expect(decodeInvoiceServiceLineCandidates(serviceLines([serviceItem({ productCode: '' })]))).toBeNull()
    expect(decodeInvoiceServiceLineCandidates(serviceLines([serviceItem({ productName: null })]))).toBeNull()
    expect(decodeInvoiceServiceLineCandidates(serviceLines([serviceItem({ unitCode: ' ' })]))).toBeNull()
    const { unitCode: _unitCode, ...withoutUnitCode } = serviceItem()
    expect(decodeInvoiceServiceLineCandidates(serviceLines([withoutUnitCode]))).toBeNull()
  })

  it('keeps a shares-only body unchanged and sends the chosen service lines only when there are some', () => {
    expect(createSalesInvoiceBody({ companyAccountId: ACCOUNT, shipmentIds: [SHARE_1], serviceLines: [] })).toEqual({
      companyAccountId: ACCOUNT, shares: [{ shipmentId: SHARE_1 }],
    })
    expect(createSalesInvoiceBody({
      companyAccountId: ACCOUNT, shipmentIds: [], serviceLines: [{ salesOrderId: ORDER, salesOrderLineId: LINE_1, quantity: '2.5' }],
    })).toEqual({
      companyAccountId: ACCOUNT, shares: [], serviceLines: [{ salesOrderId: ORDER, salesOrderLineId: LINE_1, quantity: '2.5' }],
    })
  })

  it('reads an invoice line without dispatch facts as a service line and refuses half of them', () => {
    const line = (over: Json = {}): Json => ({
      lineId: 'e4000000-0000-4000-8000-000000000001', lineNo: 1, shipmentId: null, dispatchNoteId: null, dispatchNoteNumber: null,
      noteLineNo: null, shipmentDate: '2026-11-01', salesOrderId: ORDER, salesOrderLineId: LINE_1, priceBasisRevision: '1',
      productId: PRODUCT, unitId: UNIT, quantity: '4', netUnitPrice: '60.00', vatPercent: '20', withholdingShare: null,
      amounts: invoiceDetail().totals, functional: null, ...over,
    })
    const detail = decodeSalesInvoiceDetail(invoiceDetail({ lines: [line()] }), INVOICE_ID)
    expect(detail?.lines.map((item) => [item.shipmentId, item.dispatchNoteNumber])).toEqual([[null, null]])
    expect(decodeSalesInvoiceDetail(invoiceDetail({ lines: [line({ dispatchNoteNumber: 'IRS-1' })] }), INVOICE_ID)).toBeNull()
    expect(decodeSalesInvoiceDetail(invoiceDetail({ lines: [line({ theoreticalKg: '1', actualKg: '1' })] }), INVOICE_ID)).toBeNull()
    expect(decodeSalesInvoiceDetail(invoiceDetail({ lines: [line({ shipmentId: SHARE_1 })] }), INVOICE_ID)).toBeNull()
  })
})

describe('B2c-3 service lines on S-08', () => {
  it('asks a customer filter first and reads no service line on the whole list', async () => {
    const fetch = serve(() => problem(500))
    renderPool('/satis/faturaya-hazir')
    await screen.findByRole('region', { name: DISPATCH_TEXT.candidates.group(1) })
    expect(screen.getByTestId('sales-invoice-service-lines-filter-hint').textContent).toBe(ST.filterHint)
    expect(fetch.calls.filter(isServiceLines)).toHaveLength(0)
  })

  it('lists the filtered customer service lines with the remaining quantity proposed and sends a service-only draft', async () => {
    const user = userEvent.setup()
    const fetch = serve(() => json(created(), 201))
    renderPool(FILTERED)
    const section = await serviceSection()
    const select = await within(section).findByTestId(`sales-invoice-service-line-${LINE_1}-select`)
    const quantity = within(section).getByTestId(`sales-invoice-service-line-${LINE_1}-quantity`) as HTMLInputElement
    expect((select as HTMLInputElement).checked).toBe(false)
    expect(quantity.value).toBe('6')
    expect(quantity.disabled).toBe(true)
    // The row names the order document and line, the product code and name and the unit code, never a bare id.
    const row = select.closest('tr') as HTMLElement
    expect(row.textContent).toContain('SS-2026-000010 / 2')
    expect(row.textContent).toContain('HZM-001 Örnek hizmet')
    expect(within(row).getByText('kg')).toBeTruthy()
    expect(row.textContent).not.toContain(PRODUCT)
    expect(row.textContent).not.toContain(UNIT)
    expect(fetch.calls.find(isServiceLines)?.url).toContain(`companyAccountId=${ACCOUNT}`)
    expect(fetch.calls.find(isServiceLines)?.companyId).toBe(COMPANY_A)

    await user.click(select)
    await user.clear(quantity)
    await user.type(quantity, '2,5')
    expect(within(section).getByTestId('sales-invoice-service-lines-count').textContent).toBe(ST.selectedCount(1))
    await user.click(within(section).getByTestId('sales-invoice-service-only-draft-create'))

    expect((await screen.findByTestId('sales-invoice-created-notice')).textContent).toBe(CT.completed(INVOICE_NO))
    const [post] = fetch.posts()
    expect(post.companyId).toBe(COMPANY_A)
    expect(post.body).toEqual({
      companyAccountId: ACCOUNT, shares: [], serviceLines: [{ salesOrderId: ORDER, salesOrderLineId: LINE_1, quantity: '2.5' }],
    })
    // Both lists are read again after the draft.
    await waitFor(() => expect(fetch.calls.filter(isServiceLines).length).toBeGreaterThanOrEqual(2))
    await waitFor(() => expect(fetch.calls.filter(isCandidates).length).toBeGreaterThanOrEqual(2))
  })

  it('adds the chosen service lines to a shipment group draft of the same customer', async () => {
    const user = userEvent.setup()
    const fetch = serve(() => json(created(), 201))
    renderPool(FILTERED)
    const section = await serviceSection()
    await user.click(await within(section).findByTestId(`sales-invoice-service-line-${LINE_2}-select`))
    const group = await screen.findByRole('region', { name: DISPATCH_TEXT.candidates.group(1) })
    expect(within(group).getByTestId('sales-invoice-group-1-draft-service-lines').textContent).toBe(CT.withServiceLines(1))
    await user.click(within(group).getByTestId('sales-invoice-group-1-draft-create'))

    await screen.findByTestId('sales-invoice-created')
    expect(fetch.posts()[0].body).toEqual({
      companyAccountId: ACCOUNT,
      shares: [{ shipmentId: SHARE_1 }, { shipmentId: SHARE_2 }],
      serviceLines: [{ salesOrderId: ORDER, salesOrderLineId: LINE_2, quantity: '1.5' }],
    })
  })

  it('refuses an ambiguous or empty quantity locally and sends nothing', async () => {
    const user = userEvent.setup()
    const fetch = serve(() => problem(500))
    renderPool(FILTERED)
    const section = await serviceSection()
    await user.click(within(section).getByTestId('sales-invoice-service-only-draft-create'))
    expect(within(section).getByTestId('sales-invoice-service-only-draft-error').textContent).toBe(ST.noneSelected)

    await user.click(within(section).getByTestId(`sales-invoice-service-line-${LINE_1}-select`))
    const quantity = within(section).getByTestId(`sales-invoice-service-line-${LINE_1}-quantity`)
    await user.clear(quantity)
    await user.type(quantity, '1.000')
    expect(document.getElementById(quantity.getAttribute('aria-describedby') ?? '')?.textContent).toBe(ST.quantityError['ambiguous-separator'])
    expect(quantity.getAttribute('aria-invalid')).toBe('true')
    await user.click(within(section).getByTestId('sales-invoice-service-only-draft-create'))
    expect(within(section).getByTestId('sales-invoice-service-only-draft-error').textContent).toBe(CT.serviceLinesInvalid)
    const group = await screen.findByRole('region', { name: DISPATCH_TEXT.candidates.group(1) })
    await user.click(within(group).getByTestId('sales-invoice-group-1-draft-create'))
    expect(within(group).getByTestId('sales-invoice-group-1-draft-error').textContent).toBe(CT.serviceLinesInvalid)
    expect(fetch.posts()).toHaveLength(0)
  })

  it('refuses a quantity with more than three decimals with a Turkish field message and sends nothing', async () => {
    const user = userEvent.setup()
    const fetch = serve(() => problem(500))
    renderPool(FILTERED)
    const section = await serviceSection()
    await user.click(await within(section).findByTestId(`sales-invoice-service-line-${LINE_1}-select`))
    const quantity = within(section).getByTestId(`sales-invoice-service-line-${LINE_1}-quantity`)
    await user.clear(quantity)
    await user.type(quantity, '1,0005')
    expect(document.getElementById(quantity.getAttribute('aria-describedby') ?? '')?.textContent).toBe(ST.quantityError.scale)
    expect(ST.quantityError.scale).toBe('Miktar en fazla 3 ondalık basamak olabilir.')
    await user.click(within(section).getByTestId('sales-invoice-service-only-draft-create'))
    expect(within(section).getByTestId('sales-invoice-service-only-draft-error').textContent).toBe(CT.serviceLinesInvalid)
    expect(fetch.posts()).toHaveLength(0)

    // Three decimals are the server's kg scale: accepted here, the server decides the rest.
    await user.clear(quantity)
    await user.type(quantity, '1,005')
    expect(quantity.getAttribute('aria-invalid')).toBeNull()
  })

  it('reads the next page with the server cursor, appends it and retries a failed page with the same cursor', async () => {
    const user = userEvent.setup()
    let pageReads = 0
    const fetch = installPoolFetch((call) => {
      if (isServiceLines(call) && call.url.includes('cursor=')) {
        pageReads += 1
        return pageReads === 1 ? problem(503) : json(serviceLines([serviceItem({ salesOrderLineId: LINE_2, lineNo: 3 })]))
      }
      if (isServiceLines(call)) return json(serviceLines([serviceItem()], 'SENTETIK-next'))
      if (isCandidates(call)) return json(invoiceable())
      throw new Error(`unexpected ${call.method} ${call.url}`)
    }, WRITE)
    renderPool(FILTERED)
    const section = await serviceSection()
    await within(section).findByTestId(`sales-invoice-service-line-${LINE_1}-select`)
    expect(within(section).queryByTestId(`sales-invoice-service-line-${LINE_2}-select`)).toBeNull()

    await user.click(within(section).getByTestId('sales-invoice-service-lines-load-more'))
    expect((await within(section).findByTestId('sales-invoice-service-lines-more-failed')).textContent).toBe(ST.moreFailed)
    expect(within(section).getByTestId(`sales-invoice-service-line-${LINE_1}-select`)).toBeTruthy()

    await user.click(within(section).getByTestId('sales-invoice-service-lines-load-more'))
    await within(section).findByTestId(`sales-invoice-service-line-${LINE_2}-select`)
    expect(within(section).getByTestId(`sales-invoice-service-line-${LINE_1}-select`)).toBeTruthy()
    expect(within(section).queryByTestId('sales-invoice-service-lines-load-more')).toBeNull()
    expect(within(section).queryByTestId('sales-invoice-service-lines-more-failed')).toBeNull()
    const cursorReads = fetch.calls.filter((call) => isServiceLines(call) && call.url.includes('cursor='))
    expect(cursorReads.map((call) => new URL(call.url, 'http://sentetik.invalid').searchParams.get('cursor')))
      .toEqual(['SENTETIK-next', 'SENTETIK-next'])
    expect(cursorReads.every((call) => call.url.includes(`companyAccountId=${ACCOUNT}`))).toBe(true)
  })

  it('keeps a choice on a next page when the first page is read again, says it is not sent, and shows it chosen again', async () => {
    // Review B P3-3: the read again drops the next pages; the chosen line there is kept, not sent, and named on screen.
    const user = userEvent.setup()
    const fetch = installPoolFetch((call) => {
      if (isServiceLines(call) && call.url.includes('cursor=')) return json(serviceLines([serviceItem({ salesOrderLineId: LINE_2, lineNo: 3 })]))
      if (isServiceLines(call)) return json(serviceLines([serviceItem()], 'SENTETIK-next'))
      if (isCandidates(call)) return json(invoiceable())
      if (isCreate(call)) return problem(409, { code: 'service_line_over_invoiced',
        errors: [{ field: 'serviceLines[0].quantity', code: 'service_line_over_invoiced' }] })
      throw new Error(`unexpected ${call.method} ${call.url}`)
    }, WRITE)
    renderPool(FILTERED)
    const section = await serviceSection()
    await within(section).findByTestId(`sales-invoice-service-line-${LINE_1}-select`)
    await user.click(within(section).getByTestId('sales-invoice-service-lines-load-more'))
    await user.click(await within(section).findByTestId(`sales-invoice-service-line-${LINE_2}-select`))
    expect(within(section).queryByTestId('sales-invoice-service-lines-hidden-chosen')).toBeNull()

    // A conflict reads both lists again: the second page is gone, its chosen line is kept but not sent.
    await user.click(within(section).getByTestId('sales-invoice-service-only-draft-create'))
    expect((await within(section).findByTestId('sales-invoice-service-lines-hidden-chosen')).textContent).toBe(ST.hiddenChosen(1))
    expect(within(section).queryByTestId(`sales-invoice-service-line-${LINE_2}-select`)).toBeNull()
    expect(fetch.posts()).toHaveLength(1)

    // The next page brings it back, still chosen; the note goes away.
    await user.click(within(section).getByTestId('sales-invoice-service-lines-load-more'))
    expect(((await within(section).findByTestId(`sales-invoice-service-line-${LINE_2}-select`)) as HTMLInputElement).checked).toBe(true)
    expect(within(section).queryByTestId('sales-invoice-service-lines-hidden-chosen')).toBeNull()
  })

  it('explains service_line_over_invoiced with the line and reads both lists again', async () => {
    const user = userEvent.setup()
    const fetch = serve(() => problem(409, {
      code: 'service_line_over_invoiced',
      errors: [{ field: 'serviceLines[0].quantity', code: 'service_line_over_invoiced' }],
    }))
    renderPool(FILTERED)
    const section = await serviceSection()
    await user.click(await within(section).findByTestId(`sales-invoice-service-line-${LINE_1}-select`))
    await user.click(within(section).getByTestId('sales-invoice-service-only-draft-create'))
    const notice = await within(section).findByTestId('sales-invoice-service-only-draft-notice')
    expect(notice.textContent).toContain(CT.serviceOverInvoiced)
    expect(within(within(notice).getByRole('list', { name: CT.notReady })).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      CT.notReadyItem('SS-2026-000010 / 2', invoiceNotReadyReasonText('service_line_over_invoiced')),
    ])
    await waitFor(() => expect(fetch.calls.filter(isServiceLines).length).toBeGreaterThanOrEqual(2))
    expect(screen.queryByTestId('sales-invoice-created')).toBeNull()
  })

  it('names a service line in the invoice_not_ready reasons of a mixed draft', async () => {
    const user = userEvent.setup()
    serve(() => problem(409, {
      code: 'invoice_not_ready',
      errors: [{ field: 'serviceLines[0]', code: 'rate_mismatch' }],
    }))
    renderPool(FILTERED)
    const section = await serviceSection()
    await user.click(await within(section).findByTestId(`sales-invoice-service-line-${LINE_2}-select`))
    const group = await screen.findByRole('region', { name: DISPATCH_TEXT.candidates.group(1) })
    await user.click(within(group).getByTestId('sales-invoice-group-1-draft-create'))
    const notice = await within(group).findByTestId('sales-invoice-group-1-draft-notice')
    expect(within(within(notice).getByRole('list', { name: CT.notReady })).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      CT.notReadyItem('SS-2026-000010 / 3', invoiceNotReadyReasonText('rate_mismatch')),
    ])
  })

  it('shows the read states: none to invoice, a next page to read, unavailable and malformed', async () => {
    serve(() => problem(500), () => json(serviceLines([])))
    renderPool(FILTERED)
    let section = await serviceSection()
    await waitFor(() => expect(within(section).queryByRole('table')).toBeNull())
    expect(within(section).queryByTestId('sales-invoice-service-only-draft-create')).toBeNull()
    cleanup()

    serve(() => problem(500), () => json(serviceLines([serviceItem()], 'SENTETIK-next')))
    renderPool(FILTERED)
    section = await serviceSection()
    expect((await within(section).findByTestId('sales-invoice-service-lines-load-more')).textContent).toBe(ST.loadMore)
    cleanup()

    serve(() => problem(500), () => problem(503))
    renderPool(FILTERED)
    section = await serviceSection()
    await waitFor(() => expect(within(section).getByRole('button')).toBeTruthy())
    expect(within(section).queryByTestId('sales-invoice-service-only-draft-create')).toBeNull()
    cleanup()

    serve(() => problem(500), () => json({ items: [serviceItem({ remaining: '-1' })], nextCursor: null }))
    renderPool(FILTERED)
    section = await serviceSection()
    await waitFor(() => expect(within(section).queryByTestId('sales-invoice-service-only-draft-create')).toBeNull())
    expect(within(section).queryByRole('table')).toBeNull()
  })

  it('lists the lines without inputs when the draft create is not published', async () => {
    serve(() => problem(500), () => json(serviceLines()), READ)
    renderPool(FILTERED)
    const section = await serviceSection()
    await within(section).findByRole('table')
    expect(within(section).queryByTestId(`sales-invoice-service-line-${LINE_1}-select`)).toBeNull()
    expect(within(section).queryByTestId(`sales-invoice-service-line-${LINE_1}-quantity`)).toBeNull()
    expect(within(section).queryByTestId('sales-invoice-service-only-draft-create')).toBeNull()
  })
})
