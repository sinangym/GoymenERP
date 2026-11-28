import { afterEach, describe, expect, it, vi } from 'vitest'
import { incomingInvoiceFixture, invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import { decodeUnorderedServiceMatchOptions, fetchUnorderedServiceMatchOptions } from './unorderedServiceInvoiceMatchApi'
function fixture() {
  const initial = incomingInvoiceFixture(), line = { ...initial.lines[0], linePurpose: 'service', itemType: 'Service', serviceTypeId: id(70) }
  const invoice = { ...initial, version: '9007199254740993', lines: [line] }
  const item = { controlId: id(71), acceptanceId: id(72), acceptanceLineId: id(73), acceptanceVersion: '1', serviceTypeId: id(70), serviceTypeVersion: '7',
    unitId: line.unitId, unitProfileId: id(74), unitProfileVersion: '9007199254740993', quantityScale: 6,
    acceptedQuantity: '9007199254740993.123456', availableQuantity: '9007199254740993.123455', invoiceLineIds: [line.id] }
  return { invoice, page: { invoiceId: invoice.id, invoiceVersion: invoice.version, pageIndex: 0, hasMore: false, items: [item] } }
}
afterEach(() => vi.unstubAllGlobals())
describe('native durable service control options', () => {
  it('keeps exact quantities and versions without using JS Number or granting general source access', () => {
    const { invoice, page } = fixture()
    expect(decodeUnorderedServiceMatchOptions(page, invoice, 0)).toEqual(page)
    expect(decodeUnorderedServiceMatchOptions({ ...page, invoiceVersion: '1' }, invoice, 0)).toBeNull()
    expect(decodeUnorderedServiceMatchOptions({ ...page, items: [{ ...page.items[0], availableQuantity: '9007199254740993.123457' }] }, invoice, 0)).toBeNull()
    expect(decodeUnorderedServiceMatchOptions({ ...page, items: [{ ...page.items[0], invoiceLineIds: [id(99)] }] }, invoice, 0)).toBeNull()
    expect(decodeUnorderedServiceMatchOptions({ ...page, items: [{ ...page.items[0], extra: true }] }, invoice, 0)).toBeNull()
  })
  it('uses the current metadata-free native Match GET and retains empty continuation', async () => {
    const { invoice, page } = fixture(), result = { ...page, hasMore: true, items: [] }
    const fetcher = vi.fn().mockResolvedValue(new Response(JSON.stringify(result), { status: 200 })); vi.stubGlobal('fetch', fetcher)
    expect(await fetchUnorderedServiceMatchOptions(invoice.companyId, invoice, 0, new AbortController().signal)).toEqual({ type: 'ok-single', data: result })
    expect(fetcher.mock.calls[0][0]).toContain('/unordered-service-match-options?expectedVersion=9007199254740993&pageIndex=0')
    expect(fetcher.mock.calls[0][1].cache).toBe('no-store')
  })
})
