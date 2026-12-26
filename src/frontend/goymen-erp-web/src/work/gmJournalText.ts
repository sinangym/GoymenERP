/**
 * WRK-03 slice 3 (KLN-D129, KLN-D136) — every user text of the General Manager journal rows in Onaylarım. Turkish, in one
 * file (TEK-03): the TSX imports these and writes no literal text of its own.
 */

import type { GmExcludedActorCode, GmJournalRecordKind } from './gmJournalDecisionContract'

export const GM_JOURNAL_TEXT = {
  // Sources
  reversalLabel: 'Muhasebe — GM ters kayıt',
  reversalKindText: 'Muhasebe · Fiş ters kaydı (Genel Müdür onayı)',
  reversalCaption: 'Genel Müdür onayınızı bekleyen fiş ters kayıtları; tutar ve kişiler sunucudan gelir',
  reversalSubject: 'Genel Müdür onayı bekleyen fiş ters kayıtları',
  reversalDetailHeading: 'Fiş ters kaydı — Genel Müdür onayı',
  draftLabel: 'Muhasebe — GM normal fiş',
  draftKindText: 'Muhasebe · Normal fiş / virman (Genel Müdür onayı)',
  draftCaption: 'Genel Müdür onayınızı bekleyen normal fişler ve virmanlar; tutar ve kişiler sunucudan gelir',
  draftSubject: 'Genel Müdür onayı bekleyen normal fişler',
  draftDetailHeading: 'Normal fiş / virman — Genel Müdür onayı',
  openReversals: 'Ayrıntıya git',
  openDraft: 'Ayrıntıya git',
  openProposal: 'Ters kayıt önerisini aç',
  // Columns and facts
  document: 'Belge',
  waitingSince: 'Bekliyor (ilk onaydan beri)',
  amount: 'Borç toplamı',
  sourceDocument: 'Kaynak belge',
  proposedBy: 'Öneren',
  firstApproval: 'İlk onay',
  decision: 'Karar',
  record: 'Kayıt',
  recordKind: 'Tür',
  accountingDate: 'Muhasebe tarihi',
  transactionDate: 'İşlem tarihi',
  reason: 'Gerekçe',
  version: 'Kayıt sürümü',
  financeRejection: 'Finans reddi',
  currencyUnknown: 'para birimi kodu yok',
  firstApprovalBy: (who: string, when: string) => `${who} · ${when}`,
  // Row states
  previewLoading: 'Ayrıntı okunuyor…',
  previewUnavailable: 'Ayrıntı şu an okunamadı',
  previewUnavailableHelp: 'Bu satırda karar verilemez; liste açık kalır. Daha sonra yeniden deneyin.',
  previewUnavailableReversalPointer: 'Bu kaydı Genel Müdür ters kayıt onayları ekranından karara bağlayabilirsiniz.',
  previewUnavailableReversalLink: 'Genel Müdür ters kayıt onayları',
  previewUnavailableDraftPointer: 'Bu fişi kendi sayfasından inceleyebilirsiniz.',
  previewUnavailableDraftLink: 'Fişin sayfası',
  notWaiting: 'Bu kayıt artık Genel Müdür onayı beklemiyor.',
  // Decision
  approve: 'Onayla',
  reject: 'Reddet',
  rejectReason: 'Ret gerekçesi',
  rejectReasonHelp: 'Zorunlu; en fazla 500 karakter.',
  sendReject: 'Reddi gönder',
  cancel: 'Vazgeç',
  reasonRequired: 'Ret gerekçesi boş olamaz ve 500 karakteri geçemez. Hiçbir şey gönderilmedi.',
  busy: 'Gönderiliyor…',
  approved: 'Onaylandı. Kayıt sunucuda kaydedildi.',
  rejected: 'Reddedildi. Gerekçe sunucuda kaydedildi.',
  replayed: 'Bu karar zaten kaydedilmişti; sunucunun kayıtlı cevabı gösterildi. İkinci kez kaydedilmedi.',
  conflict:
    'Kayıt bu arada değişti ya da aynı istek daha önce farklı içerikle gönderilmişti; hiçbir şey kaydedilmedi. Ayrıntıyı yeniden okuyup yeniden inceleyin.',
  /** Work passes only the status on (the owner keeps its codes), so the row says where the reason is shown. */
  conflictDraft:
    'Bu bir açılış fişiyse açılış denetimi artık tutmuyor da olabilir (örneğin arada stok hareketi oldu). Nedeni görmek için fişi açın.',
  reload: 'Ayrıntıyı yeniden oku',
  invalid: 'Sunucu isteği kabul etmedi; ret gerekçesi zorunludur ve 500 karakteri geçemez.',
  excludedRefused: 'Sunucu kararı kabul etmedi: bu kayıtta karar veremezsiniz (dört göz kuralı). Karar başka bir Genel Müdür yetkilisinindir.',
  forbidden: 'Bu kararı verme yetkiniz yok.',
  unauthenticated: 'Oturumunuz sona erdi.',
  notFound: 'Bu kayıt bulunamadı veya artık bu adımda değil.',
  unsupported: 'İstek biçimi desteklenmiyor (415).',
  tlEquivalentMissing:
    'Dövizli fişin satırlarında geçerli kur yok ya da TL tutarı döviz × kur ile aynı değil; hiçbir şey kaydedilmedi. Onayınız kuru tamamlamaz veya düzeltmez; önce fişin kur bilgisi netleşmelidir.',
  refusedOther: (status: number, code: string | null) => `Sunucu kararı kabul etmedi (${status}${code === null ? '' : ` · ${code}`}).`,
  unknownTitle: 'Sonuç bilinmiyor',
  unknownHelp:
    'Karar kaydedilmiş olabilir. Yeni karar başlatmayın; aynı isteği aynen yeniden gönderin. Böylece karar iki kez kaydedilmez.',
  unknownEdited: 'Önceki istek hâlâ belirsiz; farklı bir karar gönderilmedi. Önce aynı isteği yeniden gönderin.',
  resend: 'Aynı isteği yeniden gönder',
  // Excluded person / lockout
  cannotDecideTitle: 'Bu kayıtta karar veremezsiniz',
  lockoutNoEligibleApprover:
    'Bu kayıt için karar verebilecek başka bir Genel Müdür yetkilisi yok; yetki tanımı yöneticinin kararıdır.',
  serverRechecks: 'Karar verdiğinizde sunucu bu kuralı yeniden denetler.',
} as const

