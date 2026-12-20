/**
 * Turkish text for the outgoing bank payment list and its status (`ManualBankPaymentStatus`). Chosen from the decoded
 * status, never from server prose. The list shows the record's own fields: the Cari account and the bank account are
 * the record's identities, named only from a real read (the bank-account read; Cari is shown by reference because the
 * payment carries no Cari name and there is no Finance read of one).
 */

import { financeRef } from './financeText'
import type { ManualBankPaymentStatus } from './manualBankPaymentContract'

export const MANUAL_BANK_PAYMENT_STATUS_LABEL: Record<ManualBankPaymentStatus, string> = {
  Draft: 'Taslak — onaya gönderilmedi',
  Submitted: 'Onaya gönderildi — onay bekliyor',
  Approved: 'Onaylandı — kesin kayıt bekliyor',
  Recorded: 'Kesin kaydedildi',
}

/**
 * "Kontrol ettim ve onaya gönder": a draft reaches Onaylarım only after someone who may edit it sends it. Whoever sends it
 * cannot approve it; editing a sent draft takes it back to draft.
 */
export const MANUAL_BANK_PAYMENT_SUBMISSION_TEXT = {
  action: 'Kontrol ettim ve onaya gönder',
  busy: 'Gönderiliyor',
  done: 'Ödeme onaya gönderildi.',
  submittedBy: 'Onaya gönderen',
  notSubmitted: 'Gönderilmedi',
  editReturnsToDraft: 'Düzenlerseniz ödeme taslağa döner ve yeniden onaya gönderilmesi gerekir.',
  /** SINAN-CEVAP R18 (decision 13): only the preparer sends, bank and cash alike. */
  notPreparer: 'Ödemeyi yalnız hazırlayan kişi onaya gönderebilir.',
} as const

/** SINAN-CEVAP R17 (decision 11): the record confirmation names what happened, by the payment's book. */
export const MANUAL_PAYMENT_RESULT_CONFIRMATION = {
  Bank: 'Banka sonucu gerçekleşti',
  Cash: 'Kasa çıkışı gerçekleşti',
} as const

export const MANUAL_BANK_PAYMENT_LIST_TEXT = {
  caption: 'Giden banka ödemeleri',
  column: {
    occurredOn: 'İşlem tarihi',
    party: 'Cari',
    bank: 'Banka hesabı',
    currency: 'Para birimi',
    amount: 'Tutar',
    status: 'Durum',
    action: 'İşlem',
  },
  /** The payment carries the Cari account's identities only; there is no Finance read of its name. */
  partyReference: (partyId: string) => `Cari ${financeRef(partyId)}`,
} as const
