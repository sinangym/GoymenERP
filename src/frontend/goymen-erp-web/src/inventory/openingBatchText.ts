import type { OpeningBatchStatus } from './openingBatchContract'
import { NUMBER_ENTRY_TEXT } from '../shared/number/numberEntryText'

/** P2-b (YOL-D51, YOL-D54): Turkish texts of the opening batch screens; the server's closed codes map to these. */
export const OPENING_BATCH_TEXT = {
  eyebrow: 'İlk stok',
  uploadTitle: 'Toplu açılış stoku (dosyadan)',
  uploadIntro: 'ERP açılış şablonundaki (stock-opening-count) CSV dosyasını seçin. Önizleme hiçbir şey yazmaz; '
    + 'sorunsuz dosya gönderildikten sonra başka bir yetkili kişi dosyanın tamamını onaylar veya reddeder.',
  fileLabel: 'Açılış sayım dosyası (CSV)',
  countedOnLabel: 'Sayım tarihi',
  previewAction: 'Önizle',
  previewing: 'Dosya denetleniyor…',
  submitAction: 'Onaya gönder',
  submitting: 'Gönderiliyor…',
  resendAction: 'Yeniden gönder',
  previewTitle: 'Önizleme',
  linesLabel: 'Satır',
  totalKgLabel: 'Toplam kg',
  hashLabel: 'İçerik özeti (SHA-256)',
  locationsTitle: 'Lokasyon toplamları',
  locationColumn: 'Lokasyon',
  piecesColumn: 'Parça',
  kgColumn: 'Kg',
  issuesTitle: 'Düzeltilmesi gereken satırlar',
  noIssues: 'Sorun yok; dosya onaya gönderilebilir.',
  lineColumn: 'Satır',
  fieldColumn: 'Alan',
  reasonColumn: 'Sorun',
  submittedTitle: 'Dosya onaya gönderildi',
  submittedReplay: 'Bu dosya daha önce gönderilmişti; ikinci kez kaydedilmedi, kayıtlı parti gösteriliyor.',
  openBatch: 'Parti durumunu aç',
  homeLink: '← Açılış stokları',
  fileTooLarge: 'Dosya 8 MB sınırını aşıyor.',
  fileUnreadable: 'Dosya okunamadı; yeniden seçin.',
  fileRequired: 'Bir dosya ve geçerli bir sayım tarihi seçin.',
  fileChanged: 'Dosya veya tarih önizlemeden sonra değişti; yeniden önizleyin.',
  statusTitle: 'Açılış partisi',
  statusLabel: 'Durum',
  fileNameLabel: 'Dosya',
  submittedByLabel: 'Gönderen',
  submittedAtLabel: 'Gönderilme',
  decidedByLabel: 'Karar veren',
  decidedAtLabel: 'Karar zamanı',
  reasonLabel: 'Gerekçe',
  queueTitle: 'Açılış partisi onayları',
  queueIntro: 'Onay bekleyen açılış dosyaları. Kendi gönderdiğiniz dosyaya karar veremezsiniz.',
  queueEmpty: 'Onay bekleyen açılış dosyası yok.',
  reviewAction: 'İncele',
  actionColumn: 'İşlem',
  approveAction: 'Partiyi onayla ve stoka kaydet',
  rejectAction: 'Partiyi reddet',
  rejectReasonLabel: 'Ret gerekçesi',
  deciding: 'Karar kaydediliyor…',
  approvedResult: (recorded: number) => `Parti onaylandı; ${recorded} parça açılış stoku olarak kaydedildi.`,
  rejectedResult: 'Parti reddedildi; stoka hiçbir şey yazılmadı.',
  decisionReplay: 'Bu karar daha önce kaydedilmişti; ikinci kez kaydedilmedi.',
  previewUnknown: 'Dosya denetlenemedi (bağlantı veya sunucu yanıtı). Bu adımda kayıt oluşmaz; “Önizle” düğmesiyle yeniden deneyin.',
  unknownOutcome: 'Sonuç belirsiz (bağlantı veya sunucu yanıtı). Bu ekrandaki “Yeniden gönder” düğmesini kullanın; formu yeniden göndermeyin, sayfayı yenilemeyin. Böylece işlem iki kez kaydedilmez.',
  appliedLabel: 'Kaydedilen parça',
  applyFailureLabel: 'Uygulama durdu',
  incompleteTitle: 'Uygulama tamamlanmadı',
  incompleteDetail: (applied: number, total: number) =>
    `Parti onaylandı ancak ${total} parçanın ${applied} tanesi stoka kaydedildi. Engeli giderip uygulamayı sürdürün ya da engelli satırları gerekçeyle çıkarın.`,
  continueAction: 'Uygulamayı sürdür',
  excludedLabel: 'Çıkarılan satır',
  pendingTitle: 'Kaydedilmemiş satırlar',
  pendingIntro: 'Engeli olan satırı ilgili kaydı açarak giderip uygulamayı sürdürebilir ya da satırı gerekçe yazarak partiden çıkarabilirsiniz. Yalnız engelli satır çıkarılabilir. Çıkarılan satır stoka yazılmaz; düzeltilmiş dosyayla yeniden yüklenebilir.',
  pendingSubject: 'kaydedilmemiş satırlar',
  selectColumn: 'Seç',
  labelCodeColumn: 'Etiket kodu',
  sourceColumn: 'Kaynak',
  blockColumn: 'Engel',
  noBlock: 'Engel görünmüyor (aynı lokasyondaki başka bir satırı bekliyor olabilir; çıkarılamaz).',
  openLabel: 'Kodu tutan etiketi aç',
  selectLine: (line: number) => `Satır ${line} seç`,
  excludeReasonLabel: 'Çıkarma gerekçesi',
  excludeAction: 'Seçili satırları çıkar ve kalanı uygula',
  excludeNeedsSelection: 'Çıkarmak için en az bir satır seçin ve gerekçe yazın.',
  excludedResult: (recorded: number, excluded: number) =>
    `${excluded} satır gerekçeyle çıkarıldı; parti tamamlandı (${recorded} parça stoka kayıtlı).`,
  refusedLinesTitle: 'Engel olan satırlar',
  subjectBatch: 'açılış partisi',
  subjectQueue: 'açılış partisi onayları',
  noCompany: 'Yetkili tek şirket bağlamı seçilmeden açılış stoku kullanılamaz.',
  linesSummary: (lines: number, kg: string) => `${lines} satır · ${kg} kg`,
} as const

