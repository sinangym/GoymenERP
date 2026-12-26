export const FISCAL_CLASSIFICATION_TEXT = {
  mikroNote: 'Fişi Mikro\'da oluşan ya da sahibi belirlenmemiş faturalar burada düzeltilecek fiş olarak görünmez.',
  pageTitle: 'Mali sınıflandırma', title: 'Mali kullanım amacı', subject: 'mali sınıflandırma', empty: 'Sınıflandırılabilir bekleyen alış satırı yok.',
  scope: 'Fiş kabulü bekleyen veya henüz kesinleşmemiş fişi bulunan alış satırlarının mali kullanım payları düzenlenebilir. Kesinleşmiş fişler bu işlemle değiştirilemez.',
  select: 'Miktar paylarını düzenle', production: 'Üretim girdisi miktarı', resale: 'Ticari satış miktarı',
  source: 'Kaynak', invoice: 'Fatura', line: 'Satır', missingInvoice: 'Fatura numarası bulunamadı', missingLine: 'Satır numarası bulunamadı', evidence: 'Kaynak kanıtı', approvedUnit: 'Onaylı birim kimliği', action: 'İşlem', state: 'Durum', states: { AdmissionWaiting: 'Fiş kabulü bekliyor', AwaitingPosting: 'Kesinleşmemiş fiş' }, quantity: 'Kaynak miktarı', save: 'Payları kaydet', refresh: 'Yenile', next: 'Sonraki sayfa', back: 'İlk sayfa',
  note: 'Miktarları virgülle girin. Kullanılmayan amacı boş bırakın. Toplam ve birim hassasiyeti sunucuda doğrulanır. Bu işlem stok hareketi veya fiş onayı değildir.',
  invalid: 'En az bir geçerli pozitif miktar girin.', unknown: 'İşlemin sonucu doğrulanamadı. İçeriği değiştirmeden aynı isteği yeniden gönderin.',
  retry: 'Aynı isteği yeniden gönder', refused: 'İşlem uygulanamadı', done: 'İstek alındı; güncel sınıflandırma yeniden okunuyor.',
} as const
