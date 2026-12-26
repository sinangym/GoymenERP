import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import type { InvoiceCorrection, InvoiceCorrectionDocument, InvoiceCorrectionReceipt } from './invoiceCorrectionContract'
/** ALS-D168: 10 received, 2 returned, 8 left. The shape is the server's (`PurchaseInvoiceCorrectionWireV1.View`); SENTETIK. */
export const correctionReceipt = (part: Partial<InvoiceCorrectionReceipt> = {}): InvoiceCorrectionReceipt => ({ purchaseOrderId: id(21), purchaseOrderNumber: 'SENTETIK-PO', orderLineNo: 1,
  goodsAcceptanceId: id(23), acceptedAtUtc: '2026-12-20T08:00:00+00:00', productId: id(9), unitId: id(10), acceptedQuantity: '10', returnedQuantity: '2',
  remainingQuantity: '8', invoicedQuantity: '0', expectedNet: '80.00', ...part })
export const correctionDocument = (part: Partial<InvoiceCorrectionDocument> = {}): InvoiceCorrectionDocument => ({ invoiceId: id(41), officialNumber: 'SENTETIK-RIGHT', invoiceDate: '2026-12-22',
  status: 'Matched', net: '80.00', payable: '96.00', linked: false, ...part })
export const correctionFixture = (part: Partial<InvoiceCorrection> = {}): InvoiceCorrection => ({ invoiceId: id(1), invoiceVersion: '2', currencyId: id(5), expectedNet: '80.00',
  confirmedPayable: null, receipts: [correctionReceipt()], documents: [correctionDocument()], ...part })
