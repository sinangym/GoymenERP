/** YOL-D76: Turkish texts of the customer credit limit opening batch panel (the server's codes are mapped here). */

import type { CreditLimitOpeningBatchStatus, CreditLimitOpeningLineState } from './CreditLimitOpeningBatchContract'
import { NUMBER_ENTRY_TEXT } from '../shared/number/numberEntryText'

export const CREDIT_LIMIT_OPENING_TEXT = {
  title: 'Açılış kredi limiti dosyası',
  intro: 'Müşteri kredi limitleri açılışta tek dosyayla yüklenir: hazırlayan dosyayı önizler ve gönderir, başka bir yetkili dosyanın tamamını onaylar veya reddeder. 0 yazılan müşterinin limiti tanımsız kalır; kayıt yazılmaz.',
  uploadTitle: 'Dosya yükle',
  fileLabel: 'Limit dosyası (CSV, 7 kolon)',
  fileRequired: 'Önce bir dosya seçin.',
  fileTooLarge: 'Dosya en çok 4 MB olabilir.',
  fileUnreadable: 'Dosya okunamadı.',
  previewAction: 'Önizle',
  previewing: 'Önizleniyor…',
  previewTitle: 'Önizleme',
  submitAction: 'Onaya gönder',
  submitting: 'Gönderiliyor…',
  resendAction: 'Aynı isteği yeniden gönder',
  submittedTitle: 'Dosya onaya gönderildi',
  submittedReplay: 'Bu dosya bu istekle daha önce gönderilmişti; ilk cevap gösteriliyor.',
  unknownOutcome: 'İsteğin sonucu bilinmiyor. Aynı isteği yeniden gönderin; dosya iki kez kaydedilmez.',
  noIssues: 'Engelleyen sorun yok.',
  issuesTitle: 'Engelleyen sorunlar',
  warningsTitle: 'Uyarılar (engellemez)',
  totalsTitle: 'Para birimine göre toplam limit',
  fileNameLabel: 'Dosya',
  linesLabel: 'Satır',
  zeroLinesLabel: 'Limit tanımsız (0) satır',
  hashLabel: 'Dosya özeti (SHA-256)',
  statusLabel: 'Durum',
  warningCountLabel: 'Uyarı',
  submittedByLabel: 'Hazırlayan',
  submittedAtLabel: 'Gönderilme',
  decidedByLabel: 'Karar veren',
  decidedAtLabel: 'Karar zamanı',
  reasonLabel: 'Gerekçe',
  appliedLabel: 'Kaydedilen limit',
  excludedLabel: 'Çıkarılan satır',
  applyFailureLabel: 'Uygulama durdu',
  currencyColumn: 'Para birimi',
  totalColumn: 'Toplam limit',
  lineColumn: 'Satır',
  fieldColumn: 'Kolon',
  reasonColumn: 'Neden',
  warningColumn: 'Uyarı',
  partyColumn: 'Cari',
  writtenCodeColumn: 'Dosyadaki kod',
  legalNameColumn: 'Unvan',
  termsColumn: 'Çalışma şekli',
  limitColumn: 'Limit',
  previousColumn: 'Önceki limit',
  stateColumn: 'Satır durumu',
  determinedByColumn: 'Belirleyen',
  blockColumn: 'Engel',
  selectColumn: 'Seç',
  actionColumn: 'İşlem',
  noBlock: 'Engel yok (sırasını bekliyor)',
  none: '—',
  queueTitle: 'Onay bekleyen limit dosyaları',
  queueEmpty: 'Onay bekleyen limit dosyası yok.',
  reviewAction: 'İncele',
  approveAction: 'Dosyayı onayla',
  rejectAction: 'Dosyayı reddet',
  continueAction: 'Uygulamayı sürdür',
  deciding: 'Gönderiliyor…',
  rejectReasonLabel: 'Ret gerekçesi (ret için zorunlu)',
  rejectNeedsReason: 'Ret için gerekçe yazın.',
  approvedResult: (applied: number, total: number) => `Dosya onaylandı: ${applied} / ${total} limit kaydedildi.`,
  rejectedResult: 'Dosya reddedildi; satırlar serbest bırakıldı.',
  decisionReplay: '(Bu karar daha önce verilmişti; ilk cevap gösteriliyor.)',
  incompleteTitle: 'Uygulama tamamlanmadı',
  incompleteDetail: (applied: number, total: number) => `${applied} / ${total} limit kaydedildi. Engelli satırları gerekçeyle çıkarın veya uygulamayı sürdürün.`,
  refusedLinesTitle: 'Reddedilen satırlar',
  pendingTitle: 'Bekleyen satırlar',
  pendingIntro: 'Yalnız şu an engelli satırlar çıkarılabilir; çıkarılan satır düzeltilmiş bir dosyayla yeniden gelebilir.',
  excludeReasonLabel: 'Çıkarma gerekçesi',
  excludeAction: 'Seçili satırları çıkar',
  excludeNeedsSelection: 'Engelli en az bir satır seçin ve gerekçe yazın.',
  selectLine: (line: number) => `Satır ${line}`,
  linesTitle: 'Dosyanın satırları',
  previousPage: 'Önceki sayfa',
  nextPage: 'Sonraki sayfa',
  pageSummary: (from: number, to: number, total: number) => `${from}–${to} / ${total}`,
  subjectQueue: 'onay kuyruğu',
  subjectBatch: 'limit dosyası',
  subjectLines: 'dosya satırları',
  subjectPending: 'bekleyen satırlar',
} as const

