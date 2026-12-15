/**
 * DEC-FIN-016 first release — the Turkish words of the customer cheque / note portfolio. Kept apart from
 * ./financeText.ts so the receipt screens' copy does not move.
 */

import type {
  CustomerInstrumentAction,
  CustomerInstrumentKind,
  CustomerInstrumentRiskBucketName,
  CustomerInstrumentStatus,
} from './customerInstrumentContract'

export const PORTFOLIO_TITLE = 'Çek / senet portföyü'
export const PORTFOLIO_SUBJECT = 'çek/senet portföyü'
export const PORTFOLIO_NOTICE =
  'Müşteriden alınan çek ve senetler. Portföye almak para etkisi yaratmaz; müşterinin borcu çek/senet tahsil '
  + 'edildiğinde ya da tedarikçiye ciro edildiğinde nominal tutarla bir kez kapanır.'
export const PORTFOLIO_UNAVAILABLE = 'Çek/senet portföyü şu anda kullanılamıyor.'
export const PORTFOLIO_EMPTY = 'Portföyde çek veya senet yok.'
export const INSTRUMENT_SUBJECT = 'çek/senet'
export const OPEN_INSTRUMENT = 'Aç'
export const CLOSE_INSTRUMENT = 'Kapat'

export const KIND_LABEL: Readonly<Record<CustomerInstrumentKind, string>> = {
  Cheque: 'Müşteri çeki',
  PromissoryNote: 'Müşteri senedi',
}

export const STATUS_LABEL: Readonly<Record<CustomerInstrumentStatus, string>> = {
  InPortfolio: 'Portföyde',
  AtBankForCollection: 'Bankada (tahsilde)',
  Collected: 'Tahsil edildi',
  Bounced: 'Karşılıksız',
  Protested: 'Protestolu',
  ReturnedToCustomer: 'Müşteriye iade edildi',
  Endorsed: 'Tedarikçiye ciro edildi',
  EndorsementSettled: 'Ciro edildi — ödendi',
  OpeningReversed: 'Açılış ters kaydı',
  DishonouredSettled: 'Karşılıksız evrak alacağı tahsil edildi (riskten çıktı)',
}

export function actionLabel(action: CustomerInstrumentAction, kind: CustomerInstrumentKind): string {
  switch (action) {
    case 'DepositForCollection':
      return 'Bankaya tahsile ver'
    case 'WithdrawFromBank':
      return 'Bankadan portföye geri al'
    case 'Dishonour':
      return kind === 'Cheque' ? 'Karşılıksız olarak işaretle' : 'Protesto olarak işaretle'
    case 'ReturnToCustomer':
      return 'Müşteriye iade et'
    case 'Collect':
      return 'Tahsil edildi olarak kaydet'
    case 'Endorse':
      return 'Tedarikçiye ciro et'
    case 'SettleEndorsement':
      return 'Ciro edilen evrakı ödendi olarak kaydet'
  }
}

export const COLUMN = {
  kind: 'Tür',
  serial: 'Seri / belge no',
  drawer: 'Keşideci / borçlu',
  bank: 'Banka',
  dueOn: 'Vade',
  amount: 'Tutar',
  currency: 'Para birimi',
  status: 'Durum',
  actions: 'İşlem',
} as const

export const FACT = {
  kind: 'Tür',
  serial: 'Seri / belge no',
  drawer: 'Keşideci / borçlu',
  bank: 'Banka / şube',
  dueOn: 'Vade tarihi',
  receivedOn: 'Alış tarihi',
  amount: 'Nominal tutar',
  currency: 'Para birimi',
  status: 'Durum',
  statusChangedOn: 'Son durum tarihi',
  treasury: 'Banka hesabı',
  description: 'Açıklama',
  collectionSource: 'Tahsilat kaydı',
  endorsee: 'Ciro edilen tedarikçi',
} as const

export const NONE = 'Yok'
export const MOVEMENTS_TITLE = 'Hareketler'
export const MOVEMENT_RECEIVED = 'Portföye alındı'
export const OPEN_COLLECTION_SOURCE = 'Tahsilat kaydını aç'
export const COLLECTED_NOTICE =
  'Tahsil edildi: tek para olayı oluştu ve müşteri nominal tutarla bir kez alacaklandı. Tahsilat kaydı diğer '
  + 'tahsilatlar gibi açık kalemlere dağıtılır.'

