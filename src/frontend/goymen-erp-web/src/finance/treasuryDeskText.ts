/**
 * Turkish text for H-2 (FNS-D204) — Hazine masası (each treasury account's ledger balance as of a date).
 *
 * Same rule as ./financeText.ts: chosen from a decoded state or a stable status, never parsed from server prose. The
 * screen shows the server's balance text only; it adds, converts and rounds nothing (FNS-D6).
 */

export const TREASURY_DESK_TEXT = {
  title: 'Hazine masası',
  notice:
    'Her banka ve kasa hesabının bakiyesi, seçilen günün sonu itibarıyla Finans defterindeki kayıtlı hareketlerden ' +
    'gelir ve hesabın kendi para biriminde gösterilir. Farklı para birimleri toplanmaz ve çevrilmez; banka ekstresi ' +
    'değildir. Bir bakiye okunamazsa sıfır gösterilmez, satırda hata olarak görünür.',
  date: 'Bakiye tarihi',
  dateHelp: 'Seçilen günün sonuna kadar kayıtlı hareketler dahildir.',
  dateInvalid: 'Geçerli bir tarih seçin.',
  bankHeading: 'Banka hesapları',
  cashHeading: 'Kasa hesapları',
  bankSubject: 'banka hesapları',
  cashSubject: 'kasa hesapları',
  bankCaption: 'Banka hesapları ve bakiyeleri',
  cashCaption: 'Kasa hesapları ve bakiyeleri',
  bankEmpty: 'Banka hesabı yok.',
  cashEmpty: 'Bakiye gösterilecek kasa hesabı yok.',
  bankNotAllowed: 'Banka hesapları listesini görme yetkiniz yok.',
  cashNotAllowed: 'Kasa hesapları listesini görme yetkiniz yok.',
  column: {
    name: 'Hesap adı',
    currency: 'Para birimi',
    state: 'Durum',
    balance: 'Bakiye',
  },
  active: 'Etkin',
  inactive: 'Etkin değil',
  passive: 'Pasif',
  /** A currency the caller cannot name: only a proposer reads Settings' candidates. */
  currencyUnnamed: (currencyId: string) => `Para birimi ${currencyId.slice(0, 8)}`,
  balanceAsOf: (date: string) => `${date} günü sonu`,
  balance: {
    loading: 'Bakiye okunuyor…',
    forbidden: 'Bakiyeyi görme yetkiniz yok.',
    notFound: 'Hesap bulunamadı.',
    unavailable: 'Bakiye şu an okunamıyor.',
    malformed: 'Beklenmeyen yanıt.',
    offline: 'Bağlantı yok.',
    network: 'Sunucuya ulaşılamadı.',
    unauthenticated: 'Oturumunuz sona erdi.',
    retry: 'Yeniden dene',
  },
} as const
