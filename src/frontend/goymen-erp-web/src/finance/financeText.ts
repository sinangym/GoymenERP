/**
 * Turkish user-facing text for the Finance manual receipt screens.
 *
 * Same rule as the other lanes: text is chosen from a decoded state or a stable issue
 * `code`, never parsed from server prose, and never claims more than we know. In Finance
 * that rule has a sharper edge — "tahsil edildi", "bakiye" or "0" where the server said
 * nothing is a false money statement.
 */

import type { FieldError, ManualReceiptFields } from './manualReceiptForm'
import type { RefusalReason, UnknownReason } from './receiptCommand'
import type { SourceStatusView } from './sourceView'

export const SOURCE_SUBJECT = 'finansal kaynak'
export const SOURCE_LIST_SUBJECT = 'finansal kaynaklar'
export const BANK_ACCOUNTS_SUBJECT = 'banka hesapları'

export const FIELD_LABEL: Readonly<Record<keyof ManualReceiptFields, string>> = {
  treasuryKind: 'Hesap türü',
  treasuryAccountId: 'Banka hesabı',
  amount: 'Tutar',
  occurredOn: 'Banka işlem tarihi',
  valueOn: 'Valör tarihi',
  bankReference: 'Banka referansı',
  description: 'Açıklama',
  collectionChannel: 'Tahsilat şekli',
  commissionAmount: 'Banka POS komisyonu',
  commissionBearer: 'Komisyonu üstlenen',
  purpose: 'Paranın amacı',
  refundsAdvanceId: 'İade edilen avans',
  refundsReturnId: 'Karşılığı gelen mal iadesi',
  confirmedOpenAdvance: 'Açık avans teyidi',
}

/** FNS-D263: what an incoming receipt is for. */
export const RECEIPT_PURPOSE_LABEL = {
  CustomerReceipt: 'Müşteri tahsilatı',
  SupplierAdvanceRefund: 'Tedarikçi avans iadesi',
  SupplierReturnRefund: 'Mal iadesi karşılığı',
} as const
export const RECEIPT_ADVANCE = {
  notChosen: 'Seçilmedi',
  chooseAdvance: 'Avans seçin',
  chooseReturn: 'Mal iadesi seçin',
  noReturn: 'Bu carinin bu para biriminde karşılığı beklenen mal iadesi yok.',
  returned: 'Karşılığı gelen mal iadesi',
  returnRefund: 'Mal iadesi karşılığı sayılan tutar',
  subject: 'Carinin açık avansları',
  none: 'Bu carinin bu para biriminde açık avansı yok.',
  hidden: 'Açık avans tutarını görme yetkiniz yok. Amacı boş bırakabilirsiniz; tahsilatı yetkili bir kişi işaretler.',
  unmarked: (total: string) => `Bu carinin ${total} açık avansı var. Amaç seçilmezse paranın bu tutara kadar olan kısmı incelemede bekler ve faturaya dağıtılamaz.`,
  confirm: (total: string) => `Bu carinin ${total} açık avansı var. Gelen para bu avansın iadesi değil, müşteri tahsilatıdır.`,
  left: (left: string) => `kalan ${left}`,
  orderLinked: 'siparişe bağlı',
  chosenBy: 'Amacı seçen',
  refund: 'Avans iadesi sayılan tutar',
  advance: 'İade edilen avans ödemesi',
  review: 'İncelemede bekleyen tutar',
  reviewNote: 'Bu tutar bir avansın iadesi olabilir. Amacı belli olana kadar faturaya dağıtılamaz. Düzeltmek için tahsilatı ters kaydedin ve amacını seçerek yeniden kaydedin.',
  confirmed: 'Teyit edilen açık avans',
  open: 'Carinin şimdiki açık avansı',
} as const

