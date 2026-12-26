/** YOL-D259: Turkish texts of the opening cut-off day panel (the server's codes are mapped here). */

import { openingCutoffChangeCodes, openingCutoffChangeText } from '../finance/openingCutoffChangeText'
import type { OpeningCutoffDependence } from './openingCutoffApi'

export const OPENING_CUTOFF_TEXT = {
  title: 'Açılış kesim günü',
  subject: 'Açılış kesim günü',
  intro: 'Kesim gününe kadar olan kayıtlar (o gün dahil) Mikro’da kalır ve ERP’ye yalnız açılış dosyalarıyla girer. Sonraki günlerin ' +
    'kayıtları ERP’de girilir. Günü bir kişi önerir, başka bir kişi onaylar.',
  effectiveLabel: 'Geçerli kesim günü',
  notSet: 'Henüz onaylı bir kesim günü yok. Gün onaylanmadan tarihli finans kaydı girilemez.',
  approvedLabel: 'Onay',
  pendingLabel: 'Onay bekleyen gün',
  proposedLabel: 'Öneri',
  you: 'siz',
  other: 'başka bir kullanıcı',
  changeWaits: 'Yeni gün onaylanana kadar eski gün geçerlidir.',
  ownProposal: 'Bu öneriyi siz yaptınız; onayı başka bir yetkili verir.',
  waitsForApprover: 'Onay yetkisi olan başka bir kişi bekleniyor.',
  replaceHint: 'Öneriyi geri çekmek için ayrı bir işlem yok; başka bir gün önerirseniz bekleyen önerinin yerine geçer.',
  dayLabel: 'Kesim günü',
  proposeAction: 'Günü öner',
  changeAction: 'Yeni gün öner',
  replaceAction: 'Bekleyen öneriyi değiştir',
  dayRequired: 'Geçerli bir gün seçin.',
  approveAction: (day: string) => `${day} gününü onayla`,
  approveConfirmText: (day: string) => `${day} ve öncesindeki kayıtlar Mikro’da kalacak. Onaydan sonra bu güne ait kayıtlar ERP’ye ` +
    'yalnız açılış dosyasıyla girer. Onaylıyor musunuz?',
  approveConfirm: 'Evet, onayla',
  cancel: 'Vazgeç',
  sending: 'Gönderiliyor…',
  proposedResult: 'Öneri kaydedildi; başka bir yetkilinin onayı bekleniyor.',
  approvedResult: 'Kesim günü onaylandı.',
  replayed: 'Bu istek daha önce kaydedilmişti; ikinci kez kaydedilmedi. Aşağıda güncel durum var.',
  offlineOutcome: 'Bağlantı yok. İşlemin kaydedilip kaydedilmediği bilinmiyor; bağlantı gelince aynı isteği yeniden gönderin.',
  unknownOutcome: 'Sonuç alınamadı. İşlem kaydedilmiş olabilir; aynı isteği yeniden gönderin, ikinci kez kaydedilmez.',
  resendAction: 'Aynı isteği yeniden gönder',
  setupPending: 'Şirketin kurulumu tamamlanmadı; kesim günü kurulumdan sonra tanımlanır.',
} as const

const PROBLEM_TEXT: Readonly<Record<string, string>> = {
  'organization.company.setup_pending': OPENING_CUTOFF_TEXT.setupPending,
  accounting_request_invalid: 'İstek geçersiz; seçilen günü kontrol edin.',
  antiforgery_token_invalid: 'Güvenlik doğrulaması başarısız; sayfayı yenileyip yeniden deneyin.',
  idempotency_conflict: 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi.',
  accounting_version_conflict: 'Kesim günü bu arada değişti; güncel duruma bakıp yeniden deneyin.',
  accounting_concurrent_change: 'Aynı anda başka bir işlem yapıldı; güncel duruma bakıp yeniden deneyin.',
  accounting_opening_cutoff_unchanged: 'Seçilen gün zaten geçerli veya onay bekliyor.',
  accounting_opening_cutoff_no_pending_proposal: 'Onay bekleyen öneri kalmadı.',
  accounting_opening_cutoff_opening_journal_posted: 'Açılış fişi kaydedildi; kesim günü artık değiştirilemez.',
  accounting_opening_cutoff_finance_acceptances_depend: 'Kesim günü değiştirilemez: geçerli güne göre kabul edilmiş faturalar var.',
  [openingCutoffChangeCodes.datedRecords]: 'Kesim günü onaylanamadı: yeni kesim gününde veya öncesinde finans kayıtları var.',
  [openingCutoffChangeCodes.approvedOpenings]: 'Kesim günü değiştirilemez: açılış kayıtları geçerli güne göre onaylandı.',
}

export const OPENING_CUTOFF_MAPPED_CODES: readonly string[] = Object.keys(PROBLEM_TEXT)

export function openingCutoffDay(day: string): string {
  return day.split('-').reverse().join('.')
}

const ISTANBUL_INSTANT = new Intl.DateTimeFormat('tr-TR', { timeZone: 'Europe/Istanbul', dateStyle: 'short', timeStyle: 'short' })
export const openingCutoffInstant = (instant: string): string => ISTANBUL_INSTANT.format(new Date(instant))

/** The refusal in words, with the count and days the server gave; no figure is made up when it gave none. */
export function openingCutoffProblemText(status: number, code: string | null, dependence: OpeningCutoffDependence | null): string {
  if (code !== null && dependence !== null) {
    const { count, earliestDocumentDate, latestDocumentDate } = dependence
    const known = openingCutoffChangeText({ code, count, earliestOn: earliestDocumentDate, latestOn: latestDocumentDate })
    if (known !== null) return known
    if (code === 'accounting_opening_cutoff_finance_acceptances_depend') {
      const days = earliestDocumentDate === null || latestDocumentDate === null ? ''
        : ` Belge tarihleri: ${openingCutoffDay(earliestDocumentDate)} – ${openingCutoffDay(latestDocumentDate)}.`
      return `Kesim günü değiştirilemez: geçerli güne göre kabul edilmiş ${count} fatura var.${days}`
    }
  }
  if (code !== null && PROBLEM_TEXT[code] !== undefined) return PROBLEM_TEXT[code]
  if (status === 401) return 'Oturum sona erdi; yeniden giriş yapın.'
  if (status === 403) return 'Bu işlem için yetkiniz yok. Kendi önerinizi de siz onaylayamazsınız.'
  return 'İstek reddedildi; kayıt değişmedi.'
}
