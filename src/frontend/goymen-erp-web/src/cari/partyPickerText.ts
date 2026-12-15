/**
 * Turkish text of the shared Cari account search-and-choose box (`PartyPicker`). The list is the Cari owner's
 * authorized account list (`GET /counterparties?q=`), searched by the server; nothing here filters or invents a name.
 */

export const PARTY_PICKER_TEXT = {
  label: 'Cari hesap',
  help: 'Kod, unvan veya ticari ada göre yazın; listeyi sunucu süzer. Ok tuşlarıyla seçip Enter ile onaylayın.',
  subject: 'cari hesap listesi',
  picker: {
    listLabel: 'Cari hesaplar',
    empty: 'Aramaya uyan aktif cari hesap yok.',
    loading: 'Cari hesaplar okunuyor…',
    count: (count: number) => `${count} cari hesap listelendi`,
  },
  /** The server has more accounts for the term than one page shows. */
  more: 'Daha fazla sonuç var; aramayı daraltın.',
  /** A chosen account whose name the current page does not carry (it came from the address or an earlier page). */
  kept: 'Seçili cari hesap',
} as const

/** A Cari account as the box names it: "code - legal name (trade name)"; a blank trade name is no trade name. */
export function partyPickerLabel(item: { readonly code: string; readonly legalName: string; readonly tradeName: string | null }): string {
  return item.tradeName === null || item.tradeName.trim() === ''
    ? `${item.code} - ${item.legalName}`
    : `${item.code} - ${item.legalName} (${item.tradeName})`
}
