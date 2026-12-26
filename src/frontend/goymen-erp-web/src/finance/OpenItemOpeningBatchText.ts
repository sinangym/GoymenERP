/** P2-e: Turkish texts of the open receivables/payables opening batch panel (the server's codes are mapped here). */

import type {
  OpenItemOpeningBatchStatus,
  OpenItemOpeningItemKind,
  OpenItemOpeningLineState,
  OpenItemOpeningTemplateKind,
} from './OpenItemOpeningBatchContract'
import { NUMBER_ENTRY_TEXT } from '../shared/number/numberEntryText'
import { LATE_TRANSFER_ISSUE_TEXT } from './OpeningLateTransferText'
import { OPENING_LEDGER_WAITING_TEXT } from './OpeningLateLedgerText'

export const OPEN_ITEM_OPENING_TEXT = {
  title: 'Açılış açık kalem dosyası',
  intro: 'Açık alacaklar (120) ve açık borçlar (320) açılışta belge belge tek dosyayla yüklenir: hazırlayan şablonu seçer, dosyayı önizler ve gönderir; başka bir yetkili dosyanın tamamını onaylar veya reddeder. Onay her satır için kendi para biriminde bir açık kalem yazar; para hareketi ve muhasebe kaydı oluşmaz.',
  uploadTitle: 'Dosya yükle',
  templateLabel: 'Şablon',
  fileLabel: 'Açık kalem dosyası (CSV, 12 kolon)',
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
  totalsTitle: 'Kalem türü ve para birimine göre toplam açık tutar',
  templateKindLabel: 'Şablon',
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
  appliedLabel: 'Yazılan açık kalem',
  excludedLabel: 'Çıkarılan satır',
  applyFailureLabel: 'Uygulama durdu',
  itemKindColumn: 'Kalem türü',
  currencyColumn: 'Para birimi',
  totalColumn: 'Toplam açık tutar',
  lineColumn: 'Satır',
  fieldColumn: 'Kolon',
  reasonColumn: 'Neden',
  warningColumn: 'Uyarı',
  sourceColumn: 'Kaynak',
  writtenCodeColumn: 'Dosyadaki kod',
  partyColumn: 'Cari',
  legalNameColumn: 'Unvan',
  documentColumn: 'Belge no',
  documentDateColumn: 'Belge tarihi',
  dueOnColumn: 'Vade',
  originalColumn: 'Belge tutarı',
  outstandingColumn: 'Açık tutar',
  exchangeRateColumn: 'Fatura kuru',
  functionalColumn: 'TL karşılığı (ERP)',
  mikroFunctionalColumn: 'TL karşılığı (Mikro)',
  stateColumn: 'Durum',
  blockColumn: 'Engel',
  selectColumn: 'Seç',
  actionColumn: 'İşlem',
  noBlock: 'Engel yok (sırasını bekliyor)',
  none: '—',
  queueTitle: 'Onay bekleyen açık kalem dosyaları',
  queueEmpty: 'Onay bekleyen açık kalem dosyası yok.',
  reviewAction: 'İncele',
  approveAction: 'Dosyayı onayla',
  rejectAction: 'Dosyayı reddet',
  continueAction: 'Uygulamayı sürdür',
  deciding: 'Gönderiliyor…',
  rejectReasonLabel: 'Ret gerekçesi (ret için zorunlu)',
  rejectNeedsReason: 'Ret için gerekçe yazın.',
  approvedResult: (applied: number, total: number) => `Dosya onaylandı: ${applied} / ${total} açık kalem yazıldı.`,
  rejectedResult: 'Dosya reddedildi; satırlar serbest bırakıldı.',
  decisionReplay: '(Bu karar daha önce verilmişti; ilk cevap gösteriliyor.)',
  incompleteTitle: 'Uygulama tamamlanmadı',
  incompleteDetail: (applied: number, excluded: number, lineCount: number) => `${lineCount} satırdan ${applied} açık kalem yazıldı, ${excluded} satır çıkarıldı. Engelli satırları gerekçeyle çıkarın veya uygulamayı sürdürün.`,
  refusedLinesTitle: 'Reddedilen satırlar',
  pendingTitle: 'Bekleyen satırlar',
  pendingIntro: 'Yalnız şu an engelli satırlar çıkarılabilir; çıkarılan satır düzeltilmiş bir dosyayla yeniden gelebilir.',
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
  subjectQueue: 'onay kuyruğu',
  subjectBatch: 'açık kalem dosyası',
  subjectLines: 'dosya satırları',
  subjectPending: 'bekleyen satırlar',
  approveReasonLabel: 'Gerekçe (ret için ve ek partinin onayı için zorunlu)',
  lateApproveNeedsReason: 'Bu dosya ek parti; onay için gerekçe yazın.',
  awaitingResult: 'Dosya onaylandı ama açılış fişinin dönemi kapalı: hiçbir açık kalem yazılmadı, parti dönem kararı bekliyor.',
  completionsTitle: 'Eksik kısmı tamamlayan ek satırlar',
  // ASSUMPTION-GECDEVIR-3: amounts are the server's exact texts, only regrouped (formatDecimalTextTr).
  ackNeedsAll: 'Onaydan önce her tamamlama satırının beyan çelişkisini ayrı ayrı işaretleyin.',
} as const

