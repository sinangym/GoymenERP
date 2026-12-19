# R7.1 — Codex O-5 R6 bulgularının eşlemesi (19 Aralık 2026)

> Yalnız belge eşlemesi. Kod, test, derleme, PR, CI, merge, rol veya baskı işlemi yok. 72 zorunlu görev toplamı **değişmedi**.
> Codex incelemesi tarihsel `claude/tren-13` @ `507943f12443005ab258921eb249856eb6a6723d` kesitindedir; çalışma zamanı, gerçek SQL
> veya işletme kabulü hakkında sonuç vermez. P15 plan önceliği ve Codex teknik ciddiyeti `12_P15_P0_81_Uzlastirma.csv` içinde ayrı
> sütunlardadır.

## 0. Güncel sürüm karşılaştırması (21:10Z)

| Dosya | tren-13 `507943f124…` → main `ca8e2c6c97…` | Açık PR (39 açık PR tarandı) | A `a073e3ac34…` / B `584da96ce5…` |
|---|---|---|---|
| `src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Application/PurchasingService.GoodsReceiptBatch.cs` | fark yok | dokunan yok | dokunmuyor |
| `src/frontend/goymen-erp-web/src/purchasing/GoodsReceiptBatchPanel.tsx` | fark yok | dokunan yok | dokunmuyor |
| `src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Infrastructure/Persistence/SqlInventoryPhysicalAllocationReader.cs` | fark yok | dokunan yok | dokunmuyor |
| `src/backend/GoymenERP.Api/LogisticsRuntime/LogisticsRealizationTransactionRunner.cs` | fark yok | dokunan yok | dokunmuyor |
| `src/frontend/goymen-erp-web/src/logistics/RealizationCommands.tsx` | fark yok | dokunan yok | dokunmuyor |

Bulgular güncel main'de de kaynak düzeyinde aynen duruyor. Bu, çalışma zamanı kanıtı değildir.

## 1. AG-058-11 · P1 · Toplu mal kabulü

**Kaynakta görülen (main ile aynı):**
- `PurchasingService.GoodsReceiptBatch.cs` ~95–99: `received > remaining` ise **tolerans hesabından önce** 409 `ExceedsRemaining`. Yorum: "a receipt never exceeds the line's remaining quantity".
- ~427–436 (onay kaynağı): onayda yeniden `batch.ReceivedQuantityKg > line.RemainingQuantity.Value` → 409.
- `PurchaseOrder.cs` ~520 alan kuralı `AcceptanceExceedsRemaining` ve `PurchaseAcceptanceParticipant.cs` ~240 `QuantityExceedsRemaining` aynı sınırı tekil kabulde de uyguluyor.
- `ErpPermissions.PurchasingGoodsReceiptsApproveOverdelivery` (ALS-D116) tanımlı, **başka hiçbir kaynak dosyada kullanılmıyor**.
- Karar: ALS-D114 (EK23) "fazla teslim reddedilmez", kg'da sessiz / uyarılı / onaylı bant; adet ve metrede en küçük fazla onaya; eşik giriş anında okunur; ayar yoksa red. ALS-D116 ayrı izin, ALS-D117 Critical değil, giren ≠ onaylayan.
- **Karşı kanıt aranıp bulunamadı:** ALS-D114'ü uygulayan dal veya PR yok. Fark, toplu kabule özgü değil; tekil kabul yolu da aynı sınırda.

**AG-090 yeterli mi? Hayır.** AG-090 kartı yalnız ön yüz formu ("arka uç hazır görünüyor"). Form yapılsa bile fazla teslim arka uçta reddedilir. AG-044 kuyruğu da yetmez.

**Önerilen tek uygulama sahibi:** G (Satın alma, 22 Aralık), koordinatör olarak. Mevcut görev bağları: AG-044 (zorunlu, kuyruk), AG-090 (72 dışı, form), AG-072/073 (72 dışı, kabul kanıtı). AG-058-11 ayrı zorunlu görev **açılmadı**.