export const CREDIT_LIMIT_OPENING_STATUS_TEXT: Readonly<Record<CreditLimitOpeningBatchStatus, string>> = {
  Submitted: 'Onay bekliyor',
  Approved: 'Onaylandı',
  Rejected: 'Reddedildi',
}

export const CREDIT_LIMIT_OPENING_LINE_STATE_TEXT: Readonly<Record<CreditLimitOpeningLineState, string>> = {
  Pending: 'Bekliyor',
  Applied: 'Kaydedildi',
  Excluded: 'Çıkarıldı',
  Released: 'Serbest (dosya reddedildi)',
  NotRecorded: 'Limit tanımsız (kayıt yok)',
}

const FIELD_TEXT: Readonly<Record<string, string>> = {
  partyCode: 'Cari kodu',
  cariUnvan: 'Cari unvanı',
  calismaSekli: 'Çalışma şekli',
  currencyCode: 'Para birimi',
  creditLimit: 'Limit',
  belirleyen: 'Belirleyen',
  gerekce: 'Gerekçe',
  lineNumbers: 'Satır',
  '*': 'Satır',
}

const ISSUE_TEXT: Readonly<Record<string, string>> = {
  required: 'Zorunlu alan boş.',
  too_long: 'Değer çok uzun veya geçersiz karakter içeriyor.',
  value_invalid: 'Değer listede yok (Vadeli veya Pesin).',
  party_unknown: 'Bu kodla bu şirkette bir müşteri bulunamadı (Mikro satış kodu veya CAR- kodu).',
  party_ambiguous: 'Kod birden çok cariye düşüyor.',
  party_inactive: 'Cari pasif.',
  account_inactive: 'Carinin bu şirketteki hesabı pasif.',
  party_not_customer: 'Cari bu şirkette müşteri değil.',
  party_duplicate_in_file: 'Aynı müşteri dosyada birden çok satırda.',
  party_in_open_batch: 'Bu müşteri onay bekleyen veya onaylanmış başka bir limit dosyasında.',
  currency_unknown: 'Para birimi Ayarlar\'da tanımlı değil.',
  currency_ambiguous: 'Para birimi kodu birden çok para birimine düşüyor.',
  amount_invalid: 'Limit 0 veya pozitif, en çok 2 ondalıklı, nokta ayıraçlı sayı olmalı.',
  amount_ambiguous: NUMBER_ENTRY_TEXT.ambiguous,
  limit_changed: 'Müşterinin limiti dosya gönderildikten sonra değişti.',
  line_not_pending: 'Satır bekleyen satır değil.',
  line_not_blocked: 'Satırı şu an engelleyen bir şey yok.',
  limit_replaced: 'Müşterinin mevcut limiti bu dosyayla değişecek.',
  proposal_superseded: 'Müşterinin bekleyen limit önerisi bu dosyayla geçersiz olacak.',
  limit_zero_not_recorded: 'Limit 0: limit tanımsız kalır, kayıt yazılmaz.',
  // Peşin müşteri kuralı: bunlar HATA'dır (uyarı değil).
  cash_customer_has_limit: 'HATA: Peşin müşteriye limit yazılamaz; Peşin satırında limit 0 olmalı.',
  cash_customer_live_limit:
    'HATA: "Peşin, 0" mevcut limiti kaldırmaz; müşterinin geçerli bir limiti var. Önce limit kaldırılmalı.',
  cash_customer_limit_proposal_pending: 'HATA: Müşteri için bekleyen bir limit önerisi var; önce sonuçlandırılmalı.',
  working_terms_changed: 'Müşterinin çalışma şekli dosya gönderildikten sonra değişti.',
  working_terms_not_credit: 'Hesap Vadeli değil; limit yalnız Vadeli hesaba yazılır.',
  legal_name_differs: 'Dosyadaki unvan ERP\'deki unvandan farklı (kart değişmez).',
  credit_limit_opening_batch_file_invalid: 'Dosya okunamadı (UTF-8 CSV olmalı).',
}

