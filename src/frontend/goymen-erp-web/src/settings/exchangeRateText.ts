/**
 * Ayarlar > Ana Veriler > Kurlar — every user-facing text of the exchange rate screen (F-025 / B-11; KUR_GUNU, SAT-D55,
 * SAT-D169…D172, SAT-D188). Kept here, never inline, so the screen stays localizable.
 */

import {
  EXCHANGE_RATE_INPUT,
  EXCHANGE_RATE_PROBLEM,
  EXCHANGE_RATE_UNAVAILABLE,
  type ApprovalDecision,
  type ApprovalDuty,
  type ApprovalSituation,
  type ApprovalState,
  type BulletinState,
  type HalfDayState,
  type OpenAmountModule,
  type ImportOutcome,
  type Provenance,
  type RecordKind,
} from './exchangeRateContract'

export const EXCHANGE_RATE_TEXT = {
  title: 'Kurlar',
  intro:
    'TCMB döviz satış kurları gün gün. Kur yalnız sunucunun tek kur hesaplayıcısından gelir; bir gün için kur yoksa işlem durur, eski veya varsayılan bir kur kullanılmaz.',
  contextSubject: 'kurlar',
  listSubject: 'kur listesi',
  rangeHeading: 'Tarih aralığı',
  fromLabel: 'Başlangıç',
  toLabel: 'Bitiş',
  rangeHelp: `En fazla ${EXCHANGE_RATE_INPUT.maximumListDays} gün.`,
  show: 'Göster',
  rangeInvalid: `Başlangıç bitişten sonra olamaz ve aralık en fazla ${EXCHANGE_RATE_INPUT.maximumListDays} gün olabilir.`,
  bulletinSourceDisabled: 'TCMB bülten kaynağı kapalı: yeni kur alınamaz, yeniden doğrulama yapılamaz.',
  halfDaySourceDisabled: 'Yarım gün kaynağı kapalı: yarım gün bilgisi elle işaretlenip ikinci kişi onaylamadan belirsiz kalır.',
  tableCaption: (from: string, to: string) => `${formatDate(from)} – ${formatDate(to)} kurları`,
  columnDay: 'Gün',
  columnBulletin: 'TCMB bülteni',
  columnHalfDay: 'Yarım gün',
  columnRates: 'Satış kurları',
  columnActions: 'İşlemler',
  noRates: '—',
  manualBadge: 'elle düzeltildi',
  provenanceOf: (provenance: string) => `(${provenance})`,
  rateOf: (currency: string, rate: string) => `${currency} ${rate}`,
  historySummary: (count: number) => `Kayıt geçmişi (${count})`,
  historyKindBulletin: 'Bülten',
  historyKindHalfDay: 'Yarım gün',
  historyEntry: (kind: string, state: string, provenance: string, by: string, at: string) =>
    `${kind}: ${state} — ${provenance}, ${by}, ${at}`,
  historyReason: (reason: string) => `Gerekçe: ${reason}`,
  historySource: (reference: string) => `Kaynak: ${reference}`,
  correct: 'Kuru düzelt',
  markHalfDay: 'Yarım gün işaretle',
  reverify: 'Yeniden doğrula',
  correctHeading: (date: string) => `${formatDate(date)} kur düzeltmesi`,
  markHeading: (date: string) => `${formatDate(date)} yarım gün işareti`,
  reverifyHeading: (date: string) => `${formatDate(date)} yeniden doğrulama`,
  reverifyIntro: 'Gün TCMB kaynağından yeniden alınmak üzere açılır; mevcut kayıt silinmez, geçmişte kalır.',
  currencyLabel: 'Para birimi',
  currencyHelp: 'O günün yayımlanmış kurlarından biri.',
  rateLabel: 'Satış kuru',
  rateHelp: `0'dan büyük, en çok ${EXCHANGE_RATE_INPUT.rateMaximumIntegerDigits} tam ve ${EXCHANGE_RATE_INPUT.rateMaximumScale} ondalık basamak, ondalık ayırıcı nokta (örn. 34.1234).`,
  rateInvalid: 'Kur geçersiz.',
  markIntro: 'İşaret, bağımsız ikinci kişi onaylayana kadar öneridir; o zamana kadar gün ve ona bağlı kurlar belirsizdir.',
  markStateLegend: 'Gün türü',
  reasonLabel: 'Gerekçe',
  reasonHelp: `Zorunlu, en fazla ${EXCHANGE_RATE_INPUT.reasonMaximumLength} karakter; kayıt geçmişinde saklanır.`,
  save: 'Kaydet',
  saving: 'Kaydediliyor…',
  retrySame: 'Aynı işlemi yeniden dene',
  cancel: 'Vazgeç',
  saved: 'Kaydedildi.',
  savedReplay: 'Bu işlem daha önce kaydedilmişti; aynı sonuç gösteriliyor.',
  conflict: 'Gün siz açtıktan sonra değişti; güncel hâli yüklendi, yeniden deneyin.',
  unknownOutcome:
    'İşlemin sonucu bilinmiyor (bağlantı, sunucu veya kapalı kaynak). Aynı işlemi yeniden deneyin; iki kez uygulanmaz.',
  importHeading: 'TCMB’den kur al',
  importIntro: `Seçilen günler için bülten ve yarım gün bilgisi açık kaynaklardan alınır; en fazla ${EXCHANGE_RATE_INPUT.maximumImportDays} gün.`,
  importOpen: 'Kur al',
  importSubmit: 'Al',
  importing: 'Alınıyor…',
  importRangeInvalid: `Başlangıç bitişten sonra olamaz ve aralık en fazla ${EXCHANGE_RATE_INPUT.maximumImportDays} gün olabilir.`,
  importSummaryCaption: 'Kur alma sonucu',
  importSummaryEmpty: 'Bu aralıkta alınacak gün yok.',
  importColumnBulletin: 'Bülten',
  importColumnHalfDay: 'Yarım gün',
  resolutionHeading: 'Kur sorgula',
  resolutionIntro:
    'Bir işlem gününde kullanılacak kuru sunucunun kur hesaplayıcısı verir (yarım gün kuralı dahil). Kur yoksa işlem durur.',
  rateDayLabel: 'İşlem günü',
  resolutionCurrencyLabel: 'Para birimi',
  resolutionCurrencyHelp: 'Üç harfli ISO 4217 kodu (örn. USD); TRY olamaz.',
  resolutionInputInvalid: 'Geçerli bir gün ve TRY dışında üç harfli bir para birimi girin.',
  resolve: 'Sorgula',
  resolving: 'Sorgulanıyor…',
  resolutionSubject: 'kur sorgusu',
  resolutionRejected: 'Sorgu reddedildi; gün ve para birimini kontrol edin.',
  resolvedRate: (currency: string, rate: string) => `${currency} satış kuru: ${rate}`,
  resolvedBulletin: (date: string) => `Kullanılan bülten: ${formatDate(date)}`,
  resolvedProvenance: (provenance: string) => `Kaynak: ${provenance}`,
  halfDayRuleApplied: (previous: string | null) =>
    previous === null
      ? 'Yarım gün kuralı uygulandı.'
      : `Yarım gün kuralı uygulandı: önceki tam iş günü ${formatDate(previous)}.`,
  pendingLabel: 'İkinci onay bekleyen kurlar',
  pendingRate: (currency: string, rate: string, inForce: string | null, provenance: Provenance | null) =>
    `${currency}: ${inForce === null ? 'geçerli kur yok' : `geçerli ${inForce} (${provenance === 'Manual' ? 'onaylı' : 'resmî'})`} · bekleyen ${rate}`,
  decide: 'Karar ver',
  decideHeading: (date: string, currency: string) => `${formatDate(date)} ${currency} kuru ikinci onayı`,
  decideRates: (rate: string, inForce: string | null) => `Yeni kur ${rate}; şu an geçerli kur ${inForce ?? 'yok'}.`,
  decideLegend: 'Karar',
  decideReasonHelp: `Ret için zorunlu, onay için isteğe bağlı; en fazla ${EXCHANGE_RATE_INPUT.reasonMaximumLength} karakter.`,
  historyApproval: (decision: string, duty: string, by: string, at: string) => `${decision}: ${duty}, ${by}, ${at}`,
  historyPreviousRate: (previous: string | null) => `; önceki kur ${previous ?? 'yok'}`,
  pendingSameHalfDay: (state: string) => `${state} kullanılıyor: aynı işaret yeniden girildi, ikinci onay bekliyor.`,
  pendingHalfDay: (previous: string, proposed: string) => `Belirlenemedi: ikinci onay bekliyor. Önceki ${previous}, önerilen ${proposed}.`,
  halfDayDecideHeading: (date: string) => `${formatDate(date)} tam gün/yarım gün ikinci onayı`,
  halfDayEffectSubject: 'kur ve tutar etkisi',
  halfDayEffectCaption: 'Bu günün tarihini kullanan belgelerin kuru',
  effectCurrency: 'Döviz',
  effectPrevious: (state: string) => `Önceki kur (${state})`,
  effectProposed: (state: string) => `Önerilen kur (${state})`,
  effectRate: (rate: string, bulletin: string) => `${rate} (${formatDate(bulletin)} bülteni)`,
  effectNoRate: 'Belirlenemedi',
  effectUnit: '1 birimdeki fark (TL)',
  effectAmount: 'Etkilenen tutar (döviz)',
  effectDifference: 'Tutar farkı (TL)',
  effectUnknown: 'hesaplanamadı',
  effectNoLines: 'İki durumda da bu gün için kur bulunamadı; tutar hesaplanamadı.',
  effectCounted: (modules: string) => `Tutara katılan: ${modules}.`,
  effectUncounted: (modules: string) => `${modules} hesaplanmadı.`,
  effectPurchasing: 'Satın alma: o günün faturalanmamış döviz kabulleri, KDV hariç. Bu kur yalnız faturadaki kuru denetler; faturanın TL tutarını değiştirmez.',
  effectGross: 'Alacak ve borç tutarları birbirinden düşülmeden toplanır; fark kâr ya da zarar değildir.',
  effectStoredRates: 'Kesilmiş faturaların kuru değişmez.',
  effectStale: 'Gün siz açtıktan sonra değişti; vazgeçip güncel hâlini açın.',
  dutiesHeading: 'Kur onay görevleri',
  dutiesIntro:
    'Elle girilen kuru ve tam gün/yarım gün işaretini Finans Müdürü görevindeki kişi onaylar; o kişi kaydı girdiyse Genel Müdür görevindeki kişi onaylar. Kuru giren veya değiştiren hiç kimse kendi kurunu onaylayamaz; görevleri değiştiren kişi de o sırada bekleyen kurları onaylayamaz. Bağımsız onaycı yoksa kur kullanılmaz ve ikinci yöneticiye haber verilir.',
  dutiesOnlyGeneral: 'Bu görevleri yalnız kalıcı Genel Müdür görevindeki kişi değiştirir.',
  dutiesTemporaryUntil: 'Geçici görevlendirmenin son günü',
  dutiesTemporaryHelp: 'Boş bırakılırsa kalıcıdır. Son günün bitiminde görevler kendiliğinden son kalıcı kayda döner.',
  dutiesTemporary: (until: string) => `geçici, son gün ${formatDate(until)}`,
  dutiesPermanent: 'kalıcı',
  dutiesPeople: (finance: string, general: string, second: string) =>
    `Finans Müdürü ${finance}, Genel Müdür ${general}, ikinci yönetici ${second}`,
  dutiesInitial: (people: string, by: string) => `İlk kurulum, yapan ${by}: ${people}.`,
  dutiesSetUpBy: (starter: string, approver: string) => `Kurulumu başlatan ${starter}, onaylayan ${approver}.`,
  setupHeading: 'Görevlerin ilk kurulumu ve kurtarma',
  setupIntro:
    'Kur onay görevlerini ilk kez bir kişi başlatır, farklı bir kişi onaylar; onaylanana kadar hiçbir görev geçerli olmaz. Kurulum bir kez yapılır ve kapanır. Sonraki değişiklikleri kalıcı Genel Müdür görevindeki kişi yapar.',
  setupSubject: 'görev kurulumu',
  setupClosed: 'Kurulum yolu kapalı: görevler tanımlı ve Genel Müdür görevindeki kişinin hesabı açık. İzin veya geçici yokluk için geçici görevlendirme kullanılır.',
  setupOpen: { Initial: 'Görevler hiç tanımlanmamış: ilk kurulum açık.',
    Recovery: 'Kalıcı Genel Müdür görevindeki kişinin hesabı kapalı: kurtarma işlemi açık.' },
  setupPendingTitle: { Initial: 'Onay bekleyen ilk kurulum', Recovery: 'Onay bekleyen kurtarma işlemi' },
  setupStarted: (by: string, at: string) => `Başlatan ${by}, ${at}`,
  setupStart: 'Kurulumu başlat',
  setupStartHelp: 'Kendinizi Finans Müdürü veya Genel Müdür görevine yazamazsınız.',
  setupApprove: 'Kurulumu onayla',
  setupUnnamed: 'Görev verilen kişilerden birinin adı okunamıyor. Kime görev verildiği görünmeden kurulum onaylanamaz.',
  setupReject: 'Kurulumu reddet',
  setupDecisionReason: 'Karar gerekçesi',
  setupDecisionHelp: 'Reddederken zorunludur.',
  setupNotApprover: 'Bu kurulumu, başlatan ve içinde görev verilen kişiler dışında yetkili bir kişi onaylar.',
  dutiesChanged: (before: string, after: string) => `Önce: ${before}. Sonra: ${after}.`,
  dutiesSubject: 'kur onay görevleri',
  dutiesNone: 'Görevler henüz tanımlı değil: elle girilen hiçbir kur kullanılmaz.',
  dutiesVersion: (version: string, at: string) => `Sürüm ${version}, ${at}`,
  dutyFinance: 'Finans Müdürü görevi',
  dutyGeneral: 'Genel Müdür görevi',
  dutySecond: 'Haber verilecek ikinci yönetici',
  dutyPerson: 'Kişi seçin',
  dutiesWithoutPermission: (names: string) =>
    `Görevdeki kişinin kur onaylama izni yok: ${names}. Onun onayını bekleyen kur, izin verilene veya görev değişene kadar kullanılmaz.`,
  dutiesPermissionUnknown: 'Görevdeki kişilerin onay izni şu anda denetlenemedi.',
  dutiesPeopleSearch: 'Kişi ara',
  dutiesPeopleSubject: 'kişi listesi',
  dutiesPublish: 'Görevleri yayımla',
  dutiesHistory: (count: number) => `Görev geçmişi (${count})`,
  dutiesUnknownPerson: (id: string) => `Kişi …${id.slice(-8)}`,
  dutiesConflict: 'Görevler siz açtıktan sonra değişti; güncel hâli yüklendi, yeniden deneyin.',
  unavailable: 'Kur yok — işlem durur.',
  unavailableStoppedAt: (date: string) => `Durduğu gün: ${formatDate(date)}`,
} as const