export const FIELD_HINT: Readonly<Partial<Record<keyof ManualReceiptFields, string>>> = {
  amount: 'Ondalık için virgül kullanın; nokta veya binlik ayırıcı yazmayın. Para birimi banka hesabınınkidir.',
  valueOn: 'Bilinmiyorsa boş bırakın.',
  bankReference: 'Yoksa boş bırakın; banka tarafından doğrulanmış sayılmaz.',
  commissionAmount: 'Bankanın kestiği komisyon; komisyon yoksa 0 yazın. Tutar alanıyla aynı para birimindedir.',
}

export const FIELD_ERROR: Readonly<Record<FieldError, string>> = {
  required: 'Bu alan zorunludur.',
  format: 'Tutarı yalnız rakam ve ondalık için tek virgülle yazın (ör. 1000,50).',
  'not-positive': 'Tutar sıfırdan büyük olmalıdır.',
  'date-format': 'Geçerli bir tarih girin (YYYY-AA-GG).',
  'bank-account-ineligible': 'Bu banka hesabı tahsilat için kullanılamıyor.',
  'cash-account-ineligible': 'Bu kasa hesabı tahsilat için kullanılamıyor.',
  'scale-exceeded': 'İzin verilenden fazla ondalık basamak var; tutar yuvarlanmaz, düzeltin.',
  'commission-not-below-gross': 'Komisyon brüt tutardan küçük olmalıdır; banka neti sıfırdan büyük kalmalı.',
  'bearer-required': 'Komisyonu kimin üstlendiğini seçin.',
}

// DEC-FIN-014 — müşteri POS tahsilatı. Tedarikçi POS yoktur; bu seçenek yalnız tahsilatta bulunur.
export const COLLECTION_CHANNEL_LABEL = {
  'bank-transfer': 'Banka havalesi / EFT',
  pos: 'Müşteri POS (kredi kartı)',
} as const
export const POS_GROSS_LABEL = 'Brüt POS tutarı'
export const POS_GROSS_HINT = 'Karttan çekilen brüt tutar. Müşterinin borcu bu tutarla kapanır.'
export const POS_BANK_NET_PREVIEW = 'Bankaya geçecek net (hesaplanan)'
export const POS_BANK_NET_PENDING = 'Brüt tutar ve komisyon girilince hesaplanır.'
export const POS_BEARER_PLACEHOLDER = 'Seçin'
export const POS_BEARER_LABEL = {
  Company: 'Şirket (komisyon gideri)',
  Customer: 'Müşteriye yansıtılacak',
} as const
export const POS_DETAIL = {
  title: 'Müşteri POS tahsilatı',
  channel: 'Tahsilat şekli',
  gross: 'Brüt tutar (müşteri borcu bu tutarla kapanır)',
  commission: 'Banka POS komisyonu',
  bankNet: 'Bankaya geçecek net',
  bearer: 'Komisyonu üstlenen',
} as const
/** What this record deliberately does NOT do yet, with the open decision that holds it. */
export const POS_POSTING_PENDING =
  'Muhasebe fişi (banka neti, komisyon gideri, müşteri alacağı) bu kayıttan henüz üretilmez: hesap planı kararı bekleniyor. Brüt, net ve komisyon ayrı saklanır.'
export const POS_CUSTOMER_BEARER_PENDING =
  'Komisyonun müşteriye yansıtılması ayrı bir belgeyle yapılır; bu kayıt müşterinin borcunu artırmaz.'


export const BANK_ACCOUNT_PLACEHOLDER = 'Banka hesabı seçin'
export const NO_USABLE_BANK_ACCOUNT = 'Bu şirkette tahsilata uygun banka hesabı yok.'

export const STAGE_LABEL: Readonly<Record<SourceStatusView['stage'], string>> = {
  draft: 'Taslak',
  recorded: 'Kesin',
  reversed: 'Ters kayıtla düzeltildi',
}

export const STAGE_NOTICE: Readonly<Record<SourceStatusView['stage'], string>> = {
  draft:
    'Taslak — para etkisi yok. Bu kayıt banka tahsilatı, banka bakiyesi veya dağıtılmamış tutar değildir.',
  recorded: 'Kesin kaynak kaydı. Fatura veya açık borç kapatmaz; dağıtım ayrı bir işlemdir.',
  reversed:
    'Bu kaynak bağlı ters kayıtla düzeltildi. Orijinal kayıt korunur; bu işlem bankadan para iadesi değildir.',
}

