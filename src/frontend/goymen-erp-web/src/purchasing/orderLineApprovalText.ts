import type { OrderLineApprovalKind, OrderLineApprovalStatus, OrderLineApprovalStep } from './orderLineApprovalContract'

/** ALS-D160: nobody independent is left for the step. A wait, not an error. The text does not say that somebody was notified. */
export const NO_OTHER_APPROVER_TEXT = 'Bu adımı onaylayacak bağımsız yetkili yok; kayıt bekliyor.'

export const ORDER_LINE_KIND_LABEL: Readonly<Record<OrderLineApprovalKind, string>> = {
  Stock: 'Stok', Department: 'Bölüm', Investment: 'Yatırım',
}

/** The step's order, not a person: who may take it is the server's rule. */
export const ORDER_LINE_STEP_LABEL: Readonly<Record<OrderLineApprovalStep, string>> = {
  Owner: 'İlk onay', GeneralManager: 'Genel müdür onayı', SecondManager: 'İkinci yönetici onayı',
}

export const ORDER_LINE_STATUS_LABEL: Readonly<Record<OrderLineApprovalStatus, string>> = {
  Waiting: 'Bekliyor', Approved: 'Onaylandı', Rejected: 'Reddedildi', Blocked: 'Durdu',
}

export const ORDER_LINE_APPROVAL_TEXT = {
  heading: 'Satır onayları',
  subject: 'satır onayları',
  note: 'Her satıra ayrı karar verilir. Ürün ve miktar, yukarıdaki sipariş kalemlerinde aynı satır numarasındadır.',
  historyOnlyNote: 'Şirkette satır satır onay kapalı. Yalnız daha önce kaydedilmiş kararlar gösterilir.',
  tableLabel: 'Sipariş satırlarının onay durumu',
  line: 'Satır',
  kind: 'Tür',
  department: 'Bölüm',
  status: 'Durum',
  awaitedStep: 'Beklenen adım',
  none: '—',
  lineLabel: (lineNo: number) => `Satır ${lineNo}`,
  serviceLineLabel: (position: number) => `Hizmet satırı ${position}`,
  unknownLine: 'Satır numarası okunamadı',
  boundService: 'Bağlı hizmet siparişinin satırı',
  openService: (label: string) => `${label}: hizmet siparişini aç`,
  kindMissing: 'Türü seçilmedi',
  departmentUnknown: 'Tanımsız bölüm',
  historyHeading: 'Karar geçmişi',
  historyLabel: (line: string) => `${line} karar geçmişi`,
  historyEmpty: 'Bu satır için kaydedilmiş karar yok.',
  step: 'Adım',
  result: 'Sonuç',
  decidedBy: 'Karar veren',
  decidedAt: 'Karar zamanı (UTC)',
  reason: 'Gerekçe',
  validity: 'Geçerlilik',
  approved: 'Onaylandı',
  rejected: 'Reddedildi',
  wholeDocumentDropped: 'Reddedildi; bütün fason belge düştü',
  current: 'Geçerli',
  voided: 'Sipariş sonradan değiştiği için geçersiz',
  classifyHeading: (line: string) => `${line}: türünü seç`,
  classifyHint: 'Türü yalnız siparişi hazırlayan seçer. Yeni seçim, siparişte o ana kadar verilen satır kararlarını geçersiz kılar.',
  classifySelect: 'Satırın türü',
  departmentSelect: 'Satırın bölümü',
  choose: 'Seçin',
  noDepartments: 'Şirkette tanımlı bölüm yok; önce Ayarlar\'da bölüm tanımlanmalı.',
  kindRequired: 'Satırın türünü seçin.',
  departmentRequired: 'Satırın bölümünü seçin.',
  classify: 'Türü kaydet',
  decideHeading: (line: string, step: string) => `${line}: ${step}`,
  approve: 'Satırı onayla',
  reject: 'Satırı reddet',
  reasonLabel: 'Ret gerekçesi',
  reasonHint: 'Yalnız ret için zorunludur; en fazla 4000 karakter.',
  reasonRequired: 'Reddetmek için gerekçe yazın.',
  reasonTooLong: 'Ret gerekçesi 4000 karakteri aşamaz.',
  wholeDocumentHint: 'Malzemesi bizden giden fason siparişinde bir satırın reddi bütün fason belgeyi düşürür.',
  sending: 'Gönderiliyor…',
  retry: 'Aynı işlemi yeniden gönder',
  unknown: 'Sonuç bilinmiyor. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.',
  unknownReason: {
    offline: 'İnternet bağlantısı yok.',
    'network-error': 'Sunucudan yanıt alınamadı.',
    'service-unavailable': 'Servis geçici olarak kullanılamıyor.',
    undecodable: 'Sunucunun yanıtı beklenen biçimde değil.',
    'unexpected-status': 'Sunucu beklenmeyen bir yanıt verdi.',
  },
  classified: 'Satırın türü kaydedildi ve sipariş yeniden okundu.',
  lineApproved: 'Satır onayı kaydedildi ve sipariş yeniden okundu.',
  lineRejected: 'Satırın reddi kaydedildi ve sipariş yeniden okundu.',
  replayed: 'Bu işlem daha önce kaydedilmişti; önceki yanıt gösteriliyor.',
  notSaved: 'Kaydedilmedi.',
  reload: 'Güncel kaydı oku',
  changed: 'Sipariş bu sırada değişti. Karar vermeden önce güncel kaydı okuyun.',
  readyToComplete: 'Bütün satırlar karara bağlandı. Siparişi hazırlayan dışında, sipariş onaylama yetkisi olan biri siparişi tamamlamalı.',
  goToApproval: 'Sipariş onayına git',
  unknownProblem: 'İşlem yapılamadı. Güncel kaydı okuyup yeniden deneyin; sorun sürerse destek ekibine bildirin.',
  unknownBlock: 'Satır şu anda onaylanamıyor. Sorun sürerse destek ekibine bildirin.',
} as const