/** P2-f1a (SINAN-CEVAP 7555933914 maddeler 1 ve 2): the endorsement's effect, in the user's words. */
export const ENDORSED_NOTICE =
  'Tedarikçiye ciro edildi: müşterinin alacağı ve tedarikçinin borcu ciro tarihinde nominal tutarla bir kez kapandı; '
  + 'banka hareketi yoktur. Evrak vadesi geçip ödenene kadar müşterinin evraklı riskinde kalır. Karşılıksız dönerse '
  + 'alacak müşteriye, borç tedarikçiye ters kayıtla yeniden açılır.'
export const ENDORSED_BOUNCED_NOTICE =
  'Ciro edilen evrak karşılıksız döndü: müşterinin alacağı ve tedarikçinin borcu ters kayıtla yeniden açıldı.'

export const ENDORSE_FORM = {
  supplier: 'Tedarikçi cari hesabı',
  supplierPlaceholder: 'Tedarikçi seçin',
  suppliersLoading: 'Tedarikçiler yükleniyor',
  suppliersEmpty: 'Ciro edilebilecek aktif tedarikçi cari hesabı yok.',
  suppliersUnavailable: 'Tedarikçi listesi şu anda alınamıyor.',
  suppliersForbidden: 'Tedarikçi listesini görme yetkiniz yok.',
  suppliersPartial: 'Liste ilk 100 tedarikçiyi gösteriyor; aramayı daraltın.',
  search: 'Tedarikçi ara (kod veya unvan)',
  date: 'Ciro tarihi',
  currency: 'Ciro, evrakın kendi para biriminde ve nominal tutarıyla yapılır; kur çevrimi yoktur.',
  retry: 'Yeniden dene',
  openSupplier: 'Tedarikçinin cari ekstresini aç',
} as const

/** The parts of DEC-FIN-016 this release does not do, each with the blocker that holds it. */
export const NOT_YET = [
  'Bankaya teminat — teminat/risk politikası bekleniyor.',
  'Tahsil sonrası ters akış (tahsil edilmiş çekin iadesi) — karar bekleniyor; tahsilat kaydı ters kayda kapalıdır.',
  'Muhasebe fişi — hesap planı ve fiş onayı kararları bekleniyor.',
] as const
export const NOT_YET_TITLE = 'Bu sürümde yok'

export const FORM = {
  title: 'Çek / senet ile tahsilat (portföye al)',
  notice: 'Portföye almak para etkisi yaratmaz. Müşteri borcu çek/senet tahsil edildiğinde veya tedarikçiye ciro '
    + 'edildiğinde kapanır.',
  kind: 'Tür',
  serial: 'Seri / belge no',
  drawer: 'Keşideci / borçlu',
  bankName: 'Çekin bankası',
  bankNameNote: 'Senet için banka (opsiyonel)',
  branchName: 'Şube (opsiyonel)',
  dueOn: 'Vade tarihi',
  receivedOn: 'Alış tarihi',
  amount: 'Nominal tutar',
  currency: 'Para birimi',
  currencyPlaceholder: 'Para birimi seçin',
  noCurrency: 'Tahsilata uygun banka hesabı olmadığından para birimi seçilemiyor.',
  description: 'Açıklama (opsiyonel)',
  submit: 'Portföye al',
  submitting: 'Kaydediliyor',
  saved: 'Portföye alındı — para etkisi yok.',
  openSaved: 'Portföyde aç',
} as const

export const ACTION_FORM = {
  date: 'İşlem tarihi',
  collectedOn: 'Tahsil tarihi',
  valueOn: 'Valör (opsiyonel)',
  bank: 'Banka hesabı',
  bankPlaceholder: 'Banka hesabı seçin',
  note: 'Not (opsiyonel)',
  confirm: 'Onayla',
  cancel: 'Vazgeç',
} as const

export const MESSAGE = {
  invalid: 'Alanları kontrol edin.',
  unknown: 'Sonuç bilinmiyor. Aynı işlem aynı anahtarla yeniden gönderilebilir.',
  denied: 'Bu işlem için yetkiniz yok.',
  unavailable: 'Servis şu anda kullanılamıyor.',
  conflict: 'Kayıt başka bir işlemle değişti; yeniden açıp tekrar deneyin.',
  refused: 'İşlem reddedildi',
  done: 'İşlem kaydedildi.',
} as const

