/**
 * Turkish text for the Finance entries that start from one Cari account: the Cari 360 links (`PartyFinanceActions`),
 * the receipt list's "Yeni" entry with the Cari search box and the outgoing payment start page opened for an account.
 * Each entry only opens a Finance screen; the screen's own reads and the server decide what may be saved.
 */

export const PARTY_FINANCE_ACTIONS_TEXT = {
  /** The group's accessible name on the Cari card. */
  label: 'Finans işlemleri',
  receiptDraft: 'Tahsilat taslağı',
  receiveInstrument: 'Çek/senet al',
  givenInstrument: 'Verilen çek',
  outgoingPayment: 'Giden ödeme',
} as const

export const RECEIPT_NEW_ENTRY_TEXT = {
  heading: 'Yeni tahsilat taslağı',
  hint: 'Tahsilat yapılacak cari hesabı arayıp seçin; taslak formu o hesapla açılır.',
  open: 'Taslağı başlat',
  partyRequired: 'Bir cari hesap seçin.',
} as const

export const MANUAL_BANK_PAYMENT_START_TEXT = {
  party: 'Cari hesabı',
} as const
