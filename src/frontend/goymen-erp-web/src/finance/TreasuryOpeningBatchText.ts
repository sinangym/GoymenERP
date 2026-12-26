/** Q-04 B: Turkish texts of the cash / bank opening batch panel (the server's codes are mapped here). */

import type {
  TreasuryOpeningBatchStatus,
  TreasuryOpeningLineState,
  TreasuryOpeningTargetKind,
} from './TreasuryOpeningBatchContract'

export const TREASURY_OPENING_TEXT = {
  title: 'Açılış kasa/banka dosyası',
  intro: 'Kasa ve banka hesaplarının açılış bakiyeleri tek dosyayla (açılış şablonundaki Kasa_Banka_Bakiye sayfası, 7 kolon) yüklenir: hazırlayan dosyayı önizler ve gönderir; başka bir yetkili dosyanın tamamını, gördüğü dosya özetiyle onaylar veya reddeder. Onay her satır için tekil açılışla aynı onaylı açılış bakiyesini ve tek açılış hareketini yazar. Banka kredileri bu dosyada değildir. Bankada hesap kodu, kasada kasanın adı yazılır.',
  wrongFileHint: 'Yanlış dosya onaylandıysa: kayıtlı açılış, tekil açılışın ters kaydıyla geri alınır (silinmez); düzeltme yeni bir kaynak kimliğiyle (sourceId) yeni dosyada ya da tekil açılış yoluyla girilir.',
  separationHint: 'Dosyayı hazırlayan kişi kendi dosyasını onaylayamaz veya reddedemez; kararı başka bir yetkili verir.',
  uploadTitle: 'Dosya yükle',
  fileLabel: 'Kasa/banka açılış dosyası (CSV, 7 kolon)',
  fileRequired: 'Önce bir dosya seçin.',
  fileTooLarge: 'Dosya en çok 1 MB olabilir.',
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
  offlineOutcome: 'Bağlantı yok. Bağlantı gelince aynı isteği yeniden gönderin.',
  previewUnknown: 'Önizleme cevabı alınamadı veya beklenmeyen bir yanıt geldi. Yeniden deneyin.',
  noIssues: 'Engelleyen sorun yok.',
  issuesTitle: 'Engelleyen sorunlar',
  resolvedTitle: 'Dosyanın çözümlenen satırları',
  resolvedEmpty: 'Çözümlenebilen satır yok.',
  totalsTitle: 'Tür ve para birimine göre toplam tutar (sunucunun hesabı, hatalı satırlar hariç)',
  fileNameLabel: 'Dosya',
  linesLabel: 'Satır',
  hashLabel: 'Dosya özeti (SHA-256)',
  statusLabel: 'Durum',
  submittedByLabel: 'Hazırlayan',
  submittedAtLabel: 'Gönderilme',
  decidedByLabel: 'Karar veren',
  decidedAtLabel: 'Karar zamanı',
  reasonLabel: 'Gerekçe',
  appliedLabel: 'Kaydedilen açılış',
  excludedLabel: 'Çıkarılan satır',
  applyFailureLabel: 'Uygulama durdu',
  kindColumn: 'Tür',
  currencyColumn: 'Para birimi',
  totalColumn: 'Toplam tutar',
  lineColumn: 'Dosyadaki satır',
  fieldColumn: 'Kolon',
  reasonColumn: 'Neden',
  sourceColumn: 'Kaynak',
  writtenCodeColumn: 'Dosyadaki kod / ad',
  accountColumn: 'Hesap adı',
  accountSuffixColumn: 'Hesap kimliği (son 4)',
  asOfColumn: 'Açılış tarihi',
  amountColumn: 'Tutar',
  stateColumn: 'Durum',
  blockColumn: 'Engel',
  selectColumn: 'Seç',
  actionColumn: 'İşlem',
  cashNameNote: 'Kasada bu sütuna kasa adını aynen yazın.',
  accountSuffix: (suffix: string) => `…${suffix}`,
  noBlock: 'Engel yok (sırasını bekliyor)',
  none: '—',
  queueTitle: 'Kasa/banka açılış dosyaları',
  queueEmpty: 'Onay bekleyen veya tamamlanmamış kasa/banka açılış dosyası yok.',
  reviewAction: 'İncele',
  approveAction: 'Dosyayı onayla',
  rejectAction: 'Dosyayı reddet',
  continueAction: 'Uygulamayı sürdür',
  deciding: 'Gönderiliyor…',
  rejectReasonLabel: 'Ret gerekçesi (ret için zorunlu)',
  rejectNeedsReason: 'Ret için gerekçe yazın.',
  approvedResult: (applied: number, total: number) => `Dosya onaylandı: ${applied} / ${total} açılış kaydedildi.`,
  rejectedResult: 'Dosya reddedildi; satırlar serbest bırakıldı.',
  decisionReplay: '(Bu istek daha önce yapılmıştı; ilk cevap gösteriliyor.)',
  incompleteTitle: 'Uygulama tamamlanmadı',
  incompleteDetail: (applied: number, excluded: number, lineCount: number) => `${lineCount} satırdan ${applied} açılış kaydedildi, ${excluded} satır çıkarıldı. Engelli satırları gerekçeyle çıkarın veya uygulamayı sürdürün.`,
  refusedLinesTitle: 'Reddedilen satırlar',
  pendingTitle: 'Bekleyen satırlar',
  pendingIntro: 'Yalnız şu an engelli satırlar çıkarılabilir; çıkarılan satır düzeltilmiş bir dosyayla yeni kaynak kimliğiyle yeniden gelebilir.',
  pendingEmpty: 'Bekleyen satır yok.',
  excludeReasonLabel: 'Çıkarma gerekçesi',
  excludeAction: 'Seçili satırları çıkar',
  excludeNeedsSelection: 'Engelli en az bir satır seçin ve gerekçe yazın.',
  selectLine: (line: number) => `Satır ${line}`,
  linesTitle: 'Dosyanın satırları',
  linesEmpty: 'Bu sayfada satır yok.',
  previousPage: 'Önceki sayfa',
  nextPage: 'Sonraki sayfa',
  pageSummary: (from: number, to: number, total: number) => `${from}–${to} / ${total}`,
  subjectQueue: 'kasa/banka açılış dosyaları',
  subjectBatch: 'kasa/banka açılış dosyası',
  subjectLines: 'dosya satırları',
  subjectPending: 'bekleyen satırlar',
  /** A decision sent with a file summary (SHA-256) the stored file no longer has (YOL-D51). */
  decisionHashMismatch: 'Onay eski bir dosya özetiyle (SHA-256) gönderildi; kayıtlı dosyanın özeti farklı. Hiçbir şey kaydedilmedi. Dosyayı yeniden açın ve gördüğünüz özetle karar verin.',
} as const