/**
 * Every code the two commands declare, and every reason a line can stop for, in user words. The texts state the fact, so the same one
 * reads well as a refusal and as a stopped line's reason. The code itself is never shown.
 */
export const ORDER_LINE_APPROVAL_PROBLEM_TEXT: Readonly<Record<string, string>> = {
  validation_failed: 'Gönderilen bilgi geçerli değil. Güncel kaydı okuyup yeniden deneyin.',
  command_metadata_invalid: 'İstek eksik gönderildi. Sayfayı yenileyip yeniden deneyin.',
  version_conflict: 'Sipariş bu sırada değişti.',
  concurrent_change: 'Sipariş ya da şirketin onay ayarı aynı anda başka bir işlemle değişti.',
  same_key_payload_mismatch: 'Bu işlem daha önce farklı içerikle gönderilmiş.',
  purchasing_order_state: 'Satır kararı yalnız taslak siparişte verilir; sipariş artık taslak değil.',
  purchasing_order_rejected: 'Sipariş reddedildi ve hazırlayana döndü. Hazırlayan düzeltene ya da yeniden gönderene kadar karar verilemez.',
  purchasing_order_not_preparer: 'Satırın türünü yalnız siparişi hazırlayan seçebilir.',
  purchasing_order_same_actor: 'Belgeyi hazırlayan ya da değiştiren kişi onun satırına karar veremez.',
  purchasing_order_maker_unknown: 'Siparişi hazırlayan bilinmiyor; bu yüzden işlem yapılamaz.',
  purchasing_order_exchange_rate_required: 'Siparişin kuru girilmemiş. Kur girilmeden onay tamamlanamaz.',
  purchasing_request_state: 'Siparişin kaynağı olan satın alma talebi onaylı değil.',
  purchasing_request_line_over_sourced: 'Sipariş miktarı, bağlı talep satırının kalan miktarını aşıyor.',
  purchasing_theoretical_kilograms_missing: 'Adetli satırın ürün kartında bir adedin kilosu yok. Kart tamamlanmadan onay verilemez.',
  purchasing_order_line_approval_disabled: 'Şirkette satır satır onay kapalı; sipariş bütün olarak onaylanır.',
  purchasing_order_line_approver_undefined: 'Bu adımı kimin onaylayacağı tanımlı değil. Ayarlar\'da tanımlanınca onay sürer.',
  purchasing_order_line_no_other_approver: NO_OTHER_APPROVER_TEXT,
  purchasing_order_line_approval_policy_unavailable: 'Şirketin satır onayı ayarı şu anda okunamıyor.',
  purchasing_line_service_started: 'Bu hizmet daha önce onaylanmış ya da bir kısmı kabul edilmiş; satırı burada reddedilemez.',
  purchasing_line_approval_kind_required: 'Satırın türü seçilmemiş. Siparişi hazırlayan bölüm ya da yatırım seçmeli.',
  purchasing_line_approval_kind_invalid: 'Bu satır için seçilen tür geçerli değil. Tür yalnız hizmet ve gider satırında seçilir; bölüm satırı bölümünü ister.',
  purchasing_line_approval_limit_missing: 'Satır onayı limitleri tanımlı değil. Ayarlar\'da tanımlanınca onay sürer.',
  purchasing_line_approval_amount_unknown: 'Aynı türdeki satırlardan birinin fiyatı ya da siparişin kuru yok; tutar limitle karşılaştırılamıyor.',
  purchasing_line_approval_step_mismatch: 'Satırın türü ya da beklediği onay adımı değişmiş.',
  purchasing_line_approval_same_actor: 'Aynı satırın iki onayını aynı kişi veremez.',
  purchasing_line_already_decided: 'Bu satır zaten karara bağlanmış.',
  purchasing_order_rejection_reason_required: 'Ret gerekçesi zorunludur.',
  purchasing_order_rejection_reason_too_long: 'Ret gerekçesi 4000 karakteri aşamaz.',
}

/** Refusals that carry no code of their own. */
const STATUS_TEXT: Readonly<Record<number, string>> = {
  401: 'Oturumunuz sona ermiş. Yeniden giriş yapın.',
  403: 'Bu işlemi yapamazsınız: yetkiniz yok ya da bu adım başka bir kişinin.',
  404: 'Sipariş ya da satır bulunamadı.',
}

export function orderLineProblemText(status: number, code: string | null): string {
  if (code !== null && Object.hasOwn(ORDER_LINE_APPROVAL_PROBLEM_TEXT, code)) return ORDER_LINE_APPROVAL_PROBLEM_TEXT[code]
  return STATUS_TEXT[status] ?? ORDER_LINE_APPROVAL_TEXT.unknownProblem
}

export function orderLineBlockText(code: string): string {
  return Object.hasOwn(ORDER_LINE_APPROVAL_PROBLEM_TEXT, code) ? ORDER_LINE_APPROVAL_PROBLEM_TEXT[code] : ORDER_LINE_APPROVAL_TEXT.unknownBlock
}