/** kural: the completion line texts (the five numbers come from the server; nothing is computed on the screen). */
export const OPEN_ITEM_OPENING_COMPLETION_TEXT = {
  title: (line: number, document: string) => `Satır ${line}: ${document} belgesinin eksik kısmı (geç devir tamamlaması)`,
  documentAmount: 'Belge tutarı',
  paidBeforeCutoff: 'Kesimden önce ödenen (beyan)',
  openingOpenAmount: 'Açılıştaki açık tutar',
  amountToAdd: 'Eklenecek tutar',
  resultingTotal: 'Sonuç toplam borç/alacak (açılış + eklenen)',
  openingOpenToday: 'Açılış kaleminde bugün açık kalan',
  evidence: 'Ödeme beyanının kanıtı',
  contradiction: (implied: string, declared: string, currency: string) =>
    `Açılış kaydına göre ${implied} ${currency} ödenmiş görünüyor, beyan ${declared} ${currency}. Satır yalnız bir kez gelir; kalan kısım sonradan eklenemez.`,
  acknowledgeTitle: 'Tamamlama satırlarının beyan çelişkisi',
  acknowledgeIntro: 'Her tamamlama satırının beyanı açılış kaydıyla çelişir. Onaylamak için her satırı ayrı ayrı işaretleyin; işaretleriniz denetim kaydına yazılır.',
  acknowledgeLine: (line: number) => `Satır ${line}: çelişkiyi gördüm, eklenecek tutarı kabul ediyorum`,
  subject: 'tamamlama satırları',
} as const

export const OPEN_ITEM_OPENING_TEMPLATE_TEXT: Readonly<Record<OpenItemOpeningTemplateKind, string>> = {
  receivables: 'Açık alacaklar (120)',
  payables: 'Açık borçlar (320)',
}

export const OPEN_ITEM_OPENING_ITEM_KIND_TEXT: Readonly<Record<OpenItemOpeningItemKind, string>> = {
  Fatura: 'Fatura',
  Avans: 'Avans',
  FazlaOdeme: 'Fazla ödeme',
  // P2-e3 (YOL-D115): a cheque dishonoured / note protested before the opening, still on hand.
  KarsiliksizEvrak: 'Karşılıksız evrak',
}

export const OPEN_ITEM_OPENING_STATUS_TEXT: Readonly<Record<OpenItemOpeningBatchStatus, string>> = {
  Submitted: 'Onay bekliyor',
  Approved: 'Onaylandı',
  Rejected: 'Reddedildi',
  AwaitingPeriodDecision: 'Dönem kararı bekliyor',
}

export const OPEN_ITEM_OPENING_LINE_STATE_TEXT: Readonly<Record<OpenItemOpeningLineState, string>> = {
  Pending: 'Bekliyor',
  Applied: 'Açık kalem yazıldı',
  Excluded: 'Çıkarıldı',
  Released: 'Serbest (dosya reddedildi)',
  AwaitingPeriodDecision: 'Dönem kararı bekliyor',
}

