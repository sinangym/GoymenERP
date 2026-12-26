/** P2-f2: Turkish texts of the cheque / note opening batch panel (the server's codes are mapped here). */

import type {
  InstrumentOpeningBatchStatus,
  InstrumentOpeningDirection,
  InstrumentOpeningKind,
  InstrumentOpeningLineState,
  InstrumentOpeningStatus,
} from './InstrumentOpeningBatchContract'
import { NUMBER_ENTRY_TEXT } from '../shared/number/numberEntryText'
import { LATE_TRANSFER_ISSUE_TEXT } from './OpeningLateTransferText'
import { OPENING_LEDGER_WAITING_TEXT } from './OpeningLateLedgerText'

export const INSTRUMENT_OPENING_TEXT = {
  title: 'Açılış çek/senet dosyası',
  intro: 'Açılış tarihinde elde bulunan müşteri çek/senetleri ile tedarikçiye verilmiş kendi çek/senetlerimiz tek dosyayla (şablon v2, Cek_Senet sekmesi) yüklenir: hazırlayan dosyayı önizler ve gönderir; başka bir yetkili dosyanın tamamını onaylar veya reddeder. Portföydeki ve bankadaki müşteri çeki açılış alacağını yazıp kapatır; verilen çek tedarikçinin açılış borcunu yazıp kapatır (cari bakiye Mikro ile aynı kalır). Ciro edilmiş, karşılıksız veya protestolu çek yalnız takip ve evraklı risk içindir. Para hareketi ve muhasebe kaydı oluşmaz.',
  uploadTitle: 'Dosya yükle',
  fileLabel: 'Çek/senet dosyası (CSV, 20 kolon)',
  fileRequired: 'Önce bir dosya seçin.',
  fileTooLarge: 'Dosya en çok 8 MB olabilir.',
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
  warningsTitle: 'Uyarılar (engellemez)',
  totalsTitle: 'Yön, durum ve para birimine göre toplam tutar',
  fileNameLabel: 'Dosya',
  linesLabel: 'Satır',
  hashLabel: 'Dosya özeti (SHA-256)',
  statusLabel: 'Durum',
  warningCountLabel: 'Uyarı',
  submittedByLabel: 'Hazırlayan',
  submittedAtLabel: 'Gönderilme',
  decidedByLabel: 'Karar veren',
  decidedAtLabel: 'Karar zamanı',
  reasonLabel: 'Gerekçe',
  appliedLabel: 'Kaydedilen çek/senet',
  excludedLabel: 'Çıkarılan satır',
  reversedLabel: 'Ters kaydedilen çek/senet',
  applyFailureLabel: 'Uygulama durdu',
  directionColumn: 'Yön',
  instrumentStatusColumn: 'Açılış durumu',
  kindColumn: 'Tür',
  currencyColumn: 'Para birimi',
  totalColumn: 'Toplam tutar',
  lineColumn: 'Satır',
  fieldColumn: 'Kolon',
  reasonColumn: 'Neden',
  warningColumn: 'Uyarı',
  sourceColumn: 'Kaynak',
  serialColumn: 'Çek/senet no',
  drawerColumn: 'Keşideci',
  bankColumn: 'Banka / şube',
  writtenCodeColumn: 'Dosyadaki kod',
  partyColumn: 'Cari',
  legalNameColumn: 'Unvan',
  issuedOnColumn: 'Alış / veriliş',
  asOfColumn: 'Açılış tarihi',
  dueOnColumn: 'Vade',
  amountColumn: 'Tutar',
  exchangeRateColumn: 'Kur',
  functionalColumn: 'TL karşılığı (ERP)',
  mikroFunctionalColumn: 'TL karşılığı (Mikro)',
  bankAccountColumn: 'Banka hesabımız',
  endorseeColumn: 'Ciro edilen',
  stateColumn: 'Durum',
  blockColumn: 'Engel',
  selectColumn: 'Seç',
  actionColumn: 'İşlem',
  noBlock: 'Engel yok (sırasını bekliyor)',
  none: '—',
  queueTitle: 'Çek/senet açılış dosyaları',
  queueEmpty: 'Onay bekleyen veya uygulanmış çek/senet açılış dosyası yok.',
  reviewAction: 'İncele',
  approveAction: 'Dosyayı onayla',
  rejectAction: 'Dosyayı reddet',
  continueAction: 'Uygulamayı sürdür',
  deciding: 'Gönderiliyor…',
  rejectReasonLabel: 'Ret gerekçesi (ret için zorunlu)',
  rejectNeedsReason: 'Ret için gerekçe yazın.',
  approvedResult: (applied: number, total: number) => `Dosya onaylandı: ${applied} / ${total} çek/senet kaydedildi.`,
  rejectedResult: 'Dosya reddedildi; satırlar serbest bırakıldı.',
  reversedResult: (reversed: number) => `${reversed} çek/senet ters kaydedildi.`,
  decisionReplay: '(Bu istek daha önce yapılmıştı; ilk cevap gösteriliyor.)',
  incompleteTitle: 'Uygulama tamamlanmadı',
  incompleteDetail: (applied: number, excluded: number, lineCount: number) => `${lineCount} satırdan ${applied} çek/senet kaydedildi, ${excluded} satır çıkarıldı. Engelli satırları gerekçeyle çıkarın veya uygulamayı sürdürün.`,
  refusedLinesTitle: 'Reddedilen satırlar',
  pendingTitle: 'Bekleyen satırlar',
  pendingIntro: 'Yalnız şu an engelli satırlar çıkarılabilir; çıkarılan satır düzeltilmiş bir dosyayla yeniden gelebilir.',
  pendingEmpty: 'Bekleyen satır yok.',
  excludeReasonLabel: 'Çıkarma gerekçesi',
  excludeAction: 'Seçili satırları çıkar',
  excludeNeedsSelection: 'Engelli en az bir satır seçin ve gerekçe yazın.',
  reverseTitle: 'Yanlış yüklenen çek/senedi ters kaydet',
  reverseIntro: 'Açılıştan beri hiçbir işlem görmemiş kayıtlı çek/senetler ters kaydedilir (silinmez); çek/senet no serbest kalır ve düzeltilmiş dosyayla yeniden yüklenebilir. Dosyayı hazırlayan kişi ters kayıt yapamaz; açılış dönemi açık olmalıdır.',
  reverseReasonLabel: 'Ters kayıt gerekçesi',
  reverseAction: 'Seçili çek/senetleri ters kaydet',
  reverseNeedsSelection: 'Kaydedilmiş en az bir satır seçin ve gerekçe yazın.',
  selectLine: (line: number) => `Satır ${line}`,
  linesTitle: 'Dosyanın satırları',
  linesEmpty: 'Bu sayfada satır yok.',
  previousPage: 'Önceki sayfa',
  nextPage: 'Sonraki sayfa',
  pageSummary: (from: number, to: number, total: number) => `${from}–${to} / ${total}`,
  subjectQueue: 'çek/senet açılış dosyaları',
  subjectBatch: 'çek/senet açılış dosyası',
  subjectLines: 'dosya satırları',
  subjectPending: 'bekleyen satırlar',
  approveReasonLabel: 'Gerekçe (ret için ve ek partinin onayı için zorunlu)',
  awaitingResult: 'Dosya onaylandı ama açılış fişinin dönemi kapalı: hiçbir çek/senet yazılmadı, parti dönem kararı bekliyor.',
} as const

