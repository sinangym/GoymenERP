# R11 — üç yeni karar, kuyruk, dört hat kapasitesi ve O-5 R10 (20 Aralık 2026)

Kaynak: Sinan'ın R11 talimatı (bu oturuma 19 Ara 23.48 UTC civarı, doğrudan). Önceki kayıt: `hazirlik/21` (R10; 4c91b659,
bfe8b9c5, c8cb2b6b ve 237875ea aynı kaydın gelişimidir). Bu dosya tek R11 kaydıdır; R11 tekrar gelirse bu dosya güncellenir,
kart, hatırlatma, onay veya uygulama tekrarı üretilmez.

> **Düzeltme (20 Ara, R12):** §3.3, §9.1 ve §9.5'teki geçici deneme önerileri aynı talebin aşamalarıdır; Sinan R12'de seçenek (b)'yi onayladı (iki PR, en erken 20 Ara 21.00 UTC). Güncel kayıt `hazirlik/23`. AG-179'daki sunucu bulgusunun sahibi H oldu (R12 karar 2).

Okuma anı: 19 Ara 23.50 UTC (20 Ara 02.50 TR).

| Uç | Tam SHA | Not |
|---|---|---|
| main | `e0917ca4db55dbd1796c0c48115b00602cb51dc6` | değişmedi |
| claude/tren-13 | `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` | değişmedi; bu SHA'da check-run yok (0) |
| A | `25729733d2021c48a604a47dd91eef47bf8423bc` | |
| B | `4fcfa7263eddc30565e7b012856fe223e252f650` | |
| Doküman dalı (R11 öncesi) | `237875eaf98b5d8138445cb086e727ac3221f8b5` | R11 metnindeki c8cb2b6b'den sonra §6.6 eklendi |

## 1. Kararlar

### 1.1 R10'un beş kararı sürer

R11 metni beşini aynen teyit eder. Karar 5'te entegrasyon yazarı olarak UX/menü korunur.

### 1.2 Sinan'ın üç doğrudan kararı (R11)

1. **Adet de kontrol edilsin.** H'nin kendi dalındaki izni, tahsis kimliği olmayan üretim çıkışında
   `CurrentFreePositionAsync` içindeki adet korumasına, adedi taşıyan çağrıya ve doğrudan test metinlerine genişler.
   Tahsisli yol ve sayım izni sürer. Başka yöntem, StockLedger, şema, ortak kayıt veya genel stok değişikliği izni yok.
2. **BORU/PROFİL:** Dört ondalıklı birim kg desteği 25 Aralık akşamına hedeflenir. Yetişmezse 4 Ocak 2027'de hattın
   tamamı ERP'de kapalı kalır. Üç ondalıklı ürünlerle sınırlı açılış yok. Düzeltme yetişse de diğer zorunlu kabul
   kanıtları eksikse hat açılmaz.
3. **Banka ödemesi — seçenek 1.** Boyama formu bittikten sonra DBS-2 veya KK-2'den yalnız bir ekran mevcut UX/menü
   yazarına devredilir. Finans, bankadan giden ödemenin onaya gönderim işini 25 Aralık akşamına yetiştirmeyi dener.
   Üretim formu yarıda bırakılmaz; iki ekran birden devredilmez. Karar fiilî baskıyı, kullanıcıya rol vermeyi veya
   kanıtsız açılışı kapsamaz.

R10 §10'daki üç soru bu kararlarla **cevaplandı**; yeniden sorulmaz. Uygulama ve kanıt eksikleri açık kalır.

### 1.3 Aktarım (iç kanal, 19 Ara 23.48–23.49 UTC)

| Alıcı | İçerik |
|---|---|
| H | Oturum henüz açılmadı (22 Aralık). Sınır `oturumlar/H.md` R11 ekinde; açılış talimatı bu dosyayı okur. |
| UX/menü | Karar 3 sırası (önce AG-181), tek ekran devri orkestrasyon bildirene kadar yok; AG-181 kabul ayrıntısı; iki entegrasyon satırı. |
| Finans | Karar 3; görev kabulü ve dar dosya sınırı istendi; ortak şema/rol/izin açılmadı; DBS-2/KK-2 ölçümü istendi. |
| Tren | #1488 için iki ayrı kanıt; GOV-D9 aşama ayrımı; sabit geçici aday talebi taslağı; #1492 yeni head; #1493 sıraya girmez. |
| A | D7 salt okunur izleme ve "yüklenen ≤ talimat" istisnası soruları. |
| B | Kaynak geçiş kuralı; Finans tek yazar; yetişmezse otomatik baskı açılmaz. |

## 2. Gerçek işlemler

