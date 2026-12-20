// FX-E (Muhasebe > Cari Hesaplar): the realized exchange difference report. Every user-facing text of the panel lives
// here.

import type { RealizedExchangeEffect, RealizedExchangeSource, RealizedExchangeStatus } from './realizedExchangeContract'

export const EXCHANGE_TITLE = 'Gerçekleşen kur farkı raporu'
export const EXCHANGE_NOTICE =
  'Seçilen tarih aralığında kapanan dövizli kalemlerin fatura kuru ile kapanış kuru arasındaki TL farkı. Tutarlar '
  + 'sunucuda hesaplanır; ekranda yeniden hesaplanmaz.'
export const EXCHANGE_LATE_ENTRY_NOTE = 'Geç girilen kayıt geçmiş tarihi değiştirebilir; rapor istendiği anda yeniden hesaplanır.'
export const EXCHANGE_VAT_NOTE = 'Kur farkı faturası ERP dışında kesilir; KDV uygulaması mali müşavirle netleşecek.'
export const EXCHANGE_FROM = 'Kur farkı başlangıç tarihi'
export const EXCHANGE_TO = 'Kur farkı bitiş tarihi'
export const EXCHANGE_SHOW = 'Raporu göster'
export const EXCHANGE_RANGE_INVALID = 'Başlangıç ve bitiş için geçerli tarihler seçin; bitiş başlangıçtan önce olamaz.'
export const EXCHANGE_LOADING = 'Kur farkı raporu hesaplanıyor...'
export const EXCHANGE_SUBJECT = 'kur farkı raporu'
export const EXCHANGE_FORBIDDEN = 'Kur farkı raporunu görme yetkiniz yok.'
export const EXCHANGE_REFUSED_RANGE = 'Sunucu bu tarih aralığını kabul etmedi; aralık en fazla bir yıl olabilir.'
export const EXCHANGE_REFUSED_TOO_MANY =
  'Bu aralıkta tek raporun okuyabileceğinden fazla kayıt var; toplamlar eksik kayıtla hesaplanmaz. Aralığı daraltın.'
export const EXCHANGE_EMPTY = 'Bu aralıkta gerçekleşen kur farkı kaydı yok.'
export const EXCHANGE_TOTAL_GAIN = 'Toplam kur farkı geliri (TL)'
export const EXCHANGE_TOTAL_LOSS = 'Toplam kur farkı gideri (TL)'

export const EXCHANGE_LINES_TITLE = 'Hesaplanan satırlar'
export const EXCHANGE_PENDING_TITLE = 'Tamamlanmayı bekleyen satırlar'
export const EXCHANGE_PENDING_NOTE = 'Kur veya fatura TL karşılığı gelince tamamlanır; şimdilik tutarı yoktur.'
export const EXCHANGE_REVERSED_TITLE = 'Geri alınan satırlar'
export const EXCHANGE_CANDIDATES_TITLE = 'Kur farkı faturası adayları'

export const COLUMN_ACCOUNT = 'Cari hesap'
export const COLUMN_SOURCE = 'Kaynak'
export const COLUMN_DAY = 'Kapanış günü'
export const COLUMN_AMOUNT = 'Döviz tutarı'
export const COLUMN_INVOICE_RATE = 'Fatura kuru'
export const COLUMN_SETTLEMENT_RATE = 'Kapanış kuru'
export const COLUMN_BASE_TRY = 'Fatura TL karşılığı'
export const COLUMN_SETTLED_TRY = 'Kapanış TL karşılığı'
export const COLUMN_EFFECT = 'Etki'
export const COLUMN_DIFFERENCE = 'Fark (TL)'
export const COLUMN_STATUS = 'Durum'
export const COLUMN_REVERSED_ON = 'Geri alındığı gün'
export const COLUMN_GAIN = 'Gelir (TL)'
export const COLUMN_LOSS = 'Gider (TL)'
export const COLUMN_NET = 'Net (TL)'
export const COLUMN_LINE_COUNT = 'Satır'
export const COMPLETED_MARK = ' (sonradan tamamlandı)'
export const NOT_GIVEN = '—'

export const EXCHANGE_DOWNLOAD_LINES = 'Satırları Excel olarak indir'
export const EXCHANGE_DOWNLOAD_CANDIDATES = 'Fatura adaylarını Excel olarak indir'
export const EXCHANGE_DOWNLOAD_FAILED = 'Excel dosyası indirilemedi; tekrar deneyin.'
export function exchangeDownloaded(fileName: string): string {
  return `${fileName} indirildi.`
}

export const SOURCE_LABEL: Readonly<Record<RealizedExchangeSource, string>> = {
  Receipt: 'Tahsilat',
  Payment: 'Ödeme',
  OffsetReceivable: 'Mahsup (alacak)',
  OffsetPayable: 'Mahsup (borç)',
  // P2-f1d (SINAN-CEVAP 7578572430 madde 1): an endorsed customer instrument's allocation.
  Endorsement: 'Ciro',
  // KK-1c: a foreign supplier invoice closed by a company card in its currency.
  CompanyCardPayable: 'Şirket kartı',
}

export const EFFECT_LABEL: Readonly<Record<RealizedExchangeEffect, string>> = {
  Zero: 'Fark yok',
  Gain: 'Kur farkı geliri',
  Loss: 'Kur farkı gideri',
}

export const STATUS_LABEL: Readonly<Record<RealizedExchangeStatus, string>> = {
  Calculated: 'Hesaplandı',
  Pending: 'Kur bekleniyor',
  BaseUnknown: 'Fatura TL karşılığı bilinmiyor',
  Rounding: 'Yuvarlama farkı',
}