export const OPENING_BATCH_STATUS_TEXT: Readonly<Record<OpeningBatchStatus, string>> = {
  Submitted: 'Onay bekliyor',
  Approved: 'Onaylandı',
  Rejected: 'Reddedildi',
}

/** The column names of the template as the user sees them. */
export const OPENING_BATCH_FIELD_TEXT: Readonly<Record<string, string>> = {
  '*': 'Satırın tamamı',
  sourceSystem: 'Kaynak sistem',
  sourceId: 'Kaynak kimliği',
  locationCode: 'Lokasyon kodu',
  labelCode: 'Etiket kodu',
  productCode: 'ERP ürün kodu',
  mikroStockCode: 'Mikro stok kodu',
  heatNumber: 'Döküm no',
  coilNumber: 'Rulo no',
  quantityKg: 'Kg',
  pieceCount: 'Adet',
  weightBasis: 'Tartım esası',
  ownerPartyCode: 'Sahip cari kodu',
  note: 'Not',
  costClass: 'Maliyet sınıfı (150, 151, 152, 153)',
}

/** Per-line reason codes (`InventoryOpeningBatchCodesV1`). */
export const OPENING_BATCH_ISSUE_TEXT: Readonly<Record<string, string>> = {
  inventory_opening_batch_file_invalid: 'Sütun sayısı şablonla uyuşmuyor.',
  required: 'Zorunlu alan boş.',
  too_long: 'Değer çok uzun veya geçersiz karakter içeriyor.',
  source_system_not_ascii: 'Kaynak sistem adında Türkçe harf olamaz (ör. MİKRO değil, MIKRO yazın).',
  duplicate_in_file: 'Dosyada tekrar ediyor.',
  source_already_loaded: 'Bu kaynak kaydı daha önce yüklendi.',
  location_unknown: 'Lokasyon kodu bu şirkette yok.',
  location_inactive: 'Lokasyon pasif.',
  location_external: 'Dış lokasyona açılış stoku yazılamaz.',
  product_unknown: 'ERP ürün kodu tanınmıyor.',
  product_not_eligible: 'Ürün bu tarihte stokta izlenemiyor.',
  label_code_taken: 'Etiket kodu başka bir etikette kullanılıyor.',
  quantity_invalid: 'Kg pozitif ve en çok 3 ondalıklı olmalı.',
  quantity_ambiguous: NUMBER_ENTRY_TEXT.ambiguous,
  piece_count_invalid: 'Adet pozitif tam sayı olmalı.',
  piece_count_required: 'Bu ürün kg ile birlikte adetle de sayılır; adet zorunlu.',
  value_invalid: 'Tartım esası yalnız Weighed (tartıldı) ya da Theoretical (teorik kg) olabilir.',
  cost_class_invalid: 'Maliyet sınıfı 150, 151, 152 ya da 153 olmalı.',
  cost_class_not_ours: 'Emanet stokta maliyet sınıfı yazılmaz.',
  note_required: 'Tartılmamış (teorik kg) etikette not zorunlu.',
  owner_party_unknown: 'Sahip cari kodu bu şirkette bir cari hesabına düşmüyor.',
  owner_party_ambiguous: 'Sahip cari kodu birden çok cari hesabına düşüyor.',
  owner_party_inactive: 'Sahip cari ya da bu şirketteki hesabı pasif.',
  owner_party_role_missing: 'Sahip carinin bu şirketteki hesabı müşteri ya da tedarikçi değil; emanet stok yalnız bu rollerden biri adına açılır.',
  // The opening-count core's refusals while applying an approved batch (a race after the approval's re-validation).
  inventory_location_not_found: 'Lokasyon artık bu şirkette yok.',
  inventory_location_inactive: 'Lokasyon onaydan sonra pasifleşti.',
  inventory_location_external: 'Lokasyon dış lokasyon olarak işaretlendi.',
  inventory_product_ineligible: 'Ürün kartı onaydan sonra değişti veya stokta izlenemiyor.',
  inventory_label_code_taken: 'Etiket kodu onaydan sonra başka bir etikete verildi.',
  inventory_label_conflict: 'Etiket kimliği başka bir kayıtla çakışıyor.',
  inventory_lot_conflict: 'Lot kimliği başka bir kayıtla çakışıyor.',
  inventory_opening_conflict: 'Aynı sayım farklı içerikle kaydedilmiş.',
  inventory_duplicate_source: 'Aynı kaynak hareketi daha önce kaydedilmiş.',
  inventory_label_already_in_stock: 'Etiket zaten stokta.',
  inventory_owner_account_ineligible: 'Sahip carinin bu şirketteki hesabı yok, pasif ya da müşteri/tedarikçi rolü taşımıyor.',
  inventory_owner_context_invalid: 'Emanet stok satırının sahip bilgisi geçersiz.',
  inventory_opening_period_closed: 'Açılış dönemi onaydan sonra kapandı; dönem açılınca uygulamayı sürdürün.',
  line_not_pending: 'Satır kaydedilmiş, çıkarılmış veya partide yok.',
}

