import type { CariOpeningBatchAction, CariOpeningBatchLineState, CariOpeningBatchStatus, CariOpeningRole } from './openingBatchContract'

/** P2-c (YOL-D51, YOL-D54): Turkish texts of the Cari opening batch screens; the server's closed codes map to these. */
export const CARI_OPENING_TEXT = {
  eyebrow: 'Cari açılışı',
  uploadTitle: 'Cari açılış dosyası',
  uploadIntro: 'ERP açılış şablonundaki (counterparties) CSV dosyasını seçin. Önizleme hiçbir şey yazmaz; aynı vergi kimliğini '
    + 'taşıyan satırlar tek cariye toplanır. Sorunsuz dosya gönderildikten sonra başka bir yetkili kişi dosyanın tamamını onaylar '
    + 'veya reddeder; cari kodlarını ERP verir.',
  fileLabel: 'Cari açılış dosyası (CSV)',
  previewAction: 'Önizle',
  previewing: 'Dosya denetleniyor…',
  submitAction: 'Onaya gönder',
  submitting: 'Gönderiliyor…',
  resendAction: 'Yeniden gönder',
  previewTitle: 'Önizleme',
  linesLabel: 'Satır',
  groupsLabel: 'Cari (vergi kimliği grubu)',
  createLabel: 'Yeni açılacak cari',
  linkLabel: 'Bu şirkete bağlanacak mevcut cari',
  mapLabel: 'Bu şirkette zaten hesabı olan cari',
  warningCountLabel: 'Uyarı',
  hashLabel: 'İçerik özeti (SHA-256)',
  issuesTitle: 'Düzeltilmesi gereken satırlar',
  noIssues: 'Sorun yok; dosya onaya gönderilebilir.',
  warningsTitle: 'Uyarılar (göndermeyi engellemez)',
  lineColumn: 'Satır',
  fieldColumn: 'Alan',
  reasonColumn: 'Sorun',
  warningColumn: 'Uyarı',
  partyColumn: 'Cari kodu',
  submittedTitle: 'Dosya onaya gönderildi',
  submittedReplay: 'Bu dosya daha önce gönderilmişti; ikinci kez kaydedilmedi, kayıtlı parti gösteriliyor.',
  openBatch: 'Parti durumunu aç',
  homeLink: '← Cari açılış dosyası',
  fileTooLarge: 'Dosya 8 MB sınırını aşıyor.',
  fileUnreadable: 'Dosya okunamadı; yeniden seçin.',
  fileRequired: 'Bir dosya seçin.',
  statusTitle: 'Cari açılış partisi',
  statusLabel: 'Durum',
  fileNameLabel: 'Dosya',
  submittedByLabel: 'Gönderen',
  submittedAtLabel: 'Gönderilme',
  decidedByLabel: 'Karar veren',
  decidedAtLabel: 'Karar zamanı',
  reasonLabel: 'Gerekçe',
  appliedLabel: 'Eşlenen satır',
  excludedLabel: 'Çıkarılan satır',
  applyFailureLabel: 'Uygulama durdu',
  queueTitle: 'Cari açılış onayları',
  queueIntro: 'Onay bekleyen cari açılış dosyaları. Kendi gönderdiğiniz dosyaya karar veremezsiniz.',
  queueEmpty: 'Onay bekleyen cari açılış dosyası yok.',
  reviewAction: 'İncele',
  actionColumn: 'İşlem',
  approveAction: 'Partiyi onayla ve carileri aç',
  rejectAction: 'Partiyi reddet',
  rejectReasonLabel: 'Ret gerekçesi',
  deciding: 'Karar kaydediliyor…',
  approvedResult: (applied: number, total: number) => applied === total
    ? `Parti onaylandı; ${applied} satır carilere eşlendi.`
    : `Parti onaylandı; ${total} satırın ${applied} tanesi eşlendi. Kalanı için uygulamayı sürdürün.`,
  rejectedResult: 'Parti reddedildi; hiçbir cari açılmadı ve kaynak kayıtları serbest bırakıldı.',
  excludedResult: (applied: number, excluded: number) =>
    `${excluded} satır gerekçeyle çıkarıldı; ${applied} satır carilere eşli.`,
  decisionReplay: 'Bu karar daha önce kaydedilmişti; ikinci kez kaydedilmedi.',
  previewUnknown: 'Dosya denetlenemedi (bağlantı veya sunucu yanıtı). Bu adımda kayıt oluşmaz; “Önizle” düğmesiyle yeniden deneyin.',
  unknownOutcome: 'Sonuç belirsiz (bağlantı veya sunucu yanıtı). Bu ekrandaki “Yeniden gönder” düğmesini kullanın; formu yeniden göndermeyin, sayfayı yenilemeyin. Böylece işlem iki kez kaydedilmez.',
  incompleteTitle: 'Uygulama tamamlanmadı',
  incompleteDetail: (applied: number, total: number) =>
    `Parti onaylandı; ${total} satırın ${applied} tanesi carilere eşlendi. Uygulamayı sürdürün ya da engelli satırları gerekçeyle çıkarın.`,
  continueAction: 'Uygulamayı sürdür',
  pendingTitle: 'Eşlenmemiş satırlar',
  pendingIntro: 'Engeli olan satırı ilgili cari kartında giderip uygulamayı sürdürebilir ya da satırı gerekçe yazarak partiden '
    + 'çıkarabilirsiniz. Yalnız engelli satır çıkarılabilir. Çıkarılan satır cari açmaz; düzeltilmiş dosyayla yeniden yüklenebilir.',
  pendingSubject: 'eşlenmemiş satırlar',
  selectColumn: 'Seç',
  sourceColumn: 'Kaynak',
  legalNameColumn: 'Unvan',
  taxIdColumn: 'Vergi kimliği',
  actionNameColumn: 'Plan',
  blockColumn: 'Engel',
  noBlock: 'Engel görünmüyor (sıradaki uygulamayı bekliyor; çıkarılamaz).',
  openConflictParty: (code: string) => `Çakışan kart ${code}`,
  selectLine: (line: number) => `Satır ${line} seç`,
  excludeReasonLabel: 'Çıkarma gerekçesi',
  excludeAction: 'Seçili satırları çıkar ve kalanı uygula',
  excludeNeedsSelection: 'Çıkarmak için en az bir satır seçin ve gerekçe yazın.',
  refusedLinesTitle: 'Engel olan satırlar',
  linesTitle: 'Satırlar',
  linesSubject: 'parti satırları',
  rolesColumn: 'Roller',
  integrationCodeColumn: 'Mikro kodu',
  stateColumn: 'Durum',
  pageSummary: (from: number, to: number, total: number) => `${total} satırdan ${from}–${to}`,
  previousPage: 'Önceki sayfa',
  nextPage: 'Sonraki sayfa',
  noTaxIdentity: '—',
  foreignIdentity: (country: string) => `Yurt dışı vergi kimliği (${country})`,
  subjectBatch: 'cari açılış partisi',
  subjectQueue: 'cari açılış onayları',
  noCompany: 'Yetkili tek şirket bağlamı seçilmeden cari açılış dosyası kullanılamaz.',
  groupsSummary: (lines: number, groups: number) => `${lines} satır · ${groups} cari`,
} as const

