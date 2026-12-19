# R10 — tek tek işlem yetkisi, tren kuyruğu ve dört hat (20 Aralık 2026)

Kaynak: Sinan'ın R10 talimatı (bu oturuma 20 Aralık'ta, R9'dan sonra ulaştı). Önceki kayıt: `hazirlik/20`.
Bu dosya tek R10 kaydıdır. R10 ikinci kez (tam metniyle) geldi: yeni işlem, kart veya kullanım üretilmedi; yalnız bu
kayıttaki ayrıntılar tam metne göre tamamlandı ve §6.4 düzeltildi.

Okuma anı: 19 Aralık 2026 22.58 UTC (20 Aralık 01.58 TR). Bu kayıtta hiçbir tren veya main işlemi yapılmadı.

| Uç | Tam SHA |
|---|---|
| main | `e0917ca4db55dbd1796c0c48115b00602cb51dc6` |
| claude/tren-13 | `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` (main'in 150 commit önünde, 0 geride, 123 dosya) |
| A (claude/baglanti-talepler-20261220) | `e3579d358c7ea9b4fadfb7196ccdc3fe650d4977` (R9 devri, `hazirlik/20` §12.6) |
| B (claude/belge-yazdirma-20261220) | `4fcfa7263eddc30565e7b012856fe223e252f650` |
| Doküman dalı (R10 öncesi) | `032b34318b58be2daffa2a2f6c4888df17e31775` |

## 1. Sinan'ın beş doğrudan kararı (R10)

Bunlar Sinan kararıdır. §8'deki teknik öneriler karar değildir.

1. **Tek tek işlem onayı.** Orkestrasyon oturumu, koşullar sağlandığında `claude/tren-13` ve main işlemlerini Sinan
   adına tek tek onaylayabilir. Tren-13 → main de bu yetkidedir ve kendi kararını gerektirir. Hazır her işlem için
   Sinan'dan ikinci kez aynı onay istenmez.
2. **21 Aralık kuyruğu hazır olana göre ilerler.** Yalnız hazır PR'lar, tek tek. Baştaki bir sorun bağımsız hazır işi
   durdurmaz. Toplu onay yoktur.
3. **Dört hat için 25 Aralık akşamına kadar en küçük düzeltmeler hedeflenir.** Ortak formları tek ön yüz yazarı alır.
   H stok ve onay kontrollerine öncelik verir. Kanıtı eksik hat açılmaz.
4. **Üretim çıkışında tahsisli parça koruması.** Tek yazar H, kendi dalında. Ek izin yalnız ilgili yöntem, adet taşıyan
   çağrı ve doğrudan testlerdir. Sayım izni (R9) korunur.
5. **Revizyon kontrolünün bağlanması.** #1478 çakışması çözüldükten sonra tek bir entegrasyon yazarı bağlar. A senaryoları
   ve bağlama tarifini verir. A ortak kayıt dosyasına yazmaz.

Yetkinin sınırı: iş kararı, canlı kurulum, kullanıcı yetkisi, ücretli iş, O-4/O-7/O-8, veritabanı işlemi ve canlıya geçiş
bu yetkide yoktur. Diğer oturumlar Sinan veya orkestrasyon yerine onay veremez. GitHub yorumu ve dış duyuru yapılmaz.

### 1.1 Kaynak ayrımı (tarihli)

| Kaynak | Zaman | Nitelik |
|---|---|---|
| Issue #1189 yorum 7875692606 ("Orkestrasyon onaylasın") | 19 Ara 22.16.55 UTC / 20 Ara 01.16.55 TR | Ortak hesapla aktarım; o anda doğrulanamadı, tek başına yetki sayılmadı (`hazirlik/20` §12.3) |
| R10 doğrudan talimatı | 20 Ara, bu oturuma doğrudan | Sinan kararı; yetkinin kaynağı budur |

## 2. Yürütme kuralları

- GOV-D21 19–20 Aralık için sürer. Hazırlık şimdi yapılabilir. **İlk yürütme en erken 20 Ara 21.00 UTC = 21 Ara 00.00 TR.**
- Geri çekilen 22 Ara 09.00 UTC kesimi kullanılmaz. Hedef 25 Aralık akşamıdır; kesin saat uydurulmaz.
- Orkestrasyon karar verir; tek yetkili uygulayıcı uygular. Kaynak yazarı bağımsız inceleyici olamaz.
- Yasak: toplu otomatik birleştirme, dal korumasını aşma, force-push, kanıtsız tekrar.
- Başarısız veya belirsiz yazımda önce uzak dal, PR ve olay kaydı okunur; aynı sonuç iki kez uygulanmaz.

### 2.1 Aday başına yöntem

1. PR numarası ve amacı; gerçek kaynak dal ve tam head SHA; hedef dal ve tam hedef SHA; öncüller; gerçek kalan fark ve
   dosya sahipleri. Zaten uygulanmış içerik dışarıda kalır. Yanlış taban, taslak, çakışma veya açık kararda bekler.
   Yeniden hedefleme veya güncelleme gerekiyorsa yetkili yazar adlandırılır ve fark yeniden incelenir.
2. İnceleme, kontrol ve testler son içerikle eşleşir. K3'te iki bağımsız inceleme, gerçek SQL ve kabul kanıtı. Resmî
   APPROVED, COMMENTED, bağımsız oturum kanıtı ve orkestrasyon kararı ayrı sayılır.
3. PR kontrolleri, birleşik tren aday kontrolleri ve main sonrası kontroller ayrı tutulur. Pin, OpenAPI, Designer ve
   snapshot için aşama kuralı ve sahibi adlandırılır. Hata "trende düzelir" diye geçirilmez. İş akışı olmayan dal yeşil
   sayılmaz.
4. Koşullar tamamsa tek işlem kaydı açılır (§3 biçimi). Uygulayıcı uygulamadan hemen önce iki ucu yeniden okur. Bir uç
   değiştiyse eski izin geçersizdir; yeni karar verilir.
5. Her işlemden sonra sonuç SHA, gerçek fark, UTC/TR zaman, kendiliğinden koşan kontroller ve sonuçları uzlaştırılır.
   Başka yere yazım, ardıl hizalama, geri alma ve yeniden deneme ayrı işlemdir. Tren → main bütün tren farkının main'e
   karşı değerlendirilmesidir; tren girişi onayı main'i kapsamaz. main sonrası kontroller bitmeden işlem başarılı
   kapatılmaz.

## 3. İşlem kaydı

### 3.1 Biçim

| Alan | İçerik |
|---|---|
| op | `R10-op-<n>` (R9'un op-1…op-3'ünden ayrı) |
| PR | numara ve amaç |
| Tür | tren girişi / tren → main / hizalama / geri alma / yeniden deneme |
| Kaynak | dal + tam head SHA |
| Hedef | dal + tam SHA (uygulama anında yeniden okunur) |
| Kapsam | gerçek kalan fark (dosya sayısı, sınıf K1/K2/K3) |
| İnceleme | bağlantılar; APPROVED / COMMENTED / bağımsız oturum ayrı |
| Kontrol | PR / birleşik aday / main sonrası, ayrı ayrı, run kimliğiyle |
| Onaylayan | orkestrasyon oturumu (R10 kararı 1) |
| Uygulayıcı | tek yetkili uygulayıcı (adıyla) |
| Zaman | UTC ve TR |
| Durum | bekliyor / onaylı / kullanıldı / geçersiz |

### 3.2 Gerçek işlemler

**R10 kapsamında hiçbir işlem yapılmadı ve hiçbir onay verilmedi.** Dondurma 20 Ara 21.00 UTC'ye kadar sürer. R9'un op-1'i
kapalı kalır; R10 yetkisi geçmişi onaylamaz.

## 4. #1473 (değişmeyen kayıt)

- İçerik korunur; op-1 kapalı kalır; yeni yetki geçmişi onaylamaz.
- Ayrı tutulan iki olgu: orkestrasyon R8'i 21.20.27 UTC'de aldı; koordinatör R8'i hiç görmediğini söyledi. İkincisi bu
  oturumca doğrulanamaz.
- Zamanlar ayrı: main birleştirme 21.42.47, tren commit 21.43.06, tren push 21.43.28 UTC.
- PR head'de 35/35 başarılı ve 2 COMMENTED / 0 APPROVED; bu, main veya tren sonucunun yerine geçmez.
- main CI 50543386778 (e0917ca4): okuma anında **sürüyor**. Biten işler başarılı (recovery, release manifest, prior SQL
  A/B/C, OpenAPI, ön yüz, mimari, modül grupları, tam derleme). SQL ilişkisel parçalar ve api-2/api-3 sürüyor. Yalnız
  durum okundu.

## 5. Tren kuyruğu: 26 taslağın uzlaştırılması

### 5.1 Sayımlar ayrı

| Sayım | Değer | Not |
|---|---|---|
| Tren oturumunun taslak kaydı | 26 (24 + #1483 + #1486) | Aynı küme olduğu kanıtlanmadı; tren oturumunun listesi bu oturumda görülmedi |
| Bu kayıttaki tekil açık PR | 31 (aşağıdaki tablo; #1450–1455 altı ayrı) | Hepsi açık, hiçbiri birleşmemiş |
| Gerçek işlem | 0 | |
| Kapsanan değişiklik | #1486 #1483'ün commit'ini (`6fcaa962a1`) içerir: ortak değişiklik bir kez uygulanır | |
| Ayrı izlenen | L04 (#1489, #1491), son tren → main işlemi, sonraki bağımlılıklar | |

Eksik bir kaydı tamamlamak için bağımsız hazır PR bekletilmez. #1492 yenidir; 26'ya sessizce eklenmedi.

### 5.2 Aday listesi

"Hazır" = §2.1'in beş adımı tamam. Okuma anında **hazır aday yok**.

| PR | Amaç | Taban @ SHA | Head (tam) | Durum | Bekleme nedeni | Sıradaki |
|---|---|---|---|---|---|---|
| #1488 | Kasa tarih ret metni (ön yüz + 1 birim testi) | tren @ 7040b66c | `7bdd65d262500c7e05dfd7b69b48065f4424fa47` | Taslak değil | CI 50544299342 kırmızı (§5.3); 2 COMMENTED (1'i exact head), APPROVED yok; içerik testleri koşmadı (atlandı) | Pin sınıfı hatanın tren head'inde sahibi; içerik testi kanıtı |
| #1441 | Virman dört göz, ret ters kaydı, döviz bozdurma (K3) | tren @ 71519ef4 (eski taban) | `68cd81f926c188bcd259faa2d5c8f7fbecba72e4` | Taslak değil | CI 50517012282 kırmızı (§5.3); 4 COMMENTED; eski taban; #1473 bu koşuyu değiştirmez | Güncel tabanda yeşil kanıt + K3 iki bağımsız inceleme |
| #1472 | İki kasa onay izni katalog satırı | tren @ 507943f1 | `3f5e3cb88fd446d088eeaa332c6bbc34bd8f4e3b` | Taslak | Yalnız `docs/delivery/` (ROL_YETKI_TASLAGI_v1.md CI tarafından okunur). Rol eşlemesi içeriyorsa grant/rol insan kapısı | Katalog kapsamı ayrımı: satır tanımı ≠ rol ataması |
| #1440 | Günlük kasa/banka raporu (K3) | tren @ ca8e2c6c | `64db77c3bb69676fc7d653184510800c56df81ce` | Taslak değil | **Çakışmalı (dirty)**; OpenAPI ve ShellCapabilityRegistryAuthorities değişiyor; 1 COMMENTED (16 Ara) | Çakışma yazarı ve gerçek öncüller; yeniden inceleme |
| #1466 / #1467 | AI-D100 / AI-T6 | tren @ 507943f1 | `d25d8517db0a7abaa52f79e3a10926646673105b` / `3fe1f5e965d613ee4d313dd3074f50cea3863eb4` | Taslak | **O-7 bekler** (AI kapalı, K-01) | — |
| #1450–#1455 | İP-27 kapalı ekran yayınları | tren @ 152feb65 | (altı dal; `hazirlik/20` §0) | Taslak | **O-4 ve F sınırı** | — |
| #1470 → #1479 → #1485 → #1492 | FNS-D201 DBS, şirket kartı, kart ekstresi ödemesi, kartla ödenen tedarikçi faturası | zincir | `f824a7417c…`, `7596d37a94…`, `4bfb3cc64f…`, `ca5c3edbfe…` | Taslak | Sıra zorunlu. #1470'in iki kontrolü #1441'in ExpensePaymentRejections içeriğini bekler. #1492 ayrı kanıt ister (kartla ödenen tedarikçi faturası) | #1441 sonrası |
| #1471 → #1475 | İP-15 masraf merkezi / demirbaş sınıfı (K3) | #1475 tabanı #1471 | `919965e3262b…` / `42f2b62e7eb7…` | Taslak | Önce #1471'in çakışması | #1471 çakışma çözümü |
| #1469 → #1474 → {#1481, #1478} ; #1478 → {#1484, #1482} ; #1482 → #1487 | Raporlar (UX) | zincir | `0b1437c1ae…`, `e0f36bf50d…`, `415105237d…`, `75b6f37bff…`, `08e01853b2…`, `c653fd5bee…`, `74af35315c…` | Taslak | Sıra zorunlu. #1469 bitmeden PartyLedgerService.cs'e ikinci yazar yok. #1478 SalesModuleExtensions.cs'i değiştirir (§7) | #1469 |
| #1476 | İP-08 M1 mutabakat çekirdeği | tren @ 507943f1 | `8b8a4e6491aa565be64317956e5c7c6b960b1618` | Taslak | Muhasebe snapshot ve OpenAPI için birleşik adayda tek sahip gerekir | Sahip adlandırılır |
| #1477 | İP-17 K1 Mikro aktarım çekirdeği (M1 içeriğini kapsamaz) | tren @ 507943f1 | `a0bd4214a5b049928827c2b7edc7477e3e0054b6` | Taslak | #1476'dan ayrı; aynı snapshot/OpenAPI sahibi kuralı. İptal edilen kontrol başarı sayılmaz | Sahip adlandırılır |
| #1483 ⊂ #1486 | MFG tarayıcı fikstürü / suite | tren @ 507943f1 | `6fcaa962a142…` / `3990034af96b…` | Taslak | Ortak commit bir kez uygulanır | #1486 tek işlem adayı |
| #1489 | L04 yükleme yolculuğu testi | tren @ 7040b66c | `e0843354b00676bea989b11884490d0f02e2ee14` | Taslak | "Tek başına 8/10, #1491 ile 10/10" iddiası birleşik SHA kanıtı ister | Birleşik SHA koşusu (ayrı onay) |
| #1491 | Kantar farkı okuma yeteneği | tren @ 7040b66c | `97aacf469571405cdfe93917768a221d1df9a110` | Taslak | ShellCapabilityRegistryAuthorities değişiyor (ortak). MRK-205/208'i çözmez | — |

Testler zayıflatılmaz, atlanmaz, karantinaya alınmaz.

### 5.4 Tren oturumunun kayıt listesi (19 Ara 23.19 UTC'de alındı; veri, onay değil)

- Tren oturumu 26 değil **29 kayıt** bildirdi (#1476, #1491, #1489 sonradan eklenmiş). Tam head SHA'ları §5.2 ile aynı.
- Bu oturumun 31 açık PR'ı ile fark: tren listesinde **#1471 ve #1492 yok**. #1471, #1475'in doğrudan tabanı; #1492 yeni
  taslak. İkisi ayrı aday olarak izlenir, sessizce eklenmez.
- Tren oturumunun yazdığı ama bu kaydın kabul etmediği öncüller (gerçek taban yeniden doğrulanacak):
  - #1478 için "öncül #1481": ikisinin tabanı da `ux-menu-r2`; aynı tabandan çıkan iki PR birbirinin ardılı varsayılmaz.
  - #1475 için "öncül #1485 (Settings snapshot)": GitHub tabanı #1471; snapshot sırası ayrı gerekçe, kanıt gerekir.
  - #1476 için "öncül #1477 (Accounting snapshot)": iki PR ayrı incelenir; snapshot ve OpenAPI'nin birleşik adayda tek
    sahibi tren oturumu olarak adlandırıldı mı, açık.
  - #1489 için "öncül #1491": birleşik SHA kanıtı gerekir.
- Tren oturumunun kendi uyarıları: dokuz PR'ın tabanı yığın dalı (girişten önce yazar tabanı tren-13'e çevirir, mekanik
  kanıt yazar); #1488 pin borcu kapanmadan yeşil olmaz; K3 PR'larda head'deki inceleme çoğu DELTA-OK, tam inceleme önceki
  head'de.
- Bu oturumun ek notu: listedeki inceleme kimliklerinin tamamı tek ortak GitHub hesabından COMMENTED türünde; bağımsızlık
  inceleme kimliğinden değil, inceleyen oturumun kanıtından sayılır. Her R10-op'ta tam/delta zinciri ve bağımsızlık kanıtı
  ayrı gösterilir.
- PR'sız iş (L04-03 spec düzeltmesi) ve ek tren işlemleri (#1466 sonrası karar indeksi üretimi, kapanışta tek pin commit'i,
  tren-13 → main) ayrı işlem adaylarıdır.

**#1476 / #1477 tarih ayrımı (#1189 yorum 7875554458):** belge tarihi ile Finans kabul tarihi ayrı kalır; muhasebe tarihi
kendiliğinden değiştirilmez. Açıklanabilir dönem farkı örneği (sentetik): alış faturası belge tarihi 31 Aralık, Finans
kabulü 2 Ocak. Fiş belge tarihiyle Aralık'a, kabul kaydı Ocak'a düşer; Aralık mizanı ile kabul tarihine göre okunan alt
defter arasında bu tutar kadar fark görünür ve fark kalemi belge kimliğiyle açıklanır. Mutabakat bu kalemi "dönem farkı"
olarak listeler, kapatmaz.

### 5.3 Kırmızı koşuların ilk hataları

**#1488 — CI 50544299342** (head `7bdd65d2`, 21.52–21.58 UTC): 8 başarısız + 8 atlanan iş **8 hata değildir**.

| Sınıf | İş | İlk hata |
|---|---|---|
| Kök 1: recovery/release pin kayması | Recovery surface inventory; Release manifest | "Reviewed risky C# compilation source surface drifted: expected count=2140 … actual count=2145" |
| Kök 2: ilişkisel envanter kayması | Prior SQL failure regression A, B, C | "Broad SQL Server relational discovery must retain the exact 3126-test reviewed inventory" |
| Toplayıcı (kendi hatası yok) | SQL Server relational acceptance; Frontend lint, test and build; Backend build, test and migration | Önceki işler bitmediği için |
| Atlanan | 8 iş (ön yüz testleri, backend test grupları, OpenAPI, RCSI, container…) | Koşmadı: içerik kanıtı yok |

#1488 yalnız bir C# test dosyası ekler; sayım farkı 5'tir. Tren 7040b66c main'in 150 commit önünde ve main'de aynı işler
yeşildir. Okuma: kaymanın büyük kısmı tren tabanından gelir (GOV-D9: pinler tren head'inde üretilir). Aşama kuralı ve sahip:
pin ve envanter yeniden üretimi tren head'inde tren oturumunun işidir. Bu, #1488'i yeşil yapmaz: içerik testleri koşmadı.

**#1441 — CI 50517012282** (head `68cd81f9`, 17.24 UTC): ilk hatalar — Backend test group (architecture) "Run exact
backend test group"; Backend full build "Architecture dependency guard"; Frontend audit "npm audit --audit-level=high".
Toplayıcılar: Frontend lint/test/build ve Backend build/test/migration. Container build atlandı. #1473 bu koşuyu
değiştirmez. Güncel başarı kanıtı olmadan #1488 ve #1441 tren'e girmez.

## 6. Dört hat (4 Ocak 2027)

### 6.1 74 kayıtla karşılaştırma ve yeni kartlar (74 → 78)

74 zorunlu görevde §7.6 adaylarının eşdeğeri yok (AG-041 plan–sipariş bağı; AG-020 çift miktar/birim; ikisi de aday
kapsamını içermez). R10 gereği tekil kartlar açıldı:

| Kart | Hat | Kapsam | Tek sahip | Teknik sınıf | 4 Ocak etkisi |
|---|---|---|---|---|---|
| AG-179 | DİLME (bulgu AG-058-27 / MRK-231) | Net en girişi ve eksiklik gösterimi | UX/menü oturumu (tek ön yüz yazarı) | K2 ön yüz; sunucu revizyon yolu ayrı | Olmadan hat açılmaz (onay 422) |
| AG-180 | BOY KESME (AG-058-23 / MRK-235) | İlk onay ve yeniden onayda motor reddi | H | K3 (onay kuralı + formül) | Olmadan fazla kütle onaylanır |
| AG-181 | BOYAMA (AG-058-34/-35/-36; MRK-232, 249, 258, 400, 424) | Dört sayısal alanın doldurulması ve korunması | UX/menü oturumu (tek ön yüz yazarı) | K2 ön yüz | Olmadan miktar/alan/litre çıkmaz |
| AG-182 | BORU/PROFİL (AG-058-29 / MRK-234; paket AG-058-34 / MRK-232 ayrı) | TUB-004 birim kg hassasiyeti | H (yetişemezse §6.4) | K3 formül | Olmadan 4 haneli birim kg reddedilir |

AG-058-xx kimlikleri Codex bulgularıdır; zorunlu görev sayılmaz ve kartlarla ikinci kez sayılmaz. Kabul örnekleri ve ekran
eksiklikleri ayrı kart değildir. 70 kabul maddesi ve 81 P15 P0 ayrı izlenir.

### 6.2 Hat tablosu (sahip, kapsam, 25 Aralık tahmini, kanıt açığı)

Kanıt seviyeleri ayrıdır: kaynak kuralı / yazılmış test / geçmiş test / operatör kabulü. Bugün dört hatta da en yüksek
seviye "kaynak kuralı"dır; geçmiş test ve operatör kabulü yok.

| Hat | Sahip | Kapsam | 25 Ara tahmini | Kanıt açığı | 4 Ocak'ta kapalı kalan |
|---|---|---|---|---|---|
| DİLME | UX/menü (AG-179) | PlanCreatePage, PlanEditForm, istemci alanı | 1 gün; sığabilir | Revizyonda sunucu eski spec'i koruyor (RevisePlanRequestV1'de spec yok): ekran değişmiş görünmemeli. Ek sunucu yolu yazarı adlandırılmadı | Revizyonda net en değiştirme (sunucu yolu yoksa) |
| BOY KESME | H (AG-180) | `ProductionPlan.Approve` / `Reapprove` motor reddi | Dar; AG-041 ve tahsisli parçayla yarışır | Onay yolunda motor çağrısı yok (`ProductionPlan.cs`:526–556, 699–714) | H yetişmezse hat |
| BORU/PROFİL | H (AG-182) | EngineInputs ölçek ayrımı | Dar; H sırasında üçüncü | UnitKgScale=4, MeasureScale=3 | Paket önerisi/seçimi (URT-D27, AG-020'den ayrı) |
| BOYAMA | UX/menü (AG-181) | PaintSelectionEditor dört alan | 1–2 gün; belirsiz | Hız/eşzamanlı profil onaylı parametre kaynağından; fiilî–teorik fark yok | Fiilî − teorik farkı (öneri §8), maliyet |

Her hatta yan yana izlenecek adımlar: plan oluşturma, önizleme, kaydetme, yeniden okuma, düzenleme, farklı kişi onayı,
yeniden onay, gerçekleşme, düzeltme, kapanış, maliyet. Ayrıntı kartlarda.

**H ve ön yüz yazarının bitiremeyecekleri (açıkça):**
- H: AG-041'in kalanı (PlanDetailPage.tsx, httpPort.ts) tahsisli parça + sayım + boy kesme onayından sonra kalır;
  TUB-004 aynı pencerede riskli. Paket işi (URT-D27) H'de değil.
- Ön yüz yazarı: Finans ekranlarını yapmaz (sayılmaz). Net en revizyon sunucu yolu ve boya fiilî–teorik farkı onun işi değil.

### 6.3 Ön yüz tek yazar ve dosya sınırı

UX/menü oturumu tek yazardır: `src/frontend/goymen-erp-web/src/manufacturing/PlanCreatePage.tsx`,
`PlanEditForm.tsx`, `PaintSelectionEditor.tsx` ve bu alanları önizleme ve isteğe taşıyan doğrudan istemci parçaları
(`usePlanPreview.ts` içindeki istek kurucu). AG-041'in `PlanDetailPage.tsx` ve `httpPort.ts` dosyaları H'dedir; ortak
`httpPort.ts`'e ihtiyaç olursa yöntem bazında ayrılır ve önce kayda yazılır.

### 6.4 TUB-004 için yedek sahip (düzeltildi)

İlk taslaktaki "yeni dar oturum" önerisi geri çekildi: R10 tam metni, takvim için yetkisiz oturuma yeni modül açmayı
yasaklar. Mevcut yetkili oturumlardan hiçbirinin dosya sınırı Manufacturing motorunu kapsamıyor (A Satış, B Baskı, C
Muhasebe köprüsü, D Platform, E Satış/sevkiyat, G Satın alma, UX ön yüz, Finans). Bu yüzden uygun yedek teknik sahip yok;
TUB-004 H'de kalır ve H sırasında dördüncüdür. H yetişmezse BORU/PROFİL 4 Ocak'ta 4 haneli birim kg ile açılmaz (kanıtı
eksik hat açılmaz). Karar isteği §10/2.

### 6.5 Kabul örnekleri (R10)

- **DİLME:** üç ayrı senaryo — tanım yok, net en olmayan tanım, geçersiz net en. Önizleme 200 dönebilir. 4×250 → 230
  kalır; 4×310 reddedilir; 3×410 tam; 1.220 mm rulo 1.230 net eni reddeder.
- **BOY KESME:** ilk onay ve yeniden onayda güncel girdiyle motor sert reddi. Eksik veri, motor reddi ve yetki reddi ayrı.
  6 parça geçer; 7 parça = 54.950 kg reddedilir (47.100 kg ruloya geçen yeniden onay dahil). Onay veya tahsis etkisi yok.
  Düğmeyi kapatmak yetmez; formül kopyalanmaz.
- **BORU/PROFİL:** birim kg için yalnız 4 hane; ürün tam hassasiyet; sonuç 3 hane, AwayFromZero. 1,2340×3 = 3,702;
  1,2345×3 = 3,7035 → 3,704; 5 hane sınırı ayrı. Paket: 20 önerilen / 18 seçilen / kart değişikliğinden sonra 36 parça
  korunur. Hassasiyet düzeltmesi paket işini kapatmaz.
- **BOYAMA:** packageCount, piecesPerPackage, pieceLengthMm, perimeterMm ilk seçimde, yeniden seçimde ve düzenlemede
  dolar ve korunur. 26,40 L teorik; fiilî 28,04 → +1,64; 27,00'ye düzeltme → +0,60, asla 55,04. Litre kg dengesine
  girmez. Maliyet dışlaması görünür kalır.

### 6.6 AG-179 ilerlemesi ve yeni sunucu bulgusu (19 Ara 23.47 UTC)

- UX/menü: `claude/ux-menu-20261208-ag179` @ `6a8af55d991007186fba1460a1a33586c700f3c9` (taban 7040b66c, tek commit;
  `git ls-remote` ile doğrulandı). Dosyalar: `usePlanPreview.ts` (yalnız dilme istek kurucusu), `PlanCreatePage.tsx`,
  `PlanEditForm.tsx` (revizyonda net en salt okunur), `manufacturingText.ts`, üç test dosyası. Test, tsc ve lint koşulmadı;
  kanıt seviyesi "yazılmış test".
- **Yeni bulgu (bu oturum kaynakta doğruladı; test koşulmadı):** Dilme planı dilme tanımı olmadan oluşturulabilir
  (`ProductionPlan.cs`:67 `SlittingSpec? spec = null`). `SlittingApproval.Require` tanım yoksa erken döner
  (`SlittingApproval.cs`:102–105). Yani **tanımsız dilme planı dilme onay kapısından geçebilir**. "Tanım yok" senaryosunda
  ekran eksikliği gösterir, ama sunucu onayı engellemez. Bu tasarım gereği mi, açık mı: belirsiz.
- Ek gözlem (UX): önizleme net eni parametre profilinden alabiliyor (`spec?.NetUsableWidthMm ?? P("netUsableWidthMm")`),
  onay alamıyor. Önizleme hesaplar, onay reddedebilir.
- Sahip: sunucu tarafı onay kuralı Manufacturing'de; H'nin AG-180 dosya sınırına (onay yolu) en yakın iş. Yazma izni yok;
  §10'a dördüncü karar eklenmedi. AG-180 kapsamına alınması H açılırken önerilir ve karar kaydına yazılır.
- 4 Ocak etkisi: bu kapanmadan DİLME hattında "tanımsız plan onaylanmaz" kabulü sağlanmaz; hat kanıtı eksik.

## 7. H — tahsisli parça (karar 4) ve salt okuma sorusu

### 7.1 İzin (karar 4)

Kök: `src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Infrastructure/Persistence/`.

- `InventoryManufacturingRealizationParticipant.PlanAllocations.cs`: yalnız `ConsumePlanAllocationAsync` ve tahsis hesabı.
- `InventoryManufacturingRealizationParticipant.cs`: yalnız `request.PieceCount` taşıyan çağrı (tren 7040b66c satır 133–140).
- Doğrudan testler. Mevcut `InventoryStore.StockCounts.cs` sayım izni (R9) sürer.
- Yok: StockLedger, şema, ortak kayıt, diğer yöntemler.
- Kabul: 100 kg/10 adet, başka yere 60 kg/8 adet ayrılmış → 30/3 çıkış ve 70/7 sayım reddedilir; 30/2 ve 70/8 geçebilir.
  Tekrar, eski sürüm, eşzamanlı serbest bırakma ve serbest bırakma sonrası da kapsanır.

### 7.2 Satır 136 sorusu (salt okuma, tren 7040b66c)

- Satır 133–136: `request.AllocationId` yoksa `CurrentFreePositionAsync(parent.Label, quantity, source, …)` çağrılır.
  Adet bu çağrıya geçmez; yalnız 138–140'ta hareket satırına yazılır.
- `CurrentFreePositionAsync` (533–586): etkin tahsislerden yalnız `RemainingKg` toplanır (571) ve
  `StockAllocation.Unreserved` kg ile hesaplanır. `RemainingPieces` okunmaz.
- `StockAllocation` adet takibini taşır (`AllocatedPieces`, `RemainingPieces`, `TracksPieces`; `UnreservedPieces`
  yardımcısı var) ama bu yol onu kullanmaz.
- **Sonuç:** Tahsis kimliği olmayan çıkış, adet takipli etikette de bu yola ulaşabilir (istek alanı boş olabilir).
  Örnekte 30 kg/3 adet: serbest kg 40 ≥ 30 geçer; serbest adet 2 < 3 denetlenmez. Fiziksel negatif adet başka kuralla
  korunabilir, ama başkasına ayrılmış adet bu yolda korunmaz. Bu, kaynak okumasıdır; test koşulmadı.
- **Öneri (dar ek kapsam, karar değil):** `CurrentFreePositionAsync` içinde adet takipli etkin tahsislerde ayrılmış adedi
  düşen tek kontrol ve doğrudan testleri. Karar 4'ün izni bu yöntemi kapsamaz; §10'da karar isteği.

## 8. Üç teknik öneri (karar değil)

1. Hız yokken kısmi önizleme (boyama: parça ve alan, litre yok).
2. Fiilî–teorik karşılaştırma tabanı (onaylı parametre sürümü).
3. Boya tüketiminin yalnız boyama emriyle sınırlanması (kural taslağı).

## 9. A, B/Finance, stok–maliyet

### 9.1 A ve entegrasyon (karar 5)

- A ucu `e3579d35`. #1478 `src/backend/Modules/Sales/GoymenERP.Modules.Sales.Infrastructure/SalesModuleExtensions.cs`'i
  gerçekten değiştirir (PR dosya listesi).
- #1478 çakışmasından sonra tek entegrasyon yazarı: (a) `AddSalesModule` içinde
  `AddSalesContractCommitmentsAndShipmentRequests`'i bir kez çağırır; (b) iki store ile `WithRevisionRequestFit` ekler,
  aynı kapsam SalesStore'u kullanır, mevcut güvenlik zincirini korur (bugün satır 74:
  `WithRequestApprovalSafety → … → WithRemainderDecisionSafety`).
- Entegrasyon yazarı önerisi: #1478'in yazarı olan UX/menü oturumu (aynı dosyanın tek yazarı kalır). Bu, §6.3'teki
  ön yüz işine ek bir arka uç bağlama satırıdır; sıra #1469 → #1474 → #1478 sonrası.
- A gerçek DI bileşimiyle senaryoları (el ile bağlanmış sahte yok) ve Work karar yolunu çıkarır. Geçici kopya düzeltme
  değildir. C9 kısmi; sözleşme, pin ve değişiklik notu açık.
- A'ya iki soru: (1) RevisionWithdrawal'ın Preparing / PendingApproval / Rejected durumlarında ilk ret olayı, onaylayan
  izi ve talep beklemeleri nasıl tutulur; aynı/farklı kişi, onay yarışı, tekrar ve sonraki iptal ayrı. (2)
  ReadLoadingAsync / ReadInvoicedServiceLinesAsync: yüklenen sevk edilen payı içeriyor mu, Math.Max doğru taban mı, stoklu
  ürün faturalarını hangi kaynak korur; örnek 6 t sevk + 4 t yüklenmiş sevk edilmemiş, 8 t'ye dönüş.
- **A'nın R10 yanıtı (19 Ara 23.19 UTC; veri):**
  - Yeni uç: `25729733d2021c48a604a47dd91eef47bf8423bc`. `e3579d35`'e göre +52 satır, 2 dosya:
    `SalesStore.RevisionWithdrawal.cs` (geri çekme audit olayına önceki ret durumu eklendi) ve senaryo dosyası
    `AG110_BAGLANTI_TALEP_SENARYOLARI.md`. `SalesModuleExtensions.cs` değişmedi.
  - Tarif: `AddSalesModule` içinde SalesStore kaydından sonra tek kez `AddSalesContractCommitmentsAndShipmentRequests()`.
    Satır 74 zinciri korunur, sonuna `.WithRevisionRequestFit(ISalesShipmentRequestStore, ISalesContractCommitmentStore)`
    eklenir.
  - **Açık risk (A'nın kendisi bildirdi):** `RequireRevisionRequestFitAsync` yalnız `SalesDraftService.cs`:1072'den
    çağrılıyor (bu oturum doğruladı). Work karar yolu ya da With*Safety sarmalayıcıları onayı başka yoldan yürütüyorsa,
    kontrol orada çalışmayabilir. D7 senaryosu bunu sınar. Bağlama yapılmadan kontrol etkin sayılmaz.
  - D1–D7 senaryoları yalnız metin olarak var; C# testi yazılmadı. Gerekçe: bağlama yapılmadan host servisleri çözemiyor
    ve relational inventory A'nın sınırı dışında.
  - Soru 1 yanıtı: Ret satırda kalmıyor; retin kendi audit olayında ve geri çekme olayının önceki durumunda korunuyor.
    Yalnız revizyonu açan kişi geri çekebiliyor (başkası 409 not_preparer). Yarışta başlık sürümü tek kazananı seçiyor.
    Tekrar aynı anahtarla kayıtlı sonucu döndürüyor. Talep defterlerine dokunulmuyor.
  - Soru 2 yanıtı: Sözleşmede delivered ≤ shipped ≤ loaded ≤ instructed zinciri var (`SalesDraftCancellationContractsV1.cs`
    73–77; bu oturum doğruladı). Bu yüzden `Math.Max(Shipped, Loaded) = Loaded`. 6 t sevk + 4 t yük → taban 10; 8 t'ye
    dönüş 422 below_floor ile reddediliyor. Açık varsayım: talimat verilmiş ama yüklenmemiş miktar taban sayılmıyor;
    Lojistik tarafında sınanmalı.
- Yazılmış testler "geçti" değildir.

### 9.2 B ve Finance

- **Düzeltme (`hazirlik/20` §12.7 "bulunamadı" notu yanlıştı):** `GuardedManualBankPaymentService` tren 7040b66c'de
  vardır, `src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure/` altında:
  `ManualBankPaymentService.ApprovalSafety.cs` satır 56 sınıf, 61 ApproveAsync, 150–153 devretme;
  `FinanceModuleExtensions.cs` 172 kayıt, 547–575 fabrika, 574 sarmalayıcı dönüşü;
  `Persistence/FinanceDbContext.cs` 3058+ izinli alanlar. Sınıf yeniden yazılmaz.
- **Gönderim komutunun yolu (dosya listesi; bugün yalnız taslak, onay ve kayıt uçları var, gönderim komutu yok):**
  1. Sözleşme: `Finance.Contracts/ManualBankPaymentV1.cs`
  2. Çekirdek: `Finance.Infrastructure/ManualBankPaymentService.cs`
  3. Sarmalayıcı: `ManualBankPaymentService.ApprovalSafety.cs` (bugün yalnız Approve sarılı)
  4. Yazma bekçisi: `Persistence/FinanceDbContext.cs` izinli alan listesi
  5. Denetim: çekirdekteki audit yazımı (`IAuditTransactionWriterV1`)
  6. Kalıcı olay: Finance olay sözleşmesi ve outbox
  7. Work: `WorkInbox/FinanceManualBankPaymentWorkInboxSourceV1.cs` (+ `.Decision.cs`),
     `GoymenERP.Api/WorkRuntime/WorkDecisionHostV1.ManualBankPayment.cs`
  Uç: `GoymenERP.Api/Endpoints/FinanceEndpoints.cs` 1545+ (POST oluşturma, /approval, /record).
  Hazırlama ve karar izinleri ayrıdır (`FinanceAction.ApproveManualBankPayment` bugün var; hazırlama izni ayrı
  adlandırılır). Mevcut Draft kayıtlarına geriye dönük bayrak yok.
- §12.7 şema / migration / THROW / ortak kayıt / ön yüz / test koşumu taslağı **onaylı değildir**.
- Tren içeriği: #1441 açık ve birleşmemiş, içeriği trende yok (trende ExpensePaymentRejection adı geçen 3 dosya var; bu
  #1441'in tablosu değildir, ayrıca doğrulanır). B'nin olay/outbox ve baskı parçaları (`4fcfa726`) trende yok.
- Kapasite: #1470 → #1479 → #1485 → #1492 zinciri Finans oturumunda; #1492 kapasiteye dahil. #1492 ayrı kanıt ister:
  tedarikçi borcu kapanır, borç karta geçer, aynı anda yeni kasa/banka hareketi oluşmaz.
- Finans'ın koşullu kabulü (`hazirlik/20` §12.7): DBS-2 veya KK-2 ekranlarından biri UX'e geçer ya da gönderim işi 25
  Aralık sonrasına kalır. Koşul çözülmeden iş başlamış sayılmaz; yazma onayı yoktur.
- Ekran devri seçenekleri (kapasite bir kez sayılır):
  - **Seçenek 1 — DBS-2 ya da KK-2 ekranı UX'e:** UX'in 25 Aralık'a kadarki kapasitesi AG-179 + AG-181 (dört hat) ve #1469
    zinciriyle dolu; ek ekran ancak AG-181'den sonra, 24–25 Aralık'ta başlayabilir. Etki: boyama formu gecikirse BOYAMA
    hattı kapalı kalır. Üretim formu yazarı Finans'a habersiz kaydırılmaz.
  - **Seçenek 2 — Gönderim işi 25 Aralık sonrasına:** Finans DBS/KK zincirinde kalır. Etki: 4 Ocak'ta bankadan giden ödemede
    "Kontrol ettim ve onaya gönder" geçişi ve ona bağlı otomatik dekont baskısı (B) kapalı kalır; mevcut taslak/onay/kayıt
    akışı sürer.
  Uygulama için gerekiyorsa tek kapsamlı karar talebi §10'dadır.
- B ucu `4fcfa726`: kaynakta altı test var, sonuç yok. Baskı kuralları aynı (K-05). B Finance geçişi yazmaz.

### 9.3 Stok–maliyet riskleri (değişmeyen)

- MRK-246: DeclareOutput'ta kütle kontrolü yok; kapanış yakalar. MRK-257: hurda fiyatı sürümlü, tanınmış maliyette sürüm
  görüntüsü yok. MRK-043 ve MRK-399 önceki gibi. AG-058-15/16/25 ayrı.
- Yeni: §7.2 — tahsis kimliksiz üretim çıkışında ayrılmış adet korunmuyor.
- AG-058-37 / ROL-D49 → D: görünüm amaçlı kurulum durumu ile ilk yönetici ataması ayrılır; AssignFirstAdmin verilmez.
  Hazırlayan sonradan yetkisini kaybederse bekleyen atamanın değerlendirilmesi ayrı karar sorusu olarak açık kalır.
- MRK-246 örnekleri (110 → 10 düzeltme; tam ters → 100 kg iade → iptal), MRK-257 (37.500 TL / 41,6667 TL/kg korunur;
  bekleyende 37.400 / 41,5556), MRK-043 (980/1.020 kg) ve MRK-399 (100/80/20 kg'dan otomatik 800 TL kuralı çıkarılmaz)
  R10 metnindeki gibi izlenir. Maliyet kaynağının sahibi oturumu panoda yok; kapasitesi bildirilemedi.
- Codex O-5 R9 (`507943f124`): 16 P1, 22 P2, 6 öneri = 44; -34 ek kanıtlı; -35 öneri; -36 ve -37 P2; yeni P1 yok; 46 U +
  10 H. AG-058-13 = 25 eksik GET + 5 GET zorunluluk + 4 POST gerekçe = 34.
- 162 çift: 141 yeni, 21 belirsiz; 648–669 / 1.107, kalan 438–459; 669 kesin yazılmaz. O-5'e görev yok.
- AG-007 önceliği ve ilk 15 P0 listesi sürer. MRK-057 (AG-178, R8), MRK-181 (H sayım, R9) ve MRK-255 (H koordinatör, G üç
  dosya, R9) koşullu açıldı. AG-177/MRK-161 15'in dışında.

## 10. Karar istekleri (en çok üç) — R11'de cevaplandı

> **R11 (20 Aralık, Sinan):** 1 → H izni `CurrentFreePositionAsync` adet korumasına genişledi; 2 (düzeltilmiş soru) →
> yetişmezse BORU/PROFİL'in tamamı kapalı, sınırlı açılış yok; 3 → seçenek 1. Ayrıntı `KARARLAR.md` dokuzuncu set ve
> `hazirlik/22`.

1. **Tahsis kimliksiz çıkışta adet koruması (§7.2):** H'nin izni `CurrentFreePositionAsync` içindeki tek adet kontrolüne ve
   doğrudan testlerine genişlesin mi?
2. **BORU/PROFİL geri dönüşü (§6.4):** H TUB-004'e 25 Aralık'a kadar yetişmezse, hat 4 Ocak'ta yalnız 3 haneli birim kg'lı
   ürünlerle mi açılsın, yoksa tamamen kapalı mı kalsın?
3. **Banka ödemesi gönderim işi (§9.2):** Seçenek 1 (DBS-2 ya da KK-2 ekranı AG-181'den sonra UX'e; boyama formu riski)
   mi, Seçenek 2 (gönderim ve otomatik dekont baskısı 25 Aralık sonrasına; 4 Ocak'ta kapalı) mı?

Karar istenmeyen bildirim: DİLME revizyonunda sunucu spec'i korur (RevisePlanRequestV1'de spec yok). AG-179 ekranı
revizyonda net eni salt okunur gösterir; ek sunucu yolu (Manufacturing revizyon isteği + doğrulama) bugün yazarsızdır ve
4 Ocak'ta revizyonla net en değiştirme kapalı kalır.

## 11. Çalıştırma talebi ve O-8

- `hazirlik/20` §8.2 talebi: gerçek bağlama ve güncel aday belli olunca yenilenir (A `e3579d35`, B `4fcfa726`). Koşum
  başlatılmadı. Silme engeli aşılmadı; oturum sonu temizlik doğrulanmış temizlik sayılmaz.
- O-8 açıkları `hazirlik/09` ve `hazirlik/14`'teki gibi izlenir; yeni kanıt yok.