export const INSTRUMENT_OPENING_DIRECTION_TEXT: Readonly<Record<InstrumentOpeningDirection, string>> = {
  Received: 'Alınan (müşteri)',
  Given: 'Verilen (kendi)',
}

export const INSTRUMENT_OPENING_KIND_TEXT: Readonly<Record<InstrumentOpeningKind, string>> = {
  Cheque: 'Çek',
  Note: 'Senet',
}

export const INSTRUMENT_OPENING_INSTRUMENT_STATUS_TEXT: Readonly<Record<InstrumentOpeningStatus, string>> = {
  InPortfolio: 'Portföyde',
  AtBank: 'Bankada (tahsilde)',
  Endorsed: 'Ciro edildi',
  Bounced: 'Karşılıksız',
  Protested: 'Protestolu',
  Issued: 'Verildi',
}

export const INSTRUMENT_OPENING_STATUS_TEXT: Readonly<Record<InstrumentOpeningBatchStatus, string>> = {
  Submitted: 'Onay bekliyor',
  Approved: 'Onaylandı',
  Rejected: 'Reddedildi',
  AwaitingPeriodDecision: 'Dönem kararı bekliyor',
}

export const INSTRUMENT_OPENING_LINE_STATE_TEXT: Readonly<Record<InstrumentOpeningLineState, string>> = {
  Pending: 'Bekliyor',
  Applied: 'Çek/senet kaydedildi',
  Excluded: 'Çıkarıldı',
  Released: 'Serbest (dosya reddedildi)',
  Reversed: 'Ters kaydedildi',
  AwaitingPeriodDecision: 'Dönem kararı bekliyor',
}

