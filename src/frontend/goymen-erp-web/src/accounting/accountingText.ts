/**
 * Accounting user texts (Turkish). Kept in one file so they are localizable; no server prose is
 * shown to the user — the client branches on stable codes and statuses only.
 */

import type { PeriodFailure, PeriodUnknown } from './commandApi'
import type { JournalKind, PeriodStatus } from './contract'
import type { JournalReversalFailure } from './journalReversalApi'
import type { NormalJournalFailure } from './normalJournalApi'
import { openingRefusalText } from './openingJournalText'

/** M-01, YOL-D258: vouchers that Mikro owns are never in these screens, so no balance of theirs is the official one. */
export const INVOICE_VOUCHERS_IN_MIKRO_NOTE = 'Fatura ve satış maliyeti fişleri burada eksik olabilir: sahibi Mikro olan ya da belirlenmemiş fiş ERP\'de oluşmaz. Bu mizan resmî bakiye değildir.'
/** YOL-D258: the refusal of every cost approval while the ERP does not own that voucher. */
export const COST_VOUCHER_OWNER_CODE = 'accounting_cost_voucher_owner_not_erp'
export const COST_VOUCHER_OWNER_TEXT = 'Fiş yazılmadı: resmî fişi Mikro\'da ya da resmî defter sahibi tanımlı değil. ERP yalnız yönetim maliyetini gösterir.'
export const INVOICE_JOURNALS_IN_MIKRO_NOTE = 'Fatura ve satış maliyeti fişleri burada eksik olabilir: sahibi Mikro olan ya da belirlenmemiş fiş ERP\'de oluşmaz. Bu listeden çıkan bakiye resmî bakiye değildir.'

export const PERIODS_TITLE = 'Muhasebe Dönemleri'
export const PERIODS_INTRO =
  'Bir dönem, onu hazırlayandan farklı bir yetkili onaylayana kadar açılmaz ve kayıt almaz. Kapanmış bir döneme yeni kayıt girmez; düzeltme açık bir dönemde yeni kayıtla yapılır.'
export const PROPOSE_LINK = 'Yeni dönem öner'
export const MORE = 'Daha fazla'

export const PERIOD_STATUS_LABEL: Readonly<Record<PeriodStatus, string>> = {
  Proposed: 'Önerildi — onay bekliyor',
  Open: 'Açık',
  Closed: 'Kapalı',
}

export const OWN_PROPOSAL = 'Sizin öneriniz — başka bir yetkili onaylamalı'
export const APPROVE = 'Onayla'
export const APPROVE_CONFIRM_TEXT =
  'Onaydan sonra dönem açılır ve kayıt alır. Onay tektir; dönemi öneren kişi onaylayamaz.'
export const APPROVE_CONFIRM = 'Evet, onayla'
export const CLOSE = 'Kapat'
export const CLOSE_CONFIRM_TEXT = 'Kapanış ve sonraki açık döneme bakiye devri birlikte kaydedilir. Sonraki dönem açık değilse ikisi de reddedilir. Yeniden açma farklı yetkilinin onayını gerektirir.'
export const CLOSE_CONFIRM = 'Evet, kapat'
export const PERIOD_WAITS_TEXT = {
  subject: 'dönemde bekleyen kayıtlar', none: 'Bu dönemde bekleyen kayıt görünmüyor.',
  intro: 'Bu dönemde bekleyen kayıtlar var ya da bazıları okunamadı. Bu bilgi kapatmayı engellemez.',
  documents: 'Fişi oluşmamış belge', vouchers: 'Belgeden hazırlanan, onay bekleyen fiş',
  drafts: 'Elle hazırlanan, onay bekleyen fiş', costs: 'Fişi kesinleşmemiş stok maliyeti', differences: 'Malı yolda, fiyat farkı bekleyen alış faturası',
  receipts: 'Stok sınıfı seçilmemiş mal kabulü', undated: 'Tarihi okunamayan bekleyen belge (bu dönemden olabilir)', unread: 'okunamadı',
} as const
export const CANCEL = 'Vazgeç'
export const APPROVED_NOTICE = 'Dönem açıldı. Liste sunucudan yeniden okundu.'
export const CLOSED_NOTICE = 'Dönem kapandı ve devir fişi kaydedildi. Liste sunucudan yeniden okundu.'
export const REPLAYED_NOTICE = 'Bu işlem daha önce kaydedilmişti; sunucunun ilk cevabı gösterildi. Liste yeniden okundu.'
export const JOURNALS_OF_PERIOD = 'Fişleri'

