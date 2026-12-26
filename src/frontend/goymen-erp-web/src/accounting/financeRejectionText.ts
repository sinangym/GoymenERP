/**
 * S9a (FNS-D235/D236/D237) — every user text of the "Ters fiş bekleyen Finans retleri" screen. Turkish, in one file
 * (TEK-03): the TSX imports these and writes no literal text of its own.
 */

import type { FinanceRejectionFailure } from './financeRejectionApi'
import type {
  FinanceRejection,
  FinanceRejectionFormIssue,
  FinanceRejectionProposalStatus,
  FinanceRejectionStatus,
} from './financeRejectionContract'

export const FINANCE_REJECTION_TEXT = {
  title: 'Ters fiş bekleyen Finans retleri',
  intro:
    'Finansın reddettiği kayıtlı işlemler (masraf ödemesi, virman, döviz işlemi) burada listelenir. Asıl fiş kesinleşmişse ret gününe tarihli ters fiş ' +
    'önerisi kendiliğinden hazırlanır; ret gününün dönemi kapalıysa ya da yoksa öneriyi siz açık bir dönem seçerek hazırlarsınız.',
  makerCheckerNote:
    'Ters fişi öneren kişi, Finansta ödemeyi reddeden ve ödemeyi kaydeden kişi bu öneriyi onaylayamaz; başka bir muhasebe ' +
    'yetkilisi onaylar. Bu kuralı sunucu uygular: onay denemesi yetki hatasıyla (403) reddedilir.',
  subject: 'Finans retleri',
  contextSubject: 'Finans retleri için tek şirket bağlamı',
  caption: 'Ters fiş bekleyen Finans retleri; durum ve tarihler sunucudan gelir',
  columnSource: 'Kaynak',
  columnRejectedBy: 'Reddeden',
  columnRejectedAt: 'Ret tarihi',
  columnReversalOn: 'Ters fiş tarihi',
  columnReason: 'Gerekçe',
  columnStatus: 'Durum',
  columnProposal: 'Öneri',
  columnAction: 'İşlem',
  recordedBy: 'Kaydeden',
  unknownStatusRaw: 'Sunucudaki durum',
  noProposal: '—',
  proposalStatus: 'Öneri durumu',
  unknownProposalStatusRaw: 'Sunucudaki öneri durumu',
  reviewReason: 'Gerekçe',
  // A reason the server derived from the current Accounting records (not a stored decision text).
  derivedReasonSuffix: ' (güncel kayıtlara göre)',
  unknownReviewReasonSourceRaw: 'Sunucudaki gerekçe kaynağı',
  unknownRejectedByStepRaw: 'Sunucudaki ret adımı',
  reopenable: ' — yeniden öneri açılabilir',
  parentEvent: 'Bağlı ana ret',
  listMaxNote: 'Liste en fazla 100 kayıt gösterir; bekleyenler önce gelir. Daha eskileri için önce bunları sonuçlandırın.',
  openProposal: 'Öneriyi aç',
  proposalRef: 'Öneri',
  propose: 'Ters fiş öner',
  proposeFor: 'Ters fiş öner',
  // The journal to reverse (sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor)
  candidatesLegend: 'Tersleyecek fiş',
  candidatesHelp: 'Reddedilen işlemin birden çok kesinleşmiş fişi var; tersleyecek fişi seçin. Fiş numarası henüz yok.',
  candidatesSubject: 'tersleyecek fiş adayları',
  candidatesEmpty: 'Bu ret için henüz kesinleşmiş (kayda geçmiş) muhasebe fişi yok; seçilecek fiş bulunmuyor. Fiş kesinleşince yeniden deneyin.',
  candidateUnavailable: 'Seçilemez: bu fişin zaten ters kaydı veya bekleyen önerisi var.',
  candidateAccountingDate: 'Muhasebe tarihi',
  candidatePeriod: 'Dönem',
  candidateTotal: 'Borç toplamı',
  // The currency code is a label only; when the server has none, the currency id is shown instead.
  candidateCurrencyId: 'para birimi kimliği',
  periodsForbidden: 'Muhasebe dönemlerini okuma yetkiniz yok; açık dönem seçilemediği için öneri gönderilemez.',
  // Form
  formTitle: 'Açık dönemle ters fiş önerisi',
  formFor: 'Seçilen ret',
  formHelp:
    'Yalnız açık bir dönem seçilebilir. İşlem ve muhasebe tarihi seçilen dönemin içinde olmalıdır. Bu kontrol yalnız ' +
    'yardım içindir; dönemin açık olup olmadığına ve tarihlere sunucu karar verir.',
  period: 'Dönem',
  choosePeriod: 'Açık dönem seçin',
  periodsSubject: 'muhasebe dönemleri',
  noOpenPeriod: 'Açık dönem yok. Önce bir dönem açılıp onaylanmalı.',
  morePeriods: 'Daha eski dönemleri getir',
  transactionDate: 'İşlem tarihi',
  accountingDate: 'Muhasebe tarihi',
  valueDate: 'Valör tarihi (isteğe bağlı)',
  reason: 'Gerekçe',
  submit: 'Öneriyi gönder',
  cancel: 'Vazgeç',
  proposed: 'Ters fiş önerisi kaydedildi ve onay bekliyor. Liste yeniden okundu.',
  replayed: 'Bu öneri daha önce kaydedilmişti; sunucunun kayıtlı cevabı gösterildi. Liste yeniden okundu.',
  unknownTitle: 'Sonuç bilinmiyor',
  unknownHelp:
    'Öneri kaydedilmiş olabilir. Yeni öneri başlatmayın; aynı isteği aynen yeniden gönderin. Böylece öneri iki kez kaydedilmez.',
  resend: 'Aynı isteği yeniden gönder',
  reread: 'Listeyi yeniden oku',
} as const