export const BULLETIN_STATE_LABEL: Record<BulletinState, string> = {
  Published: 'Yayımlandı',
  NoBulletin: 'Bülten yok (tatil)',
  Unverified: 'Doğrulanmadı',
  NotFound: 'Bulunamadı',
  NotRecorded: 'Kayıt yok',
}

export const OPEN_AMOUNT_MODULE_LABEL: Record<OpenAmountModule, string> = {
  Sales: 'Satış (faturası kesilmemiş sevkler, KDV dahil)',
  Purchasing: 'Satın alma',
  Finance: 'Finans',
  Inventory: 'Stok',
  Manufacturing: 'Üretim',
}

export const HALF_DAY_STATE_LABEL: Record<HalfDayState, string> = {
  FullDay: 'Tam gün',
  HalfDay: 'Yarım gün',
  Undetermined: 'Belirsiz',
}

export const PROVENANCE_LABEL: Record<Provenance, string> = {
  Official: 'resmî kaynak',
  Manual: 'elle',
}

export const APPROVAL_STATE_LABEL: Record<ApprovalState, string> = {
  Pending: 'ikinci onay bekliyor',
  Approved: 'onaylandı',
  Rejected: 'reddedildi',
  Superseded: 'karar verilmeden yerine yeni kur girildi',
}

