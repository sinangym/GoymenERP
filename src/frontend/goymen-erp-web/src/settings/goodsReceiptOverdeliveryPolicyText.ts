export const GOODS_RECEIPT_OVERDELIVERY_POLICY_TEXT = {
  title: 'Fazla teslim eşikleri', subject: 'fazla teslim eşikleri',
  intro: 'Kilogramla alınan satırlarda beklenenden fazla gelen miktar bu iki yüzdeyle değerlendirilir. Uyarı eşiğine kadar olan fazla sessiz kaydedilir, onay eşiğine kadar uyarı verilir, onay eşiğini aşan fazla onaya gider. Adet ve metre satırlarında eşik kullanılmaz; her fazla onaya gider.',
  empty: 'Fazla teslim eşiği girilmemiş. Eşikler yayımlanana kadar kilogramla alınan hiçbir satıra mal kabul yapılamaz.',
  warning: 'Uyarı eşiği (%)', approval: 'Onay eşiği (%)', reason: 'Yayın gerekçesi',
  edit: 'Yeni sürüm yayımla', publish: 'Eşikleri yayımla', pending: 'Yayımlanıyor…', cancel: 'Vazgeç',
  current: 'Geçerli sürüm', history: 'Yayın geçmişi', version: 'Sürüm', who: 'Yayımlayan', when: 'Yayın zamanı',
  saved: 'Eşik sürümü yayımlandı.', replay: 'Önceki yayın sonucu getirildi; ikinci bir sürüm oluşmadı.',
  unknown: 'Yayın sonucu belirsiz. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.', retry: 'Aynı yayını yeniden dene',
  conflict: 'Eşikler değişmiş. Güncel sürüm getiriliyor; değişikliği yeniden inceleyin.',
  refused: 'Yayın reddedildi. Uyarı eşiği onay eşiğinden büyük olamaz; değerleri ve yetkinizi kontrol edin.',
  effect: 'Değerler 0 ile 100 arasındadır, ondalık ayırıcı noktadır (örnek: 2.5). Yayın, kaydedilmiş ya da onay bekleyen mal kabulleri değiştirmez; onlar kaydedildikleri andaki sürümle değerlendirilir.',
} as const