const FIELD_TEXT: Readonly<Record<string, string>> = {
  sourceSystem: 'Kaynak sistem',
  sourceId: 'Kaynak kimliği',
  partyCode: 'Cari kodu',
  kalemTuru: 'Kalem türü',
  documentNumber: 'Belge no',
  documentDate: 'Belge tarihi',
  dueOn: 'Vade',
  ledgerOn: 'Defter günü',
  currencyCode: 'Para birimi',
  originalAmount: 'Belge tutarı',
  outstandingAmount: 'Açık tutar',
  faturaKuru: 'Fatura kuru',
  tlKarsiligi: 'TL karşılığı',
  lineNumbers: 'Satır',
  '*': 'Satır',
}

/** Every line issue and warning code of `FinanceOpenItemOpeningBatchCodesV1`. */
const ISSUE_TEXT: Readonly<Record<string, string>> = {
  ...OPENING_LEDGER_WAITING_TEXT,
  required: 'Zorunlu alan boş.',
  too_long: 'Değer çok uzun veya geçersiz karakter içeriyor.',
  source_system_not_ascii: 'Kaynak sistem adında Türkçe harf olamaz (ör. MİKRO değil, MIKRO yazın).',
  value_invalid: 'Değer listede yok (Fatura, Avans, FazlaOdeme veya KarsiliksizEvrak).',
  item_kind_not_in_template: 'Bu kalem türü bu dosyada kullanılamaz (KarsiliksizEvrak yalnız açık alacak dosyasında).',
  duplicate_in_file: 'Aynı kaynak kaydı dosyada birden çok satırda.',
  source_already_loaded: 'Bu kaynak kaydı daha önce yüklenmiş.',
  date_invalid: 'Tarih YYYY-AA-GG biçiminde gerçek bir gün olmalı.',
  amount_invalid: 'Tutar pozitif, en çok 2 ondalıklı, nokta ayıraçlı sayı olmalı.',
  amount_ambiguous: NUMBER_ENTRY_TEXT.ambiguous,
  outstanding_above_original: 'Açık tutar belge tutarından büyük.',
  party_unknown: 'Bu kodla bu şirkette bir cari bulunamadı.',
  party_ambiguous: 'Kod birden çok cariye düşüyor.',
  party_inactive: 'Cari pasif.',
  account_inactive: 'Carinin bu şirketteki hesabı pasif.',
  party_role_missing: 'Cari bu şirkette bu şablonun rolünde değil (alacaklarda müşteri, borçlarda tedarikçi olmalı).',
  currency_unknown: 'Para birimi Ayarlar\'da tanımlı değil.',
  currency_ambiguous: 'Para birimi kodu birden çok para birimine düşüyor.',
  document_duplicate_in_file: 'Aynı cari, kalem türü ve belge no dosyada birden çok satırda.',
  document_in_open_batch: 'Bu cari, kalem türü ve belge no onay bekleyen veya onaylanmış başka bir dosyada.',
  document_on_other_party_in_file: 'Bu satış faturası numarası başka bir caride de var. Hangisi doğruysa onu bırakın.',
  document_on_other_party_in_open_batch: 'Bu satış faturası numarası, daha önce yüklenen bir açılış dosyasında başka bir caride var. Hangisi doğruysa onu bırakın.',
  document_lock_unavailable: 'Aynı belge şu anda başka bir işlemde kaydediliyor; satır yazılmadı, bekliyor. Biraz sonra uygulamayı sürdürün.',
  document_admitted_in_erp: 'Bu numaralı fatura ERP\'de zaten kayıtlı (satış faturası başka bir caride de olabilir); açılışa ikinci kez alınmaz.',
  document_after_opening_cutoff: 'Belge tarihi açılış kesim tarihinden sonra; bu fatura ERP\'ye satış veya alış faturası olarak girer, açılışa alınmaz.',
  document_review_required: 'ERP\'de aynı cari ve tutarda, aynı tarihli veya tarihi bilinmeyen bir fatura var; aynı belge olup olmadığı kontrol edilmeli.',
  party_opening_balance_exists: 'Carinin bu para biriminde açılış bakiyesi var; açılış ya bakiye ya açık kalem olarak bir kez yazılır.',
  line_not_pending: 'Satır bekleyen satır değil.',
  line_not_blocked: 'Satırı şu an engelleyen bir şey yok.',
  due_before_document: 'Vade belge tarihinden önce.',
  matched_by_sales_code: 'Cari, Mikro satış koduyla eşleşti.',
  matched_by_purchase_code: 'Cari, Mikro alış koduyla eşleşti.',
  due_on_advance: 'Avans veya fazla ödeme satırında vade var; yazıldığı gibi tutulur.',
  opening_instrument_not_found: 'Bu carinin bu numarada açılışta yüklenmiş karşılıksız çeki / protestolu senedi yok (önce çek/senet dosyası yüklenmeli); satır yüklenir, açılış mutabakatında listelenir.',
  opening_instrument_mismatch: 'Bu numaradaki açılış karşılıksız çeki / protestolu senedinin tutarı belge tutarından veya para birimi farklı; satır yüklenir ama evrakla eşleşmez (tahsilat evrakın riskini düşürmez), açılış mutabakatında listelenir.',
  lira_value_not_allowed: 'TL kalemde fatura kuru ve TL karşılığı boş bırakılır.',
  functional_amount_differs: 'Mikro TL karşılığı ERP hesabından farklı; ERP değeri (açık tutar × fatura kuru, kuruşa yarım yukarı) kaydedilir.',
  // kural + YOL-D264: the late (ek) batch line codes, shared with the cheque/note batch.
  ...LATE_TRANSFER_ISSUE_TEXT,
}

