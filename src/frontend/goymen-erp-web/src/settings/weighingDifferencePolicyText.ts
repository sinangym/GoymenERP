export const WEIGHING_DIFFERENCE_POLICY_TEXT = {
  title: 'Satış kantar farkı oranı', subject: 'satış kantar farkı oranı',
  intro: 'Satışta kantarın sistemdeki stoktan fazla çıkan kilosu irsaliye toplamına oranlanır. Fazla bu oranın altındaysa kendiliğinden tamamlanır; orana eşitse veya üstündeyse yetkili onayı bekler. Oran bütün ürünler için tektir.',
  empty: 'Kantar farkı oranı girilmemiş. Oran yayımlanana kadar stoktan fazla çıkan her kilo onaya gider.',
  rate: 'Onay oranı (%)', reason: 'Yayın gerekçesi',
  edit: 'Yeni sürüm yayımla', publish: 'Oranı yayımla', pending: 'Yayımlanıyor…', cancel: 'Vazgeç',
  current: 'Geçerli sürüm', history: 'Yayın geçmişi', version: 'Sürüm', who: 'Yayımlayan', when: 'Yayın zamanı',
  saved: 'Oran sürümü yayımlandı.', replay: 'Önceki yayın sonucu getirildi; ikinci bir sürüm oluşmadı.',
  unknown: 'Yayın sonucu belirsiz. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.', retry: 'Aynı yayını yeniden dene',
  conflict: 'Oran değişmiş. Güncel sürüm getiriliyor; değişikliği yeniden inceleyin.',
  refused: 'Yayın reddedildi. Değeri ve yetkinizi kontrol edin.',
  effect: 'Değer sıfırdan büyük, en fazla 100 olur; en çok 4 ondalık basamak yazılır ve ondalık ayırıcı noktadır. Yayın, kaydedilmiş veya onay bekleyen kantar farklarını değiştirmez.',
} as const