const FIELD_TEXT: Readonly<Record<string, string>> = {
  sourceSystem: 'Kaynak sistem',
  sourceId: 'Kaynak kimliği',
  direction: 'Yön',
  instrumentKind: 'Tür',
  status: 'Açılış durumu',
  serialNumber: 'Çek/senet no',
  drawer: 'Keşideci',
  bankName: 'Banka',
  branchName: 'Şube',
  partyCode: 'Cari kodu',
  issuedOrReceivedOn: 'Alış / veriliş tarihi',
  asOfDate: 'Açılış tarihi',
  dueOn: 'Vade',
  ledgerOn: 'Defter günü',
  currencyCode: 'Para birimi',
  amount: 'Tutar',
  kur: 'Kur',
  tlKarsiligi: 'TL karşılığı',
  collectionBankAccountCode: 'Tahsil banka hesabı kodu',
  endorseePartyCode: 'Ciro edilen cari',
  ownBankAccountCode: 'Banka hesabımızın kodu',
  lineNumbers: 'Satır',
  '*': 'Satır',
}

/** Every line issue and warning code of `FinanceInstrumentOpeningBatchCodesV1`. */
const ISSUE_TEXT: Readonly<Record<string, string>> = {
  ...OPENING_LEDGER_WAITING_TEXT,
  required: 'Zorunlu alan boş.',
  too_long: 'Değer çok uzun veya geçersiz karakter içeriyor.',
  source_system_not_ascii: 'Kaynak sistem adında Türkçe harf olamaz (ör. MİKRO değil, MIKRO yazın).',
  value_invalid: 'Değer listede yok.',
  duplicate_in_file: 'Aynı kaynak kaydı dosyada birden çok satırda.',
  source_already_loaded: 'Bu kaynak kaydı daha önce yüklenmiş.',
  date_invalid: 'Tarih YYYY-AA-GG biçiminde gerçek bir gün olmalı.',
  amount_invalid: 'Tutar pozitif, nokta ayıraçlı bir sayı olmalı.',
  amount_ambiguous: NUMBER_ENTRY_TEXT.ambiguous,
  lira_value_not_allowed: 'TL çek/senette kur ve TL karşılığı boş bırakılır.',
  status_not_allowed: 'Durum bu yöne ve türe uymuyor (karşılıksız yalnız alınan çek, protestolu yalnız alınan senet; verilen yalnız Issued).',
  field_not_allowed: 'Bu kolon bu yönde veya durumda boş bırakılır.',
  date_after_opening: 'Alış / veriliş tarihi açılış tarihinden sonra.',
  party_unknown: 'Bu kodla bu şirkette bir cari bulunamadı.',
  party_ambiguous: 'Kod birden çok cariye düşüyor.',
  party_inactive: 'Cari pasif.',
  account_inactive: 'Carinin bu şirketteki hesabı pasif.',
  party_role_missing: 'Cari bu rolde değil (alınan çek/senette müşteri, verilende ve ciro edilende tedarikçi olmalı).',
  endorsee_same_account: 'Ciro edilen cari, çekin müşterisiyle aynı hesap.',
  currency_unknown: 'Para birimi Ayarlar\'da tanımlı değil.',
  currency_ambiguous: 'Para birimi kodu birden çok para birimine düşüyor.',
  money_profile_unavailable: 'Para biriminin açılış tarihinde geçerli bir para profili yok (Ayarlar).',
  amount_scale_invalid: 'Tutarın ondalık hanesi para profilinin izin verdiğinden fazla (yuvarlanmaz).',
  bank_account_unknown: 'Bu kodla onaylı bir banka hesabı yok.',
  bank_account_ineligible: 'Banka hesabı para hareketine açık değil, IBAN\'ı yok veya para birimi farklı.',
  serial_duplicate_in_file: 'Aynı çek/senet dosyada birden çok satırda.',
  serial_in_use: 'Bu çek/senet ERP\'de zaten kayıtlı.',
  serial_in_open_batch: 'Bu çek/senet onay bekleyen veya onaylanmış başka bir dosyada.',
  as_of_date_mismatch: 'Açılış tarihi dosyanın açılış tarihinden (ilk satır) farklı; bir dosyada tek kesim tarihi olur.',
  line_not_pending: 'Satır bekleyen satır değil.',
  line_not_blocked: 'Satırı şu an engelleyen bir şey yok.',
  line_not_applied: 'Satırın çek/senedi kaydedilmemiş veya zaten ters kaydedilmiş.',
  instrument_moved: 'Çek/senet açılıştan sonra işlem görmüş; ters kayıt yapılamaz (kendi ters işlemiyle geri alınır).',
  due_before_opening: 'Vade açılış tarihinden önce (vadesi geçmiş).',
  matched_by_sales_code: 'Cari, Mikro satış koduyla eşleşti.',
  matched_by_purchase_code: 'Cari, Mikro alış koduyla eşleşti.',
  functional_amount_differs: 'Mikro TL karşılığı ERP hesabından farklı (tutar × kur, kuruşa yarım yukarı); yalnız karşılaştırma içindir.',
  // kural + YOL-D264: the late (ek) batch line codes, shared with the open item batch.
  ...LATE_TRANSFER_ISSUE_TEXT,
}

