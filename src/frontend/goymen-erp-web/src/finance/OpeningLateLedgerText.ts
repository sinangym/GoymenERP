/** FNS-D310: Turkish texts of the late ledger day of opening lines. */
import type { OpeningLateLedgerDeadlineState, OpeningLateLedgerStatus } from './OpeningLateLedgerContract'

export const OPENING_LATE_LEDGER_TEXT = {
  title: 'Geç kalan açılış satırları',
  intro: 'Açılış fişi onaylandıktan veya kesim ayı kapandıktan sonra yazılamayan satırlar burada bekler. Satırların cari deftere ' +
    'hangi günle yazılacağını bir kişi önerir, başka bir kişi onaylar. Her satır için ayrı karar kaydı oluşur.',
  subject: 'Geç kalan açılış satırları',
  batchesTitle: 'Bekleyen satırı olan onaylı dosyalar',
  batchesEmpty: 'Defter günü bekleyen satırı olan dosya yok.',
  batchesMore: (shown: number, total: number) => `Bekleyen ${total} dosyanın en yeni ${shown} tanesi gösteriliyor.`,
  fileColumn: 'Dosya',
  kindColumn: 'Tür',
  kind: { openItems: 'Açık fatura ve avanslar', instruments: 'Çek ve senetler' },
  waitingCountColumn: 'Bekleyen satır',
  openProposalsColumn: 'Karar bekleyen öneri',
  submittedByColumn: 'Hazırlayan',
  approvedAtColumn: 'Dosya onayı',
  openColumn: 'Aç',
  openBatch: (fileName: string) => `${fileName} dosyasını aç`,
  waitingTitle: 'Defter günü bekleyen satırlar',
  waitingEmpty: 'Defter günü bekleyen satır yok.',
  waitingMore: (shown: number, total: number) => `Bekleyen ${total} satırın ilk ${shown} tanesi gösteriliyor.`,
  selectAll: 'Hepsini seç',
  selectLine: (line: number) => `Satır ${line} seç`,
  lineColumn: 'Satır',
  documentColumn: 'Belge no',
  partyColumn: 'Cari kodu',
  partyNameColumn: 'Cari adı',
  amountColumn: 'Tutar',
  reasonColumn: 'Neden bekliyor',
  proposeTitle: 'Defter günü öner',
  ledgerOnLabel: 'Defter günü',
  ledgerOnHelp: 'Açılış kesim gününden sonra, en geç bugün ve ayı açık bir gün olmalı.',
  reasonLabel: 'Gerekçe',
  statementLabel: 'Seçtiğim satırların tutarının onaylı açılışta zaten yer almadığını kontrol ettim.',
  proposeAction: 'Seçilen satırlar için öner',
  linesRequired: 'En az bir satır seçin.',
  dayRequired: 'Defter gününü seçin.',
  reasonRequired: 'Gerekçe yazın.',
  statementRequired: 'Tutarların açılışta yer almadığını kontrol edip işaretleyin.',
  openProposalFirst: 'Bu satır için bekleyen bir öneri var. O karara bağlanmadan yenisi yapılamaz.',
  openTitle: 'Karar bekleyen öneriler',
  openLine: (line: number) => `Satır ${line} önerisi`,
  reviewAction: (line: number) => `Satır ${line} önerisini incele`,
  reviewColumn: 'İncele',
  waitingDecision: 'Önerisi var; karar bekleniyor.',
  lineUnread: 'Bu satırın ayrıntısı okunamadı; onaylanamaz.',
  lineMoved: 'Bu satır artık beklemiyor veya dosyanın içeriği değişti. Öneri onaylanamaz, yalnız reddedilebilir.',
  afterLastDay: 'Bu öneri son günden sonra yapıldı.',
  ownProposal: 'Bu öneriyi siz yaptınız; kararı başka bir kişi verir.',
  decisionReasonLabel: 'Ret gerekçesi (ret için zorunlu)',
  rejectNeedsReason: 'Reddetmek için gerekçe yazın.',
  approveAction: 'Onayla',
  rejectAction: 'Reddet',
  sending: (done: number, total: number) => total === 1 ? 'Gönderiliyor…' : `Gönderiliyor: ${done + 1}/${total}`,
  remaining: (count: number) => `Sırada ${count} satır daha var; bu istek sonuçlanınca devam edilir.`,
  stoppedAt: (line: number, done: number) => done === 0 ? `Satır ${line}:` : `${done} satır kaydedildi. Satır ${line}:`,
  resendAction: 'Aynı isteği yeniden gönder',
  offlineOutcome: 'Bağlantı yok. İşlemin kaydedilip kaydedilmediği bilinmiyor; bağlantı gelince aynı isteği yeniden gönderin.',
  unknownOutcome: 'Sonuç alınamadı. İşlem kaydedilmiş olabilir; aynı isteği yeniden gönderin, ikinci kez kaydedilmez.',
  proposedResult: (count: number) => `${count} satır için öneri kaydedildi; başka bir kişinin onayı bekleniyor.`,
  approvedResult: 'Defter günü onaylandı. Satırı yazmak için dosyanın onay bölümünde “Uygulamayı sürdür” düğmesini kullanın.',
  rejectedResult: 'Öneri reddedildi; satır beklemeye devam ediyor.',
  replayed: 'Bu istek daha önce kaydedilmişti; ikinci kez kaydedilmedi.',
  historyTitle: 'Önceki kararlar',
  sequenceColumn: 'Sıra',
  statusColumn: 'Durum',
  proposedByLabel: 'Öneren',
  proposedAtLabel: 'Öneri zamanı',
  decidedByLabel: 'Karar veren',
  decisionReasonColumn: 'Karar gerekçesi',
  appliedLastDayLabel: 'Öneri anındaki son gün',
  noValue: '—',
} as const

