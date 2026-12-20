# GöymenERP — Sinan'a açık sorular, 2. dosya (20 Aralık 2026, ~18.05 UTC; S26 ~18.20, S27 ~18.45 UTC'de eklendi)

Hazırlayan: Orchestration. Her sorunun "Cevap:" satırına seçenek harfini yaz. Boş bırakılan soru cevaplanmamış sayılır ve bugünkü davranış sürer.

## S25 — Normal muhasebe fişinde hazırlayan kendi fişini onaylayabiliyor (bulgu)

- **Kaynak:** `NormalJournalDraftV1.cs:335`. Tren-13 7040b66c'de okundu.
- **Bugün:** Onay yetkisi olan kişi, kendi hazırladığı normal (elle) muhasebe fişini onaylayabiliyor. Kod yorumu "işletme buna izin veriyor" diyor. Ancak bu izni veren karar kimliğini depoda bulamadım.
- **Çelişen kararlar:**
  - FNS-D136 (2 Aralık): "Muhasebe personeli hazırlar, Muhasebe Müdürü kesinleştirir (hazırlayan onaylayamaz); limit üstünde GM de onaylar."
  - KLN-D17 yalnız faturadan gelen fiş için aynı yasağı koyuyor.
  - EK28 (16 Kasım) "normal fişlerde kendi fişini onaylamaya ilişkin mevcut genel karar değiştirilmez" diyor, ama o genel kararın ne olduğunu söylemiyor.
  - 29.3 (EK8): cari bakiye devir fişini yetkili kişi tek adımda yapar. Bu açıkça izin verilmiş tek istisnadır.
- **a) (Önerilen)** FNS-D136 uygulanır: normal fişte hazırlayan onaylayamaz. 29.3 devir fişi istisnası kalır. Küçük bir K3 düzeltmesidir: Accounting onay komutu ve yetki testi.
- **b)** Bugünkü gibi kalır, kendi kendine onay serbest. FNS-D136'nın bu hükmü normal fiş için uygulanmaz.
- **c)** 4 Ocak'a kadar bugünkü gibi kalır, a) canlıdan sonra yapılır.
- **Not:** #1441 oturumu da aradı. Satır #1171'deki büyük squash'tan geliyor ve orada da karar kimliği yok.
- **Cevap:**

## S26 — Muhasebe fişinde GM ek onayının hesaplanması (FNS-D136 / FNS-D238)

- **Bugün:** FNS-D136'ya göre, şirket bazındaki TL limitinin üstündeki fişi Muhasebe Müdürü'ne ek olarak GM de onaylar. Limit değeri S-7 formunda cevaplandı ve canlıya geçmeden Ayarlar'a girilecek (YOL-D91). Ancak kararlarda iki nokta yok:
- **26.1 — Limit Ayarlar'a girilmemişse ne olsun?**
  - **a) (Önerilen)** Her fiş GM onayına gider. Güvenli yöndür; limit girilene kadar GM'e iş düşer.
  - **b)** Fiş onaylanamaz ve "limit tanımlı değil" uyarısı verir.
  - **c)** GM adımı atlanır. Limit uygulanmaz.
  - **Cevap:**
- **26.2 — Hangi tutar karşılaştırılsın, eşitlikte ne olsun?**
  - **a) (Önerilen)** Fişin toplam borcu, TL karşılığıyla karşılaştırılır. Tutar limite eşitse GM gerekmez; GM yalnız limitin üstünde gerekir.
  - **b)** Toplam borç TL karşılığı. Eşitlikte de GM gerekir.
  - **c)** Başka bir ölçü (not olarak yaz).
  - **Cevap:**
- Ters fiş (S9a) ve Mikro fiş limiti (K2) aynı ayarı ve aynı kuralı kullanacak. GM izninin hangi role verileceği ayrıca insan kapısıdır.

## S27 — Mikro aktarımında hiçbir eşlemede olmayan 120/320 satırı (K1c)

- **Bugün:** Fişteki bir 120/320 satırı fişin kuralında ya da onaylı hesap eşlemesinde varsa sistem onu cari satırı sayar; cari çözülemezse fiş gerekçesiyle bekler. Satır ne kuralda ne eşlemede ise sistem onun alacak/borç hesabı olduğunu bilemez, çünkü hesap planında sınıf bilgisi yoktur ve koddan tahmin yasaktır. Bu durumda fiş cari kodu olmadan "Hazır" olabilir. Ekranda ve belgede açıkça yazılı.
- **a) (Önerilen)** 4 Ocak için böyle kalır. Muhasebe, hesap eşlemesini onaylarken 120/320 alt hesaplarının hepsini eşlemeye koyar. Süreçle kapanır, 14.50'deki "ekran yok, süreçte" kararıyla uyumludur.
- **b)** Onaylı hesap planı paketine alacak/borç bayrağı eklenir. Bayraklı ama eşlemesiz satır fişi bekletir. Bu yeni bir sözleşme ve ayrı K3 dilimidir; canlıya geçişten sonra yapılır.
- **c)** a) şimdi, b) canlıya geçişten sonra.
- **Cevap:**

## Bilgi (cevap gerekmiyor)

- **S9 (fiş numarası ve ret-ters kayıt dilimi):** Kapsam büyüdü, tahmin 4–5 gün. İkiye bölündü:
  - S9a: gider ödemesi karşı olayı, numara serisi, bekleme durumları ve dışlanan onaylayanlar. Hemen başlıyor. Kesime girip girmediği ölçülüyor.
  - S9b: virman ve döviz karşı olayları. #1441 tren-14'e girince başlıyor; 25 Aralık kesimine yetişmesi riskli.
  - S9n: fiş numarası (FNS-D239, S9=a). Beş fiş üretim yolunun her birinde numara gerekiyor, tahmin 2 gün. S9a önce yapılıyor, çünkü canlıya geçiş kapısı FNS-D227/D229. S9a ile S9n birlikte yaklaşık 5 gün sürer; ikisi birden 25 Aralık kesimine sığmaz.
- **FNS-D136 GM limiti:** YOL-D91'e göre bu değeri S-7 formunda zaten cevapladın. Değer depo dışında duruyor ve canlıya geçmeden Ayarlar'a girilecek. 34. dosyanın §9'undaki satır için ayrıca cevap gerekmiyor.
  - Değer tanımsızken ne olacağı artık S26'da soruluyor. Orchestration'ın daha önce önerdiği teknik varsayılan (ASSUMPTION-S9-N1) uygulanmadı, geri çekildi.
