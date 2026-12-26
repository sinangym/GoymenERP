/**
 * FNS-D166 — the Turkish words of the outgoing payment purpose, shared by the given (own) cheque / note issue form and
 * the customer instrument endorsement form.
 */

import type { OutgoingPaymentPurpose } from './outgoingPaymentPurpose'

export const PURPOSE_FIELD = {
  label: 'Ödemenin amacı',
  placeholder: 'Ödeme amacı seçin',
  required: 'Ödemenin amacını seçin.',
} as const

export const PURPOSE_LABEL: Readonly<Record<OutgoingPaymentPurpose, string>> = {
  SupplierPayment: 'Fatura ödemesi',
  SupplierAdvance: 'Tedarikçiye avans',
  CustomerAdvanceRefund: 'Müşteri avans iadesi',
}

/** The server's refusals of the purpose field (422, field "purpose"). */
export const PURPOSE_ISSUE_TEXT = {
  finance_outgoing_purpose_required: 'Ödemenin amacını seçin.',
  finance_outgoing_purpose_invalid: 'Seçilen ödeme amacı geçerli değil.',
  supplier_refund_debt_blocks_instrument_advance: 'Bu tedarikçinin bize iade borcu var; çek, senet veya ciroyla avans verilemez. Yalnız açık fatura borcu kadar ödeme yapılabilir.',
  supplier_refund_debt_unavailable: 'Tedarikçinin iade borcu şu an okunamıyor; kayıt yapılmadı. Daha sonra yeniden deneyin.',
} as const
