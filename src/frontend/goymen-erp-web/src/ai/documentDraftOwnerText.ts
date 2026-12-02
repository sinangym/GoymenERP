/** Human-only owner preparation; no command, price or accounting calculation. */
export const DOCUMENT_DRAFT_OWNER_TEXT = {
  heading: 'Belgeden hazırlanan form',
  notice: 'Bu yalnız hazırlıktır. Cari şirket hesabını ve para birimini mevcut listeden siz seçin; ürün, sürüm ve birimler güncel sahip kayıtlarıyla yeniden doğrulanır. Fiyat ve toplam aktarılmaz. Kaydı ayrıca kontrol edip kaydedin.',
  date: 'Doğrulanmış belge tarihini forma al',
  lines: 'Güncel ürün ve birimleri kontrol ederek satırları forma al',
  unavailable: 'Belgedeki cari, para birimi, ürün sürümü, miktar veya birim güncel seçimle doğrulanamadı ya da formda çalışma var. Alanları mevcut formdan kontrol edin.',
  source: 'Belge kaynak özeti',
} as const
