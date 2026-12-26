export const OPENING_COST_FILE_TEXT = {
  eyebrow: 'Açılış stokları',
  title: 'Açılış maliyeti dosyası — önizleme',
  intro: 'Her satır bir pozisyondur: Mikro stok kodu (ve sınıfı), konum, sayılan kg, kg başına birim maliyet (TL) ve dayanak notu. Bu ekran yalnız önizler; hiçbir şey kaydedilmez.',
  pending: 'Kayıt, parti onayı, Mikro kodunun karta bağlanması ve ölçülen stokla karşılaştırma, pozisyonun nasıl tanınacağı kararı gelince açılır.',
  columns: 'Beklenen kolonlar (bu sırayla): mikroStockCode, stockClass, locationCode, quantityKg, unitCostPerKg, basis',
  noCompany: 'Önizleme için tek bir şirket seçin.',
  homeLink: 'Açılış stoklarına dön',
  fileLabel: 'Dosya (CSV, UTF-8)',
  fileRequired: 'Bir dosya seçin.',
  fileTooLarge: 'Dosya 8 MB sınırını aşıyor.',
  fileUnreadable: 'Dosya okunamadı.',
  previewAction: 'Önizle', previewing: 'Önizleniyor…',
  previewUnknown: 'Önizleme sonucu alınamadı. Bağlantıyı kontrol edip yeniden deneyin.',
  previewTitle: 'Önizleme',
  acceptable: 'Dosya kabul edilebilir: hatalı satır yok.',
  notAcceptable: (count: number) => `Dosyada ${count} hata var. Hepsi düzeltilmeden dosya onaya gidemez (hepsi ya da hiçbiri).`,
  lineCount: 'Satır sayısı', fileId: 'Dosya kimliği', fileIdHelp: 'Aynı dosya yeniden yüklenirse aynı kimliği alır; ikinci kayıt oluşmaz.',
  issuesTitle: 'Hatalı satırlar', linesTitle: 'Okunan satırlar',
  lineColumn: 'Satır', fieldColumn: 'Alan', problemColumn: 'Sorun',
  codeColumn: 'Mikro kodu', classColumn: 'Sınıf', locationColumn: 'Konum', kgColumn: 'Kg', costColumn: 'TL/kg', basisColumn: 'Dayanak',
  noClass: '—',
} as const

const ISSUE: Record<string, string> = {
  inventory_opening_cost_file_column_count: 'Kolon sayısı başlıkla aynı değil.',
  inventory_opening_cost_file_value_required: 'Değer zorunlu.',
  inventory_opening_cost_file_value_too_long: 'Değer çok uzun ya da geçersiz karakter içeriyor.',
  inventory_opening_cost_file_quantity_invalid: 'Kg sıfırdan büyük, en çok 3 ondalıklı bir sayı olmalı.',
  inventory_opening_cost_file_unit_cost_invalid: 'Birim maliyet sıfırdan büyük, en çok 4 ondalıklı bir sayı olmalı. Maliyet yoksa "yok"tur, sıfır yazılmaz.',
  inventory_opening_cost_file_duplicate_position: 'Aynı pozisyon için ikinci satır; ortalama alınmaz.',
}
export const openingCostFileIssueText = (code: string) => ISSUE[code] ?? 'Satır okunamadı.'

const PROBLEM: Record<string, string> = {
  inventory_opening_cost_file_invalid: 'Dosya okunamadı (UTF-8 CSV değil ya da tırnak kapanmamış).',
  inventory_opening_cost_file_empty: 'Dosyada başlıktan sonra satır yok.',
  inventory_opening_cost_file_too_large: 'Dosya sınırı aşıyor.',
  inventory_opening_cost_file_header_invalid: 'Başlık satırı beklenen kolonlarla aynı değil.',
}
export function openingCostFileProblemText(status: number, code: string | null): string {
  if (status === 401) return 'Oturumunuz sona erdi; yeniden giriş yapın.'
  if (status === 403) return 'Bu önizleme için açılış maliyeti girme yetkisi gerekir.'
  return (code === null ? undefined : PROBLEM[code]) ?? 'Dosya önizlenemedi.'
}
