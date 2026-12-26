/**
 * Turkish text for FIN-S9 — Açılış bakiyeleri (FNS-D23).
 *
 * Same rule as ./financeText.ts: chosen from a decoded state or a stable code, never parsed from server prose. An
 * approved opening writes one opening movement (FNS-D84): a party opening appears in the party ledger; a cash or bank
 * opening enters the internal treasury ledger balance (FNS-D102: approved opening + recorded movements; the backend
 * computes it, this text never does). A correction is a reversal (FNS-D85).
 */

import type {
  OpeningBalanceDirection,
  OpeningBalanceReversalStatus,
  OpeningBalanceStatus,
  OpeningBalanceTargetKind,
  OpeningPeriodState,
} from './OpeningBalanceContract'
import type { OpeningBalanceOperation } from './OpeningBalanceHttp'
import { NUMBER_ENTRY_TEXT } from '../shared/number/numberEntryText'

export const OPENING_BALANCE_TEXT = {
  title: 'Açılış bakiyeleri',
  periodSubject: 'açılış dönemi',
  listSubject: 'açılış bakiyeleri',
  currencySubject: 'para birimi adayları',
  notice:
    'Kasa ve banka açılış bakiyeleri yalnız Ayarlar\'daki açılış dönemi açıkken girilir. Uzman önerir, müdür ' +
    'onaylar veya reddeder; öneren kendi önerisini onaylayamaz. Onaylanan açılış tek bir açılış hareketi olarak ' +
    'kaydedilir ve denetim izine yazılır; daha önce onaylanmış bir cari açılışı cari ekstrede görünür, kasa ve banka açılışı sistemin iç ' +
    'defterindeki kasa veya banka bakiyesine dahil edilir (dış banka hesabıyla eşleştirme yapılmaz). Onaylı açılış düzeltilmez: ters kaydı önerilir, başka bir yetkili onaylar ve ' +
    'ardından yeni öneri girilir (cari için yeni açılış açık kalem dosyasıyla). Bakiye tarihi bugünden sonra olamaz; dönem ayarı öneriden sonra değiştiyse karar ' +
    'verilemez.',
  listCaption: 'Açılış bakiyeleri',
  listEmpty: 'Henüz açılış bakiyesi önerilmedi.',
  column: {
    reference: 'Kayıt',
    target: 'Hedef',
    party: 'Cari',
    direction: 'Yön',
    amount: 'Tutar',
    asOfDate: 'Bakiye tarihi',
    status: 'Durum',
    proposedAt: 'Öneri zamanı',
    decidedAt: 'Karar zamanı',
    rejectionReason: 'Red gerekçesi',
    reversal: 'Ters kayıt',
    action: 'İşlem',
  },
  none: '—',
  /** The Cari owner does not show this party to the caller (it is absent from the page's party list). */
  partyHidden: 'Cari bu yetkiyle gösterilmiyor',
  /** A cash or bank target whose name the page did not carry. */
  targetNameMissing: 'Hesap adı okunamadı',
  ownProposal: 'Sizin öneriniz; başka bir yetkili karar verir.',
  proposeHeading: 'Açılış bakiyesi öner',
  proposeSubmit: 'Öneriyi gönder',
  targetKind: 'Hedef türü',
  targetKindPlaceholder: 'Hedef türü seçin',
  targetKindRequired: 'Hedef türü seçin.',
  targetId: 'Hedef kimliği (kasa veya banka hesabı)',
  partyMoved: 'Cari açılışları bu formdan girilmez; her cari için açık kalemler açılış açık kalem dosyasıyla yüklenir.',
  partyMovedLink: 'Açılış açık kalem dosyasına git',
  identityInvalid: 'Geçerli bir kimlik girin.',
  currency: 'Para birimi',
  currencyPlaceholder: 'Para birimi seçin',
  currencyRequired: 'Para birimi seçin.',
  noCurrencies: 'Ayarlarda bu şirket için para birimi adayı yok; açılış bakiyesi önerilemez.',
  amount: 'Tutar',
  amountHint: 'Ondalık ayırıcı virgüldür (ör. 150000,50). Tutar olduğu gibi saklanır, yuvarlanmaz.',
  amountError: {
    required: 'Tutar girin.',
    format: 'Tutar yalnız rakam ve en fazla bir virgül içerebilir.',
    'not-positive': 'Tutar sıfırdan büyük olmalı.',
  },
  asOfDate: 'Bakiye tarihi',
  asOfDateRequired: 'Bakiye tarihini girin.',
  approve: 'Onayla',
  rejectOpen: 'Reddet',
  rejectHeading: 'Açılış bakiyesini reddet',
  rejectReason: 'Red gerekçesi',
  rejectReasonRequired: 'Red gerekçesi yazın.',
  rejectSubmit: 'Reddet',
  reversalOpen: 'Ters kayıt öner',
  reversalHeading: 'Açılış bakiyesi için ters kayıt öner',
  reversalReason: 'Ters kayıt gerekçesi',
  reversalReasonRequired: 'Ters kayıt gerekçesi yazın.',
  reversalSubmit: 'Ters kaydı öner',
  reversalApprove: 'Ters kaydı onayla',
  reversalRejectOpen: 'Ters kaydı reddet',
  reversalRejectHeading: 'Ters kaydı reddet',
  reversalOwnProposal: 'Ters kayıt sizin öneriniz; başka bir yetkili karar verir.',
  close: 'Kapat',
  submitting: 'Gönderiliyor…',
  unknownTitle: 'Sonuç bilinmiyor',
  unknownBody: 'İsteğin sonucu alınamadı. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı isteği yeniden gönderin. Sunucu ilk denemenin sonucunu verir; işlem iki kez kaydedilmez.',
  resend: 'Aynı isteği yeniden gönder',
  abandon: 'Bu denemeyi bırak',
  blocked: 'Sonucu bilinmeyen bir deneme var; önce onu yeniden gönderin veya bırakın.',
  dismiss: 'Tamam',
  replayNote: 'Bu istek daha önce işlenmişti; ilk denemenin sonucu gösteriliyor.',
  refusedStatus: {
    400: 'İstek biçimi sunucu tarafından reddedildi.',
    401: 'Oturumunuz sona erdi; yeniden giriş yapın.',
    403: 'Bu işlem için yetkiniz yok.',
    404: 'Kayıt bulunamadı.',
    415: 'İstek biçimi desteklenmiyor.',
  } as Readonly<Record<number, string>>,
  refusedOther: 'İstek reddedildi.',
  outcome: {
    VersionConflict: 'Açılış bakiyesi siz bakarken değişti; güncel hâli yükleyip yeniden deneyin.',
    IdempotencyConflict: 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi.',
    ValidationFailed: 'İstek kabul edilmedi.',
    Denied: 'Bu işlem için yetkiniz yok.',
    Unavailable: 'Hizmet şu anda yanıt veremiyor.',
  },
  reload: 'Güncel hâli yükle',
} as const

