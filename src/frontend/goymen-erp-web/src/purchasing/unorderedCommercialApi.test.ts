import { afterEach, describe, expect, it, vi } from 'vitest'
import { commercialFixture } from './unorderedCommercialFixtures.testSupport'
import { commercialSubject, decodeCommercialPreview, fetchCommercialCandidates, fetchCommercialPreview, recordCommercialReview, type CommercialRequest } from './unorderedCommercialApi'
afterEach(() => vi.unstubAllGlobals())
describe('native unordered commercial wire', () => {
  it('binds exact owner facts without lossy I64 or quantity formatting conversion', () => {
    const { binding, preview } = commercialFixture()
    expect(decodeCommercialPreview(preview, binding)).toEqual(preview)
    expect(commercialSubject(preview).expectedInvoiceVersion).toBe('9007199254740993')
    expect(commercialSubject(preview).expectedAcceptanceVersion).toBe('9007199254740997')
  })
  it('refuses wrong company, operational version, profile, quantity, fabricated kg and unknown fields', () => {
    const { binding, preview } = commercialFixture()
    const cases = [{ ...preview, companyId: preview.receipt.acceptanceId }, { ...preview, extra: true },
      { ...preview, invoice: { ...preview.invoice, version: '9007199254740992' } },
      { ...preview, receipt: { ...preview.receipt, unitProfileVersion: '1' } },
      { ...preview, receipt: { ...preview.receipt, acceptedQuantity: '1' } },
      { ...preview, receipt: { ...preview.receipt, baseQuantity: '2' } }]
    for (const value of cases) expect(decodeCommercialPreview(value, binding)).toBeNull()
  })
  it('uses only the narrow candidate endpoint and retains an empty native continuation page', async () => {
    const { binding } = commercialFixture()
    const fetcher = vi.fn().mockResolvedValue(new Response(JSON.stringify({ companyId: binding.company, invoiceId: binding.invoice.id,
      invoiceLineId: binding.line.id, invoiceVersion: binding.invoice.version, pageIndex: 3, hasNext: true, items: [] }), { status: 200 }))
    vi.stubGlobal('fetch', fetcher)
    const result = await fetchCommercialCandidates(binding, 3, new AbortController().signal)
    expect(result).toMatchObject({ type: 'ok-single', data: { items: [], hasNext: true } })
    expect(fetcher).toHaveBeenCalledTimes(1)
    expect(fetcher.mock.calls[0][0]).toMatch(/unordered-commercial-reviews\/candidates$/)
    expect(JSON.parse(fetcher.mock.calls[0][1].body)).toEqual({ invoiceId: binding.invoice.id, invoiceLineId: binding.line.id,
      expectedInvoiceVersion: '9007199254740993', pageIndex: 3 })
  })
  it('refuses drift between selected actual candidate and fresh preview', async () => {
    const { binding, preview } = commercialFixture()
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ ...preview,
      receipt: { ...preview.receipt, labelVersion: '2' } }), { status: 200 })))
    expect(await fetchCommercialPreview(binding, preview, new AbortController().signal)).toEqual({ type: 'malformed' })
  })
  it('keeps ambiguous writes unresolved and retries identical payload and idempotency identity', async () => {
    const { binding, preview } = commercialFixture()
    const request: CommercialRequest = { reviewId: preview.receipt.lotId, expectedVersion: '0', ...commercialSubject(preview), decision: 1, reason: 'Belge kontrol edildi.' }
    const fetcher = vi.fn().mockResolvedValue(new Response('{}', { status: 503 })); vi.stubGlobal('fetch', fetcher)
    expect(await recordCommercialReview(binding, preview, request, 'same-key')).toMatchObject({ type: 'unknown' })
    expect(await recordCommercialReview(binding, preview, request, 'same-key')).toMatchObject({ type: 'unknown' })
    expect(fetcher.mock.calls[1]).toEqual(fetcher.mock.calls[0])
    expect(fetcher.mock.calls[0][1].headers['Idempotency-Key']).toBe('same-key')
  })
  it('forwards an explicit exact partial share while preserving actual whole receipt and invoice facts', async () => {
    const { binding, preview } = commercialFixture()
    const partial = { ...preview, share: { acceptedQuantity: '2', matchedQuantity: '1' } }
    const selected = { ...binding, matchedQuantity: '1' }
    expect(decodeCommercialPreview(partial, selected)).toEqual(partial)
    expect(decodeCommercialPreview(partial, binding)).toBeNull()
    expect(decodeCommercialPreview({ ...partial, share: { acceptedQuantity: '2', matchedQuantity: '3' } }, { ...binding, matchedQuantity: '3' })).toBeNull()
    expect(commercialSubject(partial).matchedQuantity).toBe('1')
    const fetcher = vi.fn().mockResolvedValue(new Response(JSON.stringify({ companyId: binding.company, invoiceId: binding.invoice.id,
      invoiceLineId: binding.line.id, invoiceVersion: binding.invoice.version, pageIndex: 0, hasNext: false, items: [partial] }), { status: 200 }))
    vi.stubGlobal('fetch', fetcher)
    expect(await fetchCommercialCandidates(selected, 0, new AbortController().signal)).toMatchObject({ type: 'ok-single' })
    expect(JSON.parse(fetcher.mock.calls[0][1].body).matchedQuantity).toBe('1')
  })

})