export const CARI_OPENING_STATUS_TEXT: Readonly<Record<CariOpeningBatchStatus, string>> = {
  Submitted: 'Onay bekliyor',
  Approved: 'Onaylandı',
  Rejected: 'Reddedildi',
}

export const CARI_OPENING_ACTION_TEXT: Readonly<Record<CariOpeningBatchAction, string>> = {
  Create: 'Yeni cari',
  Link: 'Mevcut cariye bağla',
  Map: 'Mevcut hesaba eşle',
}

export const CARI_OPENING_LINE_STATE_TEXT: Readonly<Record<CariOpeningBatchLineState, string>> = {
  Pending: 'Bekliyor',
  Applied: 'Eşlendi',
  Excluded: 'Çıkarıldı',
}

export const CARI_OPENING_ROLE_TEXT: Readonly<Record<CariOpeningRole, string>> = {
  Customer: 'Müşteri',
  Supplier: 'Tedarikçi',
  Tolling: 'Fason',
}

/** The column names of the template as the user sees them. */
export const CARI_OPENING_FIELD_TEXT: Readonly<Record<string, string>> = {
  '*': 'Satırın tamamı',
  sourceSystem: 'Kaynak sistem',
  sourceId: 'Kaynak kimliği',
  integrationCode: 'Mikro kodu',
  partyKind: 'Kişi türü',
  legalName: 'Unvan',
  tradeName: 'Ticari ad',
  taxId: 'Vergi kimliği',
  taxOffice: 'Vergi dairesi',
  foreignCountryCode: 'Yurt dışı vergi ülkesi',
  foreignTaxNumber: 'Yurt dışı vergi numarası',
  roles: 'Roller',
  addressPurpose: 'Adres amacı',
  addressLine1: 'Adres satırı 1',
  addressLine2: 'Adres satırı 2',
  district: 'İlçe',
  city: 'İl',
  postalCode: 'Posta kodu',
  countryCode: 'Ülke',
  phone: 'Telefon',
  email: 'E-posta',
  lineNumbers: 'Seçilen satırlar',
}