/** Every batch-level problem code of `FinanceInstrumentOpeningBatchCodesV1`. */
const PROBLEM_TEXT: Readonly<Record<string, string>> = {
  instrument_opening_batch_file_invalid: 'Dosya okunamadı (UTF-8 CSV olmalı, her satırda 20 kolon).',
  instrument_opening_batch_header_invalid: 'Başlık satırı şablon v2 ile birebir aynı değil (20 kolon).',
  instrument_opening_batch_too_large: 'Dosya çok büyük.',
  instrument_opening_batch_empty: 'Dosyada satır yok.',
  instrument_opening_batch_has_issues: 'Dosyada engelleyen sorunlar var.',
  instrument_opening_batch_hash_mismatch: 'Dosya önizlemeden sonra değişti; yeniden önizleyin.',
  instrument_opening_batch_not_found: 'Dosya bulunamadı.',
  instrument_opening_batch_version_conflict: 'Dosya bu arada değişti; yeniden açın.',
  instrument_opening_batch_already_decided: 'Dosya için karar zaten verilmiş.',
  instrument_opening_batch_self_decision: 'Dosyayı hazırlayan kişi karar veremez ve ters kayıt yapamaz.',
  instrument_opening_batch_reason_required: 'Gerekçe zorunlu.',
  instrument_opening_batch_idempotency_conflict: 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi.',
  instrument_opening_batch_page_invalid: 'Sayfa geçersiz.',
  instrument_opening_batch_validation_failed: 'İstek geçersiz.',
  instrument_opening_batch_source_already_loaded: 'Bu kayıtlardan biri başka bir dosyada; yeniden önizleyin.',
  instrument_opening_batch_stale: 'Onaydan önceki kontrol bazı satırları reddetti; hiçbir şey değişmedi.',
  instrument_opening_batch_apply_refused: 'Onay verildi ama bazı satırlar yazılamadı; bekleyen satırlara bakın.',
  instrument_opening_batch_not_incomplete: 'Dosya bu işlem için uygun değil (uygulanacak satırı kalmadı veya onaylanmamış).',
  instrument_opening_batch_lines_required: 'En az bir satır seçin.',
  instrument_opening_batch_lines_invalid: 'Seçilen satırların bazıları bu işleme uygun değil.',
  instrument_opening_batch_period_not_open: 'Açılış dönemi açık değil; dosya gönderilemez, onaylanamaz ve ters kaydedilemez.',
  instrument_opening_batch_owner_unavailable: 'Hizmet şu an kullanılamıyor; biraz sonra yeniden deneyin.',
  instrument_opening_batch_permission_unregistered: 'Hizmet şu an kullanılamıyor; biraz sonra yeniden deneyin.',
  instrument_opening_batch_late_gate_unavailable: 'Açılış fişinin durumu okunamadı; bunun geç (ek) parti olup olmadığı bilinmiyor. Hiçbir şey kaydedilmedi.',
  instrument_opening_batch_late_last_day_unavailable: 'Geç devir son günü Ayarlar\'dan okunamadı; ek parti onaylanamaz.',
  instrument_opening_batch_late_reason_required: 'Bu dosya açılış fişinden sonra gelen ek parti; onay için gerekçe zorunlu.',
  instrument_opening_batch_period_decision_pending: 'Açılış fişinin dönemi hâlâ kapalı; parti dönem kararı bekliyor.',
}

export function instrumentOpeningFieldText(field: string): string {
  return FIELD_TEXT[field] ?? field
}

export function instrumentOpeningIssueText(code: string): string {
  return ISSUE_TEXT[code] ?? PROBLEM_TEXT[code] ?? code
}

export function instrumentOpeningProblemText(status: number, code: string | null): string {
  if (code !== null && PROBLEM_TEXT[code] !== undefined) return PROBLEM_TEXT[code]
  if (status === 401) return 'Oturum sona erdi; yeniden giriş yapın.'
  if (status === 403) return 'Bu işlem için yetkiniz yok.'
  if (status === 404) return 'Dosya bulunamadı.'
  if (status === 409) return 'Dosya bu arada değişti; yeniden açın.'
  if (status === 415) return 'İstek biçimi desteklenmiyor.'
  if (status === 422) return 'Dosyada engelleyen sorunlar var.'
  return 'İstek reddedildi.'
}

/** Test seam: every code the panel maps, so a test can prove the C# code list is covered. */
export const INSTRUMENT_OPENING_MAPPED_CODES: readonly string[] = [...Object.keys(ISSUE_TEXT), ...Object.keys(PROBLEM_TEXT)]