export const PROPOSE_TITLE = 'Yeni dönem öner'
export const PROPOSE_INTRO =
  'Öneri kaydedilir ancak başka bir yetkili onaylayana kadar açılmaz. Şirketin başka bir dönemiyle çakışan tarih kabul edilmez.'
export const STARTS_ON = 'Başlangıç'
export const ENDS_ON = 'Bitiş'
export const PROPOSE_SUBMIT = 'Öner'
export const PROPOSED_NOTICE = 'Dönem önerildi; açılması için başka bir yetkili onaylamalı.'
export const BACK_TO_PERIODS = 'Dönemlere dön'
export const DATE_REQUIRED = 'Başlangıç ve bitiş tarihini girin.'
export const DATE_ORDER = 'Bitiş tarihi başlangıçtan önce olamaz.'

export const JOURNALS_TITLE = 'Muhasebe Fişleri'
export const JOURNALS_INTRO =
  'Fişler kaynak kayıtlardan türetilir ve burada yalnız okunur. Bir fiş ikinci bir para hareketi değildir.'
export const JOURNAL_KIND_LABEL: Readonly<Record<JournalKind, string>> = {
  Original: 'Asıl',
  Reversal: 'Ters kayıt',
  Correction: 'Düzeltme',
}
export const OPEN_JOURNAL = 'Aç'
export const JOURNAL_DETAIL_TITLE = 'Muhasebe fişi'
export const DERIVED_NOTE = 'Bu fiş bir kaynak kaydının türev muhasebe kaydıdır; ikinci bir para hareketi değildir.'
export const PERIOD_FILTER_NOTE = 'Yalnız bir dönemin fişleri gösteriliyor.'
export const ALL_JOURNALS = 'Tüm fişler'

// Technical references are never presented as names (Business 5745076917). The chart of accounts is an open
// decision (NEEDS-BUSINESS 5740501573), so a journal line carries an account REFERENCE with no account name;
// a source record's name belongs to its owner module, which this screen does not read.
export const ACCOUNT_COLUMN = 'Hesap referansı'
export const UNMAPPED_ACCOUNT = 'Eşlenmemiş hesap'
export const ACCOUNT_REF_NOTE =
  'Hesap planı henüz tanımlı değil: satırlar hesap adı değil, eşlenmemiş bir hesap referansı taşır.'
export const SOURCE_RECORD = 'Kaynak kayıt'
export const OPEN_LINKED_JOURNAL = 'Bağlı fişi aç'
export const REF_PREFIX = 'ref.'

/** The last eight characters of a technical id, labelled as a reference; the full id stays in the title only. */
export const shortRef = (id: string) => `${REF_PREFIX} …${id.slice(-8)}`

export const QUEUES_TITLE = 'Muhasebe Kontrol'
export const EXCEPTIONS_TITLE = 'Eşleme bekleyenler'
export const EXCEPTIONS_NOTE = 'Eksik eşleme hiçbir hesaba tahminle kaydedilmez.'
export const PENDING_TITLE = 'Tutar bekleyenler'
export const PENDING_NOTE = 'Bilinmeyen tutar sıfır sayılmaz.'
export const EMPTY_EXCEPTIONS = 'Eşleme bekleyen kayıt yok.'
export const EMPTY_PENDING = 'Tutar bekleyen kayıt yok.'

export const UNKNOWN_TITLE = 'Sonuç bilinmiyor'
export const UNKNOWN_ACTION_HELP =
  'İşlem kendiliğinden tekrarlanmadı. Aynı işlemi yeniden gönderebilirsiniz; sunucu aynı isteğe ilk cevabını verir. Yeni işlem başlatmayın, sayfayı yenilemeyin; böylece işlem iki kez kaydedilmez.'
export const RESEND = 'Aynı işlemi yeniden gönder'
export const FAILED_TITLE = 'Kaydedilmedi'

