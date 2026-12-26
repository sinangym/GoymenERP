/**
 * P2-f1b — the Turkish words of the given (own) cheque / note register. Kept apart from ./customerInstrumentText.ts so
 * the customer portfolio's copy does not move.
 */

import type { GivenInstrumentAction, GivenInstrumentKind, GivenInstrumentStatus } from './givenInstrumentContract'
import { PURPOSE_ISSUE_TEXT } from './outgoingPaymentPurposeText'

export const REGISTER_TITLE = 'Verilen çek ve senetler'
export const REGISTER_SUBJECT = 'verilen çek/senet listesi'
export const REGISTER_NOTICE =
  'Tedarikçiye verilen kendi çek ve senetlerimiz. Tedarikçi borcu çek/senet verildiğinde nominal tutarla bir kez '
  + 'kapanır; vadede bankadan ödeme yalnızca banka çıkışıdır. İade alınan veya iptal edilen çek/senet tedarikçi borcunu '
  + 'yeniden açar.'
export const REGISTER_UNAVAILABLE = 'Verilen çek/senet listesi şu anda kullanılamıyor.'
export const REGISTER_EMPTY = 'Verilmiş çek veya senet yok.'
export const INSTRUMENT_SUBJECT = 'verilen çek/senet'
export const OPEN_INSTRUMENT = 'Aç'
export const CLOSE_INSTRUMENT = 'Kapat'

export const KIND_LABEL: Readonly<Record<GivenInstrumentKind, string>> = {
  Cheque: 'Kendi çekimiz',
  PromissoryNote: 'Kendi senedimiz',
}

export const STATUS_LABEL: Readonly<Record<GivenInstrumentStatus, string>> = {
  Issued: 'Verildi',
  Paid: 'Ödendi',
  Returned: 'İade alındı',
  Cancelled: 'İptal',
  OpeningReversed: 'Açılış ters kaydı',
}

export const ACTION_LABEL: Readonly<Record<GivenInstrumentAction, string>> = {
  Pay: 'Bankadan ödendi olarak kaydet',
  Return: 'İade alındı olarak kaydet',
  Cancel: 'İptal et',
}

export const COLUMN = {
  kind: 'Tür',
  serial: 'Seri / belge no',
  dueOn: 'Vade',
  amount: 'Tutar',
  currency: 'Para birimi',
  status: 'Durum',
  actions: 'İşlem',
} as const

export const FACT = {
  kind: 'Tür',
  serial: 'Seri / belge no',
  bank: 'Banka hesabı',
  dueOn: 'Vade tarihi',
  issuedOn: 'Veriliş tarihi',
  amount: 'Nominal tutar',
  currency: 'Para birimi',
  status: 'Durum',
  statusChangedOn: 'Son durum tarihi',
  description: 'Açıklama',
} as const

export const MOVEMENTS_TITLE = 'Hareketler'
export const MOVEMENT_ISSUED = 'Tedarikçiye verildi'
export const BANK_UNKNOWN = 'Banka hesabı'

/** The parts this release does not do, each with the blocker that holds it. */
export const NOT_YET = [
  'Tedarikçi açık kalemlerine (faturalara) dağıtım — ödeme dağıtımı bugün yalnız manuel banka ödemesine bağlı; ayrı dilim bekleniyor.',
  'Belge numarası — Ayarlar belge serisi amacı tanımlı değil.',
  'Karşılıksız kalan kendi çekimiz — karar bekleniyor.',
  'Muhasebe fişi — hesap planı ve fiş onayı kararları bekleniyor.',
] as const
export const NOT_YET_TITLE = 'Bu sürümde yok'

export const FORM = {
  title: 'Tedarikçiye çek / senet ver',
  notice: 'Çek/senet verildiğinde tedarikçi borcu nominal tutarla bir kez kapanır. Banka çıkışı vadede ödemeyle oluşur.',
  kind: 'Tür',
  serial: 'Seri / belge no',
  bank: 'Banka hesabı (ödenecek hesap)',
  bankPlaceholder: 'Banka hesabı seçin',
  noBank: 'Ödemeye uygun banka hesabı yok.',
  dueOn: 'Vade tarihi',
  issuedOn: 'Veriliş tarihi',
  amount: 'Nominal tutar',
  description: 'Açıklama (opsiyonel)',
  submit: 'Tedarikçiye ver',
  submitting: 'Kaydediliyor',
  saved: 'Tedarikçiye verildi — tedarikçi borcu kapandı.',
  openSaved: 'Listede aç',
} as const

export const ACTION_FORM = {
  paidOn: 'Ödeme tarihi',
  valueOn: 'Valör (opsiyonel)',
  date: 'İşlem tarihi',
  note: 'Not (opsiyonel)',
  confirm: 'Onayla',
  cancel: 'Vazgeç',
} as const

export const MESSAGE = {
  invalid: 'Alanları kontrol edin.',
  unknown: 'Sonuç bilinmiyor. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.',
  denied: 'Bu işlem için yetkiniz yok.',
  unavailable: 'Servis şu anda kullanılamıyor.',
  conflict: 'Kayıt başka bir işlemle değişti; yeniden açıp tekrar deneyin.',
  refused: 'İşlem reddedildi',
  done: 'İşlem kaydedildi.',
} as const

/** A refusal code in the user's words where one is known; the code itself otherwise (never hidden). */
export const ISSUE_TEXT: Readonly<Record<string, string>> = {
  // inceleme-A: the bank number's confirmer never finalises the source.
  bank_transaction_confirmer_excluded: 'Bu banka numarasını teyit eden kişi bu kaydı kesinleştiremez, hazırlamış veya kaydetmiş olamaz; kaydı başka bir kişi kesinleştirmeli.',
  given_instrument_serial_clash: 'Bu banka hesabında aynı seri numaralı geçerli bir çek/senet zaten var.',
  given_instrument_payee_not_supplier: 'Cari hesap tedarikçi değil; çek/senet yalnız tedarikçiye verilir.',
  given_instrument_transition_not_allowed: 'Bu durumdayken bu işlem yapılamaz.',
  given_instrument_date_before_previous_movement: 'Tarih önceki hareketten önce olamaz.',
  given_instrument_not_found: 'Çek/senet bulunamadı.',
  bank_account_ineligible: 'Banka hesabı uygun değil (onaylı, para hareketine açık ve aynı para biriminde olmalı).',
  finance_treasury_balance_insufficient: 'Banka hesabının bakiyesi bu ödemeyi karşılamıyor.',
  finance_treasury_balance_unavailable: 'Banka bakiyesi şu anda doğrulanamıyor.',
  finance_period_not_open: 'Bu tarih için muhasebe dönemi açık değil.',
  finance_period_rule_unavailable: 'Dönem kontrolü yapılamadı.',
  settings_decimal_scale_exceeded: 'Tutarın ondalık hanesi izin verilenden fazla.',
  settings_money_profile_not_found: 'Bu para birimi için onaylı para profili yok.',
  party_account_ineligible: 'Cari hesap uygun değil.',
  bank_transaction_already_claimed: 'Bu banka hareketi başka bir kayda bağlı.',
  // FNS-D166: the outgoing payment purpose (422, field "purpose").
  ...PURPOSE_ISSUE_TEXT,
}