export const STAGE_TERM = 'Durum'
export const AMOUNT_LABEL = 'Tutar'
export const UNALLOCATED_LABEL = 'Dağıtılmamış tutar'
export const AMOUNT_REDACTED = 'Bu yetkiyle gösterilmiyor'
export const AMOUNT_UNAVAILABLE = 'Şu anda alınamadı'
export const AMOUNT_UNREADABLE = 'Tutar gösterilemiyor'

export const COLUMN = {
  sourceNumber: 'Kaynak no',
  stage: 'Durum',
  occurredOn: 'İşlem tarihi',
  valueOn: 'Valör',
  bankAccount: 'Banka hesabı',
  amount: 'Tutar',
  currency: 'Para birimi',
  actions: 'İşlem',
} as const

export const OPEN_SOURCE = 'Aç'
export const NEXT_PAGE = 'Sonraki sayfa'
export const PREVIOUS_PAGE = 'Önceki sayfa'
export const BANK_NAME_UNAVAILABLE = 'Hesap adı alınamadı'
export const VALUE_DATE_NONE = '—'
export const LIST_EMPTY = 'Bu şirkette henüz finansal kaynak yok.'

export const DETAIL = {
  sourceNumber: 'Kaynak no',
  occurredOn: 'Banka işlem tarihi',
  valueOn: 'Valör tarihi',
  bankAccount: 'Banka hesabı',
  bankReference: 'Banka referansı',
  description: 'Açıklama',
  recordedAt: 'Kesin kayıt zamanı',
  reversedBy: 'Düzelten ters kayıt',
  reverses: 'Düzelttiği kaynak',
  currency: 'Para birimi',
  none: '—',
} as const

// No technical id as final presentation (Business 5745076917). No source number series is decided, so the
// server's "source number" is the record's id: it is shown as a labelled reference, never as a number.
export const NO_SOURCE_NUMBER = 'Numara verilmedi'

/**
 * THE reference shape of Finance (ORG #356 INFO-2): "ref. …" and the last 8 characters of a technical id, the same
 * length Accounting uses. Every Finance screen shows a reference this way — a currency without its code, a source
 * without a number, a reversal link — so one reference never reads shorter than another.
 */
export const financeRef = (id: string) => `ref. …${id.slice(-8)}`
const GUID_TEXT = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

/** A real number as given; the record's own id (no series yet) as "Numara verilmedi · ref. …". */
export function sourceNumberShown(sourceNumber: string, sourceId: string): string {
  return sourceNumber === sourceId || GUID_TEXT.test(sourceNumber)
    ? `${NO_SOURCE_NUMBER} · ${financeRef(sourceId)}`
    : sourceNumber
}

export const PARTY_LABEL = 'Cari hesabı'
export const PARTY_LABEL_PENDING = 'Banka hesabı ve işlem tarihi seçilince cari etiketi okunur.'

/** Amount label with the server's currency display code, when the context is known. */
export function amountLabelFor(displayCode: string | null): string {
  return displayCode === null ? 'Tutar' : `Tutar (${displayCode})`
}

export function scaleHintFor(scale: number): string {
  return scale === 0 ? 'Bu para biriminde ondalık basamak kullanılmaz.' : `En fazla ${scale} ondalık basamak.`
}

