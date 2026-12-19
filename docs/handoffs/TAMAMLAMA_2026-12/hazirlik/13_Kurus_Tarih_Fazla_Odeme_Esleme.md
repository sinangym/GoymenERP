# Kuruş farkı, ekonomik tarih, fazla ödeme ve eksik eşleme (R6, 19 Aralık 2026)

Bu belgedeki tablolar öneridir; onaylı karar `KARARLAR.md` içindedir. Kaynak kesim tren-13 @ 507943f124.

## 1. AG-059-03 / MRK-133 — tolerans içi kuruş farkı (P0 önceliği korunur)
Mevcut kural (kodda okundu): SAT-D229 + Sinan S1 — resmî belge eşlemesinde tolerans **0,05 TL, TL karşılığında, sınır dahil**, Satış ayarından okunur (kod içinde sabit değil); resmî değer esastır (SAT-D89); toleransı aşan fark ayrı onay ister, hazırlayan onaylayamaz (SAT-D106/D204); tutar, KDV ve tevkifat farkı ayrı karşılaştırılır (SAT-D241); fark ve tolerans her eşleme kaydında saklanır.

| Fark | Eşleme | Fark onayı | Kesinleştirme | Cari tutar | Farkın muhasebe karşılığı | Mikro aktarımı |
|---|---|---|---|---|---|---|
| ±0,04 TL | Onaysız eşlenir; fark ve tolerans kaydedilir | İstenmez (gönderilirse reddedilir) | Eşlemeden sonra | Resmî tutar (SAT-D89) — Finans açık kalemindeki tutarın resmî kayıtla aynı olduğu **doğrulanacak** | **Açık — mali müşavir** | Açık — eşleme kuralına bağlı |
| ±0,05 TL | ±0,04 ile aynı (sınır dahil); sınır testi ayrıca gerekir | İstenmez | Eşlemeden sonra | Aynı | Açık — mali müşavir | Açık |
| ±0,06 TL | Onaysız 409, kayıt yok | Hazırlayan dışındaki yetkili, gerekçeyle | Onaydan sonra | Aynı | Açık — mali müşavir | Açık |

Kurallar: tolerans içindeki tutar sessizce silinmez veya sıfırlanmaz; fark kayıtta görünür kalır. Bu konu negatif satır yuvarlamasından (AG-058-01) ayrıdır.

## 2. AG-059-04 — ekonomik tarih ile sisteme giriş tarihi
Örnek: ekonomik tarihi 10 Aralık, vadesi 15 Aralık, sisteme 20 Aralık'ta girilen fatura; 18 Aralık tarihli rapor.
| Rapor tabanı | 19 Aralık'ta alınan 18 Aralık raporu | 21 Aralık'ta yeniden alınan 18 Aralık raporu |
|---|---|---|
| Ekonomik tarih | Faturayı içermez | **İçerir** (geçmiş rapor değişir; vadesi geçmiş görünür) |
| Sisteme giriş tarihi | İçermez | İçermez |
Öneri: raporlar ekonomik tarihle hesaplanır, "sonradan girilen" kayıtlar giriş tarihiyle ayrıca işaretlenir; kapanmış dönem raporu yeniden alındığında fark görünür. Hangi raporun hangi tabanı kullanacağı karar değildir.

## 3. AG-080 — bekleyen tedarikçi iadesine karşı fazla ödeme engeli
Esas: aynı şirket, tedarikçi, ilgili borç ve para birimi içinde, bekleyen iadenin ilgili açık borca **henüz yansımamış** kısmı kadar ödeme engellenir. İlgisiz borçlar kilitlenmez. Kontrol sunucuda, ödeme onayından önce ve kesin kayıttan önce yeniden yapılır.

| Durum | Açık borç | Bekleyen iade (yansımamış) | Ödenebilir üst sınır |
|---|---|---|---|
| Temel | 1.000 | 300 | 700 |
| İade borca zaten yansımış | 700 | 0 | 700 (300 ikinci kez düşülmez) |
| Kısmi yansıma (100 yansımış) | 900 | 200 | 700 |
| İade reddedildi | 1.000 | 0 | 1.000 |
| Eşzamanlı iki öneri (600 + 600) | 1.000 | 300 | İlk 600 geçer, kalan sınır 100; ikinci 600 onayda veya kesin kayıtta sürüm kontrolüyle reddedilir |
| Fatura tamamen ödenmiş | 0 | 300 | 0; 300 tedarikçiden alacak olarak izlenir, ödeme ile düşülmez |
| Aynı tedarikçinin ilgisiz 500 TL faturası | 500 | 0 | 500 (kilitlenmez) |

