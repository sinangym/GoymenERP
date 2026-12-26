// B-05 / M-03 (Muhasebe > Cari Hesaplar): the open-account list and one account's open items. Every user-facing text
// of these panels lives here.

export const ACCOUNTS_TITLE = 'Açık kalemi olan cari hesaplar'
export const ACCOUNTS_NOTICE =
  'Her cari hesap için para birimi başına tek net tutar (açık alacak eksi açık borç), altında kapanmamış alacak ve borç '
  + 'kalemlerinin kalanı. Tutarlar para birimi bazında ayrıdır; tüm kayıtlarla bakiye için cari hesabı açıp bakiye '
  + 'özetine bakın.'
export const ACCOUNTS_LOADING = 'Açık cari hesaplar yükleniyor...'
export const ACCOUNTS_SUBJECT = 'açık cari hesap listesi'
export const ACCOUNTS_EMPTY = 'Açık alacak veya borç kalemi olan cari hesap yok.'
export const ACCOUNTS_FORBIDDEN = 'Açık cari tutarlarını görme yetkiniz yok.'
export const ACCOUNTS_TOO_MANY =
  'Şirketin açık kalem sayısı bir listenin okuyabileceğinden fazla; toplamlar eksik kalemle hesaplanmaz. Cari hesabı '
  + 'seçerek açın.'
export const ACCOUNTS_COLUMN_ACCOUNT = 'Cari hesap'
export const ACCOUNTS_COLUMN_CURRENCY = 'Para birimi'
export const ACCOUNTS_COLUMN_RECEIVABLE_COUNT = 'Açık alacak kalemi'
export const ACCOUNTS_COLUMN_RECEIVABLE = 'Açık alacak'
export const ACCOUNTS_COLUMN_PAYABLE_COUNT = 'Açık borç kalemi'
export const ACCOUNTS_COLUMN_PAYABLE = 'Açık borç'
export const ACCOUNTS_OPEN = 'Ekstreyi aç'
export const ACCOUNTS_COLUMN_NET = 'Net'
export const ACCOUNTS_COLUMN_TRY_TOTAL = 'TL karşılığı toplam (bilgi)'

export const TRY_TOTAL_LABEL = 'TL karşılığı toplam (bilgi amaçlı)'
export const TRY_TOTAL_UNAVAILABLE = 'Hesaplanamadı.'
export const TRY_TOTAL_WITHHELD = 'Bu yetkiyle gösterilmiyor.'
/**
 * The rate the server used: the TCMB forex selling rate in force on the shown rate day (the bulletin announced on the
 * previous business day, the same reading as the credit risk check). The TL line is never the balance of record.
 */
export function tryTotalRateNote(day: string): string {
  return `${day} günü geçerli TCMB döviz satış kuruyla (önceki iş günü ilan edilen); esas bakiye para birimi bazındadır.`
}

export const ITEMS_TITLE = 'Açık kalemler'
export const ITEMS_NOTICE = 'Bu cari hesabın kapanmamış kalemleri, vadeye göre; vadesiz kalemler sonda.'
/**
 * 2A: the stored balances and items move at once with a cash receipt (FNS-D207), but
 * the limit and the shipment do not count it until a second person approves it. Said next to the figures it explains.
 */
export const PENDING_CASH_NOTE =
  'Onay bekleyen kasa tahsilatı cari bakiyeyi ve kalemleri hemen düşürür; kredi limiti ve sevk hesabına onaylanınca '
  + 'girer. Böyle bir tahsilatın kapattığı fatura risk hesabında açık sayılır. Tutar cari kartındaki "Onay bekleyen '
  + 'tahsilat" satırındadır.'
export const ITEMS_LOADING = 'Açık kalemler yükleniyor...'
export const ITEMS_SUBJECT = 'açık kalem listesi'
export const ITEMS_EMPTY = 'Bu cari hesabın açık kalemi yok.'
export const ITEMS_FORBIDDEN = 'Bu cari hesabı görme yetkiniz yok.'
export const ITEMS_REDACTED = 'Açık kalemler bu yetkiyle gösterilmiyor.'
export const ITEMS_WITHHELD = 'Açık kalemler şu anda alınamadı.'
export const ITEMS_TOO_MANY_OPEN =
  'Bu cari hesapta bir listenin gösterebileceğinden fazla açık kalem var; liste eksik gösterilmez.'
export const ITEMS_TOO_MANY_FACTS =
  'Bu cari hesapta tek bir özetin okuyabileceğinden fazla kayıt var; açık kalemler eksik özetle gösterilmez.'
export const ITEMS_COLUMN_DIRECTION = 'Tür'
export const ITEMS_COLUMN_DUE = 'Vade'
export const ITEMS_COLUMN_CURRENCY = 'Para birimi'
export const ITEMS_COLUMN_ORIGINAL = 'İlk tutar'
export const ITEMS_COLUMN_OUTSTANDING = 'Kalan'
export const ITEMS_COLUMN_SOURCE = 'Kaynak'
export const ITEMS_NO_DUE = 'Vadesiz'
export const DIRECTION_LABEL: Readonly<Record<'Receivable' | 'Payable', string>> = {
  Receivable: 'Alacak (satış)',
  Payable: 'Borç (alış)',
}

/** FNS-D241 (S02 condition 6): recorded cash receipts still waiting for the second person, shown apart from the balance. */
export const PENDING_RECEIPTS_TITLE = 'Onay bekleyen tahsilatlar'
export const PENDING_RECEIPTS_NOTICE =
  'Bu kasa tahsilatları kaydedildi ve bakiyeye yazıldı; ikinci kişi onaylayana kadar kredi limiti veya sevk hakkı oluşturmaz.'
export const PENDING_RECEIPTS_COLUMN_DATE = 'Tarih'
export const PENDING_RECEIPTS_COLUMN_NUMBER = 'Belge no'
export const PENDING_RECEIPTS_COLUMN_AMOUNT = 'Tutar'
export const PENDING_RECEIPTS_STATUS = 'Onay bekliyor'
export const PENDING_RECEIPTS_NO_NUMBER = '—'
export const PENDING_RECEIPTS_TRUNCATED = 'Liste en eski kayıtlarla sınırlandı; onay bekleyen başka tahsilatlar da var.'