export const TREASURY_OPENING_KIND_TEXT: Readonly<Record<TreasuryOpeningTargetKind, string>> = {
  Cash: 'Kasa',
  Bank: 'Banka',
}

export const TREASURY_OPENING_STATUS_TEXT: Readonly<Record<TreasuryOpeningBatchStatus, string>> = {
  Submitted: 'Onay bekliyor',
  Approved: 'Onaylandı',
  Rejected: 'Reddedildi',
}

export const TREASURY_OPENING_LINE_STATE_TEXT: Readonly<Record<TreasuryOpeningLineState, string>> = {
  Pending: 'Bekliyor',
  Applied: 'Açılış kaydedildi',
  Excluded: 'Çıkarıldı',
  Released: 'Serbest (dosya reddedildi)',
}

const FIELD_TEXT: Readonly<Record<string, string>> = {
  sourceSystem: 'Kaynak sistem',
  sourceId: 'Kaynak kimliği',
  targetKind: 'Tür (Cash/Bank)',
  accountCode: 'Hesap kodu / kasa adı',
  currencyCode: 'Para birimi',
  amount: 'Tutar',
  asOfDate: 'Açılış tarihi',
  lineNumbers: 'Satır',
  '*': 'Satır',
}

/** Every line issue code of `FinanceTreasuryOpeningBatchCodesV1`. */
const ISSUE_TEXT: Readonly<Record<string, string>> = {
  required: 'Zorunlu alan boş.',
  too_long: 'Değer çok uzun veya geçersiz karakter içeriyor.',
  value_invalid: 'Değer listede yok (Cash veya Bank olmalı).',
  duplicate_in_file: 'Aynı kaynak kaydı dosyada birden çok satırda.',
  source_already_loaded: 'Bu kaynak kaydı daha önce yüklenmiş; düzeltme yeni bir kaynak kimliğiyle gelir.',
  date_invalid: 'Tarih YYYY-AA-GG biçiminde gerçek bir gün olmalı.',
  amount_invalid: 'Tutar sıfırdan büyük bir sayı olmalı; ondalık ayraç NOKTA.',
  amount_ambiguous: 'Tutar iki türlü okunabiliyor. Ondalık ayraç NOKTA: on iki bin beş yüz için 12500, on iki buçuk için 12.5 yazın.',
  amount_decimal_comma: 'Ondalık ayraç NOKTA olmalı, virgül değil: 12.5',
  source_system_not_ascii: 'Kaynak sistem yalnız İngilizce harf, rakam ve işaret içerebilir (ör. MIKRO).',
  currency_unknown: 'Para birimi Ayarlar\'da tanımlı değil.',
  currency_ambiguous: 'Para birimi kodu birden çok para birimine düşüyor.',
  bank_account_unknown: 'Bu kodla bu şirkette bir banka hesabı yok.',
  cash_account_unknown: 'Bu adla bu şirkette bir kasa yok. Kasada bu sütuna kasa adını aynen yazın (büyük/küçük harf ve boşluk dahil).',
  opening_target_not_eligible: 'Hesap onaylı değil (önerilmiş, reddedilmiş veya pasif).',
  opening_currency_mismatch: 'Satırın para birimi hesabın kendi para birimi değil.',
  opening_balance_exists: 'Bu hesap ve para birimi için önerilmiş veya onaylı bir açılış zaten var.',
  target_duplicate_in_file: 'Aynı hesap ve para birimi dosyada birden çok satırda.',
  target_in_open_batch: 'Bu hesap ve para birimi onay bekleyen veya tamamlanmamış başka bir dosyada.',
  opening_as_of_date_in_future: 'Açılış tarihi bugünün iş gününden sonra.',
  as_of_date_mismatch: 'Açılış tarihi dosyanın açılış tarihinden (ilk satır) farklı; bir dosyada tek kesim tarihi olur.',
  opening_balance_period_carried: 'Bu açılış tarihi etkin bir dönem devrine girmiş.',
  account_changed: 'Kod veya ad, gönderimde eşleştiği hesaptan başka bir hesaba düşüyor.',
  line_not_pending: 'Satır bekleyen satır değil.',
  line_not_blocked: 'Satırı şu an engelleyen bir şey yok.',
}

