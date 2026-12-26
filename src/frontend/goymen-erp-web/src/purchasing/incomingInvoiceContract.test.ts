import { describe, expect, it } from 'vitest'
import { decodeIncomingInvoice, decodeInvoiceCommand, decodeInvoicePage, decodeInvoiceReceipts, decodeInvoiceAdditionalCosts, decodeInvoiceClosureOptions } from './incomingInvoiceContract'
import { closedInvoiceFixture, incomingInvoiceFixture, invoiceClosureFixture, invoiceReceiptFixture, invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
describe('Incoming invoice exact read contract (synthetic, NOT_ENV)', () => {
  it('binds the returns an invoice may be closed with to its revision and its own goods (ALS-D157)', () => {
    const invoice = incomingInvoiceFixture(), page = invoiceClosureFixture(), item = page.items[0]
    expect(decodeInvoiceClosureOptions(page, invoice, 0)).toEqual(page)
    const blocked = { ...page, items: [{ ...item, blockedCode: 'purchasing_invoice_return_source_unknown' }] }
    expect(decodeInvoiceClosureOptions(blocked, invoice, 0)).toEqual(blocked)
    for (const wrong of [{ ...page, invoiceId: id(99) }, { ...page, invoiceVersion: '2' }, { ...page, pageIndex: 1 }, { ...page, correctedInvoiceAllowed: true },
      { ...page, extra: 1 }, { ...page, items: [item, item] }, ...[{ productId: id(99) }, { unitId: id(99) }, { openQuantity: '0' }, { openQuantity: 2 },
        { returnedAtUtc: null }, { orderLineNo: 0 }, { blockedCode: '' }, { extra: 1 }].map((change) => ({ ...page, items: [{ ...item, ...change }] }))])
      expect(decodeInvoiceClosureOptions(wrong, invoice, 0)).toBeNull()
  })
  it('binds monetary expense choices to the exact invoice revision, currency, type and VAT without a fictitious acceptance', () => {
    const existing = incomingInvoiceFixture(), empty = '00000000-0000-0000-0000-000000000000'
    const line = { ...existing.lines[0], productId: empty, itemType: 'Expense', linePurpose: 'expense' }
    const invoice = { ...existing, lines: [line] }
    const page = { invoiceId: invoice.id, invoiceLineId: line.id, invoiceVersion: invoice.version, currencyId: invoice.currencyId,
      pageIndex: 0, hasNext: false, items: [{ costId: id(90), purchaseOrderId: id(91), purchaseOrderNumber: 'SENTETIK-EXP-1',
        description: 'SENTETIK nakliye', expenseTypeId: null, expenseTypeName: null, businessDate: '2026-11-17',
        netAmount: '10000', availableNetAmount: '4000', vatPercent: line.vatPercent }] }
    expect(decodeIncomingInvoice(invoice, invoice.companyId)).toEqual(invoice)
    expect(decodeInvoiceAdditionalCosts(page, invoice, line, 0)).toEqual(page)
    expect(decodeInvoiceAdditionalCosts({ ...page, invoiceVersion: '99' }, invoice, line, 0)).toBeNull()
    expect(decodeInvoiceAdditionalCosts({ ...page, currencyId: id(92) }, invoice, line, 0)).toBeNull()
    expect(decodeInvoiceAdditionalCosts({ ...page, items: [{ ...page.items[0], acceptanceId: id(93) }] }, invoice, line, 0)).toBeNull()
    expect(decodeInvoiceAdditionalCosts({ ...page, items: [{ ...page.items[0], availableNetAmount: '0' }] }, invoice, line, 0)).toBeNull()
    expect(decodeInvoiceAdditionalCosts({ ...page, items: [{ ...page.items[0], expenseTypeId: id(94), expenseTypeName: 'SENTETIK' }] }, invoice, line, 0)).toBeNull()
  })
  it('binds a typed service acceptance without disguising the service type as a Product', () => {
    const existing = incomingInvoiceFixture(), empty = '00000000-0000-0000-0000-000000000000'
    const line = { ...existing.lines[0], productId: empty, itemType: 'Service', linePurpose: 'service' as const, serviceTypeId: id(90) }
    const invoice = { ...existing, lines: [line] }, page = invoiceReceiptFixture()
    const candidates = { ...page, items: [{ ...page.items[0], productId: empty, serviceTypeId: id(90) }] }
    expect(decodeIncomingInvoice(invoice, invoice.companyId)).toEqual(invoice)
    expect(decodeInvoiceReceipts(candidates, invoice, line, 0)).toEqual(candidates)
    expect(decodeIncomingInvoice({ ...invoice, lines: [{ ...line, productId: id(91) }] }, invoice.companyId)).toBeNull()
    expect(decodeInvoiceReceipts({ ...candidates, items: [{ ...candidates.items[0], serviceTypeId: id(92) }] }, invoice, line, 0)).toBeNull()
  })
  it('preserves server decimal money and scaled quantity without arithmetic', () => {
    const invoice = incomingInvoiceFixture()
    expect(decodeIncomingInvoice(invoice, invoice.companyId, invoice.id)).toEqual(invoice)
    expect(decodeIncomingInvoice({ ...invoice, amounts: { ...invoice.amounts, net: '10.010' } }, invoice.companyId)).toBeNull()
    expect(decodeIncomingInvoice({ ...invoice, amounts: { ...invoice.amounts, net: 10.01 } }, invoice.companyId)).toBeNull()
  })
  it('rejects foreign identity, unknown status, duplicate lines and a foreign variance', () => {
    const invoice = incomingInvoiceFixture()
    expect(decodeIncomingInvoice(invoice, id(99))).toBeNull()
    expect(decodeIncomingInvoice(invoice, invoice.companyId, id(99))).toBeNull()
    expect(decodeIncomingInvoice({ ...invoice, status: 'Success' }, invoice.companyId)).toBeNull()
    expect(decodeIncomingInvoice({ ...invoice, lines: [invoice.lines[0], invoice.lines[0]] }, invoice.companyId)).toBeNull()
    expect(decodeIncomingInvoice({ ...invoice, variances: [{ invoiceLineId: id(99), kind: 'Price', expected: '1', actual: '2' }] }, invoice.companyId)).toBeNull()
  })
  it('ALS-D157: one closed invoice never hides the list, and its closure is exact', () => {
    const open = incomingInvoiceFixture(), closed = { ...closedInvoiceFixture(), id: id(77) }, cause = closed.closure!, goods = cause.returns[0]
    const page = { pageIndex: 0, hasNext: false, items: [open, closed] }
    expect(decodeInvoicePage(page, open.companyId, 0)).toEqual(page)
    // ALS-D168: waiting is open; it is closed only with a checked corrected document.
    const waiting = { ...closed, status: 'AwaitingCorrection', closure: { ...cause, kind: 'CorrectedInvoiceExpected' } }
    const link = { correctedInvoiceId: id(79), officialNumber: 'SENTETIK-RIGHT', linkedBy: 'SENTETIK-linker', linkedAtUtc: '2026-12-24T08:00:00+00:00' }
    const settlement = { settledBy: 'SENTETIK-checker', reason: 'SENTETIK', settledAtUtc: '2026-12-24T08:00:00+00:00' }
    for (const right of [waiting, { ...waiting, closure: { ...waiting.closure, previousInvoiceId: id(78) } }, { ...waiting, closure: { ...waiting.closure, correction: link } },
      { ...waiting, status: 'Closed', closure: { ...waiting.closure, correction: { ...link, settlement } } }]) expect(decodeIncomingInvoice(right, open.companyId)).toEqual(right)
    for (const wrong of [{ ...waiting, status: 'Closed' }, { ...waiting, status: 'Closed', closure: { ...waiting.closure, correction: link } }, { ...waiting, status: 'Recorded' },
      { ...closed, status: 'AwaitingCorrection' }, { ...closed, closure: { ...cause, correction: { ...link, settlement } } }, { ...waiting, closure: { ...waiting.closure, correction: null } },
      { ...waiting, closure: { ...waiting.closure, correction: { ...link, settlement } } }, { ...waiting, closure: { ...waiting.closure, correction: { ...link, extra: 1 } } },
      { ...waiting, status: 'Closed', closure: { ...waiting.closure, correction: { ...link, settlement: { ...settlement, reason: '' } } } },
      { ...waiting, status: 'Closed', closure: { ...waiting.closure, correction: { ...link, settlement: null } } }]) expect(decodeIncomingInvoice(wrong, open.companyId)).toBeNull()
    for (const part of [{ previousInvoiceId: id(78) }, { kind: 'CorrectedInvoiceExpected', previousInvoiceId: null }, { kind: 'CorrectedInvoiceExpected', previousInvoiceId: 'x' }])
      expect(decodeIncomingInvoice({ ...closed, closure: { ...cause, ...part } }, open.companyId)).toBeNull()
    const { closure: _, ...without } = closed
    for (const wrong of [without, { ...open, closure: cause }, { ...closed, closure: null }, { ...closed, finalizedVersion: '2' },
      ...[{ kind: 'Other' }, { reason: '' }, { closedBy: '' }, { closedAtUtc: '2026-12-23' }, { extra: 1 }, { returns: [] }, { returns: [goods, goods] },
        { returns: [{ ...goods, quantity: '0' }] }, { returns: [{ ...goods, goodsAcceptanceId: 'x' }] }].map((part) => ({ ...closed, closure: { ...cause, ...part } }))])
      expect(decodeIncomingInvoice(wrong, open.companyId)).toBeNull()
  })
  it('binds candidate quantity to the exact invoice revision, line, product and unit', () => {
    const invoice = incomingInvoiceFixture(), page = invoiceReceiptFixture(), line = invoice.lines[0]
    expect(decodeInvoiceReceipts(page, invoice, line, 0)).toEqual(page)
    expect(decodeInvoiceReceipts({ ...page, invoiceVersion: '2' }, invoice, line, 0)).toBeNull()
    expect(decodeInvoiceReceipts({ ...page, items: [{ ...page.items[0], productId: id(99) }] }, invoice, line, 0)).toBeNull()
    expect(decodeInvoiceReceipts({ ...page, items: [{ ...page.items[0], availableQuantity: '0' }] }, invoice, line, 0)).toBeNull()
    expect(decodeInvoiceReceipts({ ...page, items: [page.items[0], page.items[0]] }, invoice, line, 0)).toBeNull()
    const blocked = { ...page, items: [{ ...page.items[0], blockedCode: 'purchasing_invoice_return_source_unknown' }] }
    expect(decodeInvoiceReceipts(blocked, invoice, line, 0)).toEqual(blocked)
    expect(decodeInvoiceReceipts({ ...page, items: [{ ...page.items[0], blockedCode: '' }] }, invoice, line, 0)).toBeNull()
  })
  it('AK-3b: keeps a line and a document kg price exactly as sent and refuses a malformed or misplaced one', () => {
    const invoice = incomingInvoiceFixture(), line = invoice.lines[0]
    const kgPrice = { theoreticalKgPrice: '20.25', theoreticalUnavailable: null, realKgPrice: '19.99', realUnavailable: null }
    const hidden = { theoreticalKgPrice: null, theoreticalUnavailable: 'NotAllLinesHaveKg', realKgPrice: null, realUnavailable: 'NotAllLinesHaveKg' }
    const unweighed = { ...kgPrice, realKgPrice: null, realUnavailable: 'WeighedKgUnavailable' }
    const priced = { ...invoice, kgPrice, lines: [{ ...line, kgPrice: unweighed }] }
    expect(decodeIncomingInvoice(priced, invoice.companyId, invoice.id)).toEqual(priced)
    expect(decodeIncomingInvoice({ ...invoice, kgPrice: hidden }, invoice.companyId)?.kgPrice).toEqual(hidden)
    expect(decodeIncomingInvoice(invoice, invoice.companyId)?.kgPrice).toBeUndefined()
    expect(decodeInvoicePage({ pageIndex: 0, hasNext: false, items: [priced] }, invoice.companyId, 0)?.items[0].lines[0].kgPrice).toEqual(unweighed)
    const answer = { invoice: priced, isReplay: false, originalCorrelationId: 'SENTETIK-correlation', financeOutcome: null }
    expect(decodeInvoiceCommand(answer, invoice.companyId, invoice.id, false)?.invoice.kgPrice).toEqual(kgPrice)
    for (const broken of [null, { ...kgPrice, realUnavailable: 'Guessed' }, { ...kgPrice, theoreticalUnavailable: 'ZeroKg' },
      { ...kgPrice, realKgPrice: null }, { ...kgPrice, realKgPrice: '19.990' }, { ...kgPrice, realKgPrice: 19.99 }, { ...kgPrice, cost: '1.00' },
      (({ realUnavailable: _dropped, ...rest }) => rest)(kgPrice)]) {
      expect(decodeIncomingInvoice({ ...invoice, kgPrice: broken }, invoice.companyId)).toBeNull()
      expect(decodeIncomingInvoice({ ...invoice, lines: [{ ...line, kgPrice: broken }] }, invoice.companyId)).toBeNull()
    }
    const empty = '00000000-0000-0000-0000-000000000000'
    const expense = { ...line, productId: empty, itemType: 'Expense', linePurpose: 'expense' }
    const service = { ...line, productId: empty, itemType: 'Service', linePurpose: 'service', serviceTypeId: id(90) }
    expect(decodeIncomingInvoice({ ...invoice, lines: [expense] }, invoice.companyId)).not.toBeNull()
    expect(decodeIncomingInvoice({ ...invoice, lines: [{ ...expense, kgPrice }] }, invoice.companyId)).toBeNull()
    expect(decodeIncomingInvoice({ ...invoice, lines: [{ ...service, kgPrice }] }, invoice.companyId)).toBeNull()
    // A document with a service line hides its level with the reason; the line itself carries none.
    expect(decodeIncomingInvoice({ ...invoice, kgPrice: hidden, lines: [service] }, invoice.companyId)?.kgPrice?.realUnavailable).toBe('NotAllLinesHaveKg')
  })
  it('rejects duplicate invoice pages and mismatched replay envelopes', () => {
    const invoice = incomingInvoiceFixture(), answer = { invoice, isReplay: true, originalCorrelationId: 'synthetic-correlation', financeOutcome: null }
    expect(decodeInvoicePage({ pageIndex: 0, hasNext: false, items: [invoice, invoice] }, invoice.companyId, 0)).toBeNull()
    expect(decodeInvoiceCommand(answer, invoice.companyId, invoice.id, true)).toEqual(answer)
    expect(decodeInvoiceCommand(answer, invoice.companyId, invoice.id, false)).toBeNull()
    // YOL-D259: Finance's refusal code, only with a refusal.
    const refused = { ...answer, financeOutcome: 'refused', financeReason: 'finance_invoice_in_opening' }
    expect(decodeInvoiceCommand(refused, invoice.companyId, invoice.id, true)).toEqual(refused)
    expect(decodeInvoiceCommand({ ...refused, financeOutcome: 'admitted' }, invoice.companyId, invoice.id, true)).toBeNull()
    expect(decodeInvoiceCommand({ ...refused, financeOutcome: 'unavailable' }, invoice.companyId, invoice.id, true)?.financeReason).toBe('finance_invoice_in_opening')
    expect(decodeInvoiceCommand({ ...refused, financeOutcome: 'retry' }, invoice.companyId, invoice.id, true)).toBeNull()
    expect(decodeInvoiceCommand({ ...refused, financeReason: '' }, invoice.companyId, invoice.id, true)).toBeNull()
    expect(decodeInvoiceCommand({ ...refused, financeReason: null }, invoice.companyId, invoice.id, true)).toBeNull()
  })
})