const CODE_TEXT: Readonly<Record<string, string>> = {
  accounting_period_overlap: 'Bu tarihler şirketin kayıtlı bir dönemiyle çakışıyor.',
  accounting_period_conflict: 'Aynı dönem kimliği başka tarihlerle kayıtlı.',
  accounting_period_preparer_conflict: 'Aynı dönem kimliğini başka bir kişi önerdi.',
  accounting_period_not_proposed: 'Dönem artık öneri değil; liste yeniden okundu.',
  accounting_period_not_open: 'Yalnız açık bir dönem kapatılır.',
  accounting_period_carry_target_not_open: 'Kapanış ve devir için önce sonraki dönemi açın; bu işlemde kapanış veya devir kaydedilmedi.',
  accounting_period_already_closed: 'Dönem zaten kapalı.',
  accounting_period_invalid: 'Dönem tarihleri geçerli değil.',
}

export function failureText(failure: PeriodFailure): string {
  switch (failure.kind) {
    case 'validation':
      return 'İstek geçerli değil.'
    case 'unauthenticated':
      return 'Oturumunuz sona erdi.'
    case 'forbidden':
      return 'Bu işlem için yetkiniz yok. Dönemi öneren kişi kendi önerisini onaylayamaz.'
    case 'not-found':
      return 'Dönem bulunamadı.'
    case 'version-conflict':
      return 'Dönem siz okurken değişti. Liste yeniden okundu; güncel hâline göre yeniden deneyin.'
    case 'idempotency-conflict':
      return 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi. Hiçbir şey varsayılmadı.'
    case 'concurrent-change':
      return 'Aynı anda başka bir yazma oldu; hiçbir şey kaydedilmedi. Liste yeniden okundu.'
    case 'period-conflict':
    case 'rule':
      return CODE_TEXT[failure.code] ?? `Kural reddetti (${failure.code}).`
    case 'unsupported-media':
      return 'İstek biçimi desteklenmiyor.'
  }
}

export function unknownText(unknown: PeriodUnknown): string {
  switch (unknown.kind) {
    case 'offline':
      return 'Bağlantı yok; işlemin sonucu bilinmiyor.'
    case 'network-error':
      return 'Sunucudan cevap gelmedi; işlemin sonucu bilinmiyor.'
    case 'service-unavailable':
      return 'Hizmet şu an cevap veremedi; işlemin sonucu bilinmiyor.'
    case 'unexpected-success':
    case 'undecodable':
      return 'Sunucunun cevabı okunamadı; işlemin sonucu bilinmiyor.'
    case 'aborted':
      return 'Önceki işlemin sonucu bilinmiyor.'
  }
}

// ---------------------------------------------------------------------------------
// ACC-V1 journal reversal (Business #66/5827281417): propose, then ANOTHER person approves.
// ---------------------------------------------------------------------------------

export const REVERSAL_TITLE = 'Ters kayıt öner'
export const REVERSAL_INTRO =
  'Öneri kaydedilir; asıl fiş değişmez ve ters fiş henüz oluşmaz. Ters fişi, öneriyi yapandan farklı ve onay yetkisi olan bir kişi onaylayınca sistem oluşturur.'
export const REVERSAL_PERIOD = 'Ters kaydın dönemi (kimlik)'
export const REVERSAL_TRANSACTION_DATE = 'İşlem tarihi'
export const REVERSAL_ACCOUNTING_DATE = 'Muhasebe tarihi'
export const REVERSAL_VALUE_DATE = 'Valör tarihi (isteğe bağlı)'
export const REVERSAL_REASON = 'Gerekçe'
export const REVERSAL_SUBMIT = 'Ters kayıt öner'
export const REVERSAL_PROPOSED = 'Ters kayıt önerisi kaydedildi ve onay bekliyor. Asıl fiş değişmedi.'
export const REVERSAL_REPLAYED = 'Bu öneri daha önce kaydedilmişti; sunucunun kayıtlı cevabı gösterildi.'
export const REVERSAL_OPEN_APPROVAL = 'Onay ekranını aç'