const PROBLEM_TEXT: Readonly<Record<string, string>> = {
  credit_limit_opening_batch_file_invalid: 'Dosya okunamadı (UTF-8 CSV olmalı).',
  credit_limit_opening_batch_header_invalid: 'Başlık satırı şablonla birebir aynı değil (7 kolon).',
  credit_limit_opening_batch_too_large: 'Dosya çok büyük.',
  credit_limit_opening_batch_empty: 'Dosyada satır yok.',
  credit_limit_opening_batch_has_issues: 'Dosyada engelleyen sorunlar var.',
  credit_limit_opening_batch_hash_mismatch: 'Dosya önizlemeden sonra değişti; yeniden önizleyin.',
  credit_limit_opening_batch_not_found: 'Dosya bulunamadı.',
  credit_limit_opening_batch_version_conflict: 'Dosya bu arada değişti; yeniden açın.',
  credit_limit_opening_batch_already_decided: 'Dosya için karar zaten verilmiş.',
  credit_limit_opening_batch_self_decision: 'Dosyayı hazırlayan kişi karar veremez.',
  credit_limit_opening_batch_reason_required: 'Gerekçe zorunlu.',
  credit_limit_opening_batch_idempotency_conflict: 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi.',
  credit_limit_opening_batch_stale: 'Onaydan önceki kontrol bazı satırları reddetti; hiçbir şey değişmedi.',
  credit_limit_opening_batch_apply_refused: 'Onay verildi ama bazı satırlar kaydedilemedi; bekleyen satırlara bakın.',
  credit_limit_opening_batch_not_incomplete: 'Dosyanın uygulanacak satırı kalmadı.',
  credit_limit_opening_batch_lines_required: 'En az bir satır seçin.',
  credit_limit_opening_batch_lines_invalid: 'Seçilen satırların bazıları çıkarılamaz.',
  credit_limit_opening_batch_source_already_loaded: 'Bu müşterilerden biri başka bir dosyada; yeniden önizleyin.',
  credit_limit_opening_batch_validation_failed: 'İstek geçersiz.',
  credit_limit_opening_batch_page_invalid: 'Sayfa geçersiz.',
}

export function creditLimitOpeningFieldText(field: string): string {
  return FIELD_TEXT[field] ?? field
}

export function creditLimitOpeningIssueText(code: string): string {
  return ISSUE_TEXT[code] ?? PROBLEM_TEXT[code] ?? code
}

export function creditLimitOpeningProblemText(status: number, code: string | null): string {
  if (code !== null && PROBLEM_TEXT[code] !== undefined) return PROBLEM_TEXT[code]
  if (status === 401) return 'Oturum sona erdi; yeniden giriş yapın.'
  if (status === 403) return 'Bu işlem için yetkiniz yok.'
  if (status === 404) return 'Dosya bulunamadı.'
  if (status === 415) return 'İstek biçimi desteklenmiyor.'
  return 'İstek reddedildi.'
}
