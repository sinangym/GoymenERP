/**
 * S26b — every user text of the General Manager reversal approval screen. Turkish, in one file (TEK-03): the TSX
 * imports these and writes no literal text of its own.
 */

import type { GmDecisionFailure, GmDecisionUnknownReason } from './gmReversalApi'
import { FINANCE_REJECTION_REVERSAL_KIND } from './gmReversalContract'

export const GM_REVERSAL_TEXT = {
  tlEquivalentMissing:
    'Asıl dövizli fişin satırlarında geçerli kur ve TL karşılığı yok; ters kayıt yazılmadı. Onayınız eksik kuru tamamlamaz; önce asıl fişin kur bilgisi netleşmelidir.',
  title: 'Genel Müdür ters kayıt onayları',
  intro:
    'Muhasebede ilk onayı almış ve Genel Müdür onayı bekleyen ters fiş önerileri burada listelenir. Onaylanan öneri için ' +
    'ters fiş kaydedilir; reddedilen öneri çözülmeden kalır ve yeniden önerilebilir.',
  subject: 'Genel Müdür onayı bekleyen ters fiş önerileri',
  contextSubject: 'Genel Müdür onayları için tek şirket bağlamı',
  caption: 'Genel Müdür onayı bekleyen ters fiş önerileri; tutar ve tarihler sunucudan gelir',
  columnKind: 'Tür',
  columnAccountingDate: 'Muhasebe tarihi',
  columnTransactionDate: 'İşlem tarihi',
  columnTotal: 'Borç toplamı',
  columnReason: 'Gerekçe',
  columnProposedBy: 'Öneren',
  columnFirstApproval: 'İlk onay',
  columnSource: 'Kaynak',
  columnAction: 'İşlem',
  currencyUnreadable: 'para birimi okunamadı',
  financeRejectionLink: 'Finans reddini aç',
  financeRejectionRef: 'Finans reddi',
  openProposal: 'Öneriyi aç',
  open: 'Ayrıntı',
  openFor: 'Ayrıntı',
  listMaxNote: 'Liste en fazla 100 öneri gösterir. Daha eskileri için önce bunlara karar verin.',
  serviceUnavailable: 'Genel Müdür onay kuralı şu an okunamıyor; öneri bekliyor.',
  // Detail
  detailTitle: 'Öneri ayrıntısı',
  proposal: 'Öneri',
  version: 'Sürüm',
  approve: 'Onayla',
  rejectReason: 'Ret gerekçesi',
  reject: 'Reddet',
  close: 'Kapat',
  reasonRequired: 'Ret gerekçesi boş olamaz ve 1024 karakteri geçemez.',
  cannotDecide:
    'Bu öneride karar veremezsiniz: öneren, ilk onaylayan, Finans\u2019ta reddeden veya kaydeden kişi karar veremez ' +
    '(dört göz kuralı). Karar başka bir Genel Müdür yetkilisinindir.',
  serverRechecks: 'Karar verdiğinizde sunucu bu kuralı yeniden denetler.',
  // Outcomes
  approved: 'Ters fiş onaylandı ve kaydedildi. Liste yeniden okundu.',
  rejectedFinance: 'Ters fiş reddedildi, çözülmedi — Finans reddi muhasebe listesinde yeniden öneriye açıldı',
  rejectedOther: 'Ters fiş reddedildi, çözülmedi',
  replayed: 'Bu karar daha önce kaydedilmişti; sunucunun kayıtlı cevabı gösterildi.',
  changed: 'Öneri bu arada değişti; hiçbir şey kaydedilmedi. Liste yeniden okundu, öneriyi yeniden inceleyin.',
  notAwaiting: 'Bu öneri artık Genel Müdür onayı beklemiyor. Liste yeniden okundu.',
  notFound: 'Bu öneri bulunamadı. Liste yeniden okundu.',
  unknownTitle: 'Sonuç bilinmiyor',
  unknownHelp:
    'Karar kaydedilmiş olabilir. Yeni karar başlatmayın; aynı isteği aynen yeniden gönderin. Böylece karar iki kez kaydedilmez.',
  resend: 'Aynı isteği yeniden gönder',
} as const

const KIND_LABEL: Readonly<Record<string, string>> = {
  [FINANCE_REJECTION_REVERSAL_KIND]: 'Finans reddi ters fişi',
}

/** Known kinds in Turkish; any other kind is shown as the server sent it, under "diğer". */
export const gmKindLabel = (kind: string): string => KIND_LABEL[kind] ?? `diğer: ${kind}`

export function gmDecisionFailureText(failure: GmDecisionFailure): string {
  switch (failure.kind) {
    case 'validation':
      return failure.field === null || failure.field.toLowerCase() === 'reason'
        ? GM_REVERSAL_TEXT.reasonRequired
        : `İstek geçerli değil (${failure.field}). Alanları kontrol edin.`
    case 'unauthenticated':
      return 'Oturumunuz sona erdi.'
    case 'forbidden':
      return GM_REVERSAL_TEXT.cannotDecide
    case 'not-found':
      return GM_REVERSAL_TEXT.notFound
    case 'version-conflict':
      return GM_REVERSAL_TEXT.changed
    case 'not-awaiting':
      return GM_REVERSAL_TEXT.notAwaiting
    case 'awaiting':
      return 'Bu öneri Genel Müdür onayı bekliyor; bu adımda işlem yapılamaz. Listeyi yeniden okuyun.'
    case 'concurrent-change':
      return 'Kayıt aynı anda başka bir işlemle değişti; hiçbir şey kaydedilmedi. Liste yeniden okundu.'
    case 'idempotency-conflict':
      return 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi.'
    case 'rule':
      if (failure.code === 'accounting_journal_tl_equivalent_missing') return GM_REVERSAL_TEXT.tlEquivalentMissing
      return `Sunucu kararı kabul etmedi (${failure.code}).`
    case 'unsupported-media':
      return 'İstek biçimi desteklenmiyor (415).'
  }
}

export const GM_UNKNOWN_REASON_TEXT: Readonly<Record<GmDecisionUnknownReason, string>> = {
  offline: 'Bağlantı yok; istek sunucuya ulaşmamış olabilir.',
  network: 'Sunucudan yanıt alınamadı.',
  service: GM_REVERSAL_TEXT.serviceUnavailable,
  malformed: 'Sunucu yanıtı beklenen biçimde değil.',
  'unexpected-success': 'Sunucu beklenmeyen bir başarı yanıtı verdi.',
}
