# Belge ve otomatik yazdırma — devir notu (AG-111 / AG-112 / AG-113), 20 Aralık 2026

- Dal: `claude/belge-yazdirma-20261220` (başlangıç `origin/claude/tren-13` @ `507943f12443005ab258921eb249856eb6a6723d`).
- Yetki: O-3 (Sinan, 19 Aralık 2026). Kaynak karar: K-05 (`docs/handoffs/TAMAMLAMA_2026-12/KARARLAR.md`,
  `origin/claude/pano-kararlar-20261219`). Mimari öneri: `docs/adr/ADR-PRT-001-print-queue-and-receipt-auto-print.md` (**OPEN**).
- **Hiçbir şey derlenmedi, tip denetimi yapılmadı, hiçbir test/SQL/E2E çalıştırılmadı** (19 Aralık yetki güncellemesi:
  derleme/tip denetimi de yok). Aşağıdaki "yazıldı" ifadeleri "kod olarak var, kanıtsız" demektir. **İş bütünleşik veya
  çalışır değildir**: aşağıdaki bağlantılar yapılana kadar hiçbir parça host'ta çalışmaz.
- Koordinatör düzeltmesi (19 Aralık): `GoymenERP.slnx`, `GoymenERP.Api.csproj` ve `FinanceModuleExtensions.cs` değişiklikleri
  yeni bir commit'le geri alındı; gereken satırlar aşağıda.

## Durum

| Görev | Durum | Not |
|---|---|---|
| AG-112 baskı işi kaydı/kuyruk/geçmiş | **Kod yazıldı, doğrulanmadı** | Yeni `Printing` modülü, migration (THROW 52701), servis, uç noktalar, ön yüz ekranı. Bağlanmadı (aşağıda). |
| AG-113 tetikleyici | **Kapalı — doğrulanmış geçiş yok** | Olay sözleşmesi, outbox yazıcısı ve tüketici hazır; hiçbir Finance komutu yayımlamıyor. Sinan R6 analizi: üç akışın hiçbirinde "orijinal dekont + hazırlayanın onaya gönderme geçişi" yok (aşağıda). Taslak adayı kaldırıldı; `Finance:ReceiptAutoPrint:Trigger` yalnız `None`, `Enabled` varsayılan kapalı. |
| AG-111 (AI kapalı kısım) | **Kod yazıldı, doğrulanmadı** | `DocumentVaultManualBankPaymentDocumentValidationPortV1`: dekont Documents kasası üzerinden doğrulanır. Bugün port yalnız `Unavailable` yanıt verdiği için hiçbir banka ödemesi dekont adlandıramıyordu. AI okuma/ayrıştırma kapsam dışı. |
| Fiziksel yazıcı | **Yapılmadı (kapsam dışı)** | Yalnız `IPrinterDispatchPortV1` + üretimde görünür hata veren adaptör + test adaptörü. |

## OPEN-PRINT-03 akış analizi (Sinan R6, 19 Aralık 2026)

Ölçüt: baskı yalnız **hazırlayanın orijinal dekontu kontrol edip kaydı onaya başarıyla gönderdiği doğrulanmış geçişte**
başlar. Taslak kaydı, dosya adı değişikliği, yetkili onayı ve finansal kayıt **tek başına** baskı başlatmaz; geçişi olmayan
akışta baskı kapalı kalır; tetikleyici uydurulmaz; yeni mali onay kademesi açılmaz. Satır numaraları taban
`507943f` (= bu dalda değişmemiş Finance dosyaları) içindir; `F = src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure`.

**Sonuç: üç akışın hiçbirinde ölçütü karşılayan doğrulanmış geçiş yok → hiçbir Finance komutu olay yayımlamaz; kod
değişikliği yapılmadı.** Önceki taslak adayı (`ManualBankPaymentDraftDocumentNamed`) kaldırıldı;
`FinanceReceiptAutoPrintTriggerV1` yalnız `None` değerini taşır. Olay sözleşmesi, outbox yazıcısı
(`FinanceReceiptDocumentOutboxV1`) ve Printing tüketicisi, seçilen geçişe bağlanmak üzere hazır bekler.

