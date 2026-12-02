export const WORK_SALES_SUMMARY_TEXT = {
  heading: 'Satış siparişinin kaynaklı özeti',
  request: 'Kaynaklı özet hazırla',
  pending: 'Özet hazırlanıyor…',
  unavailable: 'Bu kayıt için yapay zekâ özeti kullanılamıyor.',
  cannotAnswer: 'Bu kayıt için kaynaklı özet hazırlanamadı.',
  stale: 'Özetin kaynağı bu kartın kaydı veya sürümüyle eşleşmiyor. Kaydı yenileyip yeniden deneyin.',
  scope: 'Özet yalnız kaydedilmiş durumları, satır miktarlarını ve sunucunun durum eksenleri ile faturalama kapısını açıklar. Onay veya ret önerisi değildir.',
  citations: 'Özetin dayandığı kaynak',
  version: 'Kaynak sürümü',
  question: 'Bu satış sipariş taslağının kayıtlı işlem ve onay durumlarını, satır miktarlarını ve sunucunun durum eksenleri ile faturalama kapısını kısa biçimde özetle. Eksik veya okunamayan kaynak için neden ya da tamamlanma sonucu çıkarma. Onay veya ret önerisi verme; fiyat, risk veya yeni hesap üretme.',
} as const

export const WORK_PURCHASING_SUMMARY_TEXT = {
  ...WORK_SALES_SUMMARY_TEXT,
  heading: 'Satın alma siparişinin kaynaklı özeti',
  scope: 'Özet yalnız kayıtlı sipariş durumunu ve ticari satır miktarlarını açıklar. Fiziksel stok, risk değerlendirmesi veya onay/ret önerisi değildir.',
  question: 'Bu satın alma siparişinin kayıtlı durumunu ve satır miktarlarını kısa biçimde özetle. Ticari miktarları fiziksel stok olarak gösterme. Eksik veya okunamayan kaynak için neden ya da tamamlanma sonucu çıkarma. Onay veya ret önerisi verme; fiyat, risk veya yeni hesap üretme.',
} as const