export const OPENING_LATE_LEDGER_STATUS_TEXT: Readonly<Record<OpeningLateLedgerStatus, string>> = {
  Proposed: 'Onay bekliyor', Approved: 'Onaylandı', Rejected: 'Reddedildi',
}

/** The three codes an opening line waits with; the opening file panels show them on their pending lines too. */
export const OPENING_LEDGER_WAITING_TEXT: Readonly<Record<string, string>> = {
  opening_ledger_decision_required: 'Açılış fişi onaylandı; bu satır için onaylı bir defter günü gerekiyor.',
  opening_ledger_period_not_open: 'Defter gününün ayı açık değil; ay açılana kadar bekler veya yeni bir gün önerilir.',
  opening_ledger_day_not_after_cutoff: 'Onaylı defter günü açılış kesim gününden sonra değil; yeni bir gün önerin.',
}

const PROBLEM_TEXT: Readonly<Record<string, string>> = {
  opening_late_ledger_validation_failed: 'İstek geçersiz; satırı, günü ve gerekçeyi kontrol edin.',
  opening_late_ledger_reason_required: 'Gerekçe zorunlu.',
  opening_late_ledger_statement_required: OPENING_LATE_LEDGER_TEXT.statementRequired,
  opening_late_ledger_not_found: 'Dosya veya öneri bulunamadı.',
  opening_late_ledger_version_conflict: 'Kayıt bu arada değişti; güncel bilgiye bakıp yeniden deneyin.',
  opening_late_ledger_idempotency_conflict: 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi.',
  opening_late_ledger_already_proposed: OPENING_LATE_LEDGER_TEXT.openProposalFirst,
  opening_late_ledger_already_decided: 'Bu öneri zaten karara bağlanmış.',
  opening_late_ledger_self_decision: OPENING_LATE_LEDGER_TEXT.ownProposal,
  opening_late_ledger_preparer_decision: 'Açılış dosyasını siz hazırladınız; kararı başka bir kişi verir.',
  opening_late_ledger_batch_changed: OPENING_LATE_LEDGER_TEXT.lineMoved,
  opening_late_ledger_lines_invalid: 'Bu satır artık dosyada beklemiyor; listeye yeniden bakın.',
  opening_late_ledger_not_needed: 'Bu satır defter günü kararı beklemiyor.',
  opening_late_ledger_period_not_open: 'Seçilen günün ayı açık değil; ay açılmadan öneri yapılamaz ve onaylanamaz.',
  opening_late_ledger_deadline_not_configured: 'Geç açılış belgeleri için son gün tanımlı değil; öneri yapılamaz.',
  opening_late_ledger_day_invalid: 'Defter günü açılış kesim gününden sonra ve en geç bugün olmalı.',
  opening_late_ledger_owner_unavailable: 'Hizmet şu an kullanılamıyor; biraz sonra yeniden deneyin.',
}

export const OPENING_LATE_LEDGER_MAPPED_CODES: readonly string[] = Object.keys(PROBLEM_TEXT)

export function openingLedgerWaitingText(code: string): string {
  return OPENING_LEDGER_WAITING_TEXT[code] ?? code
}

export function openingLateLedgerProblemText(status: number, code: string | null): string {
  if (code !== null && PROBLEM_TEXT[code] !== undefined) return PROBLEM_TEXT[code]
  if (status === 401) return 'Oturum sona erdi; yeniden giriş yapın.'
  if (status === 403) return 'Bu işlem için yetkiniz yok.'
  if (status === 404) return PROBLEM_TEXT.opening_late_ledger_not_found
  if (status === 409) return PROBLEM_TEXT.opening_late_ledger_version_conflict
  return 'İstek reddedildi.'
}

/** `2027-01-15` → `15.01.2027`. */
export function openingLateLedgerDay(day: string): string {
  return day.split('-').reverse().join('.')
}

export function openingLateLedgerDeadlineText(state: OpeningLateLedgerDeadlineState, lastDay: string | null): string {
  const day = lastDay === null ? '' : openingLateLedgerDay(lastDay)
  switch (state) {
    case 'Open': return `Geç açılış belgeleri için son gün: ${day}.`
    case 'Passed': return `Geç açılış belgeleri için son gün ${day} idi ve geçti. Her belge için ayrı öneri ve ayrı onay gerekir.`
    case 'NotConfigured': return 'Geç açılış belgeleri için son gün tanımlı değil; öneri yapılamaz.'
    case 'Unavailable': return 'Geç açılış belgeleri için son gün şu an okunamıyor; biraz sonra yeniden deneyin.'
  }
}

const ISTANBUL_DAY = new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Istanbul', year: 'numeric', month: '2-digit', day: '2-digit' })
const ISTANBUL_INSTANT = new Intl.DateTimeFormat('tr-TR', { timeZone: 'Europe/Istanbul', dateStyle: 'short', timeStyle: 'short' })

/** The Europe/Istanbul business day (`yyyy-MM-dd`) of an instant. */
export function openingLateLedgerIstanbulDay(instant: string): string {
  return ISTANBUL_DAY.format(new Date(instant))
}

export function openingLateLedgerInstant(instant: string): string {
  return ISTANBUL_INSTANT.format(new Date(instant))
}