/** Per-line issue and warning codes (`CounterpartyOpeningBatchCodesV1`). */
export const CARI_OPENING_ISSUE_TEXT: Readonly<Record<string, string>> = {
  counterparty_opening_batch_file_invalid: 'Sütun sayısı şablonla uyuşmuyor.',
  counterparty_opening_batch_apply_refused: 'Bu grup uygulanırken engel çıktı.',
  required: 'Zorunlu alan boş.',
  too_long: 'Değer çok uzun veya geçersiz karakter içeriyor.',
  source_system_not_ascii: 'Kaynak sistem adında Türkçe harf olamaz (ör. MİKRO değil, MIKRO yazın).',
  value_invalid: 'Değer şablonun izin verdiği değerlerden biri değil.',
  duplicate_in_file: 'Dosyada tekrar ediyor.',
  source_already_loaded: 'Bu kaynak kaydı daha önce yüklendi.',
  tax_identity_invalid: 'Vergi kimliği geçersiz (VKN 10, TCKN 11 hane ve kontrol hanesi tutmalı).',
  tax_identity_placeholder: 'Yer tutucu vergi kimliği (1111111111 gibi) kabul edilmez.',
  tax_office_requires_tax_identity: 'Vergi dairesi yalnız vergi kimliği olan satırda yazılır.',
  foreign_identity_incomplete: 'Yurt dışı vergi numarası ülkesiz yazılamaz; önce yurt dışı vergi ülkesini yazın.',
  foreign_country_invalid: 'Yurt dışı vergi ülkesi geçerli bir iki harfli ülke kodu değil (TR yazılamaz).',
  tax_identity_kind_conflict:
    'Satırda hem VKN/TCKN hem yurt dışı vergi kimliği var; bir cari yalnız birini taşır. Birini silin.',
  roles_invalid:
    'Roller Customer, Supplier, Tolling değerlerinden oluşmalı. Hizmet (Service) rolü yoktur: hizmet sattığımız firma Customer, hizmet aldığımız firma Supplier yazılır.',
  direction_role_required:
    'Fason satırına Customer ya da Supplier rolünü de yazın: fason müşterisi Customer, fasoncu Supplier olur.',
  address_incomplete: 'Adres amacı, adres satırı 1 ve ülke birlikte yazılmalı.',
  contact_invalid: 'Telefon veya e-posta geçersiz.',
  integration_code_taken: 'Mikro kodu bu şirkette başka bir caride (satış veya alış kodu olarak) kullanılıyor.',
  integration_code_conflict: 'Aynı Mikro kodu dosyada birden fazla caride geçiyor.',
  party_inactive: 'Vergi kimliğinin bağlı olduğu cari pasif.',
  tax_identity_ambiguous: 'Vergi kimliği birden fazla cariyle eşleşiyor; elle çözülmeli.',
  party_not_visible: 'Vergi kimliğinin bağlı olduğu cari bu şirkette görünmüyor.',
  account_inactive: 'Carinin bu şirketteki hesabı pasif.',
  line_not_pending: 'Satır eşlenmiş, çıkarılmış veya partide yok.',
  tax_identity_registered: 'Vergi kimliği onaydan sonra başka bir cariye kaydedildi.',
  account_exists: 'Cari onaydan sonra bu şirkete bağlandı.',
  legal_name_differs: 'Dosyadaki unvan mevcut cariden farklı; mevcut unvan korunur.',
  party_kind_differs: 'Dosyadaki kişi türü mevcut cariden farklı; mevcut tür korunur.',
  tax_office_differs: 'Dosyadaki vergi dairesi mevcut cariden farklı; mevcut değer korunur.',
  similar_legal_name: 'Benzer unvanlı başka bir cari var; mükerrer olmadığını kontrol edin.',
  foreign_identity_duplicate: 'Aynı yurt dışı vergi kimliği başka bir caride de var.',
  foreign_tax_number_placeholder_ignored:
    'Yurt dışı vergi numarası yer tutucu (1111111111 gibi); boş sayıldı, cari yalnız ülkeyle açılır.',
  integration_code_not_kept:
    'Dosyadaki Mikro kodu, satırın rolüne ait alanlardan en az birine yazılmaz: carinin o alan için kayıtlı ya da dosyada önce gelen farklı bir kodu var. Kod kaynak kaydında kalır.',
  contact_not_applied: 'Mevcut cariye adres ve iletişim bilgisi yazılmaz.',
  roles_added: 'Mevcut hesaba dosyadaki eksik roller eklenir.',
}