/** The period notice when entry is not possible: the list and the forms are not shown then. */
export const OPENING_PERIOD_NOTICE: Readonly<Record<Exclude<OpeningPeriodState, 'Open'>, string>> = {
  Closed: 'Açılış dönemi kapalı; açılış bakiyesi girilemez ve önceki açılışlar bu ekranda gösterilmez.',
  Unavailable: 'Açılış dönemi Ayarlar\'da henüz tanımlanmamış ya da şu anda okunamıyor; açılış bakiyesi girilemez. Tanımlı değilse önce Ayarlar\'da finans açılış dönemini açın.',
}

/** The link to the Settings screen under the Unavailable notice; the Settings screen itself checks the permission. */
export const OPENING_PERIOD_SETTINGS_LINK = 'Ayarlar → Finans açılış dönemi'

export const OPENING_BALANCE_SUCCESS: Readonly<Record<OpeningBalanceOperation, string>> = {
  propose: 'Açılış bakiyesi önerildi; başka bir yetkilinin onayını bekliyor.',
  approve: 'Açılış bakiyesi onaylandı.',
  reject: 'Açılış bakiyesi reddedildi; aynı hedef için yeni öneri girilebilir.',
  'reversal-propose': 'Ters kayıt önerildi; başka bir yetkilinin onayını bekliyor.',
  'reversal-approve': 'Ters kayıt onaylandı; aynı hedef için yeni açılış önerisi girilebilir.',
  'reversal-reject': 'Ters kayıt reddedildi; açılış bakiyesi onaylı kalır.',
}

export const OPENING_BALANCE_TARGET: Readonly<Record<OpeningBalanceTargetKind, string>> = {
  CashAccount: 'Kasa',
  BankAccount: 'Banka hesabı',
  PartyAccount: 'Cari hesap',
}

export const OPENING_BALANCE_DIRECTION: Readonly<Record<OpeningBalanceDirection, string>> = {
  Debit: 'Borç (cari şirkete borçlu)',
  Credit: 'Alacak (şirket cariye borçlu)',
}

export const OPENING_BALANCE_STATUS: Readonly<Record<OpeningBalanceStatus, string>> = {
  Proposed: 'Onay bekliyor',
  Approved: 'Onaylandı',
  Rejected: 'Reddedildi',
  Reversed: 'Ters kaydı alındı',
}

export const OPENING_BALANCE_REVERSAL_STATUS: Readonly<Record<OpeningBalanceReversalStatus, string>> = {
  Proposed: 'Ters kayıt onay bekliyor',
  Approved: 'Ters kayıt onaylandı',
  Rejected: 'Ters kayıt reddedildi',
}

