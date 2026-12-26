/**
 * Turkish text of the working terms panel. Chosen from a decoded
 * state or a stable code, never parsed from server prose. No text suggests a default: an account without a decision is
 * "Seçilmedi", never Vadeli.
 */

import type { WorkingTerms, WorkingTermsSource } from './WorkingTermsContract'

export const WORKING_TERMS_TEXT = {
  title: 'Çalışma şekli',
  subject: 'çalışma şekli',
  notice:
    'Çalışma şekli limitten ayrıdır ve hesabın bütün para birimleri için tektir. Peşin müşteriye limit yazılmaz; Vadeli → Peşin ' +
    'geçişi canlı limit veya bekleyen limit önerisi varken yapılmaz (önce limit kaldırılır, öneri sonuçlandırılır).',
  current: 'Geçerli çalışma şekli',
  revision: 'Sürüm',
  source: 'Kaynak',
  pending: 'Bekleyen öneri',
  ownPending: '(sizin öneriniz; onayı başka bir yetkili verir)',
  reason: 'Gerekçe',
  rejectionReason: 'Ret gerekçesi',
  setCredit: 'Vadeli yap',
  setCash: 'Peşin yap',
  proposeCredit: 'Vadeli öner',
  proposeCash: 'Peşin öner',
  approve: 'Öneriyi onayla',
  reject: 'Öneriyi reddet',
  resend: 'Aynı isteği yeniden gönder',
  abandon: 'Vazgeç',
  submitting: 'Gönderiliyor…',
  saved: 'Kaydedildi.',
  replayed: 'Bu istek daha önce kaydedilmişti; ilk yanıt gösteriliyor.',
  unknown: 'Sonuç bilinmiyor. "Aynı isteği yeniden gönder" düğmesiyle tekrar gönderin; ikinci kez kaydedilmez.',
  refused: 'İstek reddedildi',
  reasonRequired: 'Gerekçe zorunludur.',
} as const

export const WORKING_TERMS_VALUE: Readonly<Record<WorkingTerms, string>> = {
  NotSelected: 'Seçilmedi',
  Credit: 'Vadeli',
  Cash: 'Peşin',
}

export const WORKING_TERMS_SOURCE: Readonly<Record<WorkingTermsSource, string>> = {
  Direct: 'Onay yetkilisi (tek adım)',
  Proposal: 'Onaylanmış öneri',
  OpeningBatch: 'Kredi limiti açılış dosyası',
}

/** Stable refusal codes → text. An unknown code is named, never guessed. */
export const WORKING_TERMS_ISSUE: Readonly<Record<string, string>> = {
  working_terms_invalid: 'Çalışma şekli Vadeli veya Peşin olmalı; "Seçilmedi" bir seçim değildir.',
  working_terms_unchanged: 'Hesabın çalışma şekli zaten bu.',
  working_terms_proposal_pending: 'Bu hesap için bekleyen bir çalışma şekli önerisi var; önce ona karar verilmeli.',
  working_terms_proposal_not_found: 'Öneri bulunamadı.',
  working_terms_not_proposed: 'Bu öneriye artık karar verilemez.',
  working_terms_revision_stale: 'Öneriden sonra hesabın çalışma şekli değişti; öneri onaylanamaz.',
  working_terms_cash_has_credit_limit: 'Hesabın geçerli bir kredi limiti var; Peşin\'e geçmeden önce limit kaldırılmalı.',
  working_terms_cash_has_limit_proposal: 'Hesap için bekleyen bir kredi limiti önerisi var; önce sonuçlandırılmalı.',
  version_conflict: 'Kayıt siz açtıktan sonra değişti; güncel hâlini okuyup yeniden deneyin.',
  concurrent_change: 'Aynı anda başka bir değişiklik kaydedildi; güncel hâlini okuyup yeniden deneyin.',
  reason_invalid: 'Gerekçe zorunludur (baştaki/sondaki boşluk olmadan).',
  finance_value_does_not_fit: 'Değer çok uzun.',
  party_account_ineligible: 'Cari hesap bu işlem için uygun değil.',
  finance_approver_is_proposer: 'Kendi önerinize karar veremezsiniz.',
  identity_required: 'Kimlik bilgisi eksik.',
}

export const workingTermsIssueText = (code: string): string => WORKING_TERMS_ISSUE[code] ?? `Tanımsız ret kodu: ${code}`
