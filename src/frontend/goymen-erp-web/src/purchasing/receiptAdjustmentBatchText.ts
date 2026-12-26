import { AMBIGUOUS_NUMBER_HINT } from '../ui/numberInputText'
export const RECEIPT_BATCH_ADJUSTMENT_TEXT = {
  heading: 'Birlikte kabul düzeltme', note: 'Seçili kabuller tek işlemde düzeltilir. Genel satırın net etkisini ve ayırma paylarını sunucu belirler.',
  choose: 'Birlikte düzelt', original: 'Asıl kabul etiketi', quantity: 'Geri alınacak alış miktarı', kg: 'Çıkacak ölçülmüş kg',
  block: 'Çıkış bloğu', free: 'Serbest', blocked: 'Bloke', correction: 'Aynı işlemde yeni kabul',
  nextQuantity: 'Yeni alış miktarı', nextKg: 'Yeni ölçülmüş kg', label: 'Yeni etiket kodu',
  pieces: 'Etiketten çıkacak adet', nextPieces: 'Yeni kabulde sayılan adet (ürün kartında adet birimi varsa)',
  invalidPieces: 'Adetleri tam ve pozitif sayı olarak girin; adet kilogramdan hesaplanmaz.',
  location: 'Yeni kabul asıl kabulün konumuna yazılır; güncel uygunluğunu sunucu doğrular.',
  reason: 'Ortak gerekçe', save: 'Seçili düzeltmeleri birlikte kaydet', invalid: `Bir ile yüz arasında kabul seçip miktarları, etiketleri ve ortak gerekçeyi tamamlayın. ${AMBIGUOUS_NUMBER_HINT}`,
  pending: 'Belirsiz sonuçtaki seçili kabuller ve miktarlar donduruldu.', sending: 'Birlikte düzeltme gönderiliyor…',
  unknown: 'Sonuç doğrulanamadı. Yeni içerik göndermeyin, sayfayı yenilemeyin; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.', retry: 'Aynı toplu işlemi yeniden gönder',
  saved: 'Birlikte düzeltme kaydedildi.', replayed: 'Önceki birlikte düzeltmenin sonucu alındı.',
  version: 'Son sipariş sürümü', general: 'Genel satır', opened: 'Yeniden açılan alış miktarı', allocatable: 'Ayırılabilir tedarik miktarı',
} as const
