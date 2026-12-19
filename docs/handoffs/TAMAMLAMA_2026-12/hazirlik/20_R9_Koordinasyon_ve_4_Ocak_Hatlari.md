# R9 — Koordinasyon, yetki izi ve 4 Ocak 2027 üretim hatları

Tarih: 20 Aralık 2026 (TR). Bu belge yürürlükteki O-2/O-9 doküman yetkisiyle yazıldı.
Kod okuması salt okunurdur. Bu turda derleme, test, model üretimi, kurulum ve silme yapılmadı.
Statik okuma "çalışır" kanıtı değildir.

Saat gösterimi: UTC / TR (UTC+3).

## 0. Sabit SHA'lar (bu turda yeniden okundu, `git ls-remote`)

| Ad | Tam SHA |
|---|---|
| main | `e0917ca4db55dbd1796c0c48115b00602cb51dc6` |
| tren-13 | `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` |
| A (claude/baglanti-talepler-20261220) | `95e8c1f1e190c3b230dc65770eaac4fed608055a` |
| B (claude/belge-yazdirma-20261220) | `b8bb526a9e334cdf5e6da2b8b247b149418fa3ff` |
| Doküman dalı (R8.1 sonu) | `0d6b0685e0cf1557d41dbe1aec14b5fabdd6e905` |

A ve B'nin uçları son bildirilen sürümle aynı; aradaki fark yok.

## 1. #1473 yetki izi

### 1.1 Karar (R9, Sinan)

- #1473'ün main'deki ve tren-13'teki mevcut içeriği korunur.
- Geri alma, tekrar birleştirme, otomatik birleştirme ve yeniden koşum yapılmaz.
- Koruma geçmiş işleme geriye dönük yetki vermez.
- **21 Aralık için planlanan #1473 birleştirme talebi (op-1) kapatıldı.** Karar çelişkisinin incelemesi ayrı açık kalır.

### 1.2 Zaman çizelgesi

| Olay | Kayıt | UTC | TR |
|---|---|---|---|
| Acil doğrudan main seçimi | Issue #1189 yorum 7872477426 | 19 Ara 18.29.29 | 19 Ara 21.29.29 |
| PR CI başladı (4 iş akışı) | run 50524569363 ve diğer üç run | 18.36.42 | 21.36.42 |
| SEC-REVIEW-A | review 6425698806, COMMENTED, head `d8345816` | 18.50.20 | 21.50.20 |
| SEC-REVIEW-B | review 6425850874, COMMENTED, head `d8345816` | 19.26.04 | 22.26.04 |
| Dondurma istisnası seçimi | yorum 7873315091 | 19.27.23 | 22.27.23 |
| R8 bu oturuma ulaştı | Bu oturumun kendi kaydı | 21.20.27 | 20 Ara 00.20.27 |
| PR CI son iş bitti | run 50524569363 | 21.42.18 | 00.42.18 |
| GitHub birleştirme | PR #1473, main `ca8e2c6c…` → `e0917ca4…` | 21.42.47 | 00.42.47 |
| main push CI başladı | run 50543386778 ve diğer üçü | 21.42.49 | 00.42.49 |
| Makbuz | yorum 7875220404 | 21.42.58 | 00.42.58 |
| tren-13 commit | `7040b66c` (author ve committer aynı) | 21.43.06 | 00.43.06 |
| tren-13 push | GitHub activity API, `507943f1` → `7040b66c` | 21.43.28 | 00.43.28 |
| R8 kaydı (doküman commit / push) | `0c5018bfc6…` | 21.45.36 / 21.45.38 | 00.45.36 / 00.45.38 |
| R8.1 bu oturuma ulaştı | Bu oturumun kendi kaydı | 21.47.23 | 00.47.23 |
| R9 bu oturuma ulaştı | Bu oturumun kendi kaydı | 22.12.54 | 01.12.54 |

Notlar:

- **R8'in ulaşma zamanı.** R8 bu oturuma birleştirmeden 22 dk 20 sn önce ulaştı. Bu oturum R8'deki "istisna yok" kararını birleştirmeden önce başka bir oturuma iletmedi. Gönderilen mesajların hiçbiri #1473 hakkında değildi. Birleştiren ve treni hizalayan oturumlara R8'in ulaşıp ulaşmadığı: **doğrulanamadı**. Bu oturum, onların içeriğine erişmedi.
- **Commit ve push zamanı.** tren-13 commit zamanı 00.43.06, push zamanı 00.43.28. Push, main birleştirmesinden 41 sn sonra.
- **Önceki notlar.** hazirlik/14 §5'teki "commit zamanı" değerleri geçerli. Bu tablo onlara push zamanını ve R8'in ulaşma zamanını ekler.

### 1.3 Yorumların kaynağı

Üç yorumun özellikleri aynı:

- `sinangym` hesabıyla, `claude` uygulaması üzerinden yazılmış;
- düzenlenmemiş (created = updated).

Kaynak ayrımı:

| Yorum | İçerik türü | Ayrım |
|---|---|---|
| 7872477426 | "SINAN-CEVAP (AskUserQuestion kartı)" | Bir oturumun aktardığı metindir; asıl kullanıcı cevabının kaydı o oturumdadır. Bu oturumdan doğrulanamadı. Soru ve seçilen "Doğrudan main'e, acil" seçeneği main hakkındadır. "tren-13 sonra mekanik merge ile hizalanır" cümlesinin seçenek metninin parçası mı, oturumun eki mi olduğu ayırt edilemiyor. |
| 7873315091 | "SINAN-CEVAP (AskUserQuestion kartı)" | Soru main birleştirme zamanı hakkındadır: "Ne zaman main'e girsin?". Seçilen cevap: "Testler bitince hemen", tek seferlik istisna. Tren yazımından söz etmez. |
| 7875220404 | MERGE-MAKBUZU | Birleştiren oturumun beyanı. "Sonraki adım: tren-13 mekanik merge (tren oturumu)" der; bir yetki kaynağı göstermez. |

**Ayrı tren yazma dayanağı:** Bu üç kayıtta ayrı bir kullanıcı tren yazma onayı yok. Sürekli kurallar (GOV-D7/GOV-D8: tren dalına mekanik merge) bu işlemi kapsıyor olabilir. Bunu karar sahibinin yorumuna bırakıyorum; bu belgede yetkili sayılmadı.

**Main sonrası kontroller:** Tren push edildiğinde (21.43.28) main push CI'ı (50543386778) sürüyordu. Bu belgenin yazıldığı saatte (~22.30 UTC) hâlâ `in_progress`: 5 işten 3'ü başarılı, 2'si sürüyor. Diğer üç main iş akışı 21.43.12–21.51.53 arasında başarıyla bitti. **Main sonrası kontrollerin bitmesi beklenmeden tren yazıldı.** Tren SHA'sı `7040b66c` üzerinde hiç check-run yok (0).

**İçerik:** Tren deltası yalnız iki ön yüz paket dosyasıdır: `src/frontend/goymen-erp-web/package.json` ve `package-lock.json`. İki dosyanın blob'u main ile aynı. Tren deltası (`507943f1..7040b66c`), main deltasıyla (`ca8e2c6c..e0917ca4`) bayt olarak aynı.

### 1.4 "35/35" uzlaştırması

| Kayıt | İş | Sonuç | Koşu denemesi |
|---|---|---|---|
| CI 50524569363 (pull_request) | 32 (sayfa 1 = 32, sayfa 2 = 0, `filter=all`) | 32 success | 1 |
| UI catalog golden 50524569365 | 1 | success | 1 |
| Cari C006 50524569374 | 1 | success | 1 |
| C-01 real-browser E2E 50524569404 | 1 | success | 1 |
| **Head `d8345816` check-run toplamı** | **35** (sayfa 2 boş) | **35 success** | — |
| main push: CI 50543386778 | 5 (sürüyor) | 3 success, 2 in_progress | — |
| main push: diğer üç iş akışı | 3 | 3 success | — |
| main `e0917ca4` check-run toplamı (okuma anı) | 8 | 6 success, 2 sonuçsuz | — |
| tren `7040b66c` | 0 | koşu yok | — |