### 1. Banka ödemesi (manuel giden banka ödemesi, R47)
- Bugünkü sıra:
  - `DraftSaveAsync` (`F/ManualBankPaymentService.cs:62`): oluşturur/tamamen değiştirir; durum `Draft`. İsteğe bağlı
    `LinkedDocument` (kasa belgesi + sürüm) `ResolveLinkedDocumentAsync` ile doğrulanır (`:143`), satıra yazılır (`:817`).
    Doğrulama portu bugün yalnız `Unavailable` döner; kasa adaptörü bu dalda yazıldı
    (`DocumentVaultManualBankPaymentDocumentValidationPortV1`, bağlanmadı).
  - Taslak kaydedildiği anda onaycının iş kutusuna düşer: `WorkInbox/FinanceManualBankPaymentWorkInboxSourceV1.cs:57`
    (`Status == Draft`). Ayrı "onaya gönder" komutu yok.
  - `ApproveAsync` (`:181`): onaycı ≠ hazırlayan (`ManualBankPaymentValidator.CanApprove`, Contracts
    `ManualBankPaymentV1.cs:172`; çağrı `:215`); durum `Approved` (`:240`).
  - `RecordAsync` (`:254`): banka sonucunun açık teyidiyle tek para olayı; durum `Recorded` (`:389`).
- Ölçüt: orijinal dekont referansı **var** (taslakta); hazırlayanın açık "kontrol ettim, onaya gönder" geçişi **yok**
  (taslak kaydı = onaycıya görünür olma). → **Baskı kapalı.**
- Önerilen değişiklik (yeni onay kademesi değil): hazırlayanın ayrı bir **gönderim komutu**
  (ör. `finance.manual-bank-payment.submit`): `Draft` + bağlı dekont varken hazırlayan "Kontrol ettim ve onaya gönder"
  der; `SubmittedBy/SubmittedAtUtc` ve gönderilen dekont sürümü kaydedilir; olay bu komutun kaydıyla aynı işlemde
  yazılır. Gerektirdikleri: Finance migration (iki sütun + check), komut/izin/OpenAPI/ekran, ve **karar**: onay komutu
  yalnız gönderilmiş taslağı mı kabul etsin, iş kutusu gönderilmemiş taslağı göstermesin mi? Bu, mevcut onay akışının
  kuralını değiştirir (K3, para akışı) → Sinan kararı ister. Taslak yeniden düzenlenirse gönderim düşer mi? → karar.

### 2. Masraf ödemesi (FNS-D208 önce kayıt, sonra onay)
- Bugünkü sıra:
  - `DraftSaveAsync` (`F/ExpensePaymentService.cs:71`): yeni taslak `RecordApproval = AwaitingRecord` (`:145`).
  - Eski sıra `ApproveAsync` (`:165`) yalnız FNS-D208 öncesi taslaklar için; önce-kayıt taslağını reddeder.
  - `RecordAsync` (`:238`): `recordFirst` (`:292`) → durum `Recorded` (`:363`), `RecordApproval = Pending` (`:368`),
    muhasebe olayı aynı kayıtta (`:375`). Yani **onaya gönderme ile finansal kayıt aynı komut**.
  - Sonra başka kişi: `ApproveRecordedAsync` / `RejectRecordedAsync` (`F/ExpensePaymentService.RecordApproval.cs:38`, `:53`).
- Ölçüt: kayıtta **orijinal dekont referansı yok** (ne alan ne kasa sahip portu: `finance.expense-payment` sahip türü
  yok); onaya geçiş finansal kayıtla aynı ("finansal kayıt tek başına baskı başlatmaz"). → **Baskı kapalı.**
- Önerilen değişiklik: (a) masraf ödemesine banka ödemesindeki gibi dekont referansı (`LinkedDocumentId/Version`, kasa
  doğrulaması) + `finance.expense-payment` kasa sahip portu — Finance migration; (b) `RecordAsync` isteğine hazırlayanın
  açık "Orijinal dekontu kontrol ettim ve onaya gönderiyorum" teyidi (yalnız `recordFirst` yolunda, dekont bağlıyken).
  Yeni kademe yok: mevcut `AwaitingRecord → Pending` geçişine bağlanır. Karar gereken: banka çıkışlı masraf ödemesinde
  dekont kayıt anında zorunlu mu (yoksa teyitsiz kayıt baskısız mı kalır)?

### 3. Banka tahsilatı (manuel tahsilat, banka hesabına)
- Bugünkü sıra: `DraftSaveAsync` (`F/ReceiptDraftService.cs:91`) → `RecordAsync` (`:477`) → `Stage = Recorded` (`:682`).
  Onay bekleme yalnız **kasa** tahsilatında: `if (cashReceipt) ApprovalStatus = Pending` (`:687`); onay/red
  `F/ReceiptDraftService.CashApproval.cs:33`, `:43`. Banka tahsilatında onay adımı **yok**.