/** Every batch-level problem code of `FinanceTreasuryOpeningBatchCodesV1`. */
const PROBLEM_TEXT: Readonly<Record<string, string>> = {
  treasury_opening_batch_file_invalid: 'Dosya okunamadı (UTF-8 CSV olmalı, her satırda 7 kolon).',
  treasury_opening_batch_header_invalid: 'Başlık satırı şablonla birebir aynı değil (sourceSystem, sourceId, targetKind, accountCode, currencyCode, amount, asOfDate).',
  treasury_opening_batch_too_large: 'Dosya çok büyük (en çok 1 MB ve 1000 satır).',
  treasury_opening_batch_empty: 'Dosyada satır yok.',
  treasury_opening_batch_has_issues: 'Dosyada engelleyen sorunlar var.',
  treasury_opening_batch_hash_mismatch: 'Dosya önizlemeden sonra değişti (tek bir bayt bile); yeniden önizleyin.',
  treasury_opening_batch_not_found: 'Dosya bulunamadı.',
  treasury_opening_batch_version_conflict: 'Dosya bu arada değişti; yeniden açın.',
  treasury_opening_batch_already_decided: 'Dosya için karar zaten verilmiş.',
  treasury_opening_batch_self_decision: 'Dosyayı hazırlayan kişi kendi dosyasına karar veremez ve satır çıkaramaz; başka bir yetkili karar vermeli.',
  treasury_opening_batch_reason_required: 'Gerekçe zorunlu.',
  treasury_opening_batch_idempotency_conflict: 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi.',
  treasury_opening_batch_page_invalid: 'Sayfa geçersiz.',
  treasury_opening_batch_validation_failed: 'İstek geçersiz.',
  treasury_opening_batch_source_already_loaded: 'Bu kayıtlardan biri başka bir dosyada; yeniden önizleyin.',
  treasury_opening_batch_stale: 'Onaydan önceki kontrol bazı satırları reddetti (hesap veya açılış bu arada değişti); hiçbir şey kaydedilmedi.',
  treasury_opening_batch_apply_refused: 'Onay verildi ama bazı satırlar yazılamadı; bekleyen satırlara bakın.',
  treasury_opening_batch_not_incomplete: 'Dosya bu işlem için uygun değil (uygulanacak satırı kalmadı veya onaylanmamış).',
  treasury_opening_batch_lines_required: 'En az bir satır seçin.',
  treasury_opening_batch_lines_invalid: 'Seçilen satırların bazıları bu işleme uygun değil.',
  treasury_opening_batch_period_not_open: 'Açılış dönemi açık değil; dosya gönderilemez ve onaylanamaz.',
  treasury_opening_batch_owner_unavailable: 'Hizmet şu an kullanılamıyor; biraz sonra yeniden deneyin.',
  treasury_opening_batch_permission_unregistered: 'Hizmet şu an kullanılamıyor; biraz sonra yeniden deneyin.',
}

