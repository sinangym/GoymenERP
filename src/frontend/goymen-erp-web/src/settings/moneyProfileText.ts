export const MONEY_PROFILE_TEXT = {
  title: 'Para profilleri', intro: 'Para birimi ve işlem bazında tutar ile birim fiyat ondalık basamakları. Değişiklikler yeni işlemlere uygulanır.',
  subject: 'para profilleri', empty: 'Bu şirkette onaylı para profili yok.',
  version: 'Sürüm', scale: 'Tutar ondalık basamağı', priceScale: 'Birim fiyat ondalık basamağı', active: 'Kullanımda',
  undefined: 'Tanımlı değil', yes: 'Evet', no: 'Hayır', edit: 'Yeni sürüm', reason: 'Gerekçe',
  create: 'İlk profili tanımla', unconfigured: 'Henüz profil tanımlanmadı. Bu para birimi ve işlem için aktif değer yok.',
  preview: 'Değişiklik etkisi', previewHistory: 'Geçmiş ve onay bekleyen belgeler yeniden hesaplanmaz.',
  previewIncomplete: '0–28 arası tam basamak sayısı girin; birim fiyat boşsa tanımlı değildir.',
  companyScope: 'Değişiklik seçili şirkette ve seçilen işlemde geçerlidir.',
  previous: 'Önceki değer', next: 'Yeni değer', save: 'Yeni sürümü yayımla', cancel: 'Vazgeç',
  saved: 'Yeni para profili sürümü kaydedildi.', replay: 'Önceki isteğin sonucu gösterildi.',
  unknown: 'Sonuç belirsiz. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.', retry: 'Aynı isteği yeniden dene',
  refused: 'İstek kabul edilmedi. Güncel bilgilerle yeniden deneyin.', pending: 'Kaydediliyor…',
  conflict: 'Profil değişti. Güncel bilgiler yüklendi.',
  initialSuggestion: 'Virman ve bozdurma için başlangıç önerisi',
  initialSuggestionHelp: 'Aynı şirket ve para birimindeki yürürlükte olan banka ödeme profilinin değerlerini ayrı taslağa alabilirsiniz. Bu işlem profil oluşturmaz veya yayımlamaz.',
  initialSuggestionUnavailable: 'Aynı şirket ve para biriminde tek bir yürürlükte banka ödeme profili doğrulanamadı. Başlangıç değeri önerilmedi.',
  useInitialSuggestion: 'Banka ödeme değerlerini taslağa al',
  initialSuggestionApplied: 'Kaynak değerler taslak alanlarına alındı. Yayımlamak için yürürlük tarihini ve gerekçeyi doğrulayın.',
  sourceCompany: 'Kaynak şirket', sourceOperation: 'Kaynak işlem ve para birimi', sourceProfile: 'Kaynak profil kimliği',
} as const

export function moneyOperationLabel(operation: string): string {
  const labels: Record<string, string> = {
    'accounting.journal-amount.v1': 'Muhasebe fişi',
    'finance.manual-bank-payment.v1': 'Banka ödemesi',
    'finance.manual-bank-receipt.v1': 'Banka tahsilatı',
    'finance.credit-plan': 'Banka kaynaklı kredi planı',
    'finance.cash-transfer.v1': 'Virman ve döviz bozdurma',
    'finance.expense-payment.v1': 'Masraf ödemesi',
    'organization.fixed-asset-acquisition.v1': 'Demirbaş alış tutarı',
    'finance.expense-claim.v1': 'Masraf beyanı tutarı',
    'purchasing.order.v1': 'Alış siparişi',
    'sales.order-draft.v1': 'Satış siparişi',
  }
  return labels[operation] ?? operation
}