/** Every batch-level problem code of `FinanceOpenItemOpeningBatchCodesV1`. */
const PROBLEM_TEXT: Readonly<Record<string, string>> = {
  open_item_opening_batch_file_invalid: 'Dosya okunamadı (UTF-8 CSV olmalı, her satırda 12 kolon).',
  open_item_opening_batch_header_invalid: 'Başlık satırı şablonla birebir aynı değil (12 kolon).',
  open_item_opening_batch_kind_invalid: 'Şablon geçersiz (açık alacaklar veya açık borçlar).',
  open_item_opening_batch_too_large: 'Dosya çok büyük.',
  open_item_opening_batch_empty: 'Dosyada satır yok.',
  open_item_opening_batch_has_issues: 'Dosyada engelleyen sorunlar var.',
  open_item_opening_batch_hash_mismatch: 'Dosya önizlemeden sonra değişti; yeniden önizleyin.',
  open_item_opening_batch_not_found: 'Dosya bulunamadı.',
  open_item_opening_batch_version_conflict: 'Dosya bu arada değişti; yeniden açın.',
  open_item_opening_batch_already_decided: 'Dosya için karar zaten verilmiş.',
  open_item_opening_batch_self_decision: 'Dosyayı hazırlayan kişi karar veremez.',
  open_item_opening_batch_reason_required: 'Gerekçe zorunlu.',
  open_item_opening_batch_idempotency_conflict: 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi.',
  open_item_opening_batch_page_invalid: 'Sayfa geçersiz.',
  open_item_opening_batch_validation_failed: 'İstek geçersiz.',
  open_item_opening_batch_source_already_loaded: 'Bu kayıtlardan biri başka bir dosyada; yeniden önizleyin.',
  open_item_opening_batch_stale: 'Onaydan önceki kontrol bazı satırları reddetti; hiçbir şey değişmedi.',
  open_item_opening_batch_apply_refused: 'Onay verildi ama bazı satırlar yazılamadı; bekleyen satırlara bakın.',
  open_item_opening_batch_not_incomplete: 'Dosyanın uygulanacak satırı kalmadı.',
  open_item_opening_batch_lines_required: 'En az bir satır seçin.',
  open_item_opening_batch_lines_invalid: 'Seçilen satırların bazıları çıkarılamaz.',
  open_item_opening_batch_period_not_open: 'Açılış dönemi açık değil; dosya gönderilemez ve onaylanamaz.',
  open_item_opening_batch_owner_unavailable: 'Hizmet şu an kullanılamıyor; biraz sonra yeniden deneyin.',
  open_item_opening_batch_permission_unregistered: 'Hizmet şu an kullanılamıyor; biraz sonra yeniden deneyin.',
  open_item_opening_batch_late_gate_unavailable: 'Açılış fişinin durumu okunamadı; bunun geç (ek) parti olup olmadığı bilinmiyor. Hiçbir şey kaydedilmedi.',
  open_item_opening_batch_late_last_day_unavailable: 'Geç devir son günü Ayarlar\'dan okunamadı; ek parti onaylanamaz.',
  open_item_opening_batch_late_reason_required: 'Bu dosya açılış fişinden sonra gelen ek parti; onay için gerekçe zorunlu.',
  open_item_opening_batch_completion_acknowledgement_required: 'Her tamamlama satırının beyan çelişkisini ayrı ayrı işaretlemeden parti onaylanamaz; hiçbir şey kaydedilmedi.',
  open_item_opening_batch_completion_acknowledgement_invalid: 'İşaretlenen satırlardan biri bu partinin tamamlama satırı değil veya iki kez işaretlenmiş; hiçbir şey kaydedilmedi.',
  open_item_opening_batch_period_decision_pending: 'Açılış fişinin dönemi hâlâ kapalı; parti dönem kararı bekliyor.',
}