- Dekont: kayıt üzerinde referans alanı yok; yalnız kasada `finance.manual-receipt` sahip bağı (B-26) ile belge eklenebilir.
- Ölçüt: onaya gönderme geçişi **yok**, kayıt-düzeyi orijinal dekont referansı **yok**. → **Baskı kapalı.** R6 gereği
  yeni onay kademesi önerilmez; banka tahsilatı bu baskının kapsamı dışında kalır. Kapsama alınması ancak Sinan banka
  tahsilatına bir onay adımı kararı verirse (ayrı karar) ve dekont referansı eklenirse mümkündür.

### Değişmeyen kurallar (kodda olan)
- Yalnız orijinal belge (`PrintContentMode.OriginalOnly`, tek kopya); aynı şirket + aynı belge için en fazla bir otomatik
  iş (`UX_PrintJobs_AutomaticTrigger`); tekrar teslim ikinci iş üretmez.
- Yazıcı sonucu belirsizse **otomatik yeniden basma yok**: iş "kuyrukta, gönderim yanıtsız" kalır; yalnız yetkili kişi
  `printing.jobs.retry` ile yeniden kuyruğa alır. Gerekçeli tekrar baskı ayrı iş ve ayrı yetkidir.
- Yazıcı arızası finansı geri almaz: Printing yalnız kendi şemasına yazar; olay Finance kaydı commit edildikten sonra okunur.

## Erken izole derleme (koordinatör, sabit sürüm `b0c592cba6`)
- Printing projeleri derlendi; `GoymenERP.Printing.UnitTests` 64/63. Başarısız olan
  `PrintingPersistenceModelTests.The_checks_hold_the_status_origin_and_original_only_rules` (check'ler çalışma zamanı
  modelinden okunuyordu) sonraki commit'te tasarım zamanı modelinden (`IDesignTimeModel`) okunacak şekilde düzeltildi;
  beklenti değişmedi. **Bu düzeltme o derlemede yeniden doğrulanmadı.**