/** Whole-request refusal codes (`InventoryOpeningBatchHttpCodesV1`). */
export const OPENING_BATCH_PROBLEM_TEXT: Readonly<Record<string, string>> = {
  inventory_opening_batch_empty: 'Dosya boş veya yalnız başlık satırı içeriyor.',
  inventory_opening_batch_file_invalid: 'Dosya adı, tarih veya CSV biçimi geçersiz.',
  inventory_opening_batch_header_invalid: 'Başlık satırı ERP açılış şablonuyla birebir aynı değil.',
  inventory_opening_batch_too_large: 'Dosya boyut veya satır sınırını aşıyor.',
  inventory_opening_batch_reason_required: 'Ret için gerekçe yazın.',
  inventory_opening_batch_has_issues: 'Dosyada düzeltilmesi gereken satırlar var; hiçbir şey kaydedilmedi.',
  inventory_opening_batch_hash_mismatch: 'Dosya önizlemeden sonra değişti; yeniden önizleyin.',
  inventory_opening_batch_not_found: 'Parti bulunamadı.',
  inventory_opening_batch_version_conflict: 'Parti siz bakarken değişti; listeyi yenileyin.',
  inventory_opening_batch_already_decided: 'Bu partiye zaten karar verilmiş.',
  inventory_opening_batch_self_decision: 'Kendi gönderdiğiniz partiye karar veremezsiniz.',
  inventory_opening_batch_stale: 'Dosya gönderildikten sonra bazı satırlar artık kaydedilemez; partiyi reddedin ve düzeltilmiş dosyayı yükletin.',
  inventory_opening_batch_not_incomplete: 'Bu partinin uygulaması yarım değil; listeyi yenileyin.',
  inventory_opening_batch_lines_required: 'Çıkarmak için en az bir satır seçin.',
  inventory_opening_batch_lines_invalid: 'Seçilen satırlardan bazıları artık kaydedilmemiş durumda değil; listeyi yenileyin.',
  inventory_opening_batch_apply_refused: 'Parti onaylandı ancak stoka kaydedilirken bir lokasyonda engel çıktı; engel giderilince uygulamayı sürdürün.',
  source_already_loaded: 'Dosyadaki bir kaynak kaydı bu arada yüklendi; yeniden önizleyin.',
  idempotency_conflict: 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi. Formu yenileyin.',
  validation_failed: 'İstek biçimi geçersiz.',
  inventory_opening_period_closed: 'Açılış dönemi kapalı; hiçbir şey kaydedilmedi. Dönem Ayarlar’da açılınca yeniden deneyin.',
  inventory_opening_period_unavailable: 'Dönem kaydı girilmemiş ya da açılış dönemi okunamadı; hiçbir şey kaydedilmedi. Açılış dönemini Ayarlar’da kaydettirin.',
}

export function openingBatchIssueText(code: string): string {
  return OPENING_BATCH_ISSUE_TEXT[code] ?? `Tanınmayan sorun kodu: ${code}`
}

export function openingBatchFieldText(field: string): string {
  return OPENING_BATCH_FIELD_TEXT[field] ?? field
}

export function openingBatchProblemText(status: number, code: string | null): string {
  if (status === 401) return 'Oturumunuz sona erdi; yeniden giriş yapın.'
  if (status === 403) return 'Bu işlem için yetkiniz yok.'
  if (code !== null && OPENING_BATCH_PROBLEM_TEXT[code] !== undefined) return OPENING_BATCH_PROBLEM_TEXT[code]
  return `İstek reddedildi (HTTP ${status}${code === null ? '' : `, ${code}`}).`
}
