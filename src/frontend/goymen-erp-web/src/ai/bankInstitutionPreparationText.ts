export const BANK_PREPARATION_TEXT = {
  tab: 'Ayar taslağı', title: 'Banka kurumu değişikliği hazırla', intro: 'Seçtiğiniz banka kurumu için değişikliği anlatın veya alanları kendiniz doldurun. Gerçek mevcut katalog korunur; yapay zekâ yalnız önizleme ve form önerisi hazırlar, işlem yürütmez.',
  question: 'İstenen değişiklik', fromText: 'Metinden taslak hazırla',
  choose: 'Yeni banka kurumu', name: 'Kurum adı', eft: 'EFT kodu', active: 'Etkin', from: 'Geçerlilik başlangıcı', through: 'Geçerlilik sonu', reason: 'Değişiklik gerekçesi',
  preview: 'Kaynak ve alan farklarını göster', open: 'İnsan hazırlama formuna aktar', unavailable: 'Hazırlama kaynağı kullanılamıyor veya değişti. Yeniden okuyun.',
  unknown: 'Görev ayrılığı ve etkilenen işlemler değerlendirilmedi. Bu önizleme güvenlik onayı değildir.',
  handoff: 'Öneri güncel sahip kaynağıyla yeniden doğrulandı ve forma aktarıldı. Kaydetme yalnız aşağıdaki normal hazırlama işlemiyle yapılır; politika yayımlanmaz.',
  stale: 'Aktarılan öneri doğrulanamadı; forma uygulanmadı. Güncel kaynağı yeniden okuyun.', busy: 'Kaynak okunuyor…',
} as const

export const BANK_PREPARATION_FIELD_TEXT: Readonly<Record<string, string>> = { name: BANK_PREPARATION_TEXT.name, eftCode: BANK_PREPARATION_TEXT.eft, active: BANK_PREPARATION_TEXT.active, validFrom: BANK_PREPARATION_TEXT.from, validThrough: BANK_PREPARATION_TEXT.through }
