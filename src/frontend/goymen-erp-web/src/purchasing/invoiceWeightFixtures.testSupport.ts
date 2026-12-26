import type { InvoiceReturnWeight, InvoiceWeightShare, InvoiceWeightStep, InvoiceWeights, PendingInvoiceWeight } from './invoiceWeightContract'
import { incomingInvoiceFixture, invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'

/** SENTETIK: one of four coils, 12,000 kg on one weighing. */
export const weightShareFixture = (change: Partial<InvoiceWeightShare> = {}): InvoiceWeightShare => ({ invoiceLineId: incomingInvoiceFixture().lines[0].id,
  goodsAcceptanceId: id(60), goodsAcceptanceLineId: null, version: '0', state: 'AnswerMissing', basis: 'Waiting', quantity: '1', acceptedQuantity: '4',
  receiptKg: '12000', shareKg: null, equalShareKg: '3000', suggestDifferent: false, canDecide: false, blockedCode: null, steps: [], returns: [], ...change })
export const returnWeightFixture = (change: Partial<InvoiceReturnWeight> = {}): InvoiceReturnWeight => ({ adjustmentId: id(70), version: '0', state: 'AnswerMissing',
  quantity: '1', returnedKg: null, canDecide: false, blockedCode: null, steps: [], ...change })
export const weightStepFixture = (change: Partial<InvoiceWeightStep> = {}): InvoiceWeightStep => ({ stepNo: 1, decisionNo: 1, kind: 'Answer', sameWeight: false,
  documentKg: null, scaleKg: null, labelKg: null, source: null, hasDifference: false, reason: null, recordedAtUtc: '2026-12-23T09:00:00+00:00', ...change })
export const pendingWeightFixture = (change: Partial<PendingInvoiceWeight> = {}): PendingInvoiceWeight => ({ invoiceId: id(1), officialNumber: 'SENTETIK-1',
  invoiceLineId: id(3), lineNo: 1, goodsAcceptanceId: id(60), goodsAcceptanceLineId: null, adjustmentId: null, enteredAtUtc: '2026-12-23T09:00:00+00:00', ownEntry: false, blockedCode: null, ...change })
export const invoiceWeightsFixture = (...shares: InvoiceWeightShare[]): InvoiceWeights =>
  ({ invoiceId: id(1), invoiceVersion: '3', shares: shares.length === 0 ? [weightShareFixture()] : shares })