/** Why saving is closed while the draft read context is not ready. Never claims a balance or grant. */
export const DRAFT_CONTEXT_TEXT = {
  'needs-selection': 'Para birimi ve tutar profili, banka hesabı ile işlem tarihi seçilince okunur. O zamana kadar taslak kaydedilemez.',
  loading: 'Para birimi, tutar profili ve cari etiketi okunuyor…',
  'invalid-request': 'Seçim geçersiz; banka hesabı ve işlem tarihini yeniden seçin.',
  forbidden: 'Bu taslak bağlamını okuma yetkiniz yok; taslak kaydedilemez.',
  'not-found': 'Seçilen banka hesabı veya cari hesap bu şirkette bu işlem için uygun değil.',
  unavailable:
    'Tutar profili, banka kaynağı veya finans okuma yetkisi şu anda sağlanamıyor; taslak kaydı kapalı. Bu bir bakiye veya sıfır tutar bilgisi değildir.',
  unauthenticated: 'Oturum sonlandı; yeniden giriş yapın.',
  malformed: 'Sunucu yanıtı beklenen biçimde değil; taslak kaydı güvenli biçimde kapatıldı.',
  'network-error': 'Sunucuya ulaşılamadı; taslak kaydı kapalı.',
} as const
export const DRAFT_CONTEXT_RETRY = 'Bağlamı yeniden oku'
export const SAVE_DRAFT = 'Taslağı kaydet'
export const DRAFT_SAVED = 'Taslak kaydedildi — para etkisi yok.'
/** Soru 9: money from a passive account is always recorded; the part past its debt is shown and refundable. */
export const PASSIVE_EXCESS_RECEIPT = 'Pasif cariden fazla tahsilat: tutar carinin açık borcunu aşıyor. Kayıt yapıldı; fazla kısım carinin dağıtılmamış alacağı olarak kalır ve avans iadesiyle geri ödenebilir.'
export const PASSIVE_UNKNOWN_RECEIPT = 'Pasif cari: carinin açık borcu okunamadı. Kayıt yapıldı; tutarın borcu aşıp aşmadığını cari ekstreden kontrol edin.'

export const RECORD_ACTION = 'Kesin kayda al'
export const RECORD_CONFIRM_TITLE = 'Kesin kayıt'
export const RECORD_CONFIRM_TEXT =
  'Bu işlem bir kez gerçekleşmiş banka tahsilatı kaynağı kaydeder. Fatura kapatmaz, dağıtım yapmaz.'
export const RECORD_CONFIRM = 'Kesin kaydı onayla'
export const CANCEL = 'Vazgeç'
export const RECORD_DONE = 'Kesin kayıt yapıldı.'

export const REVERSE_ACTION = 'Ters kayıt öner'
export const REVERSE_DATE = 'Ters kayıt işlem tarihi'
export const REVERSE_REASON = 'Gerekçe'
export const REVERSE_REASON_REQUIRED = 'Gerekçe zorunludur.'
export const REVERSE_CONFIRM = 'Onaya gönder'
export const REVERSE_DONE = 'Ters kayıt önerisi oluşturuldu; başka bir yetkilinin onayı bekleniyor.'

export const REREAD_AFTER_SUCCESS =
  'İşlem tamamlandı ancak güncel kayıt okunamadı. İşlem yeniden gönderilmez; yalnız kaydı yeniden okuyun.'
export const REREAD = 'Kaydı yeniden oku'
export const REREAD_AFTER_CONFLICT =
  'Kayıt başka bir işlemle değişti. Güncel kayıt okunmadan aynı sürümle yeniden gönderilmez; güncel kaydı inceleyip yeniden onaylayın.'

export const UNKNOWN_TITLE = 'İşlemin sonucu bilinmiyor'
export const UNKNOWN_REASON: Readonly<Record<UnknownReason, string>> = {
  'no-reply': 'Sunucudan yanıt alınamadı. İşlem kaydedilmiş olabilir.',
  malformed: 'Sunucu yanıtı beklenen biçimde değildi. İşlem kaydedilmiş olabilir.',
  unavailable: 'Finans servisi işlemi şu anda sonuçlandıramadı. İşlem kaydedilmiş olabilir.',
  'idempotency-conflict': 'Önceki gönderim farklı içerikle çakışmıştı. İşlem kaydedilmiş olabilir.',
}
export const RESEND_SAME = 'Aynı işlemi tekrar gönder'
export const ABANDON = 'Bu girişimi bırak'
export const UNKNOWN_FROZEN =
  'Sonuç netleşene kadar alanlar kilitli. Tekrar gönderim ilk işlemin içeriğini kullanır; yeni kayıt açmaz.'