const EXCLUDED_TEXT: Readonly<Record<GmExcludedActorCode, string>> = {
  'excluded_actor:proposer': 'Öneriyi veya fişi siz hazırladınız; hazırlayan karar veremez (dört göz kuralı).',
  'excluded_actor:first_approver': 'İlk onayı siz verdiniz; ilk onaylayan Genel Müdür adımında karar veremez (dört göz kuralı).',
  'excluded_actor:rejecter': 'Finans reddini siz verdiniz; reddeden karar veremez (dört göz kuralı).',
  'excluded_actor:recorder': 'Kaynak kaydı siz kaydettiniz; kaydeden karar veremez (dört göz kuralı).',
  'excluded_actor:original_recorder': 'Ters kaydı istenen fişi siz kaydettiniz; kaydeden karar veremez (dört göz kuralı).',
  'excluded_actor:original_preparer': 'Ters kaydı istenen fişi siz hazırladınız; hazırlayan karar veremez (dört göz kuralı).',
  'excluded_actor:reversal_preparer': 'Ters fişi siz hazırladınız; hazırlayan karar veremez (dört göz kuralı).',
}
export const gmCannotDecideText = (code: GmExcludedActorCode): string => EXCLUDED_TEXT[code]

const RECORD_KIND_TEXT: Readonly<Record<GmJournalRecordKind, string>> = {
  FinanceRejectionReversal: 'Finans reddi ters fişi',
  GeneralReversal: 'Genel ters kayıt',
  NormalJournalDraft: 'Normal fiş',
  CashTransferJournal: 'Virman fişi',
}
export const gmRecordKindText = (kind: GmJournalRecordKind): string => RECORD_KIND_TEXT[kind]