/** Whole-request refusal codes (`CounterpartyOpeningBatchCodesV1`). */
export const CARI_OPENING_PROBLEM_TEXT: Readonly<Record<string, string>> = {
  counterparty_opening_batch_empty: 'Dosya boş veya yalnız başlık satırı içeriyor.',
  counterparty_opening_batch_file_invalid: 'Dosya adı veya CSV biçimi geçersiz.',
  counterparty_opening_batch_header_invalid: 'Başlık satırı ERP cari açılış şablonuyla birebir aynı değil.',
  counterparty_opening_batch_too_large: 'Dosya boyut veya satır sınırını aşıyor.',
  counterparty_opening_batch_reason_required: 'Gerekçe yazın.',
  counterparty_opening_batch_has_issues: 'Dosyada düzeltilmesi gereken satırlar var; hiçbir şey kaydedilmedi.',
  counterparty_opening_batch_hash_mismatch: 'Dosya önizlemeden sonra değişti; yeniden önizleyin.',
  counterparty_opening_batch_not_found: 'Parti bulunamadı.',
  counterparty_opening_batch_version_conflict: 'Parti siz bakarken değişti; listeyi yenileyin.',
  counterparty_opening_batch_already_decided: 'Bu partiye zaten karar verilmiş.',
  counterparty_opening_batch_self_decision: 'Kendi gönderdiğiniz partiye karar veremezsiniz.',
  counterparty_opening_batch_idempotency_conflict: 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi. Formu yenileyin.',
  counterparty_opening_batch_page_invalid: 'Sayfa isteği geçersiz.',
  counterparty_opening_batch_stale: 'Dosya gönderildikten sonra bazı satırların planı değişti; partiyi reddedin ve dosyayı yeniden yükletin.',
  counterparty_opening_batch_apply_refused: 'Parti onaylandı ancak bir grup uygulanırken engel çıktı; engel giderilince uygulamayı sürdürün.',
  counterparty_opening_batch_not_incomplete: 'Bu partinin uygulaması yarım değil; listeyi yenileyin.',
  counterparty_opening_batch_lines_required: 'Çıkarmak için en az bir satır seçin.',
  counterparty_opening_batch_lines_invalid: 'Seçilen satırlardan bazıları artık bekleyen durumda değil; listeyi yenileyin.',
  client_contract_required: 'Ekran sürümü sunucuya bildirilmedi; sayfayı yenileyin.',
  client_contract_unsupported: 'Bu ekran sürümü desteklenmiyor; sayfayı yenileyin.',
  validation_failed: 'İstek biçimi geçersiz.',
}

export function cariOpeningIssueText(code: string): string {
  return CARI_OPENING_ISSUE_TEXT[code] ?? `Tanınmayan kod: ${code}`
}

export function cariOpeningFieldText(field: string): string {
  return CARI_OPENING_FIELD_TEXT[field] ?? field
}

export function cariOpeningProblemText(status: number, code: string | null): string {
  if (status === 401) return 'Oturumunuz sona erdi; yeniden giriş yapın.'
  if (status === 403) return 'Bu işlem için yetkiniz yok.'
  if (code !== null && CARI_OPENING_PROBLEM_TEXT[code] !== undefined) return CARI_OPENING_PROBLEM_TEXT[code]
  return `İstek reddedildi (HTTP ${status}${code === null ? '' : `, ${code}`}).`
}