export const REVERSAL_APPROVAL_TITLE = 'Ters kayıt onayı'
// The proposer sees no decision button (maker ≠ checker); the server refuses it too. There is no withdrawal either.
export const REVERSAL_OWN_PROPOSAL = 'Öneren kendi önerisini reddedemez ve onaylayamaz; geri çekme de yoktur.'
export const REVERSAL_APPROVE = 'Ters kaydı onayla'
export const REVERSAL_APPROVED = 'Onaylandı: ters fiş oluşturuldu. Asıl fiş ve ters fiş birbirine bağlı kalır.'
// The manager approved, but the proposal waits for the general manager: no reversal journal exists yet.
export const REVERSAL_APPROVED_AWAITING_GM = 'Onaylandı; Genel Müdür onayı bekliyor, ters fiş henüz yazılmadı.'
export const REVERSAL_OPEN_SOURCE = 'Asıl fişi aç'
export const REVERSAL_OPEN_REVERSAL = 'Ters fişi aç'
export const REVERSAL_REREAD = 'Öneriyi yeniden oku'
// The first approver's (manager's) rejection of a pending proposal: it writes no journal.
export const REVERSAL_REJECT = 'Reddet'
export const REVERSAL_REJECT_REASON = 'Ret gerekçesi'
export const REVERSAL_REJECT_REASON_ISSUE = 'Ret gerekçesi boş olamaz ve 1024 karakteri geçemez.'
export const REVERSAL_REJECTED = 'Öneri reddedildi: ters fiş oluşturulmadı, asıl fiş değişmedi.'
export const REVERSAL_REJECT_REPLAYED = 'Bu ret daha önce kaydedilmişti; sunucunun kayıtlı cevabı gösterildi.'
export const REVERSAL_DECIDED_BY: Readonly<Record<'Approved' | 'Rejected', string>> = {
  Approved: 'Onaylayan',
  Rejected: 'Reddeden',
}

export const REVERSAL_STATUS_LABEL: Readonly<Record<'Pending' | 'Approved' | 'Rejected' | 'AwaitingGeneralManager', string>> = {
  Pending: 'Onay bekliyor',
  AwaitingGeneralManager: 'Genel müdür onayı bekliyor',
  Approved: 'Onaylandı — ters fiş oluşturuldu',
  Rejected: 'Reddedildi',
}

export const REVERSAL_FORM_ISSUE: Readonly<Record<'periodId' | 'transactionDate' | 'accountingDate' | 'valueDate' | 'reason', string>> = {
  periodId: 'Geçerli bir dönem kimliği girin.',
  transactionDate: 'İşlem tarihini girin.',
  accountingDate: 'Muhasebe tarihini girin.',
  valueDate: 'Valör tarihi geçerli değil.',
  reason: 'Gerekçe boş olamaz ve 1024 karakteri geçemez.',
}

const REVERSAL_CODE_TEXT: Readonly<Record<string, string>> = {
  accounting_journal_reversal_source_journal_not_found: 'Bu şirkette terslenecek fiş bulunamadı.',
  accounting_journal_reversal_period_not_found: 'Bu şirkette seçilen dönem bulunamadı.',
  accounting_journal_reversal_closed_by_receivable:
    'Bu masraf fişini reddedilen ödemenin alacak fişi kapatıyor; ayrıca ters çevrilemez. Önce alacak fişini ters çevirin.',
  accounting_journal_reversal_opening_journal_closed:
    'Açılış fişinin ters kaydı karar bekliyor (OPEN-ACF-1). Düzeltme fişiyle düzeltin.',
  accounting_invalid_reference: 'Fiş veya dönem bağlantısı geçerli değil.',
  accounting_reversal_of_reversal: 'Bir ters kayıt yeniden terslenemez.',
  accounting_period_closed: 'Seçilen dönem kapalı; ters kayıt açık bir döneme yapılmalı.',
  accounting_period_does_not_cover_date: 'Muhasebe tarihi seçilen dönemin içinde değil.',
  accounting_period_not_open: 'Seçilen dönem henüz onaylanıp açılmadı; öneri beklemede kaldı.',
  accounting_period_not_found: 'Önerideki dönem artık bulunamıyor.',
  accounting_journal_tl_equivalent_missing:
    'Asıl dövizli fişin satırlarında geçerli kur ve TL karşılığı yok; ters kayıt yazılmadı, öneri beklemede kaldı. Önce asıl fişin kur bilgisini netleştirin.',
}

const REVERSAL_AWAITING_GENERAL_MANAGER = 'Öneri Genel Müdür onayını bekliyor; ilk onay adımında artık karar verilemez.'

/**
 * The rejection's refusals. A 403 here is a command refusal (four-eyes), not a lost grant: it is written out and the
 * page stays. A changed proposal is read again by the page.
 */