Eksik muhasebe eşlemesi kendi başına iade tutarı oluşturmaz; sınır yalnız gerçek bekleyen iade belgesinden hesaplanır. Mevcut karar çatışması: `hazirlik/07` madde 6'da "engel mi uyarı mı" açık bırakılmıştı; R6 "engel" esasını belirledi. Başka çatışma bulunursa kullanıcıya getirilir.

## 4. Eksik eşleme
Değişmez: tahmini veya kısmi fiş yok; Mikro aktarımı yok; boşluk görünür kalır; tekrar denemede tek fiş.

İşlem başına öneri (kullanıcı tüm kayıtların koşulsuz devamını onaylamadı; her satır ayrı karar):
| İşlem | Operasyonel kayıt beklesin mi? (öneri) | Gerekçe |
|---|---|---|
| Satış faturası kesinleşme | Devam; fiş bekler | Resmî belge kesilmiştir |
| Müşteri iadesi | Devam; fiş bekler | Fiziksel iade gerçekleşmiştir |
| Alış faturası | Devam; fiş bekler | Resmî belge |
| Tedarikçi iadesi (AG-080) | Devam; fiş bekler; fazla ödeme engeli geçerli | — |
| Tahsilat / banka ödemesi / masraf ödemesi | Devam; fiş bekler | Para hareketi gerçekleşmiştir |
| Çek/senet hareketleri | Devam; fiş bekler | — |
| Virman / döviz bozdurma | Devam; kur farkı fişi bekler | — |
| Mahsup | **Bekler** | Yalnız defter işlemidir; operasyonel zorunluluk yok |
| Dönem kapanışı | **Bekler** (kuyruk boşalana kadar) | Kapanmış dönemde eksik fiş kalmamalı |

## 5. Mali müşavir için dokuz açık kural ailesi (boş liste)
S-3 ve 29 satırlık formda bulunmayan kurallar: müşteri iadesi, tedarikçiye ödeme, mahsup, ret ve ters fiş, çek/senet hareketleri, tedarikçiye iade faturası, ödeme planı, kur farkı, banka masraf/komisyon. Boş Excel formu Sinan'a ayrıca verilir; gerçek hesap ve dökümler yalnız yetkili şirket ortamında kalır.

## 6. R7 — eksik eşlemede işlem başına tablo (4. bölümün yerine geçer)
Ayrım: **gerçekleşmiş ve doğrulanmış dış işlem** kayıt altına alınır ve "muhasebeleşmeyi bekliyor" olarak izlenir; **henüz başlatılmamış ödeme/transfer** taslakta korunur, ilgili adım bekler. Tüm işlemlerin koşulsuz devamı onaylanmadı. Hesaplar ve istisnalar mali müşavir teyidi olmadan kesinleşmez.

| İşlem | Gerçekleşme kanıtı (saklanır: kanıt, şirket, tutar, belge, işlem kimliği) | Eksik eşlemede bekleyen adım | Tekrar güvenliği |
|---|---|---|---|
| Satış faturası kesinleşme | Resmî belge (ETTN/no), fatura kimliği | Muhasebe fişi | Aynı kaynak+sürüm için tek fiş; tekrar ikinci cari hareket üretmez |
| Müşteri iadesi | Kabul edilmiş iade kimliği, resmî iade belgesi | Muhasebe fişi | Tek kesinleşmiş iade, tek cari etki (AG-176) |
| Alış faturası | Resmî belge, fatura kimliği | Muhasebe fişi | Tek fiş, tek açık borç |
| Tedarikçi iadesi | İade belgesi + fiziksel çıkış kimliği | Mali iade onayı ayrı; fiş bekler; fazla ödeme engeli (AG-080) | Fiziksel iade tek başına mali iade onayı değildir; ikinci stok çıkışı yok |
| Gerçekleşmiş banka ödemesi / tahsilat / masraf ödemesi | Banka dekontu veya hareket kimliği, tutar | Muhasebe fişi | Tekrar ikinci nakit hareketi üretmez |
| **Yeni** ödeme, virman, döviz işlemi | — (henüz gerçekleşmedi) | Güvenli kesinleştirme için zorunlu bilgi eksikse taslak korunur, gönderim/onay/kayıt adımı bekler | Taslak anahtarı korunur; çift gönderim yok |
| Çek/senet hareketi | Belge no, hareket kimliği | Muhasebe fişi | Tek hareket |
| Mahsup (eksik fişe bağlı) | — | **Bekler** | — |
| İlgili şirket/dönem kapanışı | — | **Tam mutabakat olmadan ilerlemez** | — |
| Mikro aktarımı | — | Eksik kaynak aktarılmaz; tahmini veya kısmi fiş yok | Tek fiş, tek aktarım |
