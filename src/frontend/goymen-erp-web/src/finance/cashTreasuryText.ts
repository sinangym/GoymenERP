/**
 * E-35 (FNS-D206, FNS-D207, FNS-D210): Turkish text for choosing the book (Banka / Kasa) of a manual receipt or payment.
 * Only states this screen knows: a cash receipt is recorded first and then waits for another person's approval in
 * Onaylarım; the screen never says it is approved.
 */
export const TREASURY_KIND_LABEL = { Bank: 'Banka', Cash: 'Kasa' } as const
export const TREASURY_KIND_FIELD = 'Hesap türü'
export const CASH_ACCOUNT_FIELD = 'Kasa hesabı'
export const CASH_ACCOUNT_PLACEHOLDER = 'Kasa hesabı seçin'
export const CASH_ACCOUNTS_SUBJECT = 'kasa hesapları'
export const NO_USABLE_CASH_ACCOUNT = 'Bu şirkette kullanılabilir onaylı kasa hesabı yok.'
export const CASH_RECEIPT_APPROVAL_NOTICE =
  'Kasa tahsilatı kaydedildikten sonra kaydedenden farklı bir kişinin Onaylarım ekranındaki onayını bekler. Banka referansı ve POS bilgisi kasa tahsilatında sorulmaz.'
export const CASH_RECEIPT_APPROVAL_STATUS = {
  Pending: 'Kasa onayı bekliyor',
  Approved: 'Kasa tahsilatı onaylandı',
  Rejected: 'Kasa tahsilatı reddedildi; ret günü tarihli ters kayıtla geri alındı',
} as const
export const CASH_OCCURRED_ON_FIELD = 'İşlem tarihi'
export const CASH_PAYMENT_TITLE = 'Yeni kasa ödemesi'
export const CASH_PAYMENT_START_INTRO = 'Cari hesabı, ödeme kasasını ve işlem tarihini seçin. Para profili sunucudan doğrulanır.'
export const CASH_APPROVAL_FIELD = 'Kasa onayı'
export const CASH_REJECTION_REASON_FIELD = 'Ret gerekçesi'