export function reversalRejectFailureText(failure: JournalReversalFailure): string {
  switch (failure.kind) {
    case 'forbidden':
      return (
        'Bu öneriyi reddedemezsiniz: öneren kişi, Finans reddine bağlı öneride ödemeyi reddeden veya kaydeden kişi bu ' +
        'öneride karar veremez (dört göz kuralı). Hiçbir şey kaydedilmedi.'
      )
    case 'version-conflict':
    case 'concurrent-change':
      return 'Öneri siz okurken değişti; hiçbir şey kaydedilmedi. Güncel hâli yeniden okundu.'
    default:
      return reversalFailureText(failure)
  }
}

export function reversalFailureText(failure: JournalReversalFailure): string {
  switch (failure.kind) {
    case 'validation':
      return 'İstek geçerli değil.'
    case 'unauthenticated':
      return 'Oturumunuz sona erdi.'
    case 'forbidden':
      return 'Bu işlem için yetkiniz yok. Öneriyi yapan kişi kendi önerisini onaylayamaz.'
    case 'not-found':
      return 'Ters kayıt önerisi bulunamadı.'
    case 'version-conflict':
      return 'Öneri siz okurken değişti. Güncel hâlini yeniden okuyun.'
    case 'idempotency-conflict':
      return 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi. Hiçbir şey varsayılmadı.'
    case 'concurrent-change':
      return 'Aynı anda başka bir yazma oldu; hiçbir şey kaydedilmedi.'
    case 'content-conflict':
      return 'Aynı öneri kimliği başka içerikle kayıtlı; hiçbir şey değişmedi.'
    case 'not-pending':
      return 'Öneri artık onay beklemiyor.'
    case 'awaiting-general-manager':
      return REVERSAL_AWAITING_GENERAL_MANAGER
    case 'posting-conflict':
      return 'Ters fiş oluşturulamadı; hiçbir şey kaydedilmedi.'
    case 'rule':
      return REVERSAL_CODE_TEXT[failure.code] ?? `Kural reddetti (${failure.code}).`
    case 'unsupported-media':
      return 'İstek biçimi desteklenmiyor.'
  }
}

// ---------------------------------------------------------------------------------
// ACC-V1 normal journal drafts (BLG-05: every user text of NormalJournalDraftPages lives here)
// ---------------------------------------------------------------------------------