export const CONFLICT_TITLE = 'Bu işlem daha önce farklı içerikle gönderilmiş'
export const CONFLICT_TEXT =
  'Bu, önceki gönderimin yazılmadığını kanıtlamaz. Kaydı yeniden okuyun; form kendiliğinden yeni bir işlem başlatmaz.'

export const REFUSAL_TITLE: Readonly<Record<RefusalReason, string>> = {
  denied: 'Bu işlem için yetkiniz yok.',
  validation: 'Sunucu kaydı kabul etmedi.',
  'version-conflict': 'Kayıt başka bir işlemle değişti. Güncel kaydı okuyup yeniden inceleyin.',
}
export const REFUSAL_AFTER_UNKNOWN =
  'Tekrar gönderim reddedildi; bu, ilk gönderimin sonucunu değiştirmez.'

/** Stable issue codes from #258 PreparationValidator / Settings adapter. */
const ISSUE_TEXT: Readonly<Record<string, string>> = {
  // inceleme-A: the bank number's confirmer never finalises the source.
  bank_transaction_confirmer_excluded: 'Bu banka numarasını teyit eden kişi bu kaydı kesinleştiremez, hazırlamış veya kaydetmiş olamaz; kaydı başka bir kişi kesinleştirmeli.',
  identity_required: 'Kayıt kimlikleri eksik.',
  company_required: 'Şirket bağlamı yok.',
  bank_account_unavailable: 'Banka hesabı bilgisi alınamadı.',
  bank_account_ineligible: 'Banka hesabı bu şirkette, bu para biriminde veya tahsilat için kullanılamıyor.',
  party_account_unavailable: 'Cari hesap bilgisi alınamadı.',
  party_account_ineligible: 'Cari hesap bu şirkette aktif değil veya taraf ile eşleşmiyor.',
  settings_provider_unavailable: 'Tutar hassasiyet profili şu anda alınamadı.',
  settings_access_denied: 'Ayar bilgisine erişim yetkiniz yok.',
  profile_mismatch: 'Tutar hassasiyet profili bu hesap, para birimi veya tarih için geçerli değil.',
  settings_decimal_invalid: 'Tutar geçerli bir pozitif sayı değil.',
  settings_decimal_scale_exceeded: 'Tutarda izin verilenden fazla ondalık basamak var; yuvarlanmadı.',
  settings_profile_invalid: 'Tutar hassasiyet profili geçersiz.',
  finance_period_scope_mismatch: 'Dönem bilgisi bu işlemle eşleşmiyor.',
  finance_period_ineligible: 'İşlem tarihi uygun bir döneme ait değil.',
  finance_period_metadata_invalid: 'Dönem bilgisi eksik veya geçersiz.',
  // FIN-UI-1a (bank-account master, terminal refusals)
  draft_not_found: 'Bu taslak bu şirkette bulunamadı.',
  version_conflict: 'Kayıt başka bir işlemle değişti; güncel sürümü okuyun.',
  display_name_invalid: 'Hesap adı boş olamaz ve başında/sonunda boşluk olamaz.',
  // YOL-D118 (bank account code)
  bank_account_code_invalid: 'Hesap kodu en fazla 32 karakter olabilir; yalnız harf (A-Z), rakam, alt çizgi veya tire içerir ve harf ya da rakamla başlar.',
  bank_account_code_taken: 'Bu hesap kodu bu şirkette başka bir banka hesabında kullanılıyor.',
  bank_account_code_required: 'Hesap kodu verilmedi; bir hesabın kodu bu işlemle kaldırılamaz.',
  bank_account_code_unchanged: 'Hesabın kodu zaten bu; değişiklik yok.',
  finance_value_does_not_fit: 'Bir alan izin verilen uzunluğu aşıyor.',
  currency_not_a_candidate: 'Seçilen para birimi bu şirketin para birimleri arasında değil.',
  bank_account_not_found: 'Bu banka hesabı bu şirkette bulunamadı.',
  bank_account_not_proposed: 'Bu hesap onay beklemiyor; zaten onaylanmış olabilir.',
  finance_approver_is_proposer: 'Öneriyi yapan kişi kendi onay veya ret kararını veremez; başka bir yetkili karar vermeli.',
  finance_reversal_proposal_not_found: 'Ters kayıt önerisi bu şirkette bulunamadı.',
  finance_reversal_proposal_not_pending: 'Bu ters kayıt önerisi artık onay beklemiyor.',
  finance_source_not_found: 'Düzeltilecek finansal kaynak bu şirkette bulunamadı.',
  finance_source_not_recorded: 'Yalnız kesin kayda alınmış bir kaynak için ters kayıt önerilebilir.',
  finance_reversal_has_allocations: 'Bu kaynağa dağıtım bağlı; ters kayıt onaylanamaz.',
  finance_allocation_rule_unavailable: 'Dağıtım durumu doğrulanamadı; ters kayıt onayı kapalı.',
  finance_period_rule_unavailable: 'Ters kayıt dönemi doğrulanamadı; onay kapalı.',
  finance_treasury_balance_unavailable: 'Hesabın güncel bakiyesi doğrulanamadı; kayıt yapılmadı.',
  finance_treasury_balance_insufficient: 'Hesabın güncel bakiyesi bu işlem için yeterli değil; kayıt yapılmadı.',
  // S10 / FNS-D270 (müşteri iadesi: iade edilebilir tutar ve sevkte kullanılan tutar)
  finance_customer_refund_exceeds_shipment_cash_use: 'İade tutarı müşterinin iade edilebilir tutarını aşıyor; iade kaydedilmedi. Bu carinin bekleyen iade talepleri iade edilebilir tutardan düşülür.',
  finance_customer_refund_cash_use_unavailable: 'Sevkte kullanılan tutar geçici olarak okunamadı; iade kaydedilmedi. Lütfen tekrar deneyin.',
  // Para iadesi iptal / ret dilimi
  finance_manual_bank_payment_closure_not_refund: 'Yalnız müşteri iadesi talepleri iptal edilir veya reddedilir.',
  finance_manual_bank_payment_not_cancellable: 'Kesin kaydedilmiş ödeme iptal edilemez; ters kayıt yolunu kullanın.',
  finance_manual_bank_payment_not_rejectable: 'Yalnız onay bekleyen talep reddedilebilir.',
  finance_manual_bank_payment_reason_required: 'Gerekçe zorunlu (en çok 500 karakter, başında ve sonunda boşluk olmadan).',
  finance_manual_bank_payment_cancel_not_preparer: 'Talebi yalnız hazırlayan kişi iptal edebilir.',
  finance_manual_bank_payment_rejecter_is_preparer: 'Talebi hazırlayan veya düzenleyen kişi reddedemez.',
  finance_manual_bank_payment_closed: 'Bu talep iptal edilmiş veya reddedilmiş; işlem yapılamaz.',
  supplier_refund_debt_requires_order: 'Bu tedarikçinin bize iade borcu var. Ödeme, açık fatura borcunu aşıyor; aşan kısım avanstır ve yalnız onaylı, açık bir siparişe bağlanırsa verilebilir. Tutarı düşürün ya da ödemeyi Tedarikçi avansları ekranından siparişe bağlayın.',
  supplier_refund_debt_unavailable: 'Tedarikçinin iade borcu şu an okunamıyor; kayıt yapılmadı. Daha sonra yeniden deneyin.',
  finance_period_not_open: 'Ters kayıt işlem tarihi açık bir muhasebe dönemine ait değil.',
  finance_reversal_before_receipt: 'Ters kayıt tarihi tahsilat tarihinden önce olamaz.',
  // API-23 (manual bank payment reversal)
  finance_payment_not_found: 'Ters kaydedilecek giden ödeme bu şirkette bulunamadı.',
  finance_payment_not_recorded: 'Yalnız kesin kayda alınmış bir giden ödeme için ters kayıt önerilebilir.',
  finance_reversal_before_payment: 'Ters kayıt tarihi ödeme tarihinden önce olamaz.',
  finance_source_already_reversed: 'Bu kayıt zaten ters kaydedilmiş.',
  finance_reversal_proposal_already_pending: 'Bu kayıt için onay bekleyen bir ters kayıt önerisi zaten var.',
  finance_reversal_source_not_original_payment: 'Ters kayıt yalnız orijinal giden ödeme için önerilebilir.',
  finance_allocation_state_invalid: 'Dağıtım durumu tutarsız; ters kayıt onayı kapalı.',
  finance_permission_mapping_unavailable: 'Yetki eşlemesi doğrulanamadı; işlem kapalı.',
  concurrent_change: 'Bu kaynak başka bir işlemle değişti; güncel durumu yeniden okuyun.',
  idempotency_key_invalid: 'İşlem bilgileri geçersiz; kayıt yapılmadı.',
  settings_number_series_format_missing: 'Bu şirketin belge numara biçimi henüz tanımlanmamış. Ayarlar yetkilisi makbuz ve dekont serilerini açıkça kaydetmelidir.',
  settings_number_series_unavailable: 'Belge numarası kaynağı okunamadı; kesin kayıt tamamlanmadı. Yeni işlem başlatmayın; aynı işlemi yeniden deneyin.',
  settings_number_series_version_conflict: 'Belge numara biçimi değişti; kayıt tamamlanmadı. Güncel ayarla tekrar deneyin.',
  settings_number_series_idempotency_conflict: 'Belge numarası isteği daha önce farklı içerikle gönderilmiş; kayıt yapılmadı.',
  settings_document_already_numbered: 'Bu gerçek kayıt zaten belge numarası taşıyor.',
  settings_money_profile_not_found: 'Seçilen para birimi için onaylı tutar profili yok.',
  // DEC-FIN-014
  pos_commission_invalid: 'POS komisyonu geçerli bir tutar değil (sıfır veya pozitif, yalnız rakam).',
  pos_commission_not_below_gross: 'POS komisyonu brüt tutardan küçük olmalıdır.',
  pos_commission_bearer_invalid: 'Komisyonu üstlenen taraf geçersiz.',
  // FNS-D263
  receipt_refund_advance_required: 'İade edilen avansı seçin.',
  receipt_refund_advance_not_allowed: 'Avans yalnız amaç "Tedarikçi avans iadesi" iken seçilir.',
  receipt_refund_pos_not_allowed: 'POS tahsilatı tedarikçiden gelen iade olamaz.',
  receipt_refund_return_required: 'Karşılığı gelen mal iadesini seçin.',
  receipt_refund_return_not_allowed: 'Mal iadesi yalnız amaç "Mal iadesi karşılığı" iken seçilir.',
  receipt_refund_return_not_found: 'Seçilen mal iadesi bu carinin bu para birimindeki açık iade alacakları arasında yok.',
  receipt_refund_return_settled: 'Seçilen mal iadesinin karşılığı tamamen alınmış.',
  receipt_amount_is_return_refund: 'Bu tutar bir mal iadesinin karşılığı olarak işaretli; müşteri faturasına dağıtılamaz.',
  receipt_refund_return_unreadable: 'Carinin mal iadesi tutarları okunamadı; işlem yapılmadı.',
  receipt_refund_advance_not_found: 'Seçilen avans bu carinin bu para birimindeki açık avansları arasında yok.',
  receipt_refund_advance_used_up: 'Seçilen avansın iade edilebilecek kalanı yok.',
  receipt_amount_is_advance_refund: 'Bu tutar bir tedarikçi avansının iadesi olarak işaretli; müşteri faturasına dağıtılamaz.',
  receipt_amount_under_advance_review: 'Bu tahsilat incelemede. Niteliğini değiştirmek için tahsilatı ters kaydedip doğru nitelikle yeniden girin.',
  receipt_advance_amount_unreadable: 'Carinin avans tutarları okunamadı; işlem yapılmadı.',
  receipt_open_advance_confirmation_required: 'Bu carinin açık avansı var. Müşteri tahsilatı seçmek için açık avans tutarını teyit edin.',
  receipt_open_advance_changed: 'Carinin açık avansı teyit ettiğiniz tutardan farklı. Taslağı açıp güncel tutarı yeniden teyit edin.',
  receipt_open_advance_confirmation_not_allowed: 'Açık avans teyidi yalnız müşteri tahsilatında verilir.',
  finance_reversal_has_advance_refund: 'Bu avans için kayıtlı bir iade tahsilatı var; önce o tahsilat ters kaydedilmeli.',
  // SINAN-CEVAP 7545246157
  manual_bank_payment_purpose_required: 'Ödemenin amacını seçin: tedarikçi ödemesi ya da müşteriye avans iadesi.',
  // FNS-D214/D216/D217 (cash book date rule, cash receipt four-eyes)
  cash_movement_future_dated: 'Kasa hareketi bugünden ileri bir tarihle kaydedilemez.',
  finance_business_day_unavailable: 'Şirket iş günü şu anda belirlenemiyor; kayıt yapılmadı.',
  cash_receipt_rejection_not_business_day: 'Ret günü değişti; kaydı yenileyip yeniden deneyin.',
  finance_approver_is_recorder: 'Kaydı yapan kişi kendi onay veya ret kararını veremez; başka bir yetkili karar vermeli.',
}