export const FINANCE_REJECTION_STATUS_LABEL: Readonly<Record<FinanceRejectionStatus, string>> = {
  WaitingOriginal: 'Asıl fiş kesinleşmedi',
  WaitingPeriod: 'Dönem seçimi bekliyor',
  Proposed: 'Öneri onay bekliyor',
  WaitingReview: 'Muhasebe incelemesi bekliyor',
  // Neutral: used when a ReversalRejected row does not name (or names an unrecognised) rejecting step.
  ReversalRejected: 'Ters fiş önerisi reddedildi',
  NoOriginalJournal: 'Bu işlemin muhasebe fişi yok, ters fiş gerekmez',
  Unknown: 'İnceleme bekliyor / tanınmayan durum',
}

export const FINANCE_REJECTION_PROPOSAL_STATUS_LABEL: Readonly<Record<FinanceRejectionProposalStatus, string>> = {
  Pending: 'Onay bekliyor',
  AwaitingGeneralManager: 'Genel Müdür onayı bekleniyor',
  Approved: 'Onaylandı',
  Rejected: 'Reddedildi',
  ClosedBySystem: 'Sistem kapattı',
  Unknown: 'Tanınmayan öneri durumu',
}

/** The ReversalRejected row's words by the rejecting step; null or an unrecognised step stays neutral. */
const REJECTED_BY_STEP_LABEL: Readonly<Record<'manager' | 'general-manager', string>> = {
  'general-manager': 'Genel Müdür reddetti',
  manager: 'Muhasebe onayında reddedildi',
}

export interface FinanceRejectionStatusView {
  readonly label: string
  /** The server's review wording, verbatim (never rewritten or matched here). */
  readonly reviewReason: string | null
  /** The reason was derived from the current records: shown with "güncel kayıtlara göre". */
  readonly reviewReasonDerived: boolean
  /** The row may take a new proposal after a rejection or a system close. */
  readonly reopenable: boolean
  /** Drawn prominently: a rejected or system-closed proposal nobody resolved yet. */
  readonly attention: boolean
}

/**
 * The status cell of a row:
 *  - ReversalRejected names the rejecting step from `rejectedByStep` only ("general-manager" / "manager"); null or an
 *    unrecognised step stays neutral (the proposal status alone never names the General Manager);
 *  - a system close keeps WaitingReview with proposal status `ClosedBySystem`;
 *  - a Proposed row whose proposal waits for the General Manager says so.
 * The review reason is the server's text, shown as sent; a "derived" one is followed by "(güncel kayıtlara göre)".
 */
export function financeRejectionStatusView(row: FinanceRejection): FinanceRejectionStatusView {
  const base = {
    reviewReason: row.reviewReason,
    reviewReasonDerived: row.reviewReason !== null && row.reviewReasonSource === 'derived',
    reopenable: false,
    attention: false,
  }
  switch (row.status) {
    case 'ReversalRejected':
      return {
        ...base,
        label:
          row.rejectedByStep === 'manager' || row.rejectedByStep === 'general-manager'
            ? REJECTED_BY_STEP_LABEL[row.rejectedByStep]
            : FINANCE_REJECTION_STATUS_LABEL.ReversalRejected,
        reopenable: true,
        attention: true,
      }
    case 'WaitingReview':
      return row.proposalStatus === 'ClosedBySystem'
        ? { ...base, label: FINANCE_REJECTION_PROPOSAL_STATUS_LABEL.ClosedBySystem, reopenable: true, attention: true }
        : { ...base, label: FINANCE_REJECTION_STATUS_LABEL.WaitingReview }
    case 'Proposed':
      return {
        ...base,
        label:
          row.proposalStatus === 'AwaitingGeneralManager'
            ? FINANCE_REJECTION_PROPOSAL_STATUS_LABEL.AwaitingGeneralManager
            : FINANCE_REJECTION_STATUS_LABEL.Proposed,
      }
    default:
      return { ...base, label: FINANCE_REJECTION_STATUS_LABEL[row.status] }
  }
}