export const APPROVAL_DECISION_LABEL: Record<ApprovalDecision, string> = { Approved: 'Onayla', Rejected: 'Reddet' }

export const APPROVAL_DUTY_LABEL: Record<ApprovalDuty, string> = {
  Finance: EXCHANGE_RATE_TEXT.dutyFinance,
  General: EXCHANGE_RATE_TEXT.dutyGeneral,
}

/** Whose approval a pending rate waits for, or why nobody can give it. */
export function pendingSituationText(situation: ApprovalSituation, duty: ApprovalDuty | null): string {
  if (situation === 'DutiesNotDefined') return 'Onay görevleri tanımlı değil.'
  if (duty === null) return 'Bağımsız onaycı yok; ikinci yöneticiye bildirildi.'
  return `${APPROVAL_DUTY_LABEL[duty]} onayı bekleniyor.`
}

export const RECORD_KIND_LABEL: Record<RecordKind, string> = {
  Bulletin: EXCHANGE_RATE_TEXT.historyKindBulletin,
  HalfDay: EXCHANGE_RATE_TEXT.historyKindHalfDay,
}

export const IMPORT_OUTCOME_LABEL: Record<ImportOutcome, string> = {
  Recorded: 'Kaydedildi',
  Unchanged: 'Değişmedi',
  SourceDisabled: 'Kaynak kapalı',
}

