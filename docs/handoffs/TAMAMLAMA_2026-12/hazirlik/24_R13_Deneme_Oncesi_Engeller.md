# R13 — geçici deneme öncesi kaynak engelleri, Finans yazarı, kuyruk (20 Aralık 2026)

Kaynak: Sinan'ın R13 talimatı (doğrudan; 20 Ara ~09.20 UTC). R13 yeni karar vermez. R12'nin üç kararı geçerli.
Bu dosya tek R13 kaydıdır; R13 tekrar gelirse yalnız fark eklenir.

Okuma anı 20 Ara 09.22 UTC (12.22 TR):

| Uç | SHA |
|---|---|
| main | `e0917ca4db55dbd1796c0c48115b00602cb51dc6` |
| claude/tren-13 | `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` |
| Doküman dalı (R13 öncesi) | `42b7dde37465…` (R13 metnindeki 6bfa12f8'den sonra Finans eki) |
| A | `fe2cc35b564a990a58f92aac4d08292d3c7291b4` |
| B | `4fcfa7263eddc30565e7b012856fe223e252f650` |
| UX (AG-179+181) | `1483e060b338fe3ed9691efab62466fac070fe6e` |
| #1492 `claude/fns-d201-card-payable` | `3529ddc722d6…` |
| #1494 `claude/fns-d201-dbs-screen` | `7346a6085868…` |
| #1495 `claude/fns-d201-card-screen` | `63d310982105…` |

Açık PR: 51 (47 taslak). R13'teki 49/45'ten sonra #1495 (KK-2) ve #1496 (`claude/fns-d201-card-fx`) açıldı.

## 1. Açılış öncesi karar (orkestrasyon, R12 sınırında)

**PR-2 açılmaz (R12 durma kuralı).** Kaynak, PR-2'nin hedefe ulaşması için R12 kapsamı dışında elle incelenmesi
gereken kayıt ve test değişiklikleri gerektiğini gösteriyor (§2.2–2.4). R13 bu durumda durmayı öngörüyor.

**PR-1 için PR açılmaz; dal yayımlanabilir ve incelenebilir.** CI'da `sql-regression` (A/B/C) dışındaki bütün içerik
işleri `needs: sql-regression` ile ona bağlı (`backend-build`, `backend-test-group`, `relational-*`, `contract-drift`,
`frontend-*`). Yalnız `recovery-surface-inventory` ve `release-manifest` bağımsız başlıyor. PR-1 açılırsa `sql-regression`
keşif adımında beş eksik ad yüzünden durur; mimari işler hiç başlamaz. Yani PR-1'in tek otomatik koşusu kendi iki kaydını
ölçmez, bilinen üç kırmızıyı tekrar gösterir. Hak boşa harcanmasın diye PR-1'in açılış hakkı kullanılmadan bekletilir.
- R12'nin izin verdiği kısım sürer: 21.00 UTC'den sonra yazar temiz tren tabanından dalı yayımlar, tam SHA'yı bildirir,
  iki bağımsız tam K3 inceleme o SHA'ya yapılır. Dal yayımlamak hiçbir iş akışını tetiklemiyor (`ci.yml` push yalnız
  `main`; diğer iş akışları `pull_request`/`main`/elle).
- Harcanan PR hakkı: **0 / 2**. Yerelde izinsiz koşturulan mimari testi kanıt değildir ve hak tüketmez (`hazirlik/23` §7).
- Bu bekletme Sinan'ın R12 kararını geri almaz; Sinan PR-1'in yine de açılmasını isterse açılır.

## 2. Kaynakta doğrulanan engeller (tren 7040b66c, salt okuma; hiçbiri koşu sonucu değildir)

### 2.1 SQL keşfi (ilk engel)
- `verify_rcsi_relational_acceptance.py` 255–272: keşfedilen ad kümesi `BROAD_EXPECTED_TESTS` ile birebir aynı olmalı;
  1129–1159: regresyon modu da aynı keşif kontrolünü kullanır.