/** A refusal code in the user's words where one is known; the code itself otherwise (never hidden). */
export const ISSUE_TEXT: Readonly<Record<string, string>> = {
  instrument_duplicate: 'Bu çek/senet portföyde zaten kayıtlı.',
  instrument_bank_name_required: 'Çekin bankası zorunludur.',
  instrument_transition_not_allowed: 'Bu durumdayken bu işlem yapılamaz.',
  instrument_date_before_previous_movement: 'Tarih önceki hareketten önce olamaz.',
  instrument_bank_mismatch: 'Çek hangi bankaya verildiyse o banka hesabına tahsil edilir.',
  bank_account_ineligible: 'Banka hesabı bu çek/senet için uygun değil (onaylı ve aynı para biriminde olmalı).',
  finance_period_not_open: 'Bu tarih için muhasebe dönemi açık değil.',
  finance_period_rule_unavailable: 'Dönem kontrolü yapılamadı.',
  settings_decimal_scale_exceeded: 'Tutarın ondalık hanesi izin verilenden fazla.',
  settings_money_profile_not_found: 'Bu para birimi için onaylı para profili yok.',
  party_account_ineligible: 'Cari hesap uygun değil.',
  party_account_unavailable: 'Cari hesap şu anda doğrulanamıyor.',
  instrument_endorsee_not_supplier: 'Seçilen cari hesap tedarikçi değil; ciro yalnız tedarikçiye yapılır.',
  instrument_endorsee_same_account: 'Evrak kendi müşterisinin cari hesabına ciro edilemez.',
  instrument_endorsement_not_due: 'Ciro edilen evrak vadesi gelmeden ödendi olarak kaydedilemez.',
  identity_required: 'Zorunlu bir kimlik alanı eksik; seçimleri kontrol edin.',
  instrument_identity_invalid: 'Çek/senet kimliği veya sürümü geçersiz; kaydı yeniden açıp tekrar deneyin.',
  instrument_endorsed_on_required: 'Ciro tarihi zorunludur.',
  instrument_date_before_allocation: 'Karşılıksız tarihi, ciro dağıtımının tarihinden önce olamaz.',
  instrument_settlement_items_invalid: 'Toplu ödeme için 1 ile 100 arasında farklı evrak seçin.',
  version_conflict: 'Kayıt başka bir işlemle değişti; listeyi yenileyip tekrar deneyin.',
  finance_allocation_exceeds_source: 'Tutar, cironun dağıtılmamış kısmını aşıyor.',
  finance_allocation_exceeds_open_item: 'Tutar, fatura satırının açık tutarını aşıyor.',
  finance_allocation_exceeds_transferred_amount: 'Tutar, bu carinin fatura satırında ulaşabildiği açık tutarı aşıyor.',
  finance_allocation_amount_invalid: 'Tutar geçersiz (ondalık hanesi kaynaktan fazla olamaz).',
  finance_allocation_source_not_endorsed: 'Yalnız ciro edilmiş (karşılıksız dönmemiş) evrak faturaya dağıtılabilir.',
  finance_allocation_reference_invalid: 'Fatura satırı bu evrakın müşteri cari hesabına ait ve açık olmalı.',
  finance_allocation_reference_not_found: 'Evrak veya fatura satırı bulunamadı.',
  finance_allocation_direction_mismatch: 'Ciro yalnız müşteri alacağı (satış faturası) satırına dağıtılır.',
  finance_allocation_cross_currency_unsupported: 'İki farklı döviz arasında dağıtım yapılmaz; taraflardan biri TL olmalı.',
  finance_allocation_amount_currency_invalid: 'Farklı para birimli dağıtımda tutar dövizli tarafın para biriminde girilir.',
  finance_allocation_rate_unavailable: 'Ciro gününün TCMB döviz satış kuru bulunamadı; kur kaydedilince tekrar deneyin.',
  finance_allocation_economic_date_invalid: 'Dağıtım tarihi ciro tarihinden önce olamaz.',
  finance_allocation_state_invalid: 'Dağıtım bu durumdayken değiştirilemez.',
  finance_allocation_id_in_use: 'Bu dağıtım kimliği başka bir dağıtımda kullanılmış; formu yeniden açıp tekrar deneyin.',
}

// Risk view (user decision 2026-09-27): facts only, no limit or warning (OPEN-010).
export const RISK_TITLE = 'Çek/senet riski'
export const RISK_NOTICE =
  'Müşteri borcu çek/senet tahsil edildiğinde veya tedarikçiye ciro edildiğinde kapanır; risk durumu ayrıca izlenir. '
  + 'Ciro edilen evrak ödenene kadar açık riskte kalır. Tablo seçilen günün resmidir: o güne kadar alınmış '
  + 'çek/senetler, o gün geçerli durumlarıyla. Yalnız olgular gösterilir: limit veya uyarı eşiği yoktur.'