export const NORMAL_JOURNAL_TEXT = {
  contextSubject: 'muhasebe şirket bağlamı',
  draftTitle: 'Normal fiş taslağı',
  draftSubject: 'normal fiş taslağı',
  createTitle: 'Yeni normal fiş taslağı',
  createdTitle: 'Normal fiş taslağı kaydedildi',
  createHelp:
    'Hesaplar yalnız sunucudaki onaylı Mikro aynası ve posting rule ile doğrulanır. Sağlayıcı hazır değilse kayıt yapılmaz.',
  invalidSourceAndDates: 'Kaynak ve tarihler geçerli olmalıdır.',
  reason: 'Gerekçe',
  draftStatuses: { Draft: 'Taslak', Approved: 'Onaylandı', Rejected: 'Genel Müdür reddetti',
    AwaitingGeneralManager: 'Genel Müdür onayı bekliyor; fiş henüz kaydedilmedi' },
  reasonRequired: 'Gerekçe yazın. Belgesi olmayan elle fiş gerekçesiz kaydedilmez.',
  preparationRequired: 'Kaynağın onaylı hesap hazırlığı yüklenmelidir.',
  invalidLines: 'Her satırda geçerli hesap, taraf ve pozitif tutar gerekir.',
  reopen: 'Kaydı kapat ve yeniden aç',
  openApproval: 'Onay ekranını aç',
  createUnknown: 'Sonuç belirsiz. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı içerikle yeniden gönderin. Böylece işlem iki kez kaydedilmez.',
  approvalUnknown: 'Onay sonucu bilinmiyor.',
  resend: 'Aynı isteği yeniden gönder',
  source: 'Onaylı finans kaynağı',
  sourceMode: 'Kaynak grubu',
  manualSources: 'Kaydedilmiş manuel tahsilatlar',
  financialSources: 'Muhasebeye ulaşan masraf ve virmanlar',
  creditSources: 'Onaylanmış gerçek kredi hareketleri',
  expenseSource: 'Masraf ödemesi',
  receiptSource: 'Banka tahsilatı',
  sourceWaiting: 'bekliyor',
  sourceDrafted: 'taslağı var',
  sourceDraftedHelp: 'Bu belge için zaten taslak var. Yalnız bir taslak fişe dönüşebilir; yenisini hazırlamadan önce mevcut taslağa bakın.',
  transferSource: 'Aynı para biriminde virman',
  exchangeSource: 'Döviz bozdurma — defter değeri onayı bekliyor',
  approvedExchangeSource: 'Döviz bozdurma — onaylı defter değeri',
  targetBookValueUnavailable: 'Hedef dövizin gerçek TL defter değeri kaydedilmemiş; muhasebe fişi hazırlanamaz.',
  sourceExactAmounts: 'Gerçek kaynak ve onaylı hesap eşlemesinin fiş satırlarını kullan',
  sourceExactHelp: 'Bu satırlar gerçek işlem, belgeli kaynak defter değeri ve onaylı hedef TL değerinden gelir. TCMB karşılaştırması muhasebe tutarı değildir.',
  sourceAmount: 'Kaynak tutarı',
  receivedSourceHelp: 'Bu listeye alınmış kaynaklar henüz muhasebe fişi değildir. Taslak hazırlama ve farklı yetkilinin onayı ayrıca gerekir.',
  bindingUnavailable: 'Bu kaynak için onaylı hesap eşlemesi yok. Eşleme tamamlanmadan fiş taslağı hazırlanamaz.',
  chooseSource: 'Kaynak seçin',
  transactionDate: 'İşlem tarihi',
  accountingDate: 'Muhasebe tarihi',
  valueDate: 'Valör tarihi',
  sourcesSubject: 'yetkili finans kaynakları',
  sourcesEmpty: 'Bu kaynak grubunda fiş hazırlığı için seçilebilecek kayıt yok.',
  preparationSubject: 'onaylı hesap hazırlığı',
  preparationUnreadable: 'Kaynağın onaylı hesap hazırlığı okunamadı.',
  account: 'Onaylı hesap',
  chooseAccount: 'Hesap seçin',
  debit: 'Borç',
  credit: 'Alacak',
  amount: 'Tutar',
  removeLine: 'Satırı kaldır',
  addLine: 'Satır ekle',
  saveDraft: 'Taslağı kaydet',
  closeForm: 'Formu kapat',
  preparationChanged: 'Onaylı hesap hazırlığı değişti. Seçimleri yenileyin.',
  refreshPreparation: 'Hazırlığı yenile',
  status: 'Durum',
  version: 'Sürüm',
  sourceRef: 'Kaynak',
  postingRule: 'Posting rule',
  lineNumber: 'Satır',
  lineAccount: 'Hesap',
  // BLG-05b: accounts are named by the draft's own frozen account plan.
  accountLoading: 'Hesap adı yükleniyor…',
  accountUnavailable: 'Hesap adı bulunamadı',
  accountReadFailed: 'Hesap adı okunamadı',
  accountsSubject: 'taslak satırlarının hesap adları',
  rereadDraft: 'Taslağı yeniden oku',
  lineSide: 'Taraf',
  approve: 'Normal taslağı onayla',
  openPostedJournal: 'Oluşturulan fişi aç',
  backToJournals: 'Fişlere dön',
  // BLG-05: the approval period is chosen from the readable open periods, never typed as an id.
  period: 'Onay dönemi',
  choosePeriod: 'Açık dönem seçin',
  periodsSubject: 'açık muhasebe dönemleri',
  periodListUnavailable:
    'Onay dönemi seçmek için muhasebe dönemlerini görme yetkisi gerekir. Bu yetki olmadan onay verilemez.',
  noOpenPeriod: 'Bu şirkette açık muhasebe dönemi yok. Önce bir dönemin açılması gerekir.',
  morePeriods: 'Daha eski dönemleri yükle',
  morePeriodsFailed: 'Daha eski dönemler yüklenemedi. Aynı düğmeyle yeniden deneyin.',
  periodsRestarted: 'Dönem listesi bu arada değişti; liste baştan yüklendi.',
  periodRequired: 'Bir açık dönem seçin.',
} as const

/** A draft line's account as its frozen plan names it: code and name. */
export function accountLabel(code: string, name: string): string {
  return `${code} — ${name}`
}

export function normalDraftSavedText(version: number): string {
  return `Taslak sürüm ${version} olarak kaydedildi.`
}

export function normalPreparationVersionsText(accountPlanVersion: string, ruleVersion: string): string {
  return `Onaylı ayna ${accountPlanVersion}; kural ${ruleVersion}.`
}