export function issueText(code: string): string {
  return ISSUE_TEXT[code] ?? `Sunucu bu kaydı reddetti (kod: ${code}).`
}

export const PORT_MISSING_DETAIL = 'Finans servisi bu ortamda bağlı değil.'

// F-02 route pages (FIN-UI-1b)
export const RECEIPTS_TITLE = 'Tahsilat taslakları'
export const RECEIPTS_NOTICE =
  'Taslaklar para etkisi taşımaz. Yeni bir tahsilat taslağı cari hesabın ekranından veya aşağıda cari hesap seçilerek başlatılır.'
export const RECEIPT_DRAFT_TITLE = 'Yeni tahsilat taslağı'
export const RECEIPT_DRAFT_NEEDS_PARTY =
  'Tahsilat taslağı bir cari hesaptan başlatılır. Cari hesabın ekranındaki "Tahsilat taslağı" bağlantısını kullanın.'
export const RECEIPT_DETAIL_TITLE = 'Tahsilat taslağı'
export const OPEN_SAVED_DRAFT = 'Kaydedilen taslağı aç'
export const BACK_TO_RECEIPTS = 'Tahsilat taslaklarına dön'


/** SINAN-CEVAP 7545246157: the purpose of the part of a payment not linked to an invoice. */
export const MANUAL_BANK_PAYMENT_PURPOSE_TEXT = {
  label: 'Ödemenin amacı',
  choose: 'Seçin',
  SupplierPayment: 'Tedarikçi ödemesi (faturaya bağlanmayan kısım tedarikçiye avanstır)',
  CustomerAdvanceRefund: 'Müşteriye avans iadesi (müşteri riskini artırır)',
  none: 'Seçilmemiş (eski kayıt; iade sayılır)',
  required: 'Ödemenin amacını seçin.',
} as const

export const MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT = {
  unknown: 'Sonuç bilinmiyor. İsteği değiştirmeyin, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.',
  retry: 'Aynı isteği yeniden gönder',
  busy: 'Gönderiliyor',
} as const

/** FNS-D253: what the supplier of a waiting payment still has to give back. The server computes every figure. */
export const SUPPLIER_REFUND_DEBT_TEXT = {
  title: 'Tedarikçinin iade borcu',
  unreadable: 'Tedarikçinin iade borcu şu an okunamıyor.',
  warning: 'Bu tedarikçinin bize iade etmesi beklenen para var.',
  total: 'Beklenen iade',
  returns: 'Mal iadesinden',
  cancelledOrders: 'İptal edilen siparişin avansından',
  openOrderAdvance: 'Süren siparişlerin avansı (bilgi)',
  closedOrderAdvance: 'Kapanan siparişlerin kullanılmamış avansı (bilgi)',
} as const