**Yok.** Kullanılmış onay yok. R10 ve R11 kapsamında işlem kaydı açılmadı. İlk uygulama en erken 20 Ara 21.00 UTC
(hatırlatma 21.05 UTC; yalnız yeniden değerlendirme). #1473 içeriği korunur, op-1 kapalı.

**main CI 50543386778 (e0917ca4):** 19 Ara 23.50 UTC okumasında hâlâ `in_progress`; 18 iş başarılı, 11 iş sürüyor (SQL
ilişkisel parçalar ve api-2/api-3). Run'ın son güncellenmesi 22.50.40 UTC'de; bir saattir değişmemiş. Başarısız iş yok.
Main sonrası kontrol tamam sayılmaz. Tren 7040b66c'de push koşusu yok.

## 3. Kuyruk

### 3.1 Sayımlar (19 Ara 23.50 UTC)

| Sayım | Değer |
|---|---|
| Depodaki açık PR | 48 (44 taslak) |
| R10 takip kaydı | 31 = tren listesi 29 + #1471 + #1492 |
| Depo genelindeki ek kayıt | 17 (aşağıda) |
| Gerçek işlem | 0 |

Ek 17 kayıt — yalnız adayla bağlantı:

| PR | Bağlantı |
|---|---|
| #1493 (`c5194bb4cf920a5b92d60cfa9d7e520bbbe7fc13`, taban #1476) | Yeni bağımlılık: #1476'ya bağlı. `TrainCompletionHostComposition.cs` (ortak kayıt), OpenAPI ve AI bilgi kataloğunu değiştirir; Inventory'ye yeni dosyalar ekler (stok değeri okuma portu). Sıraya kendiliğinden alınmaz. |
| #1480 (taban `ip15-demirbas-sinif` = #1475 dalı), #1490 (taban `ip15-demirbas-karti` = #1480 dalı) | Yeni bağımlılık: İP-15 yığını #1471 → #1475 → #1480 → #1490 |
| #1468, #1439, #1204, #1205, #1208 | main'e doküman PR'ları; tren kuyruğu dışı |
| #1377 | `claude/tren-12` tabanlı eski taslak |
| #1093, #1099, #1102, #1109, #1155 | R9'daki eski taslaklar; değiştirilmez, kapatılmaz |
| #1097, #1150, #760 | Eski taslaklar; aday zinciriyle bağlantı görülmedi |

### 3.2 Aşama ayrımı (GOV-D9 + R10)

GOV-D9 (`docs/decisions/SINAN_KARARLARI_2026-11-14_KOD_ONCE_GOV_D9.md` satır 33, uygulama notları 37–42): iş başına
pin/OpenAPI/recovery üretimi yapılmaz; pinler tren head'inde bir kez üretilir; tam test ve tam CI tren head'inde koşar;
K3 iki, K1/K2 bir inceleme; main'e yalnız yeşil tam CI'lı ve incelemeli ağaç girer. R10 ek şartı: kırmızı veya başlamamış
kontrol başarılı sayılmaz; "trende düzelir" gerekçesiz kullanılmaz.

| Kontrol | PR'da üretilebilir mi | Birleşik tren adayında |
|---|---|---|
| Ön yüz birim testi, tsc, lint | Evet (PR CI) — ama pin işi önce kırmızı olunca atlanıyor | Evet |
| Backend birim/modül testleri | Evet — pin işi kırmızıyken atlanıyor | Evet |
| Recovery/release pin, ilişkisel envanter | Hayır (taban tren pin borcu taşıyor) | Evet, tek kez |
| OpenAPI, Designer, muhasebe/Settings snapshot | Yalnız tek sahip ve birleşik adayda | Evet |
| Gerçek SQL kabul | PR CI'da var, pin işi kırmızıyken atlanıyor | Evet |

