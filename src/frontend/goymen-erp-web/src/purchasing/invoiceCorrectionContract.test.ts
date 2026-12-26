import { describe, expect, it } from 'vitest'
import hostRaw from './examples/invoice-correction-host.json?raw'
import { correctionFixture, correctionReceipt } from './InvoiceCorrection.testSupport'
import { decodeIncomingInvoice } from './incomingInvoiceContract'
import { invoiceTestId as id, waitingInvoiceFixture } from './incomingInvoiceFixtures.testSupport'
import { decodeInvoiceCorrection } from './invoiceCorrectionContract'

const read = (value: unknown) => decodeInvoiceCorrection(value, waitingInvoiceFixture())
describe('ALS-D168 invoice correction decoder (SENTETIK)', () => {
  it('reads what the real host answers', () => {
    const host = JSON.parse(hostRaw) as { waiting: { companyId: string }; correction: unknown; settled: unknown }
    const waiting = decodeIncomingInvoice(host.waiting, host.waiting.companyId), settled = decodeIncomingInvoice(host.settled, host.waiting.companyId)
    expect([waiting?.status, settled?.status, settled?.closure?.correction?.officialNumber]).toEqual(['AwaitingCorrection', 'Closed', 'SENTETIK-RIGHT'])
    const view = decodeInvoiceCorrection(host.correction, waiting!)
    expect(view).toEqual(host.correction)
    expect([view?.expectedNet, view?.confirmedPayable, view?.receipts[0].remainingQuantity, view?.documents.map((item) => [item.linked, item.blockedCode])])
      .toEqual(['80.00', '96.00', '8', [[true, undefined], [false, 'purchasing_invoice_correction_already_used']]])
  })
  it('keeps an unknown amount unknown and refuses a total beside an unknown part', () => {
    const unknown = correctionFixture({ expectedNet: null, receipts: [correctionReceipt({ expectedNet: null })] })
    expect(read(unknown)).toEqual(unknown)
    expect(read({ ...unknown, expectedNet: '0.00' })).toBeNull(); expect(read(correctionFixture({ expectedNet: null }))).toBeNull()
  })
  it('refuses another invoice, revision, currency, product or a loose shape', () => {
    const page = correctionFixture(), receipt = page.receipts[0], document = page.documents[0]
    expect(read(page)).toEqual(page); expect(read({ ...page, documents: [] })).not.toBeNull()
    for (const wrong of [{ ...page, invoiceId: id(99) }, { ...page, invoiceVersion: '3' }, { ...page, currencyId: id(99) }, { ...page, extra: 1 }, { ...page, receipts: [] },
      { ...page, receipts: [receipt, receipt] }, { ...page, documents: [document, document] }, { ...page, confirmedPayable: 96 }, { ...page, expectedNet: '80.0' },
      ...[{ productId: id(99) }, { acceptedQuantity: 10 }, { returnedQuantity: '-2' }, { remainingQuantity: '' }, { orderLineNo: 0 }, { expectedNet: '80' }, { extra: 1 }]
        .map((part) => ({ ...page, receipts: [{ ...receipt, ...part }] })),
      ...[{ status: 'Other' }, { linked: true }, { linked: 'false' }, { invoiceId: id(1) }, { invoiceDate: '2026-02-30' }, { payable: null }, { blockedCode: '' }, { extra: 1 }]
        .map((part) => ({ ...page, documents: [{ ...document, ...part }] })), null, []]) expect(read(wrong)).toBeNull()
  })
})
