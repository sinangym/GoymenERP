export const BASE_SCRAP_TEXT = {
  heading: 'Temel birimde hurda çıkışı', note: 'Bu işlem yalnız gerçek hurda veya fire çıkışı içindir. Normal sarf ve bakım tüketimi değildir. Stok, farklı yetkilinin onayından sonra değişir.',
  quantity: 'Hurdaya ayrılan temel birim miktarı', reason: 'Hurda gerekçesi', record: 'Hurda talebi kaydet', invalid: 'Pozitif miktarı kayıtlı birim hassasiyetinde ve gerekçeyi en çok 1000 karakter girin.',
  empty: 'Bu etiket için hurda kaydı yok.', more: 'Daha eski hurda kayıtları da var.', book: 'Kayıt anındaki miktar', remaining: 'Onay sonrası kalan miktar',
  approve: 'Hurda çıkışını onayla', reject: 'Hurda talebini reddet', decisionReason: 'Karar gerekçesi', own: 'Kendi hazırladığınız hurdayı onaylayamazsınız.',
  unknown: 'Sonuç belirsiz. Bu ekrandaki “Aynı işlemi yeniden gönder” düğmesini kullanın; formu yeniden göndermeyin, sayfayı yenilemeyin. Böylece işlem iki kez kaydedilmez.', retry: 'Aynı işlemi yeniden gönder', failed: 'İşlem uygulanamadı',
  saved: 'Hurda işlemi kaydedildi.', pending: 'Onay bekliyor', approved: 'Onaylandı', rejected: 'Reddedildi', refresh: 'Hurda kayıtlarını yenile',
} as const