export function openItemOpeningFieldText(field: string): string {
  return FIELD_TEXT[field] ?? field
}

export function openItemOpeningIssueText(code: string): string {
  return ISSUE_TEXT[code] ?? PROBLEM_TEXT[code] ?? code
}

/** The issue's sentence; a sales number written on two customers names the other customer and line. */
export function openItemOpeningIssueSentence(issue: {
  readonly code: string; readonly otherLineNumber: number | null; readonly otherParty: string | null
}): string {
  if (issue.otherLineNumber === null || issue.otherParty === null) return openItemOpeningIssueText(issue.code)
  if (issue.code === 'document_on_other_party_in_file')
    return `Bu satış faturası numarası ${issue.otherParty} carisinde de var (satır ${issue.otherLineNumber}). Hangisi doğruysa onu bırakın.`
  if (issue.code === 'document_on_other_party_in_open_batch')
    return `Bu satış faturası numarası ${issue.otherParty} carisinde de var (daha önce yüklenen dosyanın ${issue.otherLineNumber}. satırı). ` +
      'Hangisi doğruysa onu bırakın.'
  return openItemOpeningIssueText(issue.code)
}

export function openItemOpeningProblemText(status: number, code: string | null): string {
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
/**
 * YOL-D259: Finance's refusal of an invoice admission against the opening cut-off, for any screen that shows the reason Sales
 * or Purchasing received.
 */
export const INVOICE_OPENING_CUTOFF_TEXT: Readonly<Record<string, string>> = {
  finance_invoice_opening_cutoff_not_configured: 'Açılış kesim tarihi onaylanmadı.',
  finance_invoice_opening_cutoff_unavailable: 'Açılış kesim tarihi şu an okunamıyor; biraz sonra yeniden deneyin.',
  finance_invoice_date_required_for_opening_cutoff: 'Fatura tarihi olmadan açılış kesim tarihiyle karşılaştırılamaz.',
  finance_invoice_in_opening: 'Bu fatura açılış açık kalemlerinde var; ikinci kez alınmaz.',
  finance_invoice_before_opening_cutoff: 'Fatura tarihi açılış kesim tarihinde veya öncesinde; eksik açık kısmı geç açılış dosyasıyla girilir.',
}

export const OPEN_ITEM_OPENING_MAPPED_CODES: readonly string[] = [...Object.keys(ISSUE_TEXT), ...Object.keys(PROBLEM_TEXT)]