**Açık dosya sınırı:**
- G'nin mevcut sınırı içinde: `src/backend/Modules/Purchasing/**` (domain `PurchaseOrder.cs`, `PurchasingService.GoodsReceiptBatch.cs`, `PurchaseAcceptanceParticipant.cs`, sözleşme kodları).
- G'nin sınırı dışında, **onay gerektiren**: `src/frontend/goymen-erp-web/src/purchasing/GoodsReceiptBatchPanel.tsx` ve `goodsReceiptBatchApi.ts` (F #1451 bitene kadar yasak); fazla teslim onayının Onaylarım'a düşmesi için Work onay kaynağı kaydı (dosyası doğrulanmadı); `ErpPermissions.cs` ve modül manifesti (ortak kayıt, koordinatör). Stok girişi Inventory'ye katılımcı üzerinden gider; `Inventory/**` G'ye yasak kalır.
- K3: stok + yetki + miktar kuralı. İki bağımsız inceleme ve gerçek SQL kanıtı gerekir (K-03).

**Kabul koşulu (üç ayrı kanıt):**
1. Hazırlayan uygun ekrandan toplu kabulü gönderebiliyor (salt okunur liste yetmez).
2. ALS-D114/116/117 hem gönderimde hem onayda uygulanıyor. KLN-D45 kg sapması (ölçülen ≠ beklenen) ile fazla teslim yetkisi ayrı. Sipariş sürümü, kalan, bağımsız onay ve eşzamanlı kabul korumaları sürüyor.
3. Onaydan önce stok artmıyor. Başarılı kabulün tekrarı her etiket için tek stok girişi üretiyor.

**Eşik örneği (karar belgesindeki başlangıç değerleri %1/%2; gerçek şirket ayarı varsayılmaz), 10.000 kg kalan:**

| Teslim | Oran | Beklenen |
|---|---|---|
| 10.050 | %0,5 | sessiz kabul |
| 10.100 | %1,0 | metin: "uyarı eşiğine **kadar** sessiz" → sessiz okuması. Eşitlik golden'da açıkça yazılmalı. |
| 10.150 | %1,5 | uyarıyla kabul |
| 10.200 | %2,0 | metin: onay "eşiğin **üstünde**" → uyarı okuması. Eşitlik golden'da açıkça yazılmalı. |
| 10.250 | %2,5 | bağımsız onay (Satın Alma Müdürü ve üstü, ALS-D116 izni) |
| ayarsız | — | red (fail-closed) |
| adet / metre | en küçük fazla | onaya düşer |

Kontrolü kaldırmak çözüm sayılmaz. Planlı 4.000 kg kısmi teslim ile 10.000 kg beklenen partide 4.000 kg fiilî teslim ayrı senaryodur. Kıyas tabanı kararlardan doğrulanmadan %60 sapma kusur olarak kaydedilmedi.

## 2. AG-058-12 · P1 · 101. fiziksel tahsisin kesin sevki

**Kaynakta görülen (main ile aynı):**
- `SqlInventoryPhysicalAllocationReader.cs` `Query(...)` (~170–175) yalnız şirket + sipariş + satır süzer; **etkin/kapalı ayrımı yok**. Pencere `CreatedAtUtc` sırasıyla `Take(limit + 1)`.
- `LogisticsRealizationTransactionRunner.cs` ~207–231: `SearchAsync(..., 100)` ile ilk 100 kaydı okur. Hedef bulunmaz ve pencere doluysa **503**.
- `RealizationCommands.tsx` ~137: `Active` süzgeci istemcide, aynı pencereden sonra. 100 kapalı + 1 etkin durumunda etkin kayıt ekrana gelmez.
- `IInventoryPhysicalAllocationReadsV1` içinde kimlikle tek tahsis okuma yok (`SearchAsync`, `SearchBaseAsync`, `ReadLabelAsync`, `ReadBaseLabelAsync`).

**Gereken kapsam (yalnız limit artırmak yetmez):**
- Inventory: kimlikle tek tahsis çözümü (şirket, sipariş, satır, etiket, etkinlik, kalan, sürüm) veya etkin-öncelikli/sayfalı okuma. Bu `IInventoryPhysicalAllocationReadsV1` sözleşmesine ekleme demektir → **çapraz modül sözleşmesi, K3**.
- Api: `LogisticsRealizationTransactionRunner.FindAllocationAsync` hedefi pencereden bağımsız çözer.
- Ön yüz: `RealizationCommands.tsx` bütün uygun etkin tahsislere erişir (sayfalama veya etkin süzgeci sunucuda).
- Yetki, sürüm, şirket ve tek stok çıkışı korumaları aynen sürer.

