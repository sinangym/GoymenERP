# Sinan Kararları — 28 Kasım 2026 (Temel birim maliyeti)

**Kaynak:** Bu oturumdaki `Q-UNIT-COST-BASIS` sorusuna Sinan'ın son doğrudan cevabı. Mevcut `W1-URUN/UNIT-SCOPE` paketini netleştirir; yeni paket veya aktivasyon değildir.

## Soru ve son cevap

Kg dışı stoklarda mevcut hareketli ortalamanın ürünün onaylı temel birimi başına uygulanması soruldu. İlk yanıtta değerlemenin şimdilik kapalı kalması istendi. Ardından aynı soruya verilen daha yeni ve ayrıntılı cevap, öneriyi açıkça onayladı. Aşağıdaki karar son cevabı esas alır ve önceki kapalı bırakma cevabının yerini alır.

## Karar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| URN-D27 | Onaylı temel birim üzerinden mevcut hareketli ortalama | Mevcut hareketli ortalama yöntemi ürünün onaylı temel ölçü birimi üzerinden uygulanır: çelikte TL/kg; yedek parça ve stoklanabilir ekipmanda TL/adet; boya ve sıvılarda onaylı profile göre TL/kg veya TL/litre; diğer sarfta tanımlanmış temel birim başına maliyet. Mevcut stok/maliyet altyapısı yeniden kullanılır. Onaylı dönüşüm olmadan farklı birimler birleştirilmez, yapay kg üretilmez. Stoklanabilir malzeme, doğrudan gider, hizmet ve sabit kıymet ayrımı korunur. Temel birim değişiklikleri geçmiş miktar ve maliyet kayıtlarını bozmaz. Mevcut çelik hesapları ve maliyet politikaları korunur; yeni motor, modül veya paralel defter oluşturulmaz. | Product, Settings, Purchasing, Inventory maliyet ve miktar sözleşmeleri; ilgili ekran, rapor ve testler |

## Uzlaştırma ve kabul sınırları

- `Q-UNIT-COST-BASIS` cevaplanmıştır. Ürün ailesi bazındaki gerçek birim profilleri ve dönüşüm parametreleri (`Q-UNITS`) bu kararla uydurulmaz.
- Mevcut hareketli ortalamanın şirket, mülkiyet, havuz, tutar ve yuvarlama kuralları korunur. Çelik için ALS-D80 ve ilgili daha yeni maliyet kararları değiştirilmez.
- Mevcut kg zorunluluğu yalnız doğrulanmış birim/miktar, kabul, stok ve maliyet bağlantıları birlikte tamamlandıktan sonra ilgili ailede genişletilebilir. Bu karar tek başına mevcut korumayı kaldırma veya geçmiş hareketleri dönüştürme talimatı değildir.
- Yeni davranış için deterministik maliyet örnekleri, şirket/mülkiyet/birim izolasyonu, replay/eşzamanlılık, geçmiş sürüm bütünlüğü ve gerçek SQL kabulü gerekir. Kaynak geliştirme, yerel test, bütünleşik kabul ve tamamlanma ayrı izlenir.
- Rol/grant/Critical ataması, sağlayıcı, secret, deployment, ortam, canlı aktivasyon veya `OPEN-*` kapatma yetkisi verilmez.