- `finance.txt`: 33 yorum satırı, 577 tekil ve sıralı ad. Beş RecordFirst adının hiçbiri listede değil; kaynakta her biri
  bir kez var. Beş ad eklenince Finans 582, toplam 3.131 ad (3.168 → 3.173 beklenen çalıştırma R13 sayımıdır; bu turda
  çoklu vaka sayımı yeniden yapılmadı).

### 2.2 SQL-B beklenen tablo kümesi (ikinci engel)
- Migration `20261215110653` satır 26–28 `finance.ExpensePaymentRejections` tablosunu ekliyor.
- `FinanceBankAccountSqlServerRelationalAcceptanceTests.cs` ve `FinanceDraftSqlServerRelationalAcceptanceTests.cs` sabit
  metinleri 87 ad içeriyor; `ExpensePaymentRejections` yok. Testler `MigrateAsync` sonrası `sys.tables` ile tam eşitlik
  arıyor (`Run.StartAsync`).
- `A_proposal_is_not_usable_until_another_user_approves_it_once_and_moves_no_money` regresyon manifestinde
  (`sql-regression-46323558374.json`) 1 kez var; `A_draft_is_saved_reopened…` manifestte 0 (yalnız tam envanterde).
- `SHARD_MODULES["B"]` finance'ı içeriyor. Beş ad eklense de SQL-B ilk tablo karşılaştırmasında durabilir. Bu **risk**dir,
  sonuç değil. SQL-B durursa ona bağlı işler (mimari dahil) başlamaz.
- Beklenen aday 88 ad (87 + ExpensePaymentRejections). #1441'deki 90 ad (CashExchangeBookValueReversals ve
  CashTransferDecisions dahil) bu tabana ait değil.