**Önerilen tek uygulama sahibi:** E (Satış, sevkiyat ve fatura). Kesin sevk dosyaları ve AG-081 zaten E'de. Mevcut görev: zorunlu bir görev yok; AG-071 (72 dışı) kabul senaryosudur, uygulama sahibi değildir. Ayrı zorunlu görev **açılmadı**; 72 değişmedi.

**Açık dosya sınırı (E'nin mevcut sınırı dışında; onay gerektirir):**
- `src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Application/InventoryPhysicalAllocationReadContractsV1.cs`
- `src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Infrastructure/Persistence/SqlInventoryPhysicalAllocationReader.cs`
- `src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Infrastructure/InventoryPhysicalAllocationReadService.cs`
- `src/backend/GoymenERP.Api/LogisticsRuntime/LogisticsRealizationTransactionRunner.cs`
- `src/frontend/goymen-erp-web/src/logistics/RealizationCommands.tsx` (+ aynı klasördeki tahsis sorgu/sözleşme dosyası, varsa)
- Çakışma kontrolü: G ve H'nin talimatlarında `Inventory/**` yasak; hiçbir açık PR veya A/B bu dosyalara dokunmuyor. E'nin yasak listesi `Logistics/**/Loading/**` ve `Shell/**`; bu dosyalar o listelerde değil.

**Kabul koşulu:** 99, 100, 101 ve 150. kayıtlar; 100'den fazla etkin tahsis; önceki 100 kayıt serbest bırakılmışken 101. etkin kayıt; yanlış şirket (sıfır etki); eski sürüm (409); aynı sevkin tekrarı. Her durumda geçerli hedefte **tek stok çıkışı**.

## 3. Diğer bulgular

- **AG-058-13 (P2):** altı GET işlemi tek bulgu, altı ayrı kontrol: etiket kodu uygunluğu (`code` listesi), etiket arama (`text`, `limit`), kabul partileri (`limit`), Work takibi (`view`), belge listesi (`ownerKind`, `ownerId`), bağlantı adayları (bu ikisi + `sha256`). Kaynak tanım ve üretilen sözleşme birlikte doğrulanır; `contracts/openapi/goymen-erp-v1.json` doğrudan değiştirilmez (tren üretimi). Sahip ataması yok; kesim treninin OpenAPI üretim adımında kontrol listesine alındı.
- **AG-058-14 (öneri):** genel görev oluşturma yanıtının tekrarında görev kapanmış/iptal olabilir; cari açılışın ayrı çözücüsü var. Yeni zorunlu görev **açılmadı**.
- **AG-080:** iki olay adından iki fiziksel çıkış sonucu çıkarılmadı. Stok, tedarikçi borcu, ödeme planı ve fiş etkileri ayrı. SAT-D461: hesabı olmayan maliyet farkı açık hata ile bekler; genel eşleme kuyruğu bu kontrolü geçersiz kılmaz (13_Kurus... §6 ile uyumlu).
- **OPEN-PRINT-03:** FNS-D118'de ayrı gönderim geçişi yok. Banka ödemesindeki "Kontrol ettim ve onaya gönder" adımı **19 Aralık 2026 R7 kullanıcı kararıdır**; yalnız manuel banka ödemesi akışını kapsar. Masrafın kayıt sonrası kararı ve banka tahsilatının ayrı akışı korunur. Work Arrived/Opened/OwnerScreenOpened ve taslak kaydı baskı tetiklemez. `OriginalReceiptDigest` komut sonucu özetidir (dekontun kendisi değil). Yeni banka ödemesinde `linkedDocument` boş gitmesi ve etkin belge doğrulayıcısı AG-107 ile AG-111/112/113 arasında ayrı kontrol edilecek. B'nin ADR-PRT-002 önerisi (`584da96ce5`) eski tren kesitinden ayrı değerlendirilir; derlenmedi.
