export const ADVANCE_POLICY_TEXT = {
  title: 'Çalışan avansı', intro: 'İş avansının para birimini, tutar limitini ve açık kalabileceği gün sayısını yönetin. Üçü de kaydedilmeden avans onaylanamaz.',
  subject: 'Çalışan avansı ayarı', missing: 'Henüz ayar kaydedilmedi. Avans taslak olarak kaydedilebilir, ama para birimi, tutar limiti ve gün sayısı kaydedilene kadar onaylanamaz.',
  currency: 'Para birimi', limit: 'Tutar limiti', openDays: 'Açık kalabileceği gün', days: 'gün', choose: 'Açıkça seçin',
  history: 'Değişiklik geçmişi', version: 'Sürüm', who: 'Kaydeden', when: 'Kayıt zamanı', reason: 'Gerekçe', edit: 'Yeni sürüm',
  limitHint: 'Yuvarlanmamış, sıfırdan büyük ondalık sayı; ondalık ayırıcı nokta (ör. 10000 veya 12500.5).', daysHint: '1 ile 366 arasında tam gün.',
  preview: 'Değişiklik önizlemesi', effect: 'Yeni sürüm sunucuda kaydedilir; geçmiş kayıtlar değiştirilmez. Limit, çalışanın açık avanslarıyla yeni avansın toplamına uygulanır.',
  save: 'Kaydet', cancel: 'Vazgeç', pending: 'Kaydediliyor', retry: 'Aynı işlemi yeniden dene',
  unknown: 'Sonuç belirsiz. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.',
  refused: 'İşlem tamamlanamadı. Yetki, sürüm ve bağlantı durumunu kontrol edin.', invalid: 'Ayar kaydedilmedi. Para birimini, limiti ve gün sayısını kontrol edin.',
  saved: 'Yeni sürüm kaydedildi.', replay: 'Önceki işlemin sonucu doğrulandı.', conflict: 'Ayar değişti. Güncel değer yenilendi; yeni işlemi yeniden hazırlayın.',
  unknownCurrency: 'Bilinmeyen para birimi',
} as const