/** Stable issue codes → text. An unknown code falls back to the generic refusal. */
export const OPENING_BALANCE_ISSUE: Readonly<Record<string, string>> = {
  opening_amount_invalid: 'Tutar sıfırdan büyük, geçerli bir ondalık sayı olmalı.',
  opening_amount_ambiguous: NUMBER_ENTRY_TEXT.ambiguous,
  opening_amount_decimal_comma: NUMBER_ENTRY_TEXT.commandComma,
  opening_balance_exists: 'Bu hedef ve para birimi için bekleyen veya onaylanmış bir açılış bakiyesi zaten var.',
  opening_open_items_exist:
    'Bu cari ve para birimi için açık kalem açılışı var (bekleyen dosya satırı veya kayıtlı açılış kalemi); açılış ya bakiye ya açık kalem olarak bir kez yazılır.',
  opening_balance_not_found: 'Açılış bakiyesi bulunamadı.',
  opening_balance_not_proposed: 'Bu açılış bakiyesine zaten karar verilmiş.',
  opening_balance_not_approved: 'Yalnız onaylanmış bir açılış bakiyesi için ters kayıt önerilebilir.',
  opening_balance_reversal_exists: 'Bu açılış bakiyesi için bekleyen veya onaylanmış bir ters kayıt zaten var.',
  opening_balance_reversal_not_proposed: 'Bu açılış bakiyesinin karar bekleyen bir ters kaydı yok.',
  opening_as_of_date_in_future: 'Bakiye tarihi bugünden (İstanbul iş günü) sonra olamaz.',
  opening_period_version_changed:
    'Açılış dönemi ayarı öneriden sonra değişti; bu öneriye karar verilemez. Yeni dönemde yeniden önerin.',
  finance_business_day_unavailable: 'İş günü şu anda belirlenemiyor; işlem yapılamaz.',
  finance_treasury_balance_unavailable: 'Hesabın güncel bakiyesi doğrulanamadı; ters kayıt onaylanmadı.',
  finance_treasury_balance_insufficient: 'Hesabın güncel bakiyesi bu ters kayıt için yeterli değil; açılış bakiyesi değiştirilmedi.',
  opening_currency_mismatch: 'Seçilen para birimi kasanın veya banka hesabının para birimi değil.',
  opening_direction_required: 'Cari açılışı için cari ve yön gerekir; kasa ve banka açılışında yön verilmez.',
  opening_period_closed: 'Açılış dönemi kapalı; işlem yapılamaz.',
  opening_balance_period_carried: 'Bu tarihli bakiye kapalı dönem devir fişine alınmış. Devir geçerliyken açılış veya ters açılış onaylanamaz.',
  opening_period_unavailable: 'Açılış dönemi ayarı şu anda okunamıyor; işlem yapılamaz.',
  opening_target_kind_invalid: 'Hedef türü tanınmıyor.',
  opening_target_not_eligible: 'Hedef bu şirkette bulunamadı veya açılış bakiyesi için uygun değil.',
  finance_approver_is_proposer: 'Kendi önerinizi onaylayamaz veya reddedemezsiniz.',
  opening_balance_party_target_closed:
    'Cari açılışı artık bu formdan önerilemez; açılış açık kalem dosyasıyla yükleyin.',
  party_account_ineligible: 'Bu cari hesap uygun değil veya cariye ait değil.',
  party_account_unavailable: 'Cari hesap bilgisi şu anda doğrulanamıyor.',
  currency_not_a_candidate: 'Seçilen para birimi bu şirketin para birimi adayları arasında değil.',
  identity_required: 'Zorunlu bir kimlik eksik veya geçersiz.',
  reason_invalid: 'Gerekçe boş olamaz ve başında veya sonunda boşluk olamaz.',
  finance_value_does_not_fit: 'Değer izin verilen uzunluğu aşıyor.',
  version_conflict: 'Açılış bakiyesi siz bakarken değişti.',
  concurrent_change: 'Aynı anda başka bir değişiklik kaydedildi; güncel hâli yükleyip yeniden deneyin.',
  idempotency_key_invalid: 'İstek bilgileri geçersiz; işlem kaydedilmedi.',
  settings_access_denied: 'Ayarlar kaydını okuma yetkiniz yok.',
  finance_permission_mapping_unavailable: 'Yetki eşlemesi şu anda okunamıyor.',
}

export const openingBalanceIssueText = (code: string): string =>
  OPENING_BALANCE_ISSUE[code] ?? OPENING_BALANCE_TEXT.outcome.ValidationFailed

/** A short, non-identifying reference for an id the read carries without a name. */
export const shortOpeningReference = (id: string): string => id.slice(0, 8)
