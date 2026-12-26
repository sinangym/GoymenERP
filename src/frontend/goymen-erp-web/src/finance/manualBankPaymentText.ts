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
  Cancelled: 'İptal edildi (hazırlayan)',
  Rejected: 'Reddedildi',
}

/**
 * Para iadesi iptal / ret dilimi (S10 treni): the cancel (preparer) and reject (another person, reason required) texts and
 * the warning shown before cancelling an APPROVED refund. Listed in the Finance README for review.
 */
export const MANUAL_BANK_PAYMENT_CLOSURE_TEXT = {
  cancel: 'İadeyi iptal et',
  reject: 'Reddet',
  reasonLabel: 'Gerekçe',
  reasonOptional: 'Gerekçe (taslak iptalinde isteğe bağlı)',
  confirmCancel: 'İptali onayla',
  confirmReject: 'Reddi onayla',
  back: 'Vazgeç',
  approvedWarning: 'Bu iade onaylanmış. Banka talimatı verilmiş olabilir; iptalden önce bankada işlem yapılmadığını kontrol edin. '
    + 'Gerekçe zorunludur.',
  reasonRequired: 'Gerekçe yazın.',
  busy: 'Gönderiliyor',
  retry: 'Aynı isteği tekrar dene',
  unknown: 'Sonuç bilinmiyor; aynı isteği tekrar deneyin. Yeni bir istek gönderilmedi.',
  cancelled: 'İade talebi iptal edildi; ayrılan tutar serbest bırakıldı.',
  rejected: 'İade talebi reddedildi; ayrılan tutar serbest bırakıldı.',
  denied: 'Bu işlem için yetkiniz yok.',
  refused: 'İşlem yapılamadı.',
  closedBy: 'Kapatan',
  closedAt: 'Kapatma zamanı',
  closedReason: 'Gerekçe',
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

/**
 * AG-080 (Q-06, no new rule): the pending supplier return limit counts recorded payments only. An approved payment that is
 * not recorded yet is not counted; each one is measured again when it is recorded and refused there if it exceeds the limit.
 * Shown beside approval and record of a payment that is not a customer advance refund.
 */
export const MANUAL_BANK_PAYMENT_SUPPLIER_RETURN_TEXT = {
  approvalNote: 'Bekleyen tedarikçi iadesi sınırı: onaylanmış ama henüz kesin kaydedilmemiş diğer ödemeler bu sınırda sayılmaz. '
    + 'Sınır kesin kayıtta yeniden ölçülür; sınırı aşan ödeme kaydedilmez.',
  recordNote: 'Kesin kayıtta bekleyen tedarikçi iadesi sınırı yeniden ölçülür; sınırı aşan ödeme kaydedilmez.',
} as const

/** S10 inceleme (2): the customer's refund requests not yet recorded — reserved from the refundable money. */
export const MANUAL_BANK_PAYMENT_RESERVED_TEXT = {
  title: 'Bu müşteri için bekleyen iade talepleri',
  explanation:
    'Kaydedilmemiş (taslak veya onaylı) iade talepleri iade edilebilir tutardan ayrılmıştır ve peşin sevkte kullanılamaz. '
    + 'Kullanılmayacak bir talebi hazırlayan iptal etmelidir; süre dolunca kendiliğinden düşmez.',
  column: { amount: 'Tutar', status: 'Durum', preparedBy: 'Talep eden', preparedAt: 'Talep zamanı' },
  total: 'Ayrılan toplam',
  more: '(liste devam ediyor; toplam yalnız gösterilen talepleri içerir)',
  empty: 'Bu müşteri için ayrılmış başka iade talebi yok.',
  loading: 'Bekleyen iade talepleri yükleniyor…',
  unavailable: 'Bekleyen iade talepleri okunamadı.',
} as const