### 2.3 Mimari parmak izleri
`ComputeReviewedSourceFingerprint` (13271–13281: satır sonu normalleştirme, satır sonu boşluk kırpma, tek son satır,
UTF-8; `File.ReadAllText` BOM'u atar) ile tren dosyalarından ölçüldü:

| Kayıt yeri | Kaynak | Kayıtlı → ölçülen | Değiştiren |
|---|---|---|---|
| GuardTests ~1202 | FinanceDbContext.cs | f2c95a6f → defdb5c9 | #1445 (70b657cb) |
| GuardTests ~2658 | FinanceModuleExtensions.cs | 566b7e2e → 8c810af3 | #1445 |
| GuardTests ~2769 | ExpensePaymentService.cs | d390142e → 361fedc5 | #1445 |
| GuardTests ~3026 | Api/Ai/AiAskService.cs | 29c9e674 → b1612c8f | #1465 (507943f1, AI-D87) |
| TypedCallsTests ~102 | DecisionLookupAiTool.cs | b931692a → 1752fe0a | a172708e (AI-D78), #1465 ile trende |
| TypedCallsTests ~107 | ReleaseKnowledgeLookupAiTool.cs | f7dc2517 → 24504b07 | aynı |
| GuardTests 384–418 | relational_inventory/finance.txt | 919ab6da (uyuyor) → +5 adla 258c22c9 | PR-2 içeriği |

- Migration özeti `234f732d` (BOM'suz metin) doğrulandı; ham dosya özeti farklı (87225192), kıyas metin üzerinden.
- Üç AI kaynağı #1445'e ait değil. a172708e ve 507943f1 main'de yok; main'in yeşil CI'sı bu farkları içermiyor.
- Altı fark altı CI hatası demek değildir; yetki ihlali veya güvenli davranış kanıtı da değildir. Her biri gerçek kaynak
  farkı, izinli çağrılar ve sahibiyle ayrı incelenmelidir. AI kaynak okuması O-7 ve K-01'i (AI kapalı) değiştirmez.

### 2.4 Recovery ve release
- `generate_recovery_surface_inventory.py` `REVIEWED_LIVE_SOURCE_SHA256` ham dosya özeti arıyor ve uyuşmazlıkta
  "Live recovery evidence blob drifted" hatası veriyor (2106–2112). Ölçülen: ExpensePaymentService.cs d390142e → 361fedc5,
  FinanceFinancialMovementOutboxV1.cs c0483f75 → eccc5ffc (ikisi de yalnız #1445'te değişti; main'deki outbox c0483f75).
- Sonuç: "zorunlu pin üretimi" bu iki elle incelenen girdi güncellenmeden çalışmayabilir. Hangi kontrolün (sayı mı blob mu)
  önce hata verdiği bu turda doğrulanmadı. 2.140 → 2.145 ve 460 → 461 mekanik beklenti; #1441'in 2.149 / 462 / 689318d1
  değerleri başka ağaca ait.

### 2.5 PR-2 dar kapsamda neyi ölçebilirdi
Yalnız: SQL keşfinin 3.131 adla geçmesi; SQL-A ve SQL-C regresyon sonuçları (B'nin durması muhtemel). Recovery/release
büyük olasılıkla blob kontrolünde durur; mimari, backend ve ilişkisel işler SQL-B'ye bağlı. Bu, R12'nin "içerik testlerine
ulaşma" hedefini karşılamıyor.

## 3. Tek öneri — kalıcı tren düzeltmesi (karar değil; Sinan onayı gerektirir)

Tek bir K3 "tren-13 taban borcu" adayı, temiz tren tabanından, ürün kodu değiştirmeden:

| # | Dosya | Değişiklik | Gerekçe | Yazar | İnceleme |
|---|---|---|---|---|---|
| 1 | `tools/relational_inventory/finance.txt` | Beş RecordFirst adı, sıralı | Keşif eşitliği | Tren oturumu | 2 bağımsız K3 |
| 2 | `FinanceBankAccountSqlServerRelationalAcceptanceTests.cs`, `FinanceDraftSqlServerRelationalAcceptanceTests.cs` | Beklenen tablo kümesine yalnız `ExpensePaymentRejections` (88) | #1445 migration'ı | #1441 yazarı | 2 bağımsız K3; migration/model ile ad ad kıyas |
| 3 | `PlatformTenantQueryFilterBypassGuardTests.cs` | R12'nin iki kaydı + FinanceDbContext, FinanceModuleExtensions, ExpensePaymentService özetleri + finance.txt özeti 258c22c9 | #1445 kaynakları | #1441 yazarı | 2 bağımsız K3; her kaynakta yeni API/sorgu yok kanıtı |
| 4 | `PlatformTenantQueryFilterBypassGuardTests.cs` (AiAskService), `…TypedCallsTests.cs` (iki AI aracı) | Üç AI özeti | #1465 / AI-D78 | #1465'in sahibi | Ayrı 2 bağımsız K3; `.Find` çağrılarının bellek içi katalog olduğu; AI'ı açmaz |
| 5 | `tools/generate_recovery_surface_inventory.py` `REVIEWED_LIVE_SOURCE_SHA256` | ExpensePaymentService 361fedc5…, outbox eccc5ffc… (tam değer incelemeyle) | #1445 kaynakları | Tren oturumu | 2 bağımsız K3; yöntem/olay kanıtı |
| 6 | Recovery/release pinleri | Üretici çıktısı (2.145 / 461 beklentisi) | GOV-D9 tren head üretimi | Tren oturumu | 5'ten sonra; mekanik |

- 3 ve 4 aynı dosyada: tek yazar sırası gerekir (önce 3, sonra 4 ya da tek yazar).
- Bu aday tren → main işleminin ön koşuludur; R10 işlem kurallarıyla ayrıca onaylanır. Geçici deneme yerine bu yol
  önerilir: aynı CI hakkı, hedefe ulaşan bir ağaçla kullanılır.

## 4. Kuyruk ve gerçek işlemler

- Tren ve main'de işlem **yok**. Kullanılan işlem onayı 0.
- Main CI 50543386778 tamamlandı, başarılı (R13 okuması). Sonuç yalnız e0917ca4 için geçerli. R12'deki "26 başarılı,
  3 sürüyor" eski bir anlık görüntüdür. Tren main'den 150 commit ileride.
- #1493, #1478/#1481, #1466/#1467 (O-7), #1450–1455 (O-4/F) koşulları R12'deki gibi.

## 5. Finans

- **Yazar:** DBS-2 ve KK-2'yi Finans oturumu yazdı. UX'e devredilecek somut fark yok; devir yapılmaz. UX'in boşalan
  süresi yeni kapsama taşınmaz, #1478'in iki entegrasyon satırı için ayrılmış kalır.
- #1494 açıklamasındaki "KK-2 … UX oturumu alamıyor (R10)" satırı eski; R11 karar 3 tek ekran devrine izin veriyordu, Finans
  iki ekranı da kendisi yazdı.
- #1494 (DBS-2) taslak, head 7346a608, taban `claude/fns-d201-card-payable` (#1492, head 3529ddc7). #1492'nin tabanı
  `claude/fns-d201-card-payment-item`. "Yalnız #1470 bekliyor" tahmini geçersiz.
- #1495 (KK-2) taslak, head 63d31098, taban #1494 dalı; #1494'ün bir commit ilerisinde, 27 dosya. #1496 kart döviz farkı
  dilimi (#1189 yorum 7876968218).
- CI: #1494 50560806173 ve #1492 50560802381 başarısız. İlk hatalar SQL A/B/C, recovery ve release (tren taban borcu);
  "Frontend…", "Backend…", "SQL Server relational acceptance" toplayıcı işler. #1495'in CI'sı (50565797389) da başarısız;
  yan iş akışları yeşil. Bu sonuçlar deneme haklarına bağlanmaz.
- #1492/#1469 ortak yolları: PartyLedgerService.cs, FinanceModuleExtensions.cs, PlatformTenantQueryFilterBypassGuardTests.cs,
  finance.txt. 51d366a5 → 3529ddc7 farkı yalnız `docs/delivery/ROL_YETKI_TASLAGI_v1.md` (R13 okuması; bu turda yeniden
  ölçülmedi). #1469 bitene kadar ikinci PartyLedgerService.cs yazarı yok.
- **Gönderim:** Finans koşullu kabul etti; sıra #1496 → gönderim; 25 Ara garanti değil, durum 23 Ara sabahı. Ekranlar
  "Kontrol ettim ve onaya gönder" geçişini kanıtlamaz; gönderim ve baskı doğrulanmamış. Baskı B'de; orijinal dekont kuralları
  değişmedi.

## 6. Satın alma (G, 22 Ara)

- **AG-177 / AG-058-11 payda önerisi (karar değil):** kabule bağlı, sürümü belli, önceden onaylı teslim dilimi varsa o
  dilimin kalanı; yoksa açık sipariş satırı kalanı. 10.000 kg siparişte onaylı ilk 4.000 kg tam gelirse sapma 0; dilim bağı
  yokken 4.000 kg gelirse %60 eksik. Takvim satırı tek başına onay kanıtı değil; fiilî kilodan geriye beklenti türetilmez;
  değişmiş/kullanılmış dilimin ikinci kez tüketilmesi incelenir.
- **#1093 / #1101 kaydı farkı:** Termin dilimleri #1101 ile 14 Kasım'da main'e girdi, trende de var. #1093 açık bir taslak
  (14 Kasım'dan beri güncellenmedi; başlığı AI-2a, ama 80 dosyası içinde Purchasing dosyaları da var). `PurchaseOrder.cs` ve
  `PurchaseAcceptanceParticipant.cs` #1093'te tabanına göre hâlâ farklı; trendeki içerikle de aynı değil. G.md ve AG-177
  bu yüzden iki dosyayı bekletiyor: #1101'in girmesi #1093'ün kendi farkını ortadan kaldırmıyor.
- **Yazma izni:** Bu iki dosya için G'nin yazma izni **yok**. Açılması, #1093'ün bu iki dosyadaki farkının #1101 ile
  karşılanıp karşılanmadığının ayrı incelemesine bağlı.
- G açılınca ALS-D81/D94, KLN-D45 ve ALS-D114/116/117 ayrımını göster; sapma ile kalan üstü fazla teslim ayrı kararlar;
  10.050 / 10.150 / 10.250 örneklerinde eşik ayardan okunur. Yeni kabul alanı, veri modeli veya yetki yok. F'nin #1451 devri
  ve O-4 sınırı sürer.

## 7. Satış, stok, üretim ve O-5 R12

- A fe2cc35b: bu turda kaynakta yeniden okunmadı (A'nın beyanı). 30 t / 18 t açığı ve AG-058-41 bu düzeltmeyle kapanmaz;
  ikisi ayrı K3 aday, kod/SQL izni yok. #1478 sonrası Sales bağlantısını yalnız UX yazar.
- AG-058-41'deki ret kodu işletme kararı değildir; teknik eşleme (409 `sales_remainder_blocked` ↔ Stok iç sebebi) olarak
  ele alınır. `hazirlik/23` §7'deki NEEDS-SINAN adaylığı bu kalem için geri çekildi.
- ApprovedPlanExcess: SAT-D112/D406/D417 asıl metinden okunacak; rakamlı ticari sonuç gösterilmeden karar istenmez.
- H sırası ve örnekleri değişmedi (22 MRK-181, 23 AG-180 + dar dilme, 24 AG-182, sonra AG-041 kalanı). Boyama AG-181
  örnekleri: 500 profil, 600 m², 26,40 L teorik, 28,04 L fiilî, 27,00 L düzeltme (+1,64 / +0,60 L).
- O-5 R12 eşlemesi (kaynak 507943f1; 878 işlem, 22 P1 + 33 P2 + 6 öneri = 61; aralık 878–1.041, kalan 66–229; 78 görevle
  toplanmaz):

| Kimlik | Sınıf | Eşleme | Not |
|---|---|---|---|
| AG-058-51 | P1 | F #1451 / O-4 | ImplementationAvailable main/trende false; gözlenmiş kesinti değil |
| AG-058-52 | P1 risk | F #1451 / O-4 risk kaydı | Satıcı/alıcı kimliği–hesap bağı; P/A, Q/A, P/B, eksik, yabancı |
| AG-058-53 | P1 | AG-031, G | 100 → 110 TL karma hizmet revizyonu Draft'a dönüyor |
| AG-058-54 | P2 | Finans (gönderimden ayrı) | Manuel banka ödemesi listesi ilk sayfa; DBS-2/KK-2 değil |
| AG-058-50 | P2 | G | Work'ün eski onaydan sonra Rejected 5'i kabulü; bağımsız ekran ayrı |
| AG-058-16 | — | H/G, MRK-255 sırası | 1.000 / 400 / 150 / 600 / 250 |
| AG-059-02 / -05 | — | Finans / Muhasebe | aynı tarih kesiti; 100 iki kez düşülmez |
| AG-058-13 | — | Platform | 105 aday (68 GET + 37 POST); kusur veya test sayısı değil |

Bu turda bu satırlar için bulgu bazında kaynak doğrulaması yapılmadı; sahiplere salt okuma olarak gider.

## 8. Sınırlar

Yerel test, derleme, tsc, lint, CI, SQL, migration, silme, baskı, rol, gerçek veri, canlı işlem yok. O-8 eksikleri,
MRK-246/257/043/399 ve mali müşavir kararı değişmedi. Hiçbir hat P0/P1 kapanışı, iki prova ve operatör kabulü olmadan
açılmaz.

## 9. Sonraki kanıt (20 Ara 09.26–09.48 UTC; oturum bildirimleri, onay değildir)

- **#1441 yazarı:** PR açmayacak. 21.02 UTC'de tren tabanı hâlâ 7040b66c ise yalnız iki kayıtlı dalı yayımlayıp tam SHA
  bildirecek; taban değiştiyse duracak.
- **Tren:** PR-2, geçici dal ve pin üretimi yok. ExpensePaymentRejections eksikliğini 19 Ara 19.19Z ölçümüyle doğruladı.
- **Finans:**
  - #1494 açıklaması düzeltildi; #1494/#1495/#1496 gövdelerine yazar/inceleyen/SHA tablosu eklendi (orkestrasyon okumadı).
  - **Gönderim engelde:** FNS-D118 ayrı "onaya gönder" adımı olmadığını kabul ediyor. `CK_ManualBankPayments_Status`
    (FinanceDbContext.cs:1508) yalnız Draft/Approved/Recorded'a izin veriyor. "Gönderildi" durumu ile gönderen ve zaman
    alanları migration ister. Finans #1189'a NEEDS-SINAN yazdı (yorum 7884479685, 09.48 UTC): A dar migration (eski
    taslaklar işaretlenmez, FNS-D118 güncellenir); B iş 25 Aralık sonrasına kalır. Karar gelene kadar gönderim kodu yok.
    Bu, R11 karar 3'teki "dener" hedefini bir şema kararına bağlıyor.
  - **Çelişki:** Finans, koordinatörün brifindeki "K3'te gerçek SQL kanıtı" şartına dayanarak kendi dallarında yerel
    derleme ve test koşturuyor (CI tetiklemiyor). R12 §8 ve R13 §7 "mevcut izinler dışında yerel test yok" diyor.
    Koordinatör brifinin Sinan izni olup olmadığı orkestrasyonca doğrulanmadı; Sinan'a soruldu.
  - Finans'ın dayanağı (09.49 UTC): AGENTS.md 31 Ağustos K3 merge kapısı ("gerçek SQL/browser/failure kanıtı") ve
    koordinatör brifi ("gerçek SQL kanıtı PR'da"). Çelişen kural GOV-D9 (testler yazılır, koşulmaz; tam test tren head'inde).
    Tarihli bir Sinan kararı veya #66/#1189 satırı gösterilmedi. Finans yeni yerel koşum başlatmıyor; çalışan koşum yok.
  - **Gönderim migration'ı:** #1189 yorum 7884498226 (09.49 UTC) SINAN-CEVAP olarak A'yı kaydediyor. Kayıt, koordinatör
    oturumunun aktardığı bir kart yanıtı; Sinan bunu orkestrasyona doğrudan vermedi. Paylaşılan hesap nedeniyle yazar
    kanıtlanamıyor. Bu yüzden KARARLAR'a işlenmedi ve Finans'a migration yazma sınırı orkestrasyonca açılmadı; Sinan'ın
    doğrudan teyidi istendi. Teyit gelirse sınır: tek dar Finance migration (yeni durum + gönderen/zaman), forward-fix
    Down, eski taslaklar işaretlenmez, Work kaynağı yalnız gönderilmiş kayıt, K3 iki bağımsız inceleme; R11 karar 3'teki
    baskı/rol/kanıtsız açılış dışlamaları sürer.
  - **Yerel test:** koordinatör, Sinan'a kartla sorduğunu ve "yerel test serbest" yanıtını #1189 yorum 7884524977'ye
    yazdığını bildirdi. Bildirilen kapsam: yalnız container içinde yerel build, unit ve gerçek SQL koşuları; GitHub Actions,
    main ve tren işlemleri dahil değil. Gönderim migration kaydıyla aynı durumda: aktarılan kart yanıtı, doğrudan teyit
    bekliyor; KARARLAR'a işlenmedi. Teyit edilirse R12 §8 / R13 §7'deki yerel test yasağı bu kapsamda kalkar.

**Düzeltme (20 Ara 10.35 UTC, R14):** §6'daki "#1093 iki dosyada kendi farkını taşıyor" gerekçesi yanlıştı. İki dosyanın
nesneleri #1093, #1101 ve #1101 main birleşiminde aynı; tren sonradan geliştirildi. #1093'ten taşınacak eski fark yok. Yazma
izni yine yok (R14 öneri 5 teyit bekliyor). Ayrıntı: `hazirlik/25` §7.