export function normalSourceRefText(sourceId: string): string {
  return `Kaynak ref. ...${sourceId.slice(-8)}`
}

/** An open period as the approver reads it: its date range, and whether it holds the draft's accounting date. */
export function approvalPeriodLabel(startsOn: string, endsOn: string, holdsAccountingDate: boolean): string {
  return holdsAccountingDate
    ? `${startsOn} – ${endsOn} (taslağın muhasebe tarihi bu dönemde)`
    : `${startsOn} – ${endsOn}`
}

/** The server's stable rule codes for a period that can no longer take the draft (422). */
const NORMAL_JOURNAL_CODE_TEXT: Readonly<Record<string, string>> = {
  accounting_period_closed: 'Seçilen dönem bu sırada kapandı. Açık dönemler yeniden okundu; başka bir açık dönem seçin.',
  accounting_period_not_open: 'Seçilen dönem açık değil. Açık dönemler yeniden okundu; başka bir açık dönem seçin.',
  accounting_account_closed: 'Fişteki hesaplardan biri kayda kapalı işaretli.',
  accounting_journal_tl_equivalent_missing:
    'Dövizli fişin bir satırında geçerli kur yok ya da TL tutarı döviz × kur ile aynı değil; hiçbir şey kaydedilmedi. Fişi hazırlayan, kuru ve TL karşılığını düzelterek fişi yeniden hazırlamalıdır.',
  accounting_period_does_not_cover_date: 'Seçilen dönem taslağın muhasebe tarihini kapsamıyor. Tarihi kapsayan açık dönemi seçin.',
  accounting_period_not_found: 'Seçilen dönem bulunamadı. Açık dönemler yeniden okundu.',
}

/** Codes after which the open-period list is re-read and the choice cleared. */
export const NORMAL_JOURNAL_PERIOD_CODES: ReadonlySet<string> = new Set(
  // A missing rate is the draft's own fact: another period does not cure it.
  Object.keys(NORMAL_JOURNAL_CODE_TEXT).filter((code) => code !== 'accounting_journal_tl_equivalent_missing'),
)

export function normalJournalCreateFailureText(failure: NormalJournalFailure): string {
  return `İstek reddedildi: ${normalJournalFailureDetail(failure)}`
}

export function normalJournalApprovalFailureText(failure: NormalJournalFailure): string {
  return `Onay reddedildi: ${normalJournalFailureDetail(failure)}`
}

function normalJournalFailureDetail(failure: NormalJournalFailure): string {
  switch (failure.kind) {
    case 'validation':
      return failure.field === 'periodId' ? NORMAL_JOURNAL_TEXT.periodRequired
        : failure.field === 'reason' ? NORMAL_JOURNAL_TEXT.reasonRequired : 'İstek geçerli değil.'
    case 'unauthenticated':
      return 'Oturumunuz sona erdi.'
    case 'forbidden':
      return 'Bu işlem için yetkiniz yok.'
    case 'not-found':
      return 'Taslak bulunamadı.'
    case 'version-conflict':
      return 'Taslak siz okurken değişti. Güncel hâlini yeniden okuyun.'
    case 'idempotency-conflict':
      return 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi. Hiçbir şey varsayılmadı.'
    case 'concurrent-change':
      return 'Aynı anda başka bir yazma oldu; hiçbir şey kaydedilmedi.'
    case 'content-conflict':
      return 'Aynı taslak kimliği başka içerikle kayıtlı; hiçbir şey değişmedi.'
    case 'not-pending':
      return 'Taslak artık onay beklemiyor.'
    case 'posting-conflict':
      return 'Fiş oluşturulamadı; hiçbir şey kaydedilmedi.'
    case 'preparation-version-conflict':
      return 'Onaylı hesap hazırlığı değişti.'
    case 'opening-refusal':
      return openingRefusalText(failure.code)
    case 'rule':
      if (failure.code === 'accounting_normal_journal_source_amount_mismatch') return 'Borç ve alacak toplamları kaynaktaki tutara ayrı ayrı eşit olmalıdır. Kaynak para birimi ve tutarı değiştirilemez.'
      return NORMAL_JOURNAL_CODE_TEXT[failure.code] ?? `Kural reddetti (${failure.code}).`
    case 'unsupported-media':
      return 'İstek biçimi desteklenmiyor.'
  }
}