export const RISK_AS_OF = 'Tarih itibarıyla'
export const RISK_EMPTY = 'Çek/senet riski yok.'
export const RISK_UNAVAILABLE = 'Çek/senet riski şu anda alınamıyor.'
export const RISK_CUSTOMERS = 'Carilere göre'
// SINAN-CEVAP 7699654748: shown only when the server says a live dishonoured instrument is shown at its whole face value.
export const RISK_UNCAPPED_NOTE =
  'Kendi açık kalemi olmayan karşılıksız/protestolu çek ve senetler bu görünümde tam tutarıyla gösterilir: geçmiş bir '
  + 'tarihte açık alacak sınırı uygulanmaz. Satış riskinde bu evraklar müşterinin açık alacağıyla sınırlanır.'

export const RISK_LABEL: Readonly<Record<CustomerInstrumentRiskBucketName, string>> = {
  inPortfolioNotDue: 'Portföyde — vadesi gelmemiş',
  inPortfolioOverdue: 'Portföyde — vadesi geçmiş',
  atBankForCollection: 'Bankada (tahsilde)',
  dishonoured: 'Karşılıksız / protestolu',
  returnedToCustomer: 'Müşteriye iade edildi',
  collected: 'Tahsil edildi',
  endorsed: 'Tedarikçiye ciro edildi — ödenmesi bekleniyor',
  endorsementSettled: 'Ciro edildi — ödendi',
  openExposure: 'Açık risk (tahsil, iade veya ciro ödemesi tamamlanmamış)',
}

/** P2-f1c (SINAN-CEVAP 7568133617 madde 1): vadesi geçmiş cirolu evraklar listesi ve toplu "ödendi" işareti. */
export const OVERDUE = {
  title: 'Vadesi geçmiş cirolu evraklar',
  notice: 'Tedarikçiye ciro edilmiş, vadesi seçilen günden önce olan ve henüz ödendi işaretlenmemiş evraklar. '
    + 'Ödendi işareti her evrak için ayrı bir kayıttır; biri reddedilirse diğerleri etkilenmez.',
  subject: 'vadesi geçmiş cirolu evrak listesi',
  asOf: 'Vade şu günden önce',
  occurredOn: 'Ödeme tarihi',
  note: 'Not (opsiyonel)',
  empty: 'Vadesi geçmiş, ödenmesi beklenen cirolu evrak yok.',
  windowFull: 'Liste ilk 200 evrakı gösteriyor; işaretledikten sonra yenileyin.',
  select: 'Seç',
  selectAll: 'Tümünü seç',
  submit: 'Seçilenleri ödendi olarak kaydet',
  submitting: 'Kaydediliyor',
  nothingSelected: 'Önce en az bir evrak seçin.',
  resultTitle: 'Toplu ödeme sonucu',
  succeeded: 'ödendi olarak kaydedildi',
  replayed: 'daha önce kaydedilmişti (aynı istek)',
  caption: 'Vadesi geçmiş cirolu evraklar',
} as const

/** P2-f1c (madde 2): ciro, tahsilat gibi faturaya dağıtılır; karşılıksız dönerse dağıtım ters kayıtla geri alınır. */
export const ALLOCATION = {
  title: 'Faturaya dağıtım',
  subject: 'ciro dağıtımları',
  notice: 'Ciro, tahsilat gibi müşterinin açık fatura satırlarına dağıtılır ve onları kapatır. Evrak karşılıksız '
    + 'dönerse dağıtımlar ters kayıtla geri alınır; kayıt silinmez. Farklı para birimli fatura satırına dağıtım, '
    + 'dövizli tahsilat gibi ciro gününün TCMB döviz satış kuruyla yapılır; kur farkı ayrıca kaydedilir.',
  original: 'Nominal tutar',
  unallocated: 'Dağıtılmamış tutar',
  empty: 'Bu ciro henüz faturaya dağıtılmadı.',
  caption: 'Ciro dağıtımları',
  columnOpenItem: 'Fatura satırı',
  columnDate: 'Dağıtım tarihi',
  columnAmount: 'Tutar',
  columnStatus: 'Durum',
  columnAction: 'İşlem',
  active: 'Etkin',
  release: 'Dağıtımı geri al',
  releaseReason: 'Geri alma gerekçesi',
  releaseDate: 'Geri alma tarihi',
  openItem: 'Açık fatura satırı',
  openItemPlaceholder: 'Fatura satırı seçin',
  openItemsLoading: 'Açık fatura satırları yükleniyor',
  openItemsEmpty: 'Bu sayfada müşterinin açık fatura satırı yok.',
  openItemsUnavailable: 'Açık fatura satırları şu anda alınamıyor.',
  openItemsMore: 'Sonraki fatura satırları',
  amount: 'Dağıtılacak tutar',
  amountCurrency: 'Tutarın para birimi',
  amountCurrencyHint: 'Farklı para birimli satırda tutar dövizli tarafın para biriminde girilir; TL karşılığı ciro gününün '
    + 'kuruyla sunucuda hesaplanır.',
  columnItemSide: 'Fatura tarafı',
  rate: (rate: string, day: string) => `kur ${rate} (${day})`,
  date: 'Dağıtım tarihi',
  reason: 'Gerekçe',
  submit: 'Faturaya dağıt',
  done: 'Dağıtım kaydedildi.',
  released: 'Dağıtım geri alındı.',
} as const