- Makbuzun "35 check-run'ın hepsi success" beyanı PR head'i için doğru: iki sayfa okundu, atlanan, iptal edilen ya da yeniden denenen iş yok.
- Main ve tren için başarılı sonuç yok. Devam eden iş başarılı sayılmadı.

### 1.5 İnceleme

- İki inceleme de `sinangym` hesabından **COMMENTED** durumunda; resmî APPROVED sayısı 0. Gövdelerde "SEC-REVIEW-A/B APPROVE" yazıyor.
- **Bağımsız inceleme oturumu kanıtı:** Bu oturumun görebildiği oturum listesinde (iki sayfa, yalnız başlıklar) #1473'e ait bir inceleme oturumu görünmedi. Liste tamamlanmadı (`has_more`). İçeriğe erişilmedi. Bağımsızlık **doğrulanamadı**.

### 1.6 İşlem izleme tablosu

R9'dan itibaren her main/tren işlemi için şu alanlar tutulur:

- işlem
- kaynak tam SHA
- hedef tam SHA
- kapsam
- karar kaynağı
- zaman (UTC/TR)
- uygulayacak tek oturum
- kullanım durumu

Çelişkide yalnız o işlem bekler. GOV-D21 diğer işler için sürer; dondurmanın bitişi kendiliğinden işlem başlatmaz. O-6 ile main ve tren yazımı için yeni onay yok.

| # | İşlem | Kaynak → hedef | Kapsam | Karar kaynağı | Tek oturum | Durum |
|---|---|---|---|---|---|---|
| op-1 | #1473 main birleştirme talebi (21 Ara) | `d8345816` → main | vite | R9 | Orkestrasyon | **Kapatıldı** (başka oturum 00.42.47'de birleştirdi; içerik korunuyor) |
| op-2 | tren-13 hizalama | `507943f1` → `7040b66c` | 2 paket dosyası | Belirsiz (bkz. 1.3) | tren oturumu (beyan) | Korunuyor; yetki incelemesi açık |
| op-3 | #1488, #1441 → #1440 → #1466/#1467 tren girişleri; tren → main | — | — | Diğer oturumların takvimi (bu oturumun kararı değil) | tren oturumu | Bilgi; R9 yeni onay vermez |

**Bildirimler (iç devir kanalı, 20 Ara ~01.20 TR).** Mükerrer işlem yapılmaması ve çelişkinin tek noktada toplanması şu oturumlara yazıldı: S-1…S-9 koordinatörü, tren oturumu, A, B, Finans (FX/DBS/kart). GitHub yorumu yazılmadı.

## 2. A — bağlantı, sevk ve revizyon

**Talimat iletildi:** C9 A seçeneği, kısmi bağlı satır kuralı, 20→22 kuralı, iki kaynak kontrolü ve migration'a dokunmama. A'nın yeni sürümü gelince yeniden sabitlenecek.

### 2.1 WithRevisionRequestFit (A @ `95e8c1f1`, salt okunur)

- **Çağrı:** `SalesDraftService.cs`:1072 → `RequireRevisionRequestFitAsync`.
- **Erken dönüş:** `SalesDraftService.RevisionRequestFit.cs`:35–41, `revisionShipmentRequests is null || revisionDeterminations is null` olduğunda. Bağımlılıklar `ISalesShipmentRequestStore` ve `ISalesContractCommitmentStore`. Yalnız `WithRevisionRequestFit` (satır 25) bunları atar.
- **Bağlantı:** `SalesModuleExtensions.cs`:74 zinciri `WithRequestApprovalSafety…WithRemainderDecisionSafety` ile biter; `WithRevisionRequestFit` yok.
- **Depo kayıtları:** Yalnız `SalesContractCommitmentRegistration.cs`:23–24'te, `AddSalesContractCommitmentsAndShipmentRequests` içinde. Kaynakta bu yöntemi çağıran yok.
- **Sonuç: kontrol A, tren ve main'de üretim bileşiminde etkin değil.** Tren ve main'de dosya ve arayüzler hiç yok. Kapanış verilmez.

**Koordinatörün hazırladığı bağlantı ve senaryo (öneri; yazılmadı):**

