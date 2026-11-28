export const BASE_TRANSFER_TEXT = {
  heading: 'Temel birimli stok transferi', scope: 'Gerçek etiketin kayıtlı temel birimi korunur. Kg dönüşümü yapılmaz; kaynak miktar bir stok rezervasyonu değildir.',
  labels: 'Temel birimli etiketler', query: 'Etiket ara', search: 'Ara', choose: 'Seçiniz', select: 'Etiket seç',
  quantity: 'Fiziksel miktar', unit: 'Onaylı temel birim', version: 'Kayıt sürümü', noLabels: 'Uygun temel birimli etiket bulunamadı.',
  window: 'Arama penceresi dolu. Daha dar bir arama yapın.', destinations: 'Hedef lokasyonlar', destinationQuery: 'Hedef lokasyon ara', destination: 'Hedef lokasyon',
  at: 'Plan zamanı', submit: 'Temel birimli transfer planla', invalid: 'Güncel etiket, aynı kaynak konum, farklı hedef ve geçerli plan zamanını seçin.',
  mixed: 'Bu etiket birden fazla kaynak konumda bulunuyor; bu formdan tek kaynak seçilemez.', allocated: 'Etikette etkin tahsis bulunuyor. Sevkte mevcut stok kontrolleri uygulanır.',
  stale: 'Seçimlerin kaynak sürümü değişti. Kaynakları yenileyin.', refresh: 'Kaynakları yenile', pending: 'İşlem kaydediliyor…',
  unknown: 'İşlem sonucu doğrulanamadı. Aynı anahtar ve içerikle sonucu sorgulayarak yeniden deneyin.', retry: 'Özgün işlemi yeniden dene',
  saved: 'Transfer planı kaydedildi.', detail: 'Temel birimli transfer kaydı', sourceVersion: 'Kaynak sürümü', buckets: 'Gerçek sevk payları',
  accepted: 'Kabul edilen miktar', remaining: 'Yoldaki miktar', readUnavailable: 'Güncel transfer kaydı okunamadı.',
} as const