**Sonuç:** Bugünkü tren tabanının pin borcu (main'in 150 commit önü) yüzünden hiçbir PR'ın CI'sı içerik testlerine
ulaşamıyor. Bu yüzden ilk işlem için "güncel başarı kanıtı" PR CI'sından gelemez.

### 3.3 Sabit geçici aday doğrulama talebi (taslak; başlatılmadı)

| Alan | İçerik |
|---|---|
| Amaç | Tren tabanı + tek aday PR'ın birleşik ağacında pinleri bir kez üretip tam CI'yı içerik testlerine kadar koşturmak |
| Kapsam (§9.1 sonrası güncellendi) | `claude/tren-13` @ 7040b66c + tek chore commit'i: #1445 için recovery/release yeniden pin ve `tools/relational_inventory/finance.txt`'e #1445'in 5 SQL fact satırı; yalnız üretici çıktısı. İsteğe bağlı ikinci aşama: aynı aday üzerine #1488 (`7bdd65d262500c7e05dfd7b69b48065f4424fa47`) mekanik birleşimi. #1441 dahil değil. |
| Kimlikler | Geçici dal `claude/tren-13-aday-1488-<zaman>`; taslak PR hedef `claude/tren-13`, birleştirilmez |
| Beklenen fark | Pin dosyaları (recovery 2145 / 461 migration, release manifest, guard parmak izleri) + `finance.txt` 5 satır; ikinci aşamada #1488'in 3 dosyası |
| Yetkili yazar | Tren oturumu (tek uygulayıcı) |
| Maliyet | GitHub-hosted CI (açık depo); ücretli kaynak yok. Bir tam CI koşusu (~1 saat) |
| Temizlik | Taslak PR kapatılır; geçici dal silinmesi ayrı izin (silme engeli aşılmaz) |
| Çıktı | Pin üreticisi exit kodları, CI run kimliği, içerik testlerinin sonucu, SQL envanteri 3126 kaymasının nedeni |
| Durum | **Talep; Sinan kararı gerekir.** R11 açıkça "bu metin o denemeyi başlatmaz" diyor. |

### 3.4 Aday listesi (değişenler)

| PR | Değişen |
|---|---|
| #1488 | Recovery üreticisinin kapsamı yalnız `src/backend/` ve kök build-control dosyalarıdır (`tools/generate_recovery_surface_inventory.py` 21–46; seçim 4282–4309; sayaç 164: 2140). #1488'in üç dosyası (iki ön yüz, `tests/…/CashReceiptServiceTests.BankNotDecided.cs`) bu kapsama girmez; 2140 → 2145'in tamamı tren tabanındandır. Bu, SQL envanteri 3126 kaymasının da aynı nedenle olduğunu kanıtlamaz (#1488 bir test sınıfı ekliyor; birim testi, ilişkisel değil — doğrulanmadı). Tren oturumundan taban ve birleşik ağaç için iki ayrı kanıt istendi. Eski 2f10c095'teki Vitest/20-20 beyanı son koşu değildir. |
| #1441 | Değişmedi: ilk hatalar mimari test grubu, mimari bağımlılık koruyucusu, npm audit; toplayıcılar bağlı. Güncel taban ve K3 kanıtı gerekli. |
| #1440 | OpenAPI ve `ShellCapabilityRegistryAuthorities.cs` çakışması: çözüm tek yazarla (PR yazarı) ve birleşik adayda OpenAPI tek sahip (tren). |
| #1472 | Katalog satırı ≠ rol ataması; iki boş/YOK rol satırı yetki ataması sayılmaz. #1441 bağımlılığı sürer. |
| #1492 | **Head yine değişti:** `51d366a57656686816da2c154c1baf5089b18a20` (23.46.54 UTC); R11'deki 6aaff326 ve eski ca5c3ed kullanılmaz. `PartyLedgerService.cs` (+7) ve yeni `PartyLedgerService.CompanyCards.cs` değiştiriyor; #1469 de `PartyLedgerService.cs`'i (+39/−9) değiştiriyor. **#1469 devri bitmeden ikinci aktif yazar kuralıyla çakışıyor**: #1492 bu dosya için bekler; yazarına bildirilir. Ortak dosyalar ayrıca: `FinanceModuleExtensions.cs` (ikisi), `tools/relational_inventory/finance.txt` (ikisi), `PlatformTenantQueryFilterBypassGuardTests.cs` (ikisi). İstenen kanıt: liste, ayrıntı, bakiye ve kesim tarihinde kart ve iade etkileri kaybolmuyor; kart borcu karta geçiyor; yeni kasa/banka hareketi yok; iptal eski ekonomik gün ve önceki kayıtla ilişkili. ExchangeRateText dövizli kapsam ve NEEDS-SINAN ayrı. 32/33 ve BuildTimeContract beyanı son birleşik içerikte doğrulanacak (doğrulanmadı). |
| #1493 | Eldeki, dışarıdaki ve yoldaki stok ile güncel TL değeri ayrı istenir; eksik maliyet sıfır sayılmaz; güncel karşılık geçmiş tarihli mutabakatın kanıtı değildir. Snapshot ve OpenAPI tek sahipte. |
| #1471 → #1475 (→ #1480 → #1490) | Gerçek taban zinciri. Dosya kesişimi (#1475/#1485 13 dosya; #1476/#1477 21; #1478/#1481 12) zorunlu sıra değildir. |
| #1489 / #1491 | L04 10/10 beyanı birleşik SHA'ya bağlanacak. |

## 4. Dört hat

### 4.1 H sırası (R10 §6.2/§6.4 farkı giderildi)

Tek sıra: **MRK-181 (kimlikli + kimliksiz yol + sayım) → AG-180 → AG-182 → AG-041 kalanı.** PANO ve `oturumlar/H.md`
bu sıraya çekildi. AG-182'ye 24 Aralık'ta açık bir dar çalışma aralığı ayrıldı.

### 4.2 Tek kapasite hesabı (tahmin; ölçüm değil)

| Gün | H (22 Ara açılır) | UX/menü |
|---|---|---|
| 20 Ara | — | AG-181 BOYAMA (AG-179 yazıldı: 6a8af55d) |
| 21 Ara | — | AG-181 tamamlanır, kalan fark kayda geçer |
| 22 Ara | MRK-181 (iki yol + sayım, test metinleri) | Tek Finans ekranı (devir AG-181 kaydından sonra) |
| 23 Ara | AG-180 boy kesme onay/yeniden onay | Finans ekranı |
| 24 Ara | AG-182 TUB-004 (dar aralık) | Finans ekranı; #1478 çözüldüyse iki Satış entegrasyon satırı |
| 25 Ara (akşam kesimi) | AG-041 kalanı (PlanDetailPage.tsx, httpPort.ts) — **sığmayabilir** | Tampon |

- Yetişmeyebilecek iş: **H'de AG-041 kalanı** (plan–sipariş bağı ekranı ve üretim ihtiyacı listesi). Kaybedilecek tarih
  25 Aralık; etkisi 4 Ocak'ta bağın ekrandan kurulamaması (arka uç ucu var). AG-041 kapsamdan çıkarılmadı.
- UX'te #1478 entegrasyonu #1469 → #1474 → #1478 zincirinin tren girişine bağlı; zincir girmezse 25 Aralık'a kalmaz.

### 4.3 Hat tablosu

| Hat | Tek yazar | 25 Ara tahmini | Eksik kanıt | 4 Ocak'ta kapalı kapsam |
|---|---|---|---|---|
| DİLME | UX (AG-179 yazıldı) + sunucu bulgusu sahipsiz | Ön yüz hazır (yazılmış test) | Geçmiş test; tanımsız dilme planı onay kapısından geçebiliyor (`hazirlik/21` §6.6); operatör kabulü | Revizyonda net en değiştirme; tanımsız plan onayı kapanmazsa hat |
| BOY KESME | H (AG-180) | 23 Ara | Onay yolunda motor çağrısı; geçmiş test; operatör kabulü | Hat, AG-180 yetişmezse |
| BORU/PROFİL | H (AG-182) | 24 Ara | Ölçek ayrımı; geçmiş test; paket (URT-D27) ve AG-020 kanıtı; operatör kabulü | **Karar 2:** TUB-004 yetişmezse hattın tamamı; yetişse de diğer kabul kanıtı eksikse hat |
| BOYAMA | UX (AG-181) | 21 Ara | Dört alan; geçmiş test; operatör kabulü | Kısmi gösterim, fiilî fark, boyama dışı sarf (karar bekleyen başlıklar) |

**BORU/PROFİL yetişme planı ve ilk bağımlılık:** H 22 Aralık'ta açılır (O-3; daha erken değil). MRK-181 ve AG-180'den sonra
24 Aralık aralığı. İlk gecikme bağımlılığı: **H'nin açılışı ve öndeki iki işin bir günü aşması.** Hattı açmak için ayrıca
geçmiş test (ayrı çalıştırma onayı) ve operatör kabulü gerekir; bunlar 25 Aralık'tan sonra prova penceresine kalır.

### 4.4 H — kimliksiz yolun erişilebilirliği (salt okuma, tren 7040b66c)

- Tahsis kimliği istemciden gelmez; sunucuda türer: `ManufacturingInventoryInputIssueHost.cs` 113–134 —
  `orders.FindPlanInputAllocationAsync(stored.PlanId, command.ParentLabelId)`; bulunamazsa `AllocationId = null`,
  `PlanId = null` gider ve katılımcı `CurrentFreePositionAsync` yolunu kullanır (satır 133–136).
- Yani kimliksiz yol, emrin planında o etiket için plan girdi tahsisi bulunmadığında erişilir. Böyle bir etiketin
  çıkışını Manufacturing tarafında engelleyen önkoşul bu turda bulunmadı (doğrulanmadı; test koşulmadı).
- `StockAllocation.ExitLeavesActiveAllocations` (Domain `StockAllocation.cs`:164) hurda, tedarikçi iadesi ve mal kabul
  ters kaydı çıkışlarında kullanılıyor; üretim çıkışının iki yolunda kullanılmıyor. H'nin işi bu kuralla tutarlılığı
  göstermektir.
- Kabul (R11): 100 kg/10 adet, başkasına 60 kg/8 adet; serbest 40 kg/2 adet. Kimlikli ve kimliksiz yolda 30/3 ret, 30/2
  geçebilir; sayım 70/7 ret, 70/8 geçebilir; kg baskın karşı örnek 41 kg/1 adet ret. Eski sürüm, tam sınır, eksik adet,
  eşzamanlı bırakma, bırakma sonrası, aynı komut tekrarı. Rette stok hareketi, tahsis tüketimi veya gerçekleşme yok.

## 5. Banka ödemesi ve tek ekran devri

- **Seçilen ekran (geçici, Finans ölçümüyle teyit edilecek): DBS-2.**
  Gerekçe:
  - DBS-2'nin tek öncülü #1470 (DBS-1, 36 dosya, ön yüz dosyası yok).
  - KK-2'nin öncülleri üç PR'dır (#1479 → #1485 → #1492). #1492'nin head'i hâlâ değişiyor ve `PartyLedgerService.cs`'te
    #1469 ile çakışıyor. Bu yüzden KK-2, UX'i bekleyen bir dosya kuralına bağlar.
  - Finans'tan, iki ekranın kalan işini ve devrin boşaltacağı süreyi ölçmesi istendi. Ölçüm DBS-2'yi çürütürse seçim
    değişir ve kaydedilir.
- Devir koşulu: AG-181 tamamlanmış, kalan fark ve kanıt durumu kayda geçmiş. Tek ekran, tek yazar, tek devir zamanı.
  Boyama tamamlanmazsa UX kaydırılmaz.
- Finans gönderim kapsamı: `hazirlik/21` §9.2 dosya yolu; `GuardedManualBankPaymentService` esas. Görev kabulü ve dar
  dosya sınırı bekleniyor. Ortak şema, rol ve yeni izin bu karardan türemez.
- B bağımlılıkları: #1441 ve B'nin olay/outbox parçaları trende yok (doğrulandı: `AutomaticReceiptPrintInboxConsumerV1`
  ve `DocumentAlreadyPrinted` tren 7040b66c'de 0 eşleşme). B'nin altı test metni çalışma kanıtı bekliyor. Yetişmezse
  taslak/onay/kayıt yolu sürer; yeni geçiş ve otomatik baskı açılmaz.
- Fiilî kalan süre: 20 Ara 02.50 TR'den 25 Ara akşamına ~5,5 gün. Finans'ın DBS/KK zinciri (#1470 → #1492) ile gönderim
  işi aynı kapasiteyi paylaşır; sayım Finans'ın görev kabulüyle yapılacak.

## 6. A ve D7 (salt okuma)

- Normal onay (`SalesEndpoints.cs` 527–528) ve Work kararı (`WorkDecisionHostV1.cs` 902–913) aynı
  `ISalesDraftService.ApproveDraftAsync`'e gider; o da `StateCommandAsync` içinde Approve komutunda
  `RequireRevisionRequestFitAsync`'i çağırır (`SalesDraftService.cs` 500–505, 1068–1072). İkinci bir onay yolu bu
  okumada görülmedi (A ucu 25729733).
- `RequireRevisionRequestFitAsync` iki depo boşsa erken döner (`SalesDraftService.RevisionRequestFit.cs` 38–41). Bağlama
  yapılmadan kontrol etkin değildir. Sarmalayıcıların aynı servis örneğini koruyup korumadığı: A'dan istendi.
- Yarış (20 t temel, 12 t talep, 10 t'ye revizyon), 409 kodu, araya giren müşteri kabulü ve tekrar: A'dan istendi.
  Kaynak okuması çalışma kanıtı değildir. D1–D7 yalnız senaryo metni.
- "Yüklenen ≤ talimat" istisnasız genellenmez (`SalesDraftService.Cancellation.cs` 716–720; ApprovedPlanExcess).
  6 t + 4 t = 10 t yüklenen; 8 t'ye dönüş reddi beklenir.

## 7. Codex O-5 R10 (kaynak 507943f1; salt okuma kayıt)

Bu turda bulgu bazında kaynak doğrulaması **yapılmadı**; yalnız kayıt ve sahip adayı:

| Kimlik | Sınıf | Konu | Tek sahip adayı | Mevcut yetki |
|---|---|---|---|---|
| AG-058-41 | P1 | Kısmi teslimden sonra kalan değişikliğinde bağlı payın bırakılması (100/40/60 → 80: 40 bağlı, 20 bırakılır) | A (Satış) | Yok (salt okuma) |
| AG-058-44 | P1 | Pasif P / halef Q ile 6 Aralık'ta yeni satış faturası | E (Satış, sevkiyat, fatura) | Yok |
| AG-058-13 | — | 34 → 64 işlem (O-5 beyanı); 30 yeni anahtarın dökümü bekleniyor | Platform/sözleşme | Yok |
| AG-058-17 | — | Sipariş toplam sınırı ile satış aşım onayı sırası | E | Yok |
| AG-059-02 | — | 1.000 / 400 / 100 → net 500 (iade ters çevrilirse 600); #1469/#1492 kesişimi | Finans | Yok |
| AG-058-38, -39, -40, -42, -43, -45, -46, -47 | P2 | Kendi siparişinde karar düğmesi; başarılı tekrar; termin ekranı; fason fiyat listesi; pasifleştirme uyarı kaynakları; vergi kimliği türü düzeltmesi; tarihsel yabancı vergi kimliği; rapor görünümü tekrar anahtarı | Bulgu başına atanacak | Yok |

- İki yeni P1 otomatik P0, kart veya kod izni yaratmaz. Özette kanıtı olmayan ayrıntı kaydedilmedi.
- Sayımlar ayrı: teknik sicil 18 P1 + 30 P2 + 6 öneri = 54; 64 sözleşme farkı; 78 zorunlu görev; ekran bağları.
- Kapsam: 1.107 işlemden 664 izlenebilir (O-5 beyanı); eşlenebilen 551 (490 + 61); 113'ün tam anahtarı yok; geçmiş dâhil
  673–829, kalan 278–434 aralık. Tek sayıya indirilmez. O-5'e görev yok.

## 8. Açık riskler, çalıştırma ve O-8 (değişmeyen)

- MRK-246, 257, 043, 399; AG-058-15/16/25 ayrı; soğuk hadde dışarıda. Değişen kanıt yok.
- R11 ayrı çalıştırma izni vermez. `hazirlik/20` §8.2 talebi, tek sabit aday ve gerçek bağlama belli olunca yenilenecek
  (A 25729733, B 4fcfa726, C9, D1–D7, adet/formül sınırları, Printing testleri, istemci/şema karşılaştırması). §3.3 ayrı
  bir CI talebidir.
- O-8: sabit aday, yalıtılmış ortam, ayrılmış test veritabanı, yürütücü, bağımsız onaycı, yedek ve geri yükleme kanıtı
  eksik. Prova ve test DB migration'ı ayrı izin. 4 Ocak hazır beyanı yok.

## 9. R11 sonrası gelen kanıtlar (19 Ara 23.47–23.55 UTC; diğer oturumların verisi, onay değil)

### 9.1 Tren — #1488'in iki ayrı kanıtı (yerel ölçüm, yazım yok)

- **Recovery 2140 → 2145:** main `ca8e2c6c` 2140; tren `7040b66c` 2145; tren + #1488 birleşik yerel ağaç (itilmedi,
  tree `33e73110`) 2145, liste tren ile aynı. Artan 5 dosyanın hepsi trende zaten olan **#1445** (`70b657cb`)
  kaynaklı (ExpensePaymentService.RecordApproval.cs, `20261215110653_AddExpensePaymentRecordApproval` migration +
  Designer, iki WorkInbox kaynağı). Migration 460 → 461. Yalnız tren head'inde yeniden pin kapatır; #1488 kapatamaz.
- **SQL envanteri 3126 (ayrı neden):** `tools/verify_rcsi_relational_acceptance.py` BROAD listesi
  `tools/relational_inventory/*.txt`'ten 3126 ad okur. Keşfedilen fazlalık: #1445'in 5 SQL fact'i `finance.txt`'te yok.
  Test kaydı eksiği; recovery'den bağımsız. #1488 SQL fact eklemez. #1441 bu 5'i kendi 6 fact'iyle ekliyor.
- Sonuç: #1488'in kırmızısı tren tabanının iki pin/kayıt borcundan gelir; #1488'in içerik testleri hiç koşmadı.
  Tren oturumunun GOV-D9 ayrımı §3.2 ile aynı.
- Tren oturumunun geçici aday önerisi: tren + #1441 + tek chore(pins). Bu kaydın önerisi daha dar: **tren + yalnız
  taban borcunu kapatan tek chore commit'i** (#1445 için yeniden pin ve `finance.txt`'e 5 satır; yalnız üretici
  çıktısı ve envanter satırı). #1441 K3'tür, kendi kırmızıları ve inceleme şartı vardır; tabanın yeşile dönmesi onun
  kanıtına bağlanmaz. Karar Sinan'da (talep §3.3 bu dar biçimle güncellendi).

### 9.2 UX/menü — AG-181

- `claude/ux-menu-20261208-ag181` @ `e5299e2c976f0293463dff170c4a19d52584c01e` (taban 7040b66c; bildirilen ilk commit). 23.56 UTC'de `ls-remote` ucu
  `03143722b1e910080bca0ffb4ced0755ae2dcbd6` gösteriyor (genişletilmiş kabul için ek commit; içeriği henüz bildirilmedi). Dosyalar: `PaintSelectionEditor.tsx`, `PaintSelectionEditor.test.tsx` (6 test metni), `paintSelectionText.ts`.
  Kök neden: dört alanın girişi yoktu, seçim her alanı null nesneden kuruluyordu. Test, tsc ve lint koşulmadı.
- Açık: geçersiz alan null gönderiliyor, uyarı var ama kaydı engellemiyor (bağlantı PlanCreatePage/PlanEditForm'da —
  aynı yazarın AG-179 dosyaları; kapsam içi takip). perimeterMm'in sunucu ölçeği teyit edilmedi. Hız yokken kısmi
  önizleme (MRK-400) sunucu tarafında açık ve karar bekleyen başlık.
- Genişletilmiş kabul (önizleme, kaydetme, geri okuma, sürüm, renk, hazırlayan/onaylayan) aynı dalda sürüyor.
- **Finans ekranı devri henüz yapılmadı:** AG-181 kalan fark ve kanıt durumu kayda geçmedi.

### 9.3 B

- Değişiklik yok (`4fcfa726`). Bugün hiçbir Finance komutu baskı olayını yayımlamıyor (tetik yok). Finans'ın olay adı ve
  geri çekme sözleşmesi kesinleşince B tüketici aboneliğini ekleyecek (devir tablosu sıra 4). Altı test çalıştırma
  kanıtı bekliyor.

### 9.4 A — D7 ve yeni bulgular (kaynak okuması; çalışma kanıtı değil)

- D7: REST ve Work aynı `ApproveDraftAsync` → `StateCommandAsync` → `RequireRevisionRequestFitAsync` kancasına varır.
  DI'da tek örnek; With*Safety ve WithRevisionRequestFit alan kurup aynı örneği döndürür. Bağlama sonrası iki yol da aynı
  çelişkide 409 `sales_revision_conflicts_requests` verir. Kanca replay kontrolünden sonra çalışır; 409 kaydedilmez.
- **Yeni bulgu 1 — müşteri kabulü:** Kanca yalnız ApproveV1'de çalışıyor. Revizyonu tamamlayan son adım
  RecordCustomerAcceptanceV1 ise talep çelişkisi orada yeniden ölçülmüyor. Ayrıca HoldOf iç onay verilmiş ama müşteri
  kabulü bekleyen revizyonu yürürlükte sayıyor; sevk tavanı ise son kabul edilmiş revizyonu esas alıyor. İki kural
  hizalanmalı.
- **Yeni bulgu 2 — yarış penceresi:** Talep komutu satırı revizyon açılmadan önce okuyup defter kaydını onayın defter
  okumasından sonra yazarsa, ikisi birlikte geçebilir; ortak kilit ya da sürüm belirteci yok. Öneri: talep/tahsis kaydı
  sipariş başlığı sürümünü eşzamanlılık koşulu yapsın ya da onay satır defter sürümlerini koşul alsın.
- **Taban:** shipped ≤ loaded istisnasız; loaded ≤ instructed istisnalı (`Loaded − Instructed ≤ ApprovedPlanExcess`).
  Onaylı plan fazlasıyla yüklenen miktar son onaylı miktarı aşarsa geri çekme below_floor ile durur — ihtiyatlı, ama
  meşru bir geri çekmeyi de engelleyebilir. **İşletme kararı gerektirir** (açık; bu turda sorulmadı, 4 Ocak'ı
  engellemez çünkü davranış ihtiyatlı yönde).
- Stoklu ürün faturası koruması sevk tabanından geliyor; ayrı "stok satırı faturalanan" okuması yok — kaynaktan
  doğrulanacak.
- Kapsam: bulgu 1 ve 2'nin düzeltmesi A'nın AG-110 (C5) kendi Satış dosyaları içindedir; yalnız kod ve test metni olarak
  A'ya açıldı. Ortak kayıt dosyası ve şema yok; şema gerekiyorsa ayrı getirilir.

### 9.5 Ek (19 Ara 23.56–23.57 UTC)

- **AG-181:** UX `03143722b1e910080bca0ffb4ced0755ae2dcbd6` = e5299e2c + yalnız test commit'i. Kanıt seviyesi "yazılmış
  test". Yol bazında: önizleme, kaydetme (`sameProcessSpec` doğrulaması), geri okuma, sürüm ve renk korunuyor;
  hazırlayan ≠ onaylayan mevcut (`self_approval` 422). Kalan: (1) geçersiz alanın kaydı engellemesi — UX'e kapsam içi
  açıldı; (2) perimeterMm ölçeği; (3) MRK-400 sunucu. **Finans ekran devri kalan fark (1) yazılıp bildirilince
  başlar** (R11: form tamamlanınca); ekran seçimi Finans ölçümünü bekliyor (geçici DBS-2).
- Birleşik aday notu: `PlanCreatePage.test.tsx` ve `PlanEdit.test.tsx` iki dalda değişiyor; metin çakışmasını aynı
  yazar çözer.
- **Dar geçici aday için engel (tren oturumu):** #1445'in iki mimari guard borcu üretici çıktısı değil, incelenmiş guard
  kaydıdır: (1) `20261215110653_AddExpensePaymentRecordApproval` içindeki `migrationBuilder.Sql` için
  ReviewedMigrationMutationSources kaydı; (2) ExpensePaymentService'in FinanceDbContext kullanım sayısı 5 → 9. Bugün
  yalnız #1441'de (68cd81f9). Bunlar #1441 olmadan eklenmezse ArchitectureTests iki kalemle kırmızı kalır.
  Seçenekler: (a) "kısmi yeşil" — kırmızı başarılı sayılamayacağı için **bu kayıt kabul etmez**; (b) #1441 sahibinden
  yalnız bu iki guard kaydını içeren küçük K3 PR (iki bağımsız inceleme), adaya eklenir — **öneri**; (c) #1441'i adaya
  dahil etmek — #1441'in kendi kırmızılarını adaya taşır.
- **AG-181 tamamlandı (yazılmış test; 20 Ara 00.01 UTC):** `169e0e3b8bfba33d6e529c9d37711ea5241b4e6b` = 03143722 + geçerlilik
  bağlantısı (`onValidityChange`; PlanCreatePage/PlanEditForm geçersiz alanla önizleme ve kaydı reddediyor; 3 test metni).
  perimeterMm/pieceLengthMm sunucu ölçeği 3 ondalık (UX kaynakla teyit etti: PlanProcessSpec.cs 22/45/47,
  ManufacturingDbContext HasPrecision(18,3)). **Devir koşulu sağlandı**; devir, Finans'ın ekran ölçümü ve dar dosya sınırı
  gelince tek seferde yapılır (ekran sınırı olmadan UX'in Finans dosyalarıyla çakışma riski var). Kapsam dışı kalanlar:
  MRK-400, fiilî − teorik fark, onay sonrası adımlar, operatör kabulü.
- **A — bulgu 1 ve 2 yazıldı (20 Ara 00.02 UTC; derleme/test yok):** `claude/baglanti-talepler-20261220` @
  `3a979c01671f88ba4f335eaa04eb07d486ee73e4` (25729733'ten 12 dosya, +337/−28). Şema, sütun, migration ve ortak dosya
  değişikliği yok (A beyanı). Bulgu 1: yürürlükteki revizyon müşteri kabulü gerekiyorsa son kabul edilen arşivdir; kanca
  kabul adımında da ölçülür (bağlama yapılana kadar kapalı). Bulgu 2: sipariş başlığı sürüm çiti (`SalesOrderVersionFence`)
  talep ve bağlantı değişikliklerinde; eşzamanlı değişimde 409 `concurrent_change`. Yan etki: talep kaydı, siparişi
  eşzamanlı okuyan başka sipariş komutunu 409 ile yeniden okumaya döndürür. Sözleşme değişikliği
  (`ChangeShipmentRequestsAsync` zorunlu çit parametresi) Sales dışında çağıran bulunmadı (bu oturumun `git grep`'i).
  6 birim test metni; gerçek SQL iki bağlantılı yarış kanıtı trende. K3 (eşzamanlılık) → iki bağımsız inceleme gerekir.
- **#1493 (tren bildirimi, 20 Ara 00.36 UTC; veri):** head `b381efb993a78594c44c467860b411fd4596be8b` (c5194bb4'ten
  ilerledi), taban `claude/ip08-m1-mutabakat`. İki K3 inceleme kimliği bildirildi (6427306890, 6427312391; ortak hesap,
  bağımsızlık kanıtı ayrıca). Yazar sırası #1477 → #1476 → #1493. Bu kaydın notu: c5194bb4'te
  `TrainCompletionHostComposition.cs` (ortak kayıt) ve Inventory'ye yeni dosyalar vardı; ortak kayıt yazarı ve Inventory
  dosyalarının sahibi teklifte ayrıca gösterilmeli. Kendiliğinden sıraya alınmadı.