// FIN-S16 — M-05 Hesap Planı (read-only). The plan is the ACTIVE approved source package exactly as approved; this
// screen creates, renames or classifies no account. Dimensions (cost centre / project) have no decision yet.
export const ACCOUNT_PLAN_TITLE = 'Hesap Planı'
export const ACCOUNT_PLAN_INTRO =
  'Şirketin etkin onaylı hesap planı onaylı kaynaktaki hâliyle, hesap koduna göre sıralı gösterilir. Bu ekran hesap açmaz, adlandırmaz veya sınıflandırmaz.'
export const ACCOUNT_PLAN_SUBJECT = 'hesap planı'
export const ACCOUNT_PLAN_COMPANY_SUBJECT = 'hesap planı için tek şirket bağlamı'
export const ACCOUNT_PLAN_NO_ACTIVE_TITLE = 'Etkin hesap planı yok'
export const ACCOUNT_PLAN_NO_ACTIVE_DETAIL =
  'Bu şirket için henüz etkinleştirilmiş onaylı bir hesap planı kaynağı yok. Hesaplar tahminle üretilmez.'
export const ACCOUNT_PLAN_SEARCH_LABEL = 'Kod veya ad ara'
export const ACCOUNT_PLAN_SEARCH_PLACEHOLDER = 'Örn. 100 veya Kasa'
export const ACCOUNT_PLAN_FILTERED_SUBJECT = 'hesap'
export const ACCOUNT_PLAN_CODE = 'Hesap kodu'
export const ACCOUNT_PLAN_NAME = 'Hesap adı'
export const ACCOUNT_PLAN_SOURCE_TITLE = 'Kaynak'
export const ACCOUNT_PLAN_SOURCE_VERSION = 'Hesap planı kaynak sürümü'
export const ACCOUNT_PLAN_CATALOG_VERSION = 'Katalog sürümü'
export const ACCOUNT_PLAN_SHA256 = 'Kaynak SHA-256'
export const ACCOUNT_PLAN_ACTIVATED_AT = 'Etkinleşme zamanı'
export const ACCOUNT_PLAN_ACCOUNT_COUNT = 'Hesap sayısı'
export const ACCOUNT_PLAN_UNKNOWN = 'Belirtilmemiş'
export const ACCOUNT_PLAN_SHOWING = (shown: number, total: number) => `${total} hesaptan ${shown} tanesi gösteriliyor.`

const FINANCE_WAITING: Record<string, string> = {
  mapping_pending: 'Bekliyor: bu kaynağın kasa, banka, cari ya da masraf hesabı etkin eşlemede yok. Eşleme tamamlanınca taslak hazırlanabilir.',
  mapping_unavailable: 'Bekliyor: kaynağın tarihinde geçerli, etkin bir hesap eşlemesi yok.',
  mapping_accounts_not_distinct: 'Bekliyor: borç ve alacak için aynı hesap seçilmiş. Eşlemeyi düzeltin.',
  finance_source_not_eligible: 'Bekliyor: bu kaynak türü ya da durumu için onaylı muhasebe kuralı yok.',
  finance_unavailable: 'Bekliyor: Finans şu an okunamıyor. Kaynakta sorun olduğu anlamına gelmez; daha sonra yeniden bakın.',
  advance_rule_pending: 'Bekliyor: tahsilat avans içeriyor; avans payının kayıt kuralı henüz yok. Tamamı cari hesaba yazılmaz.',
  finance_tl_pending: 'Bekliyor: kaynağın belgeli TL tutarı yok; tutar tahmin edilmez.',
  expense_department_vat_pending: 'Bekliyor: masraf ödemesinde bölüm ve KDV yazmıyor. Gider hesabı tahmin edilmez, KDV dahil tutar gidere yazılmaz.',
  credit_interest_accrual_pending: 'Bekliyor: faizin tahakkuku kapatılıp kapatılmadığı belli değil.',
  credit_non_cash_pending: 'Bekliyor: nakit olmayan kredi hareketi için kural yok.',
  credit_opening_not_posted: 'Bekliyor: kredi açılış kaydı fiş üretmez.',
}
/** A reason this client does not know is still shown as waiting, never as ready. */
export const financeWaitingText = (reason: string | undefined): string =>
  reason !== undefined && Object.hasOwn(FINANCE_WAITING, reason) ? FINANCE_WAITING[reason] : NORMAL_JOURNAL_TEXT.bindingUnavailable