- Vitest print testleri geçti; `tsc` hatasız (koordinatör ölçümü).
- `FinanceReceiptDocumentOutboxV1Tests` başlatılamadı (Finance.Infrastructure → Sales.Application derleme hatası, başka
  şerit). `InitialPrinting` Designer/Snapshot üretilemedi (dotnet-ef Api'yi derleyemedi, aynı neden). İkisi açık.

## Sinan R7 (OPEN-PRINT-03) — gönderim adımı önerisi

Karar ve öneri: `docs/adr/ADR-PRT-002-bank-payment-submission-step.md` (Öneri; kod yok, Finance durum geçişleri
değiştirilmedi). İçerik: dosya sahibi/dosya listesi (Finance migration dahil, şerit başına), gönderim adımının durum
geçişleri (Draft içinde alt durum; yeni kademe yok), eski taslakların geçişi ve değişiklikte gönderimin düşmesi, dekontun
sonradan gelmesi akışı, kabul senaryoları (tekrar gönderim, eski sürüm onayı reddi, eşzamanlı onay, dekontsuz gönderim,
yazıcı belirsiz sonuç), açık karar noktaları. Erken derleme kapsamı `b0c592cba6`; bu belge kapsam dışıdır.

## Koordinatörün sırayla ekleteceği satırlar (bu oturum yazmadı — dosya sınırı)

### İzinler (Oturum A: `ErpPermissions` + modül manifest'i; grant insan kapısı)
- `printing.jobs.read` — baskı kuyruğu ve geçmişini görme
- `printing.jobs.retry` — başarısız / yanıtsız işi yeniden kuyruğa alma
- `printing.jobs.reprint` — gerekçeli tekrar baskı (ayrı yetki; DEC-LBL-005 deseni: hangi role verileceği insan kararı)
- `printing.jobs.confirm` — gönderilen iş için "basıldı / basılmadı" kaydı
  (kaynak: `src/backend/Modules/Printing/GoymenERP.Modules.Printing.Application/Contracts/PrintingPermissionNamesV1.cs`)

### Yetenekler ve rota (Oturum A: `shell/capabilities.ts`, `ShellCapabilityRegistryAuthorities`)
- Yetenek kimlikleri (öneri, `src/print/printContract.ts` `PRINT_CAPABILITY`): `printing.jobs.read`, `printing.jobs.retry`,
  `printing.jobs.reprint`, `printing.jobs.confirm` — her biri aynı adlı izinden türetilir.
- Rota önerisi: `/baski-kuyrugu` → `PrintQueuePage` (`src/frontend/goymen-erp-web/src/print/PrintQueuePage.tsx`), menü:
  Belgeler altında "Baskı kuyruğu".

### KAPSAM.csv + sürüm notu (AI-D86)
- Yeni ekran: Baskı kuyruğu ve geçmişi (`/baski-kuyrugu`).
- Yeni uç noktalar: `GET /api/v1/printing/jobs`, `GET /api/v1/printing/jobs/{jobId}`,
  `POST /api/v1/printing/jobs/{jobId}/retry`, `POST …/reprint`, `POST …/physical-outcome`.
- AI aracı: bilerek yok (`-`; K-01 AI kapalı).

### Ortak kayıt dosyaları ve bileşim kökü (sırayla; bu oturum yazmadı)
1. `GoymenERP.slnx`: Modules altında `Organization` ile `Product` arasına `/src/backend/Modules/Printing/` klasörü ve üç proje
   (`GoymenERP.Modules.Printing.Application`, `.Domain`, `.Infrastructure`); test klasörüne
   `tests/GoymenERP.Printing.UnitTests/GoymenERP.Printing.UnitTests.csproj`.
2. `src/backend/GoymenERP.Api/GoymenERP.Api.csproj`: Documents.Infrastructure satırından sonra
   `<ProjectReference Include="..\Modules\Printing\GoymenERP.Modules.Printing.Infrastructure\GoymenERP.Modules.Printing.Infrastructure.csproj" />`
   (`PrintingRuntime/*.cs` bu olmadan derlenmez).
3. `FinanceModuleExtensions.cs`: **bugün satır yok.** Tetikleme geçişi seçildiğinde o komutun fabrikasına
   `FinanceReceiptAutoPrintRegistration.Resolve(provider)` geçirilir (yardımcı hazır, çağrılmıyor).
4. `TrainCompletionHostComposition`: `FinanceCreditOutboxEventSourceV1` kaydının yayın listesine
   `new(FinanceReceiptDocumentEventsV1.SubmittedForApproval, FinanceReceiptDocumentEventsV1.SchemaVersion)`.
   (Olmazsa tüketici aboneliği açılışta reddedilir.)
5. `Program.cs`: `builder.Services.AddPrintingHost(builder.Configuration, builder.Environment);`
   (`using GoymenERP.Api.PrintingRuntime;`; içinde `AddFinanceReceiptAutoPrint` + `AddPrintingModule` + tüketici kaydı var).
6. `Program.cs`: `AddFinanceModule` sonrasında `builder.Services.AddDocumentVaultManualBankPaymentValidation();`
   (`using GoymenERP.Api.DocumentsRuntime;` zaten var; `Replace` kullandığı için sıra bağımsız).
7. `Program.cs`: `app.MapPrintingEndpoints();`
8. `Program.cs`: Documents başlatıcısından sonra `await app.Services.InitializePrintingModuleAsync();`
   (`using GoymenERP.Modules.Printing.Infrastructure;`).
9. `Startup/DatabaseSchemaCompatibilityHealthCheck.cs`: `("printing", typeof(PrintingDbContext))`.
10. Ayar: `Finance:ReceiptAutoPrint:Enabled` (varsayılan `false`), `Finance:ReceiptAutoPrint:Trigger` (varsayılan `None`;
    OPEN-PRINT-03 karar verilmeden değiştirilmez), `Printing:AutomaticReceiptPrinterKey` (OPEN-PRINT-02).
    **Etkinleştirme insan kararıdır.**

### Trende tek seferde yenilenecek pin'ler (bu oturum dokunmadı)
- `contracts/openapi/goymen-erp-v1.json` + `OpenApiContractGenerationTests.cs` (5 yeni uç; `openapi-regenerate`).
- Kurtarma envanteri (`recovery-inventory-repin`): yeni DbContext `PrintingDbContext`, yeni migration
  `20261220090000_InitialPrinting`, `src/backend/` değişiklikleri.
- `PlatformTenantQueryFilterBypassGuardTests.cs` (`architecture-guard-repin`): yeni DbContext, migration'daki
  `migrationBuilder.Sql` (Down guard), `ManualBankPaymentService.cs` parmak izi (SqlClient kullanan, düzenlendi),
  `FinanceModuleExtensions.cs`.
- `tools/relational_inventory/printing.txt` (yeni; aşağıdaki gerçek SQL olguları yazıldığında).
- Test grubu doğrulayıcı pin'i (`test-naming-and-groups`): yeni test projesi `tests/GoymenERP.Printing.UnitTests`
  (slnx satırı madde 1'de).
- **Migration elle yazıldı** (`dotnet-ef` yok; Documents `InitialDocuments` emsali, Designer/Snapshot yok). Trende
  `dotnet ef migrations add` çıktısıyla karşılaştırılmalı; gerekiyorsa Designer + ModelSnapshot üretilmeli.

## Yazılan ama çalıştırılmayan testler
- `tests/GoymenERP.Printing.UnitTests/PrintJobDomainTests.cs` — geçişler, yeniden denenebilirlik, tetikleyici anahtarı,
  gerekçe, tek içerik modu.
- `tests/GoymenERP.Printing.UnitTests/PrintJobServiceTests.cs` — aynı belge tek otomatik iş; gönderildi ≠ basıldı;
  yazıcı hatası görünür ve fırlatılmaz; hedefsiz iş; yeniden deneme + replay; gönderilmiş iş yeniden denenmez; tekrar
  baskı ayrı yetki + gerekçe + yeni iş; basıldı yalnız gönderilmiş işte; eski sürüm çakışması; başka şirket görmez;
  okuma yetkisiz red; geçmiş sırası.
- `tests/GoymenERP.Printing.UnitTests/AutomaticReceiptPrintInboxConsumerTests.cs` — Finance üretici/tüketici sözleşme
  eşliği; katı çözüm (fatura/irsaliye kaynak türü, fazla alan, başka şirket/olay/sürüm → poison); bir olay = bir alım + bir gönderim.
- `tests/GoymenERP.Printing.UnitTests/PrintingPersistenceModelTests.cs` — filtreli benzersiz indeks, check'ler, eşzamanlılık
  belirteci, şirket-önce anahtarlar, Down guard (THROW 52701), geçmiş salt-ekleme, başka şirket satırı reddi.
- `tests/GoymenERP.Finance.UnitTests/FinanceReceiptDocumentOutboxV1Tests.cs` — outbox yazıcısı tek olay ve yalnız 9 alan
  (tutar/IBAN/cari yok); başka şirket, bilinmeyen kayıt türü, boş belge reddi; anahtar/tetik varsayılanları (`None` dışında
  değer yok, geçersiz değer açılışı durdurur). (Önceki `ManualBankPaymentServiceTests.ReceiptAutoPrint.cs` ve harness
  değişikliği kaldırıldı.)
- `src/frontend/goymen-erp-web/src/print/printContract.test.ts`, `PrintQueuePage.test.tsx` — çözücü; kuyrukta/gönderildi/hata
  ayrı metin, basıldı görünmez; yetkisiz; boş ≠ filtreli boş; 401/403/503/malformed; yeniden deneme yeteneğe bağlı; bilinmeyen
  sonuçta aynı anahtar; tekrar baskı gerekçesiz gönderilmez; basıldı yalnız gönderilmiş işte.

## Yazılmamış, trende gereken kanıt (K3: migration + modüller arası sözleşme)
- Gerçek SQL (`SqlServerRelationalAcceptanceTests` partial): (1) aynı belge için eşzamanlı iki teslim → tek iş
  (`UX_PrintJobs_AutomaticTrigger`); (2) şirket izolasyonu; (3) check'ler (Origin/StatusFacts/Content); (4) Down guard
  boş şemada geçer, iş varken `THROW 52701`.
- Gerçek SQL: Finance olayı komutla aynı işlemde (komut geri alınırsa olay yok); olay yeniden teslimi → tek iş.
- E2E: başarısız işi yeniden dene; tekrar baskı gerekçe ile.
- İki bağımsız exact-head inceleme (K3).

## NEEDS-SINAN (koordinatöre iletildi)
- Banka ödemesi: ayrı hazırlayan gönderim komutu eklensin mi; onay ve iş kutusu yalnız gönderilmiş taslağı mı görsün;
  gönderimden sonra düzenleme gönderimi düşürsün mü? (Analiz §1.)
- Masraf ödemesi: dekont referansı eklensin mi; banka çıkışlı masraf ödemesinde kayıt anında dekont + hazırlayan teyidi
  zorunlu mu? (Analiz §2.)
- Banka tahsilatı: onay adımı olmadığı için kapsam dışı; değişiklik ayrı karar ister. (Analiz §3.)
- OPEN-PRINT-01/02/04/05/06: ADR-PRT-001'de.
