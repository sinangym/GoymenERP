# GöymenERP — Sinan'a açık sorular, 2. dosya (20 Aralık 2026, ~18.05 UTC)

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
- **Cevap:**

## Bilgi (cevap gerekmiyor)

- **S9 (fiş numarası ve ret-ters kayıt dilimi):** Kapsam büyüdü, tahmin 4–5 gün. İkiye bölündü:
  - S9a: gider ödemesi karşı olayı, numara serisi, bekleme durumları ve dışlanan onaylayanlar. Hemen başlıyor. Kesime girip girmediği ölçülüyor.
  - S9b: virman ve döviz karşı olayları. #1441 tren-14'e girince başlıyor; 25 Aralık kesimine yetişmesi riskli.
- **FNS-D136 GM limiti:** YOL-D91'e göre bu değeri S-7 formunda zaten cevapladın. Değer depo dışında duruyor ve canlıya geçmeden Ayarlar'a girilecek. 34. dosyanın §9'undaki satır için ayrıca cevap gerekmiyor.
  - Değer girilmeden önce ters fiş onaylanamaz ve uyarı verir (ASSUMPTION-S9-N1, teknik varsayılan, güvenli yön). Mutabakat/Mikro oturumunun limit diliminde aynı davranış farklı tanımlanmışsa ikisi eşitlenir.