export const FINANCE_REJECTION_SOURCE_LABEL: Readonly<Record<string, string>> = {
  'expense-payment': 'Masraf ödemesi',
  'cash-transfer': 'Virman',
  'cash-exchange': 'Döviz alım satımı',
  'cash-exchange-book-value': 'Döviz defter değeri farkı',
}

export const sourceKindLabel = (kind: string): string => FINANCE_REJECTION_SOURCE_LABEL[kind] ?? kind

const CANDIDATE_KIND_LABEL: Readonly<Record<string, string>> = {
  Original: 'Asıl fiş',
  Correction: 'Düzeltme fişi',
}

/** Known kinds in Turkish; any other kind is shown as the server sent it, under "diğer". */
export const candidateKindLabel = (kind: string): string => CANDIDATE_KIND_LABEL[kind] ?? `diğer: ${kind}`

export const PERIOD_UNAVAILABLE_REASON: Readonly<Record<'Proposed' | 'Closed', string>> = {
  Proposed: 'onaylanmadı, seçilemez',
  Closed: 'kapalı, seçilemez',
}

export const FINANCE_REJECTION_FORM_ISSUE: Readonly<Record<FinanceRejectionFormIssue, string>> = {
  journalId: 'Tersleyecek fişi seçin.',
  periodId: 'Açık bir dönem seçin.',
  transactionDate: 'İşlem tarihi seçilen dönemin içinde olmalı.',
  accountingDate: 'Muhasebe tarihi seçilen dönemin içinde olmalı.',
  valueDate: 'Valör tarihi geçerli değil.',
  reason: 'Gerekçe boş olamaz ve 1024 karakteri geçemez.',
}

export function financeRejectionFailureText(failure: FinanceRejectionFailure): string {
  switch (failure.kind) {
    case 'validation':
      return 'İstek geçerli değil (request_invalid). Alanları kontrol edin.'
    case 'unauthenticated':
      return 'Oturumunuz sona erdi.'
    case 'forbidden':
      return 'Bu öneriyi hazırlama yetkiniz yok.'
    case 'not-found':
      return 'Bu şirkette böyle bir Finans reddi bulunamadı.'
    case 'not-waiting':
      return 'Bu ret artık dönem seçimi beklemiyor. Listeyi yeniden okuyun.'
    case 'correction-linked':
      return 'Sistem kapattı: asıl fişe sonradan düzeltme fişi bağlandı. Önce düzeltme fişini ters çevirin.'
    case 'original-unavailable':
      return 'Reddedilen işlemin tek kesinleşmiş muhasebe fişi yok ya da fişin zaten bir ters kaydı veya bekleyen önerisi var.'
    case 'concurrent-change':
      return 'Kayıt aynı anda başka bir işlemle değişti; hiçbir şey kaydedilmedi. Listeyi yeniden okuyun.'
    case 'content-conflict':
      return 'Aynı öneri kimliği başka içerikle kullanılmış; hiçbir şey değişmedi.'
    case 'idempotency-conflict':
      return 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi.'
    case 'period-not-open':
      return 'Seçilen dönem açık değil veya muhasebe tarihi dönemin içinde değil. Başka bir açık dönem ya da tarih seçin.'
    case 'rule':
      return `Sunucu öneriyi kabul etmedi (${failure.code}).`
    case 'unsupported-media':
      return 'İstek biçimi desteklenmiyor (415).'
  }
}

export const UNKNOWN_REASON_TEXT: Readonly<Record<'offline' | 'network' | 'service' | 'malformed' | 'unexpected-success', string>> = {
  offline: 'Bağlantı yok; istek sunucuya ulaşmamış olabilir.',
  network: 'Sunucudan yanıt alınamadı.',
  service: 'Servis geçici olarak kullanılamıyor (503).',
  malformed: 'Sunucu yanıtı beklenen biçimde değil.',
  'unexpected-success': 'Sunucu beklenmeyen bir başarı yanıtı verdi.',
}

/** Presentation only: the server's instant in tr-TR; the wire value is kept in `dateTime`. */
export function formatInstant(value: string): string {
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? value : parsed.toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' })
}