export function treasuryOpeningFieldText(field: string): string {
  return FIELD_TEXT[field] ?? field
}

export function treasuryOpeningIssueText(code: string): string {
  return ISSUE_TEXT[code] ?? PROBLEM_TEXT[code] ?? code
}

export function treasuryOpeningProblemText(status: number, code: string | null): string {
  if (code !== null && PROBLEM_TEXT[code] !== undefined) return PROBLEM_TEXT[code]
  if (status === 401) return 'Oturum sona erdi; yeniden giriş yapın.'
  if (status === 403) return 'Bu işlem için yetkiniz yok.'
  if (status === 404) return 'Dosya bulunamadı.'
  if (status === 409) return 'Dosya bu arada değişti; yeniden açın.'
  if (status === 415) return 'İstek biçimi desteklenmiyor.'
  if (status === 422) return 'Dosyada engelleyen sorunlar var.'
  return 'İstek reddedildi.'
}

/** A decision's refusal: an old file summary (hash mismatch) has its own plain text; every other code as usual. */
export function treasuryOpeningDecisionProblemText(status: number, code: string | null): string {
  return code === 'treasury_opening_batch_hash_mismatch' ? TREASURY_OPENING_TEXT.decisionHashMismatch
    : treasuryOpeningProblemText(status, code)
}

/** Test seam: every code the panel maps, so a test can prove the C# code list is covered. */
export const TREASURY_OPENING_MAPPED_CODES: readonly string[] = [...Object.keys(ISSUE_TEXT), ...Object.keys(PROBLEM_TEXT)]
