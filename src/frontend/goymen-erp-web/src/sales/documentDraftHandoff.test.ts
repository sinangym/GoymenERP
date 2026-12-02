import { describe, expect, it } from 'vitest'
import { decodeDocumentDraft, type DocumentDraft } from '../ai/documentDraftContract'
import { draftBody, draftField } from '../test/aiDocumentDraftFixture'
import { emptyOrderDraftForm, type OrderDraftOptions } from './orderDraftForm'
import { prepareSalesDocumentLines, verifiedDocumentDate } from './documentDraftHandoff'
const options: OrderDraftOptions = {
  accounts: [{ partyId: 'party', companyAccountId: 'actual-company-account', label: 'SENTETIK' }],
  currencies: [{ currencyId: 'actual-currency', label: 'TRY' }],
  products: [{ productId: 'dddddddd-0000-4000-8000-0000000000b3', productVersion: 'pv-3', code: 'KUTU-40', name: 'SENTETIK', label: 'SENTETIK',
    orderUnits: [{ unitId: 'actual-product-unit', code: 'C62', label: 'Adet', profileId: 'actual-profile', profileVersion: '3' }] }],
}
function draft(): DocumentDraft {
  const raw = draftBody({ draftKind: 'sales-order', openIn: { ownerModule: 'Sales', screenCode: 'sales.drafts.create' } })
  return { ...decodeDocumentDraft(raw)!, counterparty: { ...raw.counterparty, taxId: decodeDocumentDraft(raw)!.counterparty.taxId,
    name: decodeDocumentDraft(raw)!.counterparty.name, matchedPartyId: 'party' },
    lines: decodeDocumentDraft(raw)!.lines.map(line => ({ ...line, wallThickness: { ...line.wallThickness, status: 'unverified', value: null, reasonCode: 'missing' } })) }
}
const values = () => ({ ...emptyOrderDraftForm('original-empty-line'), partyId: 'party', companyAccountId: 'actual-company-account', currencyId: 'actual-currency', businessDate: '2026-11-20' })
describe('Sales native document preparation', () => {
  it('fills only real product/unit/quantity fields after the person selects the current account and currency; never price, totals or a command', () => {
    const source = draft(), before = values(), prepared = prepareSalesDocumentLines(source, before, options, () => 'new-line')!
    expect(prepared.partyId).toBe('party'); expect(prepared.companyAccountId).toBe('actual-company-account')
    expect(prepared.companyAccountId).not.toBe(source.counterparty.matchedPartyId)
    expect(prepared.lines).toEqual([{ ...emptyOrderDraftForm('new-line').lines[0], productId: options.products[0].productId, orderUnitId: 'actual-product-unit', quantityText: '10' }])
    expect(before.lines[0].productId).toBe('')
    expect(prepared.lines[0].unitPriceText).toBe(''); expect(prepared.lines[0].priceUnitId).toBe('')
  })
  it.each(['account', 'party', 'currency', 'date', 'dirty', 'unmatched', 'version', 'unit', 'quantity', 'quarantine', 'invalid-dimension'])('withholds the entire preparation if actual owner proof is missing or changed: %s', fault => {
    let source = draft(), form = values(), offered = options
    if (fault === 'account') form = { ...form, companyAccountId: 'not-offered' }
    if (fault === 'party') form = { ...form, partyId: 'other' }
    if (fault === 'currency') form = { ...form, currencyId: 'other' }
    if (fault === 'date') form = { ...form, businessDate: '2026-11-21' }
    if (fault === 'dirty') form = { ...form, note: 'existing human work' }
    if (fault === 'unmatched') source = { ...source, counterparty: { ...source.counterparty, matchedPartyId: null } }
    if (fault === 'version') offered = { ...options, products: [{ ...options.products[0], productVersion: 'pv-4' }] }
    if (fault === 'unit') offered = { ...options, products: [{ ...options.products[0], orderUnits: [] }] }
    if (fault === 'quantity') source = { ...source, lines: [{ ...source.lines[0], quantity: { ...source.lines[0].quantity, status: 'unverified', reasonCode: 'missing' } }] }
    if (fault === 'quarantine') source = { ...source, quarantineFindings: ['instruction_like_text'] }
    if (fault === 'invalid-dimension') source = { ...source, lines: [{ ...source.lines[0], wallThickness: { ...source.lines[0].wallThickness, status: 'invalid', reasonCode: 'wall_thickness_exceeds_section' } }] }
    expect(prepareSalesDocumentLines(source, form, offered, () => 'new-line')).toBeNull()
  })
  it('does not silently drop an unsupported second line or accept an ambiguous unit', () => {
    const source = draft()
    expect(prepareSalesDocumentLines({ ...source, lines: [...source.lines, { ...source.lines[0], lineNumber: 2, matchedProductVersion: 'stale' }] }, values(), options)).toBeNull()
    expect(prepareSalesDocumentLines(source, values(), { ...options, products: [{ ...options.products[0], orderUnits: [...options.products[0].orderUnits, { ...options.products[0].orderUnits[0], unitId: 'other' }] }] })).toBeNull()
  })
  it('takes only an explicitly verified valid date, never today or an unverified suggestion', () => {
    const source = draft()
    expect(verifiedDocumentDate(source)).toBe('2026-11-20')
    expect(verifiedDocumentDate({ ...source, documentDate: { ...source.documentDate, status: 'unverified' } })).toBeNull()
    expect(verifiedDocumentDate({ ...source, documentDate: draftField('documentDate', '2026-02-30') as DocumentDraft['documentDate'] })).toBeNull()
  })
})
