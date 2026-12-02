# Sinan Kararları — 30 Kasım 2026 (Geçmiş tarihli yaşlandırma)

Kaynak: Sinan'ın WP14 geçmiş tarihli alacak/borç yaşlandırması sorusuna bu oturumdaki doğrudan cevabı. Mevcut Finance/WP14 bağlantısını tamamlar; yeni paket veya canlı aktivasyon değildir.

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| YOL-D45 | Geçmiş tarihli borç ve alacak yaşlandırmasının tarihleri | İşlemin rapora dahil edilmesinde doğrulanmış ekonomik işlem tarihi, yaşlandırma/gecikmede vade tarihi, denetim izinde ERP'ye kayıt tarihi esas alınır. Ödeme, tahsilat, mahsup, iade ve ters işlemler de kendi doğrulanmış ekonomik gerçekleşme tarihleriyle dikkate alınır. Geç kaydedilen eski ekonomik tarihli fatura yeniden oluşturulan geçmiş rapora girer; sonraki tarihte gerçekleşen ödeme geçmiş bakiyeyi azaltmaz. Önceden üretilmiş rapor çıktıları ve kapalı muhasebe dönemleri değiştirilmez. Bilinmeyen tarihler tahmin edilmez; eksik veri açıkça gösterilir. Mevcut Finance ve WP14 altyapısı kullanılır. | WP14, Finance tarihli açık kalem okuması, rapor tamlık kanıtı |

Örnek: 5 Aralık'ta kaydedilen 30 Kasım ekonomik tarihli fatura, yeniden oluşturulan 30 Kasım raporuna dahil edilir. 5 Aralık ekonomik tarihli ödeme, 30 Kasım bakiyesini azaltmaz. Bu örnek kayıt/audit tarihini değiştirme veya kapalı dönemi açma yetkisi vermez.

YOL-D30'un vade dilimleri ve mevcut şirket/yetki/para/yuvarlama kuralları korunur. Eski kayıtlarda ERP kayıt zamanı ekonomik tarihin yerine geçirilmez. Doğrulanamayan kaynaklar tam veya sıfır bakiye olarak gösterilmez. Diğer bağımsız geliştirme ve hata giderme çalışmaları devam eder.