- **Gereken bağlantı:** (1) Kompozisyonda `AddSalesContractCommitmentsAndShipmentRequests` çağrısı. (2) `SalesModuleExtensions.cs`:74 zincirine `.WithRevisionRequestFit(sp.GetRequiredService<ISalesShipmentRequestStore>(), sp.GetRequiredService<ISalesContractCommitmentStore>())` eklenmesi.
- **Dosya sahipliği:** İkisi de modül/kompozisyon kayıt dosyasıdır. A değiştirmez; tek yazar ve izin ayrı karardır (bkz. §11).
- **Senaryo — doğrudan bağlantı testi:** DI'dan çözülen `SalesDraftService`, onayda revizyon kontrolünü çalıştırmalı (sahte depo çağrı sayısı > 0). Çözülen hizmette iki bağımlılık null olmamalı.
- **Senaryo — davranış:**
  1. talebin altına düşen satır miktarı → ret;
  2. talepli satırın silinmesi → ret;
  3. kaynak okunamıyor → kapalı ret (503 ya da 409; kod A'nın belirleyeceği mevcut sözleşmeye göre);
  4. talepsiz revizyon → geçer.

### 2.2 Bağlı farklı sipariş sayısı (A @ `95e8c1f1`)

Sınırlar:

- `SalesContractCommitmentContractsV1.cs`:77 → `MaximumOrdersChecked = 200`.
- `ISalesOrderDeliveryReadPortV1.cs`:51 → `MaximumBatchSize = 100`. Aynı satır main ve trende de var.
- Port ve `LogisticsSalesOrderDeliveryReadPort.cs`:34–37, 100'ü aşan istekte `ArgumentOutOfRangeException` atar. Sayım `Distinct`'ten önce yapılır, ama çağıranlar zaten `Distinct` gönderiyor; aynı siparişin çok satırı bir sayılır.

Etki:

| Yer | Durum | 99 | 100 | 101 | 200 | 201 |
|---|---|---|---|---|---|---|
| Artış onayı `IncreaseApprovalFactsAsync` 243–244 (tek çağrı, yakalama ~250 → 318–320) | gruplama yok | geçer | geçer | **409 `sales_contract_increase_recheck_unavailable`** | 409 | 409 |
| Değişiklik `ChangeAsync` 507–510 (200 sınırı) | — | geçer | geçer | geçer | geçer | **503** |
| Kapanan payların bırakılması `ReleasesAsync` 624 (tek çağrı, `GuardedAsync` 882) | gruplama yok | geçer | geçer | **503** (101–200 kapalı sipariş) | 503 | 503 |
| Okuma ekranı `FiguresAsync` 719 | `Chunk(100)` doğru | — | — | — | — | — |

- **Durum:** Statik doğrulandı. Bu, AG-178'deki tek satırın 101. fiziksel tahsis sorunundan ayrıdır.
- **Beklenen düzeltme (A'nın kendi sınırında):** Çağrılar 100'lük gruplara bölünür ve bütün sonuçlar doğrulanır. Son gruptaki aşım gizlenmez. Herhangi bir grupta hata olursa kısmi onay ya da bırakma yapılmaz. Geçerli boş sevk listesi ile cevabın hiç dönmemesi ayrı ele alınır.

### 2.3 Migration notu

A, R8 derlemesinden (`a073e3ac`) sonra `20261220090000_AddContractCommitments.cs` dosyasına iki sütun ekledi: `CoveredByOrderRevision int NULL`, `CoveredByApprover nvarchar(128) NULL`.

- CHECK, `SalesDbContext.ContractAllocationRevisionFactsConstraint` sabitinden gelir; model ve migration aynı sabiti kullanır.
- Statik okumada model ile migration tutarlı.
- **Derlenmiş ve model üretilmiş kanıt yok.** R8'in toplu şema eşitliği bu SHA'yı ve ara Designer modellerini kapsamaz.

## 3. B — baskı ve banka ödemesi

**Talimat iletildi:**

- yalnız başarılı ve kalıcı "Kontrol ettim ve onaya gönder" olayı esas alınır;
- dekontsuz uyarılı gönderim korunur;
- bağlı ama doğrulanamayan belge varsa gönderilmez; eski sürümle onay verilmez;
- masraf ve tahsilata otomatik baskı eklenmez;
- altı örnek;
- `printing.documents.print-first` öneri olarak kalır.

### 3.1 Finance sorumlusu (R9 seçimi)

- **Seçilen:** mevcut Finans (FX/DBS/kart) oturumu, #1470 ve #1479'un yazarı. Seçim kaydedildi.
- **Sorumluluk kabulü:** bekleniyor. Kabul, kapasite, tam dosya/yöntem listesi, #1470 → #1479 sırası ve #1441/Work bağımlılığı bu oturumdan istendi.
- **Atamanın sınırı:** Atama yazma izni değildir.

**Bilinen çakışmalar (hazirlik/17):**

- `FinanceDbContext.cs`: #1102, #1109, #1441, #1470, #1479
- `FinanceEndpoints.cs`: #1102, #1109, #1377, #1440, #1441
- `WorkDecisionHostV1.cs`: #1441

#1102 ve #1109 bu dosyalarda da eski taslaktır; bkz. §4.

**Sınırlı onay önerisi (taslak, uygulanmadı).** Kabul gelince doldurulup Sinan'a tek onay olarak sunulacak:

1. **Yazar ve dal:** Finans (FX/DBS/kart) oturumu, kendi yeni dalı.
2. **Kapsam:** Banka ödeme gönderiminde dekont bağı doğrulaması, dekontsuz uyarı, onayda SHA/sahiplik/tarama yeniden doğrulaması, `submission-withdrawn` olayı.
3. **Dosyalar:** Kabulde verilen tam liste. Liste dışı dosya yok.
4. **Sıra:** #1470 ve #1479'un tren girişinden sonra. `FinanceDbContext.cs`/`FinanceEndpoints.cs` için tek yazar. #1441'in `WorkDecisionHostV1.cs` değişikliği bitmeden Work'e dokunulmaz.
5. **Yasaklar:** Yeni migration yok; gerekiyorsa ayrı onay. Çalıştırma izni yok. Codex yalnız inceleyici. K3: iki bağımsız inceleme ve gerçek SQL.

## 4. Eski taslaklar (#1093, #1099, #1102, #1109, #1155)

Kapatma, değiştirme ve birleştirme yok. Yöntem düzeyinde karşılaştırma tren `7040b66c` ile yapıldı.

| Taslak | Ortak taban | Değiştirdiği yöntemler | Trende durum |
|---|---|---|---|
| #1099 `1d17f101` | `584b2a86` | `InventoryEndpoints.cs`: yalnız `MapInventoryTransferEndpoints(endpoints);` kaydı (+1). Yeni dosyalar `InventoryEndpoints.Transfers.cs`, `InventoryTransferHostPorts.cs`. | **Trende zaten var** (`InventoryEndpoints.cs`:102, `.Transfers.cs`:44). Fiziksel tahsis GET'ine ve `TryReadPhysicalAllocationQuery`'ye dokunmuyor (tren 1078, 1485). **AG-178 için ayrık.** |
| #1093 `c8bbafa5` | `77a3f863` | `PurchaseOrder.SetLineDeliverySchedule`, `RequireReceivedPortionKept`, `MaximumScheduleSlices = 500`, teslim dilimi kayıtları; `PurchaseAcceptanceParticipant.StageAsync` içinde dilimlerle sürüm yeniden kurulumu; migration `AddPurchaseOrderLineDeliverySchedule` | **Trende #1101 (`a13a6e69`) ile girmiş.** Tren sonradan `RequireReceivedPortionKept`'i değiştirdi (`AcceptedQuantity + DefinitiveReturnQuantity`); taslak yeniden uygulanırsa geriye gider. |
| #1102 `470e916c`, #1109 `c2f19ea0`, #1155 `1bd4161c` (yığın 1155 → 1109 → 1102) | `77a3f863` | Üçünde patch-id aynı. `ConsumePlanAllocationAsync` imzası (+`issueSource`) ve yetersiz bakiye dalı (`InputIssueShortfall`). `ManufacturingApiV1.cs`: `ManufacturingStockShortfallViewV1`, `ManufacturingApiResult<T>.StockShortfall`, `RunAsync<T>` eşlemesi, `StockShortfallView` | **Trende #1201 (`9e6107ff`) ile girmiş** (tren `PlanAllocations.cs`:200, 231). Ortak kök SAT-D318 eksik bakiye açıklaması. `ReadCommercialContextAsync` ve dilme spec yöntemlerine dokunmuyor. |

Sonuç:

- Beş taslağın içeriği trende var. Bekleyen ikinci bir değişiklik taşımıyorlar.
- R9 kuralı (aynı yöntemde ikinci yazar yok) yine de uygulanır.

Oturum başına durum:

- **E (AG-178):** #1099 ayrık; R8 sınırında ilerleyebilir. Yalnız limiti yükseltmek yetmez: liste sayfasından bağımsız tekil çözüm ve tüm etkin seçimler erişilebilir olmalı.
- **G (AG-177):** #1093'ün termin dilimi planı, onaylı teslim partisine kesin bağ kurulmadan 4.000 kg kısmi teslimin paydası olarak kullanılmaz. "10.000 kg kalan, iki ayrı beklentide 4.000 kg gerçekleşme" sorusu açık. ALS-D114 (fazla teslim) ve KLN-D45 (kg sapması) ayrı korunur. Ön yüz F #1451 devrinden sonra.
- **H (AG-058-22):**
  - `ConsumePlanAllocationAsync` için ayrık düzenleme izni yok; yöntem bekletilir.
  - Önerilen tek sahipli sıra:
    1. H sayım onayını (`InventoryStore.StockCounts.cs`) R9 iznindeki gibi önce yapar.
    2. Üretim çıkışı (`ConsumePlanAllocationAsync`) için taslakların içeriği trende olduğundan H tek sahip olabilir; bu ayrı izin ister (bkz. §11, karar 2).
  - `ManufacturingApiV1.cs`'te taslakların yöntemleri ile AG-058-15 (`ReadCommercialContextAsync`) ve MRK-231 (dilme ayrıştırma) yöntemleri ayrık.

## 5. 4 Ocak 2027 üretim hatları

Teyitli hatlar: **DİLME (BANT), BORU/PROFİL, BOY KESME, BOYAMA.**

- Boyama ayrı bir hattır. Hattın kullanılması tüm boru ve profillerin boyanacağı anlamına gelmez.
- Soğuk hadde 4 Ocak listesinde yok; soğuk haddelenmiş malzeme kullanımı ayrı konudur.
- Hat teyidi AG-020, AG-042, değerleme, rol ve ekran açma kararlarının yerine geçmez.

Durum sözlüğü:

- **Statik bulgu:** tren `7040b66c` (= main) kodu okundu.
- **İncelenmedi:** bu turda okunmadı. "Açık yok" anlamına gelmez.

### 5.1 DİLME (BANT) — AG-058-27 / MRK-231 / P1

**hazirlik/19 düzeltmesi.** "Ekrandan net en girilemez, motor brüt eni kullanır, 4×310 sessizce onaylanabilir" yorumu yanlıştı. Kanıta göre:

- **Net en yokken:**
  - Spec varsa ve iki net en kaynağı boşsa motor `netUsableWidthMm` eksik der: `EngineInputs.cs`:33–39, `SlittingEngineV1.cs`:59, 74–77.
  - Onay kapısı `manufacturing_plan_parameters_unavailable` atar: `SlittingApproval.cs`:193–196. Bu kod 422 listesinde: `ManufacturingEndpoints.cs`:1592.
  - Rulonun net eni hep null: `SlittingApproval.cs`:62.
  - Brüt en yalnız hat süresinde (SLT-010) kullanılır: :144. Otomatik brüt geri dönüşü yok.
- **Tanım hiç yoksa:** Kapı erken döner (`SlittingApproval.cs`:102–105). Hesap Unavailable olur (`ProductionPlanCalculatorV1.cs`:261–263).
- **Ön yüz:** Oluşturma ve önizleme net en göndermez (`usePlanPreview.ts`:197–201; `PlanCreatePage.tsx`:588–628'de alan yok). Düzenleme saklı spec'i yalnız önizlemeye iletir (`PlanEditForm.tsx`:229).
- **Taslak:** Net ensiz saklanabilir (`ProductionPlan.cs`:1157–1162).
- **Onay ve tahsis:** Onay 422'ye düşer; tahsis onaydan sonra gelir (`ManufacturingPlanAllocationHost.cs`:49–63), yani tahsis 0.
- **Düzenleme:** Sunucu saklı spec'i korur (`RevisePlanRequestV1` spec taşımaz, `ManufacturingApiV1.cs`:90–93). Yeniden onayda kapı saklı spec ile çalışır (:850–856). `PlanSlittingSpecFixed` tanımlı ama hiçbir kod bunu atmıyor.
- **Gerçek açık:**
  1. Kullanıcı ekrandan net en giremiyor. Hesap ve onay tamamlanamıyor: plan 422'de kalır.
  2. Eksiklik ekranda "net en eksik" diye gösteriliyor mu, incelenmedi.
- **Kontrol örnekleri (net en girilebildiğinde):**
  - 1.250 mm brüt / 1.230 mm net: 4×250 = 1.000 sığar, 230 mm kalır.
  - 4×310 = 1.240 → 10 mm aşım, `engine_used_width_exceeds_net_width` → `manufacturing_plan_engine_refused` (422).
  - 3×410 = 1.230 tam sığar.
  - İkinci rulo 1.220 mm ise 1.230 mm net en kayıt ve revizyonda `PlanNetWidthExceedsParent` ile reddedilir (`ProductionPlan.cs`:1164–1167). Teknik görüntüsü olmayan eski rulo atlanır; bu bir açıktır.

### 5.2 BORU/PROFİL — AG-058-29 ve AG-058-34

- **MRK-234 / TUB-004:**
  - Plan birim kg'ı 4 hane kabul eder: `PlanProcessSpec.cs`:23, 46.
  - Motor 3 haneden fazlasını `engine_precision_exceeded` ile reddeder: `EngineInputs.cs`:10, 24–27; `TubeProfileEngineV1.cs`:60. Test kanıtı: `TubeProfileAndPaintingEngineTests.cs`:41–42.
  - **1,2345 × 3 bugün 3,704 vermez, ret verir.** Ara ya da sonuç yuvarlaması yok.
  - TUB-004 ayrıca hat hızına bağlı toplam adet ister (`ProductionPlanCalculatorV1.cs`:338–350).
  - Durum: **statik doğrulandı (P1).**
- **Paket standardı (AG-058-34 diğer kök; MRK-471, MRK-232):**
  - Ürün tarafında adet/paket standardı tablosu var (`ProductPackageStandardContractsV2.cs`).
  - Üretim bu tabloyu kullanmıyor. Operatörün girdiği `piecesPerPackage` onayda plan kaynağıyla yakalanıyor (`ProductionPlan.cs`:555, 957–959).
  - "Kart 20 önerir, operatör 18 seçer, 2 paket = 36" akışı yok.
  - Onaylı plan kaynağı ve 36 adet korunur, çünkü değer plan içeriğidir.
- **AG-020'den kalan gerçek karar:** Çift miktar ve satış birimi (adet/kg). Paket önerisinin ürün kartından gelip gelmeyeceği bu karara bağlı.

### 5.3 BOY KESME — AG-058-23 / MRK-235

- **Motor:** `engine_plan_exceeds_input_mass` (`CutToLengthEngineV1.cs`:114–119). 7×7,850 = 54,950 > 47,100 reddedilir; 6×7,850 = 47,100 tam sığar.
- **Onay:** Bu kontrol yalnız hesap/önizlemede var (`ProductionPlanCalculatorV1.cs`:311–313). **İlk onayda ve yeniden onayda uygulanmıyor**:
  - `ProductionPlan.Approve` 526–556 yalnız dilme kapısını ve vade kontrollerini çalıştırır;
  - `Reapprove` 699–714 da aynısını yapar.
  - Kayıt ve revizyonda da kütle kontrolü yok.
- **Sonuç:** Aşırı kesim planı onaylanır ve planlı girdi kg'ı **tahsis edilir.** Durum: **statik doğrulandı (P1).** Başka önkoşul reddi bu kontrolün kanıtı sayılmadı.

### 5.4 BOYAMA — 4 Ocak için ayrı kontrol

**Girdi kaynakları** (URT-D25: boya ürünü, tedarikçi ve renk seçimi sayısal girdilerden ayrıdır):

- **Plan içeriği** (`PlanProcessSpec.cs`:119–125): `packageCount`, `piecesPerPackage`, `profileLengthMm`, `perimeterMm`.
- **Settings profili** (`ManufacturingParameterProfilesV1.cs`:53–60): hat hızı (plan geçersiz kılabilir, `ProductionPlan.cs`:940–943), aynı anda geçen profil sayısı, film µm, katı madde oranı, fire katsayısı.
- **Teknik ürün bilgisi:** Yalnız kalınlık ve en verir; boya girdisi yok.
- **Diğer:** Ürün kartından ya da paket standardından boya girdisi bulunamadı.

**İlk seçim:**

- `PaintSelectionEditor.tsx`:47, 62 paket sayısı, paket içi adet, boy, birim kg ve çevreyi null başlatır.
- Editörde ve `PlanCreatePage.tsx`'te bu alanlar için giriş yok.
- **Durum (statik doğrulandı):** Operatör boya hesabını ekrandan tamamlayamaz. Kaynak başka bir yoldan gelmiyor: plan içeriği bu dört alanın tek kaynağı.

**Eksik girdi davranışı:**

- Hat hızı ya da aynı anda geçen profil sayısı yoksa `Run` hesaplanmaz (`PaintingEngineV1.cs`:65–73).
- Bu durumda yalnız süre değil, **adet (PNT-001), alan (PNT-005) ve litre (PNT-006) de belirsiz** kalır (`ProductionPlanCalculatorV1.cs`:357–360, 374).
- Matematiksel olarak adet = paket × paket içi adet hızdan bağımsızdır, alan da hızsız hesaplanabilir. Kod bunları hıza bağlıyor. Bu bağın kararın zorunlu tuttuğu sonuç mu, uygulama sırası mı olduğu karara göre ayrılmalı (bkz. MRK-400).

**Formül:**

- `alan × µm × fire / (katı × 1000)`, yuvarlama yok (`PaintingEngineV1.cs`:110–111).
- Sentetik kontrol: 10 × 50 × 6.000 mm = 500 profil, 3.000 m. Aynı anda 5 profil ve 20 m/dk ile hat geçişi 600 m, süre 30 dk.
- Çevre 200 mm → alan 600 m² → 600 × 20 × 1,10 / (0,50 × 1.000) = 26,40 L.

**Fiilî kayıt:**

- Boya kg dışı olgu olarak kaydedilir. Düzeltme `ReplacesFactId` ve gerekçeyle yapılır (`NonKgInputConsumptionV1.cs`:5–30).
- **Fiilî − teorik farkı (+1,64 L) hiçbir yerde hesaplanmıyor ya da gösterilmiyor.**
- Litre kg dengesine girmez (`MassBalance.cs`:30–31); maliyette not olarak kalır (`ProductionReceiptCostCalculatorV1.cs`:140, 460–461).

**Diğer:**

- Boyasız üründe boya sarfı doğmuyor (`ProductionPlanCalculatorV1.cs`:355, 380).
- Kodda sabit hız ya da katsayı yok.
- PNT-005, PNT-001…004'ün adet sonucuna bağımlı.

**İncelenmedi:**

- boya seçiminin sürümü;
- hazırlayan ve onaylayan ayrımı;
- düzeltme ve tekrar sonucu;
- maliyete giren ve dışarıda kalan tutarların gösterimi.

**P15 kayıtları:**

| Kayıt | Konu |
|---|---|
| MRK-232 | Boru, profil ve boya paket önerisi |
| MRK-249 | Kapanışta hurda ve kayıp oranı |
| MRK-258 | Boya, işçilik ve malzeme maliyeti |
| MRK-400 | Hız olmadan boru ve boya hesabı |
| MRK-424 | Denge ve gerçek maliyet |

Örnekler şirket politikasına dönüştürülmedi.

### 5.5 Dört hat × aşama durumu

| Aşama | DİLME | BORU/PROFİL | BOY KESME | BOYAMA |
|---|---|---|---|---|
| Plan | **Engel:** net en ekrandan girilemiyor → onay 422 | **Engel:** 4 haneli birim kg motorda ret; paket önerisi yok | Hesap çalışır | **Engel:** dört sayısal alan ekranda yok |
| Onay/emir | Kapı doğru reddediyor | Plan değeri yakalanıyor | **Engel:** aşırı kesim onaylanıp tahsis ediliyor | Hesap tamamlanmadan onay davranışı incelenmedi |
| Gerçekleşme | İncelenmedi | İncelenmedi | İncelenmedi | Fiilî litre kaydı var |
| Düzeltme | İncelenmedi | İncelenmedi | İncelenmedi | `ReplacesFactId` ile var |
| Kapanış | MRK-246/399 ortak (§6) | Ortak | Ortak | Ortak |
| Maliyet | MRK-257/399 ortak (§6) | Ortak | Ortak | Fark gösterimi yok; MRK-258 |
| Kullanıcı kabulü | Yok | Yok | Yok | Yok |

### 5.6 MRK-233 / AG-058-28 (soğuk hadde) — öneri

- **Sicildeki konu:** "Soğuk hadde planı için zorunlu fire girdisi". Silinmez, çözüldü sayılmaz.
- **Kapalı tutma yöntemi (öneri):**
  1. 4 Ocak kullanım talimatında ve kullanıcı kabul listesinde soğuk hadde plan türü "kullanılmaz" diye yazılır.
  2. Kod ya da ayarla seçim listesinden kaldırma yöntemi bu turda bulunamadı. Settings onaylı profil kataloğunda ColdRolling profil yuvası var (`ApprovedManufacturingProfileCatalog.cs`:76–77). Profilin tanımsız bırakılması planı "parametre yok" ile kapatabilir, ama bu doğrulanmadı ve kendiliğinden uygulanmadı.
- **Etki:** Yanlışlıkla soğuk hadde planı açılırsa fire girdisi zorunlu olmayabilir. Kullanım dışı olduğundan maliyet ve stok etkisi yok sayılabilir; prova bunu ölçmeli.
- **Sorumlu:** H.
- **Yeniden değerlendirme:** 31 Aralık dur/devam toplantısı.

## 6. Üretimde ortak açık işler

| Kimlik | Statik bulgu | Önerilen sahip |
|---|---|---|
| AG-058-30 / MRK-246 (P1) | `DeclareOutput` çekişe karşı kütle kontrolü yapmıyor (`ProductionOrder.cs`:477–513). 100 kg çekişte 110 kg proses kaybı kaydedilebilir; ancak kapanışta `HasOutputAboveInput` yakalar (:665–668). Telafi `ReverseOutput` ile yapılır (`OutputReversal.cs`:17–23): özgün çıktı kimliği, gerekçe, en fazla beyan kadar. Plan çıktı satırı olmayan beyanda telafi reddedilir; bu durum kapanış ve iptalin neden durduğunu açıklayabilir (doğrulanmadı). Önkontrol ile telafi ayrı. İki senaryo (110 → 10 düzeltme; tam ters kayıt + 100 kg iade + iptal) yazılmadı. | H (üretim sahibi); AG-041'den sonra, ayrı izinle |
| AG-058-31 / MRK-257 (P1) | Aylık hurda fiyatı sürümlü (`MonthlyScrapPrice.cs`:84–94). Tanınmış emir maliyetinde fiyat sürümü görüntüsü bulunamadı. 37.500 TL / 41,6667 TL/kg korunması kanıtlanamadı. | Maliyet sahibi (mevcut maliyet oturumu belirlenmeli; panoda yok) |
| AG-058-24 / MRK-043 | Bu turda yeni okuma yok. Yeniden açma ekranı kapalı; dönem kontrolü açık. | H |
| AG-058-32 / MRK-399 | Kütle dengesi ile parasal devir ayrı kararlar. 800 TL kural yapılmadı; P15'in 4.320 TL örneği korunur. İşletme ve mali müşavir kararı bekler. MRK-259 (erken ERW sarfı) ayrı. | Karar: Sinan + mali müşavir; uygulama sonra |
| AG-058-33 | Yalnız paket onay yetkisi olan kullanıcının ürün kartı ve Work yolu bu turda okunmadı. Yönetim yetkisi çözüm değildir. | D (platform/yetki) incelemesi; kod yok |

## 7. Devirde düzeltilen kayıtlar

### 7.1 KLN-D113 TK-3

- Kaynak: `SINAN_KARARLARI_2026-11-16_DALGA5_EK24.md`:105, 118. "Fason ortak tartı paylaştırmasında teorik kg kaynağı Lojistik `LoadedKgAtWeighing`; okunamazsa paylaştırma yapılmaz." Kod buna uyuyor (`SalesSubcontractDeliveryWeighingHost.cs`:45–52).
- **hazirlik/19'daki "tanım sorusu" ve 3. karar sorusu geri çekildi.**
- Örnekler:
  - Yükleme payı 610/390, net 1.010 kg → SAT-D402 ile 616/394.
  - Yükleme payı 600/400 → 606/404.
  - Okunamayan pay → dağıtma yok.
  - Normal araç tartısında SAT-D388 ayrı.
  - MRK-407: 100,500 kg eşit üç pay → fason 34 + 34 + 33; normal ölçüm 33,500 × 3.
  - Kesin belge payları yeniden dağıtılmaz.
- Bu sonuç AG-058-25'i kapatmaz.

### 7.2 AG-058-17 (tavan ve bant)

- **Tavanın kaynağı:** `SalesOrderLineLoadingLimitV1` (`ISalesOrderLineReferencePortV1.cs`:126–150). Kaynak: satır geçersiz kılması, sürümlü Settings ürün grubu varsayılanı (OPEN-004) ya da profil yoksa onaylı sipariş miktarı (`ApprovedOrderQuantity`, karar 5917438293 7B). Yeniden onayda SAT-D104/D111 sevk tavanı kullanılır.
- **Profil yoksa:** Tavan sipariş miktarıdır. İlk aşım bile gerçekleşmede 213–238'de 409 olur ve talep kapısına (73) ulaşmaz. **Bu yapılandırmada bulgu geçerli.**
- **Profil %3 blok sınırını veriyorsa:** %2 aşım talebe ulaşır. Sonuç Settings değerine bağlı (OPEN-004 kapanmadı).
- A'nın bağlantı artışıyla birleştirilmedi.

### 7.3 Diğer eşlemeler (değişmedi)

- AG-058-18 → MRK-205 (sevk öncesi stok)
- AG-058-19 → MRK-208 (ayar sağlayıcısı)
- AG-058-20 → MRK-206 (tek araç tartısı)
- 1.000 kg baz ve örnek %0,5 sınırında karşılıksız 4,999 kg ile 5 kg farklı dallardır. Sonraki stok hareketi önceki kararı değiştirmez.
- AG-058-21 (V1/V2 adayı) ve AG-058-26 (kapalı fason ekranı) ayrı izlenir.

### 7.4 Codex O-5 R8 sayıları

Kaynak yalnız `507943f12443005ab258921eb249856eb6a6723d`. Sayılar Codex'in kendi raporundan alındı; yeniden sayılmadı.

| Kalem | Değer |
|---|---|
| İncelenen | 369 + 138 = 507 / 1.107 (kalan 600) |
| Yöntem | 240 GET, 257 POST, 9 PUT, 1 PATCH |
| 507 içinde | 31 U + 9 H; 19 tekrar eklenmez |
| Teknik kimlik | 16 P1 + 20 P2 + 5 öneri = 41 |
| Envanter sayımı | Üretim 49/49, stok 90/90 |
| Boş kimlik | İlk boş görünen AG-058-35 Codex'e bırakıldı |

Tarihsel inceleme ile güncel kod kontrolü ayrı sütunlardadır: hazirlik/19 ve bu belgenin §5–§6'sı güncel kod sütunudur.

### 7.5 AG-058-13

26 GET adayı (aday sayısıdır, doğrulanmış uç değildir):

| Kaynak | Adet | İçerik |
|---|---|---|
| R6 | 6 GET | etiket kodu, etiket araması, kabul partileri, onay takibi, belge listesi, bağlantı adayları |
| R7 | 11 GET | — |
| R8 | 7 | eksik parametre grubu |
| R8 | 2 | zorunluluk farkı |

- Dört POST gerekçe (reason) farkı ayrı tutulur.
- Codex yöntem ve tam yol üzerinden doğrulayana kadar aday sayısı olarak kalır.
- OpenAPI ve pin elle değiştirilmez.

### 7.6 Sayım ayrımları

- 74 zorunlu görev, 70 kabul maddesi, 81 P15 P0 ve teknik sicil ayrı tutulur.
- İlk sahipsiz 15 P0'dan R8'de yalnız MRK-057'ye (AG-178 üzerinden) uygulama izni verildi. AG-177 / MRK-161 bu 15'in dışında.
- MRK-246, 257, 232 ve 471 P15'in geniş sicilindeki kayıtlardır; 81 P0 tablosuna eklenmedi.
- Kısmi yazım izni bütün kabulü kapatmaz.

**Yeni zorunlu kart adayları (öneri; açılmadı):**

| Aday | Karşılık | Kapsam | Tek sahip | Süre etkisi |
|---|---|---|---|---|
| Net en girişi (MRK-231) | Kart yok; AG-041 değil | Plan oluşturma/düzenleme ekranında net en alanı ve eksiklik gösterimi (ön yüz) | Claude ön yüz şeridi (mevcut UX/menü oturumu) | 1 gün; kesime sığabilir |
| Boy kesme onay kontrolü (MRK-235) | Kart yok | `ProductionPlan.Approve`/`Reapprove` içinde motor reddi | H | Dar K3; AG-041'le yarışır |
| Boya sayısal girdileri ve fark gösterimi | Kart yok | Dört alan + fiilî − teorik farkı | Ön yüz + H | 4 Ocak'a sığması belirsiz |
| TUB-004 hassasiyet | Kart yok | 4 hane birim kg, 3 hane sonuç | H | Dar; formül K3 |

Boş kimlikler AG-179 ve sonrası. Sinan seçmeden atanmaz.

## 8. Doğrulama durumu ve sonraki çalıştırma talebi (taslak)

### 8.1 Mevcut doğrulama (değişmedi)

- R8 tek kullanımlık izni bitti. Sonuçlar taban `507943f124…`, A `a073e3ac34…` ve B `584da96ce5…` üçlüsüne aittir.
- Geçen: Sales 29, Finance 10 ve Vitest 27; toplam 66 vaka.
- Printing.UnitTests CS0246 nedeniyle başlamadı.
- R7'nin 63/64 sonucu yeni sürüme taşınmaz.
- İlk geçersiz ağ yalıtımı denemesi ve R7 belirsizliği hazirlik/15 ve 18'de kayıtlı.

Bu doğrulamada olmayanlar:

- A'nın `CoveredBy*` sütunları ve CHECK kuralı;
- B'nin Metadata importu ve yeni baskı komutu;
- yeni tren.

Toplu şema eşitliği, iki A migration'ının ara Designer modellerini kanıtlamaz.

### 8.2 Sonraki tek çalıştırma talebi (taslak; onay istenmedi)

A'nın iki kaynak kontrolü ve B'nin değişiklikleri değerlendirildikten sonra tek, sabit aday için sunulacak.

- **Ağaçlar:** tren `7040b66c…` (ya da o anki tam SHA), A ve B'nin o anki tam SHA'ları. Birleşik ağaç = tren + A + B. Geçici kopya farkı (bağlantı yaması) ayrı diff olarak kaydedilir.
- **Bağlantılar:** Gerçek kompozisyon ile geçici yama ayrılır. `WithRevisionRequestFit` ve `AddSalesContractCommitmentsAndShipmentRequests` bağlantısı kalıcı yazar kararı yoksa yalnız geçici kopyada ve "geçici" etiketiyle kurulur.
- **Kontroller:**
  - yeni sütun ve CHECK için çevrimdışı model farkı;
  - her A migration'ı için ara model (Designer) üretimi; üretilemiyorsa "doğrulanamadı";
  - tüm Printing birim testleri;
  - hedefli Sales (SalesContractCommitment*, RevisionRequestFit*, sipariş sayısı 99/100/101/200/201) ve Finance testleri;
  - `tsc -b` ve Vitest.
- **Ortam:**
  - ilk andan temiz, artımsız ve kimlik bilgisiz tek kullanımlık hesap;
  - `env -i`;
  - özel NuGet ve npm önbelleği;
  - `-nodeReuse:false`, `MSBUILDDISABLENODEREUSE=1`, `DOTNET_CLI_USE_MSBUILD_SERVER=0`;
  - geri yükleme dahil tüm adımlar `unshare -n` içinde, yalnız yerel geri döngü;
  - açık kalan süreç, derleme sunucusu ya da önceki çıktı yok;
  - paket geri yüklemesi için ağ gerekiyorsa ayrı ve açık bir adım olarak talep edilir.
- **Yasak:** Veritabanı, uygulanan migration, yazıcı ve gerçek veri yok. Test yazma izni ile çalıştırma izni ayrıdır.
- **Tahmin (R8 ölçümüne göre):** yaklaşık 60–90 dk; disk yaklaşık 4 GB.
- **Temizlik:** Kullanıcının açıkça izin verdiği tek bir yönetici adımıyla. Otomatik engel varsa aşılmaz.

## 9. Temizlik (tek açık madde)

| Öğe | Boyut | Sahip | Süreç |
|---|---|---|---|
| `/var/tmp/iso-r7` | 3,2 GB | isor7 | 0 |
| `/var/tmp/iso-r8` | 3,5 GB | isor8 | 0 |
| `/tmp` üst düzeyde 99 öğe (iç içe 1.235) | 348 KB | isor7/isor8 | 0 |
| Hesaplar | isor7 (30033), isor8 (30034) | — | — |

- Toplam yaklaşık 6,7 GB. Diskte 52 GB boş.
- Bu oturumdaki silme girişimini otomatik izin denetimi engelledi. Yeni deneme yapılmadı.
- **Desteklenen yol:** Bu bulut kapsayıcısı geçicidir; oturum bitip kapsayıcı geri alındığında klasörler ve hesaplar kendiliğinden gider.
- **Daha önce silmek için:** Kullanıcı ilgili silme komutuna izin ayarından açıkça izin verir. Ardından dosyalar silinir, sonra hesaplar kaldırılır (`userdel`). Sahiplik sürerken hesap silinmez.
- Üçüncü kalıcı ortam oluşturulmaz.

## 10. Kapasite (25 Aralık akşamı kesimine kadar)

| Oturum | Açılış | Mevcut sıra | R9 dar izni | Yetişmeyen iş |
|---|---|---|---|---|
| E | 21 Ara | AG-062 → AG-178 → AG-081 → AG-049; AG-176 koordinasyonu | AG-058-25 için gerçek dosya ve sıra çıkarımı (yazma yok) | AG-058-17 ve AG-058-18 (kesime sığmaz). AG-058-25 yazımı ayrı izinle, ancak AG-049 riske girer. |
| G | 22 Ara | AG-177 → AG-010 → AG-033 → AG-044 → AG-045 → AG-031 → AG-056; AG-080 | AG-033 sonrası ve doğrulanmış dönüş kaynağı varsa 3 satın alma dosyası (MRK-255) | AG-058-16 G payı (H'nin dönüş kaynağı hazır olmadan başlayamaz); AG-045 sonrası işler |
| H | 22 Ara | AG-041; AG-020 ve AG-042 karar bekler | AG-041'den sonra `InventoryStore.StockCounts.cs` sayım onayı (MRK-181); MRK-255 dönüş okuma çıkarımı | Boy kesme onay kontrolü, TUB-004, boya girdileri, MRK-246, AG-058-15 (AG-042 kararına bağlı), AG-058-22 üretim yolu |

**4 Ocak hazır beyanı verilmez.** Şartlar karşılanmadı: iki başarılı prova yok; dört hattın her birinde açık P1 engel var; kabul kanıtı yok.

## 11. Açık kararlar

R9 yanıtında en fazla üçü sorulur.

1. **Üretim hatlarının dört P1 engeli için yazar ve izin:**
   - net en ekranı: ön yüz şeridi;
   - boy kesme onay kontrolü: H;
   - TUB-004 hassasiyeti: H;
   - boya girdileri: ön yüz + H.

   Bu işler H'nin kapasitesini aşıyor. Hangileri kesime alınsın, hangileri 4 Ocak'ta kullanım talimatıyla mı kapatılsın?
2. **`ConsumePlanAllocationAsync`:** Eski taslakların içeriği trende olduğundan H bu yöntemin tek sahibi olarak AG-058-22 üretim yolunu düzeltebilsin mi?
3. **WithRevisionRequestFit bağlantısı:** `SalesModuleExtensions.cs`:74 ve kompozisyon kaydını kim yazsın? A dışında tek yazar mı, A'ya bu iki satırla sınırlı izin mi?

Yanıt bekleyen önceki açıklar (yeniden sorulmaz):

- Finans oturumunun sorumluluk kabulü;
- #1473 yetki çelişkisi incelemesi;
- AG-058-11 teslim partisi seçeneği.

## 12. R9 sonrası devir kayıtları (20 Aralık, ~01.20 TR)

### 12.1 op-1 — birleştiren koordinatör

| Alan | Değer |
|---|---|
| Kaynak head | `d83458161a23a41bccfbf77dd283aafb2c7fbd7e` |
| Hedef main | `ca8e2c6c978368757d06db7078b72c3fe6de09a4` |
| Sonuç | `e0917ca4db55dbd1796c0c48115b00602cb51dc6` |
| Beyan edilen zaman | ~21.41 UTC |
| GitHub kaydı (merged_at) | 21.42.47 UTC |
| Karar kaynağı (beyan) | Issue #1189 yorumları 7872477426 ve 7873315091 |

Koordinatör R8'i görmediğini ve bundan sonra main'e merge etmeyeceğini bildirdi.

### 12.2 op-2 — tren oturumu

| Alan | Değer |
|---|---|
| Commit | `7040b66c` |
| Ebeveynler | ^1 `507943f1`, ^2 `e0917ca4` |
| Remerge-diff | 0 |
| Beyan edilen push zamanı | ~21.45 UTC |
| GitHub activity API | 21.43.28 UTC |
| Dayanak (beyan) | Koordinatörün 21.42 UTC mesajı ("yalnız tren dalına merge") |

Tren oturumu bu yazımın GOV-D21 dondurması içinde yapıldığını kendisi kabul etti. İşlemi tekrarlamayacağını ve geri almayacağını bildirdi.

### 12.3 Issue #1189 yorum 7875692606 (22.16.55 UTC)

Başka bir oturumun aktardığı "SINAN-CEVAP": "Her main ve tren işlemi önce orkestrasyon oturumuna kaydedilir… Orkestrasyon onaylasın."

- Bu oturumdan doğrulanamadı.
- R9'da bu oturuma doğrudan verilen talimat: "O-6, main ve tren yazımı için yeni onay yok."
- Orkestrasyon, Sinan doğrudan teyit edene kadar hiçbir main/tren işlemini onaylamaz.

### 12.4 Tren oturumunun 21 Aralık kuyruğu (kesim 22 Aralık 09.00 UTC)

Sıra:

1. #1488
2. #1441
3. #1472
4. #1440
5. #1466/#1467
6. FX (#1470, #1479, #1485)
7. #1475
8. UX yığını (#1469, #1474, #1481, #1478, #1484, #1482, #1487)
9. #1477
10. Test bloğu (L04 spec, #1483 → #1486)
11. İP-27 #1450–#1455
12. tren-13 → main

Durum: onaysız, bekliyor. Sinan'a soruldu.

### 12.5 B

- Yeni uç: `4fcfa7263eddc30565e7b012856fe223e252f650` (taban `b8bb526a`).
- Yedi dosya değişti. Finance, Work ve migration yok.
- `PrintJobService.EnqueueAsync`, belge daha önce basılmışsa `DocumentAlreadyPrinted` sonucunu döndürür.
- Altı güvence örneği yazıldı (`PrintJobServiceTests.Guarantees.cs`); çalıştırılmadı.
- Sonraki çalıştırma talebinde B'nin tam SHA'sı bu uçtur.

### 12.6 A — R9 devri (yeni uç `e3579d358c7ea9b4fadfb7196ccdc3fe650d4977`)

Taban `95e8c1f1`'in üstünde iki commit var: `1310df14` ve `e3579d35`. Toplam 15 dosya değişti (+878/−17). Ortak dosyalar, Logistics ve migration'lar değişmedi. Yeni şema yok. Hiçbiri derlenmedi ve çalıştırılmadı.

- **C9 (A seçeneği):** `WithdrawPendingRevision` alan modeli, servis, depo ve uç noktası eklendi: `POST /api/v1/sales/drafts/{id}/revision-withdrawal`.
  - Yalnız revizyonu açan kişi geri çekebilir; gerekçe zorunludur.
  - Son onaylı içerik Approved durumunda geri gelir. Sayaç sabit kalır, arşiv durur.
  - Sevk, yükleme ve fatura tabanı okunamazsa 503 döner. Son onaylı miktar bu tabanın altındaysa 422 `sales_revision_withdrawal_below_floor` döner.
  - **Sınır:** Revizyon başlığı ya da satır kümesi değiştiyse, ya da müşteri kabulü gerekiyorsa 422 `sales_revision_withdrawal_unsupported` döner. Bu durumlar şema incelemesi ister; yazılmadı.
  - **Doğrulanmamış risk:** Onayda sabitlenen marj ve kg/birim kayıtlarının revizyon numarasına bağlı olup olmadığı.
- **Yeni uç nokta ile gelen işler:** OpenAPI, pin'ler, `KAPSAM.csv` ve sürüm notu güncellenmedi; GOV-D9'a göre tren head'inde yapılır. Yetki: mevcut `sales.orders.quantity.write`.
- **Kısmi bağlı satır:** Mevcut kod "önce bağlı pay" kuralına uyuyor. Bir satır yalnız tek bağlantıya bağlanabildiği için (`UX_ContractAllocationRevisions_Line`) çoklu bağlantı paylaştırması doğmuyor.
  - **Sınır:** Açık sevk dağılımı kaydı ve ters işlemin özgün payı izlemesi için yeni şema gerekiyor; yazılmadı.
- **422 metni:** Artık gerçek yolu adıyla söylüyor: "Revizyon oluştur", `POST /api/v1/sales/drafts/{id}/quantity-revision`, "Onaya gönder".
- **C5 (WithRevisionRequestFit):** A, §2.1'deki bulguyu bağımsız olarak doğruladı. Kontrol üretimde etkin değil ve kapanış verilmedi. A ayrıca şunu ekledi: With*Safety sarmalayıcıları onay çağrısını başka bir yola yönlendiriyorsa, kontrolün o yolda da çalıştığı ayrıca sınanmalı.
- **Sipariş sayısı sınırı:** Yeni `ReadDeliveriesInBatchesAsync` okumaları 100'lük gruplarla yapıyor. Artış onayı, kapanan payların bırakılması ve S gösterimi buna geçti.
  - Her grupta cevap sayısı, sipariş kümesi ve şirket doğrulanıyor. Herhangi bir grup başarısız olursa okumanın tamamı düşüyor.
  - İşletme sınırı (200) yükseltilmedi.
  - Testler 99/100/101/200/201 farklı sipariş için yazıldı; çalıştırılmadı.
- **Sonraki çalıştırma talebinde A'nın tam SHA'sı:** `e3579d35`.

### 12.7 Finans (FX/DBS/kart) — sorumluluk cevabı ve sınırlı onay önerisi

**Kabul (koşullu).** Finans oturumu sorumluluğu iki koşuldan biriyle kabul ediyor:

- DBS-2 ya da KK-2 ekranlarından biri UX oturumuna geçer, ya da
- gönderim işi 25 Aralık sonrasına kayar.

Ayrıca B dalındaki outbox ve olay dosyaları önce trene girmeli. Finans oturumu hiçbir şey yazmadı.

**Kapasite.**

| İş | Durum / süre |
|---|---|
| #1470, #1479, #1485 | K3 review ve DELTA-OK tamam; #1441'i bekliyor |
| #1492 | Açıldı, K3 review bekliyor |
| DBS-2 ve KK-2 ekranları | yaklaşık 1,5 gün |
| Review düzeltmeleri ve tren resync | yaklaşık 0,5 gün |
| Gönderim backend'i | 1 gün kod + 0,5 gün review |

Önerdiği takvim: gönderim backend'i 20–22 Aralık, ekranlar 23–25 Aralık.

**Bağımlılık sırası.**

1. #1441 trene girer. `WorkDecisionHostV1.cs`, `FinanceDbContext.cs` ve `FinanceEndpoints.cs`'e dokunuyor.
2. B dalının Finance tarafı trene girer. `FinanceReceiptDocumentOutboxV1.cs`, `FinanceReceiptDocumentEventsV1.cs` ve kasa doğrulama portu tren-13'te yok.
3. Gönderim işi başlar.

#1470 → #1479 → #1485 → #1492 yığınının kendi içinde çakışması yok. `FinanceDbContext.cs`'teki çakışmayı #1441 girdikten sonra mekanik çözeceğini bildirdi.

**ADR'de eksik bulduğu iki nokta.**

- `ApplyWriteGuards` içinde `ManualBankPaymentRow` izinli alan listesi (`FinanceDbContext.cs`:3058).
- ~~`GuardedManualBankPaymentService` sınıfı tren-13'te bulunamadı; doğrulanacak.~~ **Düzeltme (R10):** sınıf tren 7040b66c'de var (`ManualBankPaymentService.ApprovalSafety.cs`:56; kayıt `FinanceModuleExtensions.cs`:172, fabrika 547–575). Ayrıntı `hazirlik/21` §9.2.

**Sınırlı onay önerisi (taslak; Sinan'ın onayı yok, uygulanmadı).**

1. **Yazar:** Finans (FX/DBS/kart) oturumu, kendi yeni dalında. Başlama şartları:
   - #1441 trende;
   - B dalının Finance tarafı trende;
   - Finans'ın kabul koşulu sağlanmış (ekranlardan biri UX oturumuna geçmiş).
2. **Dosyalar (yalnız bunlar):**
   - `Finance.Infrastructure/Persistence/FinanceRows.cs`: `ManualBankPaymentRow` alanları.
   - `FinanceDbContext.cs`: `CK_ManualBankPayments_Submission`, izinli alan listesi, durum guard'ı.
   - Yeni migration `<ts>_AddManualBankPaymentSubmission` + Designer + Snapshot. THROW numarası ayrı onayla verilir.
   - `Finance.Contracts/ManualBankPaymentV1.cs`.
   - `ManualBankPaymentService.cs`, `ManualBankPaymentService.ApprovalSafety.cs`.
   - `WorkInbox/FinanceManualBankPaymentWorkInboxSourceV1.cs` ve `.Decision.cs`.
   - Olay türüne `ManualBankPaymentSubmitted` (B'nin dosyası trene girdikten sonra, tek yazar Finans).
   - `FinanceModuleExtensions.cs`: yalnız port ve `receiptAutoPrint` bağlantısı.
   - `Api/Endpoints/FinanceEndpoints.cs`: yalnız submit uç noktası.
   - `Api/WorkRuntime/WorkDecisionHostV1.ManualBankPayment.cs`.
   - Testler: `ManualBankPaymentServiceTests*`, `FinanceSqlServerRelationalAcceptanceTests*`, `finance.txt`.
3. **Ekran:** `ManualBankPaymentPages.tsx`, `manualBankPaymentContract.ts`/`Text.ts`, port ve capabilities. Ön yüz yazarı ayrıca belirlenir.
4. **Yasak:**
   - yeni izin adı;
   - rol ataması;
   - ana `WorkDecisionHostV1.cs` dosyası (#1441 sonrası ayrıca);
   - geri doldurma;
   - gerçek yazıcı;
   - otomatik baskı açma;
   - çalıştırma izni (test koşumu ayrı onay).
5. **Kalite:** K3. İki bağımsız inceleme ve gerçek SQL. Codex yalnız inceleyici. Mevcut Draft satırlar gönderilmemiş sayılır. Açılış öncesi bekleyen taslak sayısı raporlanır.
