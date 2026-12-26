/**
 * FNS-D166 — the purpose of an outgoing payment made with an instrument: the given (own) cheque / note issue and the
 * customer instrument's endorsement to a supplier. The server requires one of the three values (string enum on the
 * wire); the screen preselects none, so the user always chooses.
 */

export type OutgoingPaymentPurpose = 'SupplierPayment' | 'SupplierAdvance' | 'CustomerAdvanceRefund'

export const OUTGOING_PAYMENT_PURPOSES: readonly OutgoingPaymentPurpose[] = [
  'SupplierPayment', 'SupplierAdvance', 'CustomerAdvanceRefund',
]

/** The chosen value when it is one of the three; null for the empty choice or anything else. */
export function outgoingPaymentPurposeOf(value: string): OutgoingPaymentPurpose | null {
  return OUTGOING_PAYMENT_PURPOSES.find((purpose) => purpose === value) ?? null
}
