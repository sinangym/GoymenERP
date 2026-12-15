/**
 * Turkish text for the outgoing bank payment list and its status (`ManualBankPaymentStatus`). Chosen from the decoded
 * status, never from server prose. The list shows the record's own fields: the Cari account and the bank account are
 * the record's identities, named only from a real read (the bank-account read; Cari is shown by reference because the
 * payment carries no Cari name and there is no Finance read of one).
 */

import { financeRef } from './financeText'
import type { ManualBankPaymentStatus } from './manualBankPaymentContract'

export const MANUAL_BANK_PAYMENT_STATUS_LABEL: Record<ManualBankPaymentStatus, string> = {
  Draft: 'Taslak — onay bekliyor',
  Approved: 'Onaylandı — kesin kayıt bekliyor',
  Recorded: 'Kesin kaydedildi',
}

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
