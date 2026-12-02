import { afterEach, describe, expect, it, vi } from 'vitest'
import { commercialFixture } from './unorderedCommercialFixtures.testSupport'
import { decodeUnorderedMatchOptions, fetchUnorderedMatchOptions } from './unorderedInvoiceMatchApi'
function fixture() {
  const { binding, preview } = commercialFixture(), i = preview.invoice, r = preview.receipt
  const item = { reviewId: r.lotId, invoiceLineId: i.lineId, acceptanceId: r.acceptanceId, acceptanceLineId: r.acceptanceLineId,
    acceptanceVersion: r.acceptanceVersion, receiptId: r.receiptId, productId: i.productId, unitId: i.unitId, unitProfileId: i.unitProfileId,
    unitProfileVersion: i.unitProfileVersion, quantity: i.quantity, currencyId: i.currencyId, amounts: i.amounts, functionalAmounts: i.functionalAmounts }
  return { invoice: binding.invoice, page: { invoiceId: i.id, invoiceVersion: i.version, pageIndex: 0, hasMore: false, items: [item] } }
}
afterEach(() => vi.unstubAllGlobals())
describe('durable native unordered matching discovery', () => {
  it('retains exact source I64 and decimal text and refuses stale or unbound review choices', () => {
    const { invoice, page } = fixture()
    expect(decodeUnorderedMatchOptions(page, invoice, 0)).toEqual(page)
    expect(decodeUnorderedMatchOptions({ ...page, invoiceVersion: '1' }, invoice, 0)).toBeNull()
    expect(decodeUnorderedMatchOptions({ ...page, items: [{ ...page.items[0], quantity: '1' }] }, invoice, 0)).toBeNull()
    expect(decodeUnorderedMatchOptions({ ...page, items: [{ ...page.items[0], amounts: { ...page.items[0].amounts, net: '0.00' } }] }, invoice, 0)).toBeNull()
    expect(decodeUnorderedMatchOptions({ ...page, items: [page.items[0], page.items[0]] }, invoice, 0)).toBeNull()
    expect(decodeUnorderedMatchOptions({ ...page, extra: true }, invoice, 0)).toBeNull()
  })
  it('uses current native GET rather than local decision cache and preserves empty continuation', async () => {
    const { invoice, page } = fixture(), result = { ...page, items: [], hasMore: true }
    const fetcher = vi.fn().mockResolvedValue(new Response(JSON.stringify(result), { status: 200 })); vi.stubGlobal('fetch', fetcher)
    expect(await fetchUnorderedMatchOptions(invoice.companyId, invoice, 0, new AbortController().signal)).toEqual({ type: 'ok-single', data: result })
    expect(fetcher.mock.calls[0][0]).toContain('/unordered-match-options?expectedVersion=9007199254740993&pageIndex=0')
    expect(fetcher.mock.calls[0][1].cache).toBe('no-store')
  })
  it('accepts genuine partial review options only with their explicit native accepted quantity proof', () => {
    const { invoice, page } = fixture()
    const partial = { ...page, items: [{ ...page.items[0], quantity: '1', acceptedQuantity: '2' }] }
    expect(decodeUnorderedMatchOptions(partial, invoice, 0)).toEqual(partial)
    expect(decodeUnorderedMatchOptions({ ...partial, items: [{ ...partial.items[0], acceptedQuantity: '0' }] }, invoice, 0)).toBeNull()
    expect(decodeUnorderedMatchOptions({ ...partial, items: [{ ...partial.items[0], quantity: '3' }] }, invoice, 0)).toBeNull()
  })

})