/** A record's state label; an off-list state is shown as sent (the decoder already bounded it). */
export function recordStateLabel(kind: RecordKind, state: string): string {
  if (kind === 'Bulletin') return (BULLETIN_STATE_LABEL as Record<string, string>)[state] ?? state
  return (HALF_DAY_STATE_LABEL as Record<string, string>)[state] ?? state
}

/** dd.MM.yyyy from the wire's yyyy-MM-dd day (no time zone arithmetic). */
export function formatDate(date: string): string {
  const [year, month, day] = date.split('-')
  return `${day}.${month}.${year}`
}

const INSTANT_FORMAT = new Intl.DateTimeFormat('tr-TR', {
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  timeZone: 'Europe/Istanbul',
})

/** A recorded instant in Türkiye time. */
export function formatInstant(instant: string): string {
  return INSTANT_FORMAT.format(new Date(instant))
}

export function exchangeRateRefusalText(status: number, code: string | null): string {
  switch (code) {
    case EXCHANGE_RATE_PROBLEM.reasonRequired:
      return 'Gerekçe zorunludur.'
    case EXCHANGE_RATE_PROBLEM.reasonTooLong:
      return `Gerekçe en fazla ${EXCHANGE_RATE_INPUT.reasonMaximumLength} karakter olabilir.`
    case EXCHANGE_RATE_PROBLEM.versionConflict:
      return EXCHANGE_RATE_TEXT.conflict
    case EXCHANGE_RATE_PROBLEM.idempotencyConflict:
      return 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi; formu yeniden açın.'
    case EXCHANGE_RATE_PROBLEM.dayNotPublished:
      return 'Bu gün için yayımlanmış resmî bülten yok; kur yalnız yayımlanmış günde düzeltilebilir.'
    case EXCHANGE_RATE_PROBLEM.halfDayDetermined:
      return 'Günün yarım gün durumu resmî kaynakça belirlenmiş; elle değiştirilemez.'
    case EXCHANGE_RATE_PROBLEM.markFutureDay:
      return 'İleri bir gün işaretlenemez.'
    case EXCHANGE_RATE_PROBLEM.dayNotFinal:
      return 'Gün henüz kesinleşmemiş; yeniden doğrulamaya gerek yok.'
    case EXCHANGE_RATE_PROBLEM.approvalNotPending:
      return 'Bu kur kaydı karara bağlanmış veya yerine yeni bir kur girilmiş; listeyi yenileyin.'
    case EXCHANGE_RATE_PROBLEM.approvalDutiesNotDefined:
      return 'Kur onay görevleri tanımlı değil; kur kullanılamaz.'
    case EXCHANGE_RATE_PROBLEM.noIndependentApprover:
      return 'Görevdeki kişilerin hepsi bu kuru veya onay beklerken görev kaydını değiştirmiş; bağımsız onaycı yok, kur kullanılmaz.'
    case EXCHANGE_RATE_PROBLEM.approverNotEligible:
      return 'Bu kurun ikinci onayını siz veremezsiniz; onay görevindeki bağımsız kişi verir.'
    case EXCHANGE_RATE_PROBLEM.approvalPersonNotActive:
      return 'Seçilen kişilerden biri bu şirkette etkin değil.'
    case EXCHANGE_RATE_PROBLEM.dutiesPublisherNotEligible:
      return 'Kur onay görevlerini yalnız kalıcı Genel Müdür görevindeki kişi değiştirir. Henüz hiç görev kaydı yoksa ilk kurulum başlatılır ve farklı bir kişi onaylar.'
    case EXCHANGE_RATE_PROBLEM.dutiesSelfAppointment:
      return 'Kendinize onay görevi veremezsiniz: görevleri değiştiren kişi Finans Müdürü görevine, kurulumu başlatan kişi Finans Müdürü ve Genel Müdür görevlerine kendisini yazamaz.'
    case EXCHANGE_RATE_PROBLEM.dutiesTemporaryInvalid:
      return 'Geçici görevlendirme için kalıcı bir görev kaydı ve bugün veya sonrası bir son gün gerekir.'
    case EXCHANGE_RATE_PROBLEM.dutiesSetupNotOpen:
      return 'Kurulum yolu kapalı: görevler tanımlı ve Genel Müdür görevindeki kişinin hesabı açık.'
    case EXCHANGE_RATE_PROBLEM.dutiesSetupPending:
      return 'Karar bekleyen bir kurulum var; önce o onaylanmalı veya reddedilmeli.'
    case EXCHANGE_RATE_PROBLEM.dutiesSetupNotPending:
      return 'Bu kurulum kararlaştırılmış; güncel hâlini açın.'
    case EXCHANGE_RATE_PROBLEM.dutiesSetupNotIndependent:
      return 'Bu kurulumu, başlatan ve içinde görev verilen kişiler dışında biri onaylar.'
    case EXCHANGE_RATE_PROBLEM.sourceDisabled:
      return 'Kur kaynağı kapalı.'
    case EXCHANGE_RATE_PROBLEM.requestInvalid:
    case EXCHANGE_RATE_PROBLEM.commandMetadataInvalid:
      return 'Girilen değerler geçersiz.'
    default:
      if (status === 403) return 'Bu işlem için yetkiniz yok.'
      if (status === 404) return 'Gün bu şirkette bulunamadı.'
      return 'İşlem reddedildi.'
  }
}

/** Why the calculator gave no rate; an unknown code still means "no rate" with a generic reason. */
export function unavailableReasonText(code: string): string {
  switch (code) {
    case EXCHANGE_RATE_UNAVAILABLE.halfDayUndetermined:
      return 'Günün yarım gün olup olmadığı bilinmiyor; yarım gün bilgisi alınmalı veya elle işaretlenmeli.'
    case EXCHANGE_RATE_UNAVAILABLE.dayUnconfirmed:
      return 'Gerekli günün bülteni alınmamış veya doğrulanmamış.'
    case EXCHANGE_RATE_UNAVAILABLE.currencyMissing:
      return 'En yakın yayımlanmış bültende bu para biriminin kuru yok.'
    case EXCHANGE_RATE_UNAVAILABLE.awaitingApproval:
      return 'Kur bekliyor: elle girilen kur bağımsız ikinci onay almadan kullanılmaz.'
    case EXCHANGE_RATE_UNAVAILABLE.manualConflict:
      return 'Günün elle girilmiş kayıtları çelişiyor; kayıt geçmişini kontrol edin.'
    default:
      return 'Kur hesaplanamadı.'
  }
}
