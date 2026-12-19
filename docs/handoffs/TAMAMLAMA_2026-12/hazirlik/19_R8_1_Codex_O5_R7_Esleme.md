# R8.1 — Codex O-5 (R7) bulgularının güncel kodla eşlemesi

Tarih: 20 Aralık 2026. Salt okunur karşılaştırma; yürürlükteki O-2/O-9 doküman yetkisiyle yazıldı.
Bu belge kod, dal, test, derleme, PR, CI, merge veya oturum yetkisi vermez. Bir bulguyu görev
açmış saymaz. Statik okuma "doğrulandı" demek değildir; gerçek SQL veya test koşulmadı.

## Kaynaklar

| Kaynak | Tam SHA |
|---|---|
| Codex O-5 kaynağı (tren-13) | `507943f12443005ab258921eb249856eb6a6723d` |
| Codex'in karşılaştırdığı pano | `e9a42cdeb01647cd56a386291c3665c287d72dde` |
| Güncel main (#1473 sonrası) | `e0917ca4db55dbd1796c0c48115b00602cb51dc6` |
| Güncel tren-13 | `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` |
| A oturum dalı | `95e8c1f1e190c3b230dc65770eaac4fed608055a` |
| B oturum dalı | `b8bb526a9e334cdf5e6da2b8b247b149418fa3ff` |

Codex sayıları (kendi raporundan, burada yeniden sayılmadı): 369/1.107 işlem; 13 P1, 17 P2, 3 öneri.

**Karşı kanıt taraması.** Codex'in andığı 21 dosyanın tamamı dört güncel dalda `507943f124` ile
bayt olarak aynı. Açık 42 PR içinde bu dosyalara dokunan yalnız üç eski taslak var: #1102, #1109,
#1155 (taslak, son güncelleme 14 Kasım). Üçü de `PlanAllocations.cs` ve `ManufacturingApiV1.cs`
içinde aynı SAT-D318 eksik miktar yamasını taşır. Bu yama bulguları düzeltmez; yalnız dosya
çakışması doğurur. Aynı dosyaya dokunmak düzeltme kanıtı sayılmadı.

## Altı P1

Sütunlar: güncel durum · karşı kanıt · P15 ve görev bağı · tek sorumlu önerisi · eksik dosya yetkisi · ölçülebilir kabul.

| Codex | Durum (main `e0917ca4`) | Karşı kanıt | P15 / görev | Tek sorumlu (öneri) | Eksik dosya yetkisi | Ölçülebilir kabul |
|---|---|---|---|---|---|---|
| **AG-058-15** müşteri malı | **Kısmen doğrulandı.** `ReadCommercialContextAsync` (`ManufacturingApiV1.cs` ~2873) yalnız taraf/hesap yetkisi ve sürüm bakar. Fason hizmet siparişi ve satır bağı istemez. Tahsis host'u (`ManufacturingPlanAllocationHost.cs` 49–86) yalnız CustomerOwned + PartyId eşler. | Bağ kurulurken `ProductionPlan.ChangeSalesOrderLink` (~817) kapalı sipariş ve taraf uyuşmazlığını reddeder; `Program.cs` ~509'daki fason hizmet portu bağlı planı denetler. Bağ **zorunluluğu** ve bağ kaldırılınca tahsisin bırakılması bulunamadı. | MRK-251 (P0, İP-26). Panoda AG-042 (emanet kabul) var; AG-076 panoda yok. Yeni görev açılmadı. | H | `ManufacturingApiV1.cs` ve `PlanAllocations.cs` eski taslaklar #1102/#1109/#1155 ile çakışır; ayrık bölge düzenlemesi kararı gerekir (R8 karar 2'nin devamı). | 1.000 kg siparişsiz müşteri rulosu: onay ve tahsis 0 kg. Geçerli fason hizmet siparişi + satır bağıyla 6 kg bir kez ayrılır. Bağ kaldırılınca siparişsiz etkin tahsis 0. Giden fason (AG-058-16) bu kabule katılmaz. |
| **AG-058-16** giden fason dönüş | **Statik doğrulandı.** `PurchaseServiceOrder.Accept` miktarı yalnız `line.Quantity - line.AcceptedQuantity` ile sınırlar. Fatura bağlama `accepted - billed` ile sınırlıdır (`PurchasingStore.ServiceInvoiceBindings.cs` 13–34). Fiziksel dönüş miktarına bağ yok. | KLN-D123 (`SINAN_KARARLARI_2026-12-02_KAPANIS_SORULARI.md`:165) kuralı koyar; kodda karşılığı bulunamadı. | MRK-255 (P0, İP-26); MRK-217 P15 81 listesinde yok. Görev yok. | H koordine eder. Dosya sahipliği: Üretim/Stok dönüş okuması **H**, Satın Alma kabul ve fatura sınırı **G**. | G için `PurchaseServiceOrder.cs`, `PurchaseIncomingInvoiceMatchSource.Services.cs`, `PurchasingStore.ServiceInvoiceBindings.cs` AG-177 dosya listesinde yok; H için dönüş okuma portu tanımsız. | 1.000 kg gönderim, 400 kg dönüş: faturalanabilir en çok 400. 250 faturalıysa en çok 150 daha. Normal (dönüşsüz) hizmet alımına dönüş şartı uygulanmaz. |
| **AG-058-22** tahsisli adet ve kg | **Statik doğrulandı.** Üretim çıkışı (`PlanAllocations.cs` 221–240) ve sayım (`InventoryStore.StockCounts.cs` 284–306) yalnız kg bakar. | `StockAllocation.ExitLeavesActiveAllocations` (kg + adet) yalnız üç yolda kullanılır: `InventoryGoodsReceiptReversalParticipant.cs`:373, `InventoryStore.StockScraps.cs`:421 (hurda koruması), `InventorySupplierReturnExitParticipant.cs`:556. Üretim ve sayım yolunda yok. | MRK-181 (P0, İP-16). Görev yok. | H | `PlanAllocations.cs` eski taslak çakışması (yukarıdaki gibi); `InventoryStore.StockCounts.cs` herhangi bir kartta yok. | 100 kg/10 adet, 60 kg/8 adet tahsisli: 30 kg/3 adet çıkış reddedilir (7 adet kalır, 8 tahsisli). Üretim ve sayım yolu için ayrı test. Hurda yolu değişmez. |
| **AG-058-25** fason hizmet faturası | **Statik doğrulandı.** Taslak tartı ister (`WeighingMissing`) ama sevk istemez. Sevk yokken vade hesabı `days = [null]` ile ilerler; vade sevk tarihine bağlı değilse taslak sevk öncesi oluşabilir. Fason fatura dosyalarında sevk denetimi bulunamadı. | Yok. | P15 81 listesinde doğrudan kayıt yok. MRK-131/218/254 yalnız aday; bu listede değiller. AG-081 genişletilmedi. | E | `SalesInvoiceService.SubcontractService.cs` E kart listelerinde yok (AG-081 dışı tutuldu). | Sevk öncesi faturalama hakkı 0 (taslak 409). Sevk sonrası hak = sevk edilen satırların payı. Vade kuralı değişmez. |
| **AG-058-17** satış aşım talebi | **Kısmen doğrulandı.** Yükleme yolu (`LogisticsInstructionService.cs` 184–198) talimat aşımında ve onay yokken 409 ApprovalRequired döner. Gerçekleşmede `RequireShipmentSourceAsync` (51; tavan denetimi 213–238, `OrderLineAggregateLimitExceeded`) aşım kapısından (`RequireOverDeliveryGateAsync`, 73) **önce** çalışır. | Tavan (`SalesOrderLineLoadingLimitV1`, SAT-D104/D111) ile onay bandının ilişkisi okunmadı. Tavan bandın üstündeyse bulgu düşer. ALS-D114 satışa uygulanmadı. | MRK-129 (P0, İP-18). Görev yok. | E koordine eder; A'nın yükleme sınırı korunur. | `LogisticsInstructionService*.cs` E kartlarında yok. | %2 aşım (band içi): 409 değil, tek aşım talebi; ayrı onayla tek çıkış; retle 0 çıkış; %3'te blok. |
| **AG-058-18** sevk öncesi stok kesiti | **Statik doğrulandı.** `InventoryProductPhysicalStockReadPort` (16–48) okuma anındaki serbest bakiyeyi verir. `WeighingDifferenceCalculator.cs` 156–184 fazlayı `RemainingPhysicalKg` ile karşılar. Değer kantar farkı kaydı anında saklanır (`LogisticsWeighingDifferenceStore.cs`:315); sevk anında sabitlenmez. | Sevk ile kantar kaydı arasındaki girişler karşılığı büyütür. | MRK-205 (P0, İP-18; P15 doğrudan görev AG-096, panoda yok). | E | Logistics kantar farkı ve Inventory okuma portu E kartlarında yok; Inventory portu ortak sözleşme (K3). | 1.000 stok / 1.000 sevk / 1.006 tartı: sonradan giriş olsa da 6 kg karşılıksız ve onay. 1.000 / 600 / 606: 6 kg karşılıklı. Sevk ikinci kez düşülmez. |

Aynı kök iki kez sayılmadı. AG-058-15 ile AG-058-16 ayrı köklerdir (gelen müşteri malı ve giden fason).
AG-058-17 ile AG-058-18 ayrı satış yollarıdır.

## Altı P2

P15 önceliği ile Codex ciddiyeti ayrı tutuldu.

| Codex | P15 kaydı | P15 önceliği | Codex ciddiyeti | Not |
|---|---|---|---|---|
| AG-058-19 | MRK-208 | P0 | P2 | E, İP-18 |
| AG-058-20 | MRK-206 | P1 (81 listesinde yok) | P2 | 1.010 kg net → 606/404 örneği |
| AG-058-21 | V1/V2 transfer adayı | — | P2 | MRK-213 ayrı tutuldu |
| AG-058-23 | MRK-235 | P0 | P2 | H, İP-23 |
| AG-058-24 | MRK-043 | P0 | P2 | H, İP-25 |
| AG-058-26 | Çok satırlı fason yükleme | — | P2 | F, #1453 ve O-4 bekler; kapalı ekran açılmaz |

## MRK-231 (net kullanılabilir en)

- Arka uç alanı kabul eder: `ManufacturingApiV1.cs` 50/199, doğrulama 1172–1175.
- `SlittingApproval.cs` 62: önizleme rulo parametresi `NetUsableWidthMm: null`. Satır 142: `spec.NetUsableWidthMm ?? roll.NetUsableWidthMm`.
- `planCommandApi.ts` alanı yalnız isteğe bağlı tip (30) ve geri okuma eşitliği (147) olarak tanır.
- `PlanCreatePage.tsx` ve `usePlanPreview.ts` alanı hiç göndermez (0 geçiş).
- Sonuç: ekrandan net en girilemez; motor brüt eni kullanır. **Statik doğrulandı.**
- Örnekler:
  - 1.250 mm brüt, 1.230 net, 4×250 mm: iki girişte de sığar (1.000 mm).
  - 4×310 mm (1.240 mm): brütte sığar, nette taşar; bugün sessizce onaylanabilir.
- Sahip: H (MRK-231, İP-23). Ön yüz dosyaları H listesinde yok; şerit kuralına göre ön yüz Claude şeridindedir, H içinde tutulması ayrı izin ister.

## SAT-D376/402/388 (ortak tartı paylaştırması)

- `SalesSubcontractDeliveryWeighingHost.cs` 45–52, Lojistik'in `LoadedKgAtWeighing` değerini Satış'ın `TheoreticalKg` alanına geçirir.
- `SalesInvoiceService.SubcontractService.cs` 334–354 paylaştırmayı bu değerle yapar.
- Sonuç: oran yüklenen etiket kg'ıdır (örnekte 610/390), sipariş teorik kg'ı (600/400) değildir.
- SAT-D376 "teorik kg oranı" der ama teorik kg'ın kaynağını tanımlamaz. Bu bir **tanım sorusudur**, kod hatası diye kilitlenmedi.

## AG-058-13 ve AG-058-14

- AG-058-13: 6 + 11 GET ile fason fatura gönder/onayla/kesinleştir/finansa yeniden gönder komutlarında gerekçe alanı. Görev açılmadı; E'nin AG-081 sınırı genişletilmedi.
- AG-058-14 öneri olarak kaldı.
- AI ve izleme ekranı erişimi verilmedi (K-01).

## AG-058-11 iş seçeneği (karar değildir)

Seçenek: kg sapmasının tabanı, önceden onaylanmış ve sürümlü teslim partisi olur. Aşım ise güncel kalan miktara göre ölçülür. Kabul ölçüleri AG-177 kartındaki gibi kalır. Bu seçenek `KARARLAR.md`'ye yazılmadı.

## E, G ve H kapasitesi (25 Aralık akşamına kadar)

Ölçü: oturumun açıldığı günden kesime kadar kalan iş günü. Yüzde üretilmedi.

| Oturum | Açılış | Mevcut sıra | R8.1 ile gelen | Bağımlılık | Gerçekçi değerlendirme |
|---|---|---|---|---|---|
| E | 21 Aralık | AG-062 → AG-178 (K3) → AG-081 → AG-049; AG-176 koordinasyonu | AG-058-25, -17, -18 (P15 MRK-129/205/208 ile aynı alan) | K3 iki review; gerçek SQL; A'nın yükleme sınırı | Mevcut sıra 4,5 günü doldurur. Üç yeni bulgudan en çok biri (AG-058-25, dar) sığar; diğerleri AG-049 yerine geçerse sığar. |
| G | 22 Aralık | AG-177 (K3) → AG-010 → AG-033 → AG-044 → AG-045 → AG-031 → AG-056; AG-080 | AG-058-16'nın satın alma sınırı | H'nin dönüş okuma portu önce tanımlanmalı | AG-177 tek başına K3; AG-058-16 G payı ancak AG-033 sonrası. |
| H | 22 Aralık | AG-041; AG-020 ve AG-042 karar bekler | AG-058-15, -22, -16 koordinasyonu, MRK-231 | Eski taslak çakışması (#1102/#1109/#1155); AG-042 kararı | 3,5 gün. AG-041 + bir K3 (AG-058-22 en dar) gerçekçi. AG-058-15 AG-042 kararına bağlı. |

## Açık iş kararları (yalnız soru)

1. AG-058-16: G'ye üç satın alma dosyası verilsin mi; H dönüş okuma portunu mu yazsın?
2. Eski taslaklar #1102/#1109/#1155 ile çakışan `PlanAllocations.cs` ve `ManufacturingApiV1.cs` dosyalarında ayrık bölge düzenlemesine izin verilsin mi? (R8 #1093/#1099 sorusuyla aynı tür.)
3. SAT-D376'daki "teorik kg" yüklenen etiket kg'ı mı, sipariş/plan teorik kg'ı mı?

K3 ve gerçek SQL şartı bu bulguların hepsinde sürer. Bu belge uygulama başlatmaz.
