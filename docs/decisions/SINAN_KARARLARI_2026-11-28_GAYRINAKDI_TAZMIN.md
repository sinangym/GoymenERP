# Sinan Kararları — 28 Kasım 2026 (Gayrinakdi tazmin ve geri ödeme)

**Kaynak:** Bu oturumdaki `Q-NONCASH-TAZMIN` sorusuna Sinan'ın doğrudan onaylı cevabı. Mevcut `T2/CREDIT-GROUPS` paketini ve FNS-D125'i tamamlar; yeni finans motoru veya onay aşaması oluşturmaz.

## Karar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| FNS-D129 | Gayrinakdi tazmin ve gerçek geri ödeme | Gayrinakdi kredinin açılması doğrudan nakit borcu veya banka hareketi oluşturmaz. Banka kendi kaynaklarından lehtara tazmin ödediğinde şirket banka bakiyesi değişmeden kredi borcu oluşur. Şirketin bankaya gerçek geri ödemesi ilgili borca bağlanarak tek banka hareketi oluşturur. Kısmi tazmin ve kısmi geri ödeme desteklenir. Anapara, faiz, komisyon ve diğer masraflar ayrı izlenir. Banka tazmin sırasında doğrudan şirket hesabından tahsilat yaparsa gerçek hesap hareketi esas alınır. Aynı belge veya ödeme mükerrer borç, gider veya para hareketi oluşturmaz. Mevcut finans, kredi, mahsup ve muhasebe altyapısı yeniden kullanılır. | Finance kredi hareketi, banka/borç ve kaynak bağlantıları; Accounting bileşenleri; ilgili ekran, replay, eşzamanlılık ve gerçek SQL kabulü |

## Uzlaştırma ve kabul sınırları

- FNS-D125'in teminat tutarının nakit kredi kullanımı sayılmaması ve nazım hesap izlemesinin kapalı kalması korunur. "Nakit hareket yalnız tazminde" ifadesi, her tazminin şirket banka hesabına giriş/çıkış sayılması değildir; gerçek banka hareketinin sahibi ve yönü bu son kararla ayrıştırılmıştır.
- Tazmin borcu ile şirketin gerçek ödemesi bağlantılı fakat farklı ekonomik olaylardır. Bankanın kendi kaynağıyla lehtara ödemesi şirket hesabına kredi kullandırım girişi gibi yazılmaz.
- Doğrudan şirket hesabından tahsilat ve sonraki geri ödeme aynı banka hareketini tekrar üretmemelidir. Kısmi işlemler özgün kaynak ve kalan yükümlülükle ilişkilendirilir; mevcut tutar, para profili, sürüm, yetki, idempotency, audit ve outbox kuralları korunur.
- Faiz, komisyon ve masraf oranı, hesap kodu, yeni tolerans veya muhasebe politikası bu kararla tahmin edilmez. Gerçek hesap eşlemeleri mevcut insan kapılarında kalır.
- `Q-NONCASH-TAZMIN` cevaplanmıştır. FNS-D124–127 alan listelerinin onayı yeniden açılmaz. Kredi enstrümanı için yeni release/reuse yaşam döngüsü bu kararın parçası değildir.
- Normal, kısmi, doğrudan tahsilat, mükerrer kaynak, eşzamanlı işlem, rollback/restart/replay ve şirket/yetki izolasyonu gerçek SQL dahil doğrulanır. Kaynak, yerel test, bütünleşik kabul ve tamamlanma ayrı izlenir.
- Rol/grant/Critical ataması, sağlayıcı, secret, deployment, ortam, canlı aktivasyon ve `OPEN-*` kapatma yetkisi verilmez.