export function openItemChoiceLabel(dueOn: string | null, outstanding: string): string {
  return `Vade ${dueOn ?? '—'} · açık ${outstanding}`
}

export const RELEASE_KIND_LABEL: Readonly<Record<'Command' | 'Dishonour' | 'InvoiceCancellation', string>> = {
  Command: 'Geri alındı',
  Dishonour: 'Karşılıksız — ters kayıtla geri alındı',
  InvoiceCancellation: 'Fatura iptaliyle geri alındı',
}

// ---------------------------------------------------------------------------------
// H-4: the list's server-side filters, its footer and the portfolio slips (bordro PDF).
// ---------------------------------------------------------------------------------

export const LIST_TABLE_LABEL = 'Müşteri çek ve senetleri'
export const PORTFOLIO_FILTERED_SUBJECT = 'çek/senet listesi'

export const LIST_FILTER = {
  title: 'Listeyi filtrele',
  dueFrom: 'Vade başlangıcı',
  dueTo: 'Vade bitişi',
  status: 'Durum',
  statusAll: 'Tüm durumlar',
  bank: 'Banka adı içerir',
  apply: 'Filtrele',
  clear: 'Filtreyi temizle',
  invalidRange: 'Vade başlangıcı vade bitişinden sonra olamaz.',
  invalidDate: 'Vade tarihlerini eksiksiz girin.',
  active: 'Filtre uygulandı; liste ve toplamlar sunucuda süzüldü.',
} as const

export const LIST_FOOTER = {
  title: 'Liste toplamı',
  label: 'Para birimine göre liste toplamı',
  currency: 'Para birimi',
  count: 'Evrak sayısı',
  amount: 'Tutar toplamı',
  remaining: 'Kalan (tahsil edilmemiş)',
  notice: 'Toplamlar sunucudan gelir ve filtreye uyan bütün evrakları kapsar (yalnız bu sayfayı değil). Kalan; portföyde, '
    + 'bankada, karşılıksız/protestolu ve ciroda henüz ödenmemiş evrakların müşteri risk ekranındaki evraklı risk tutarıdır. '
    + 'Açılışta ters kaydı yapılmış evraklar listede görünür ama toplamlara yalnız o durumla filtrelendiğinde girer.',
} as const

export const SLIP = {
  title: 'Bordro yazdır',
  notice: 'Giriş bordrosu aralıkta müşteriden alınan ve bankadan portföye geri alınan evrakları; çıkış bordrosu ciro '
    + 'edilen, bankaya tahsile verilen ve müşteriye iade edilen evrakları hareket tarihine göre listeler. Tahsil edilen '
    + 'evraklar ve açılışta devreden evraklar bordroya girmez.',
  from: 'Hareket tarihi başlangıcı',
  to: 'Hareket tarihi bitişi',
  entry: 'Çek Giriş Bordrosu',
  exit: 'Çek Çıkış Bordrosu',
  busy: 'Bordro hazırlanıyor…',
  invalid: 'Geçerli bir hareket tarihi aralığı seçin (başlangıç bitişten sonra olamaz).',
  saved: (fileName: string) => `Bordro indirildi: ${fileName}`,
  denied: 'Bordroyu görme yetkiniz yok.',
  unauthenticated: 'Oturum sonlandı; yeniden giriş yapın.',
  tooMany: 'Aralıkta tek bordroya sığmayacak kadar çok hareket var; aralığı daraltın.',
  unavailable: 'Bordro şu anda hazırlanamıyor; kısa süre sonra tekrar deneyin.',
  failed: 'Bordro alınamadı; bağlantıyı kontrol edip tekrar deneyin.',
} as const
