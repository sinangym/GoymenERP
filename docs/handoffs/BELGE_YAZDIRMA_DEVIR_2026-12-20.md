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
| AG-113 tetikleyici | **Kod yazıldı, tetikleme noktası SEÇİLMEDİ** | Olay sözleşmesi, outbox yazıcısı ve tüketici hazır. Tetikleme noktası yapılandırılabilir (`Finance:ReceiptAutoPrint:Trigger`, varsayılan `None`; anahtar `Finance:ReceiptAutoPrint:Enabled` varsayılan kapalı). Yazılı tek aday `ManualBankPaymentDraftDocumentNamed` (banka ödemesi taslağına yeni dekont) **seçilmedi**: koordinatöre göre K-05'in "onaya başarıyla gönderdiğinde" karşılığı değil. Karar gelince seçilen komutta aynı yazıcı çağrılır. OPEN-PRINT-03. |
| AG-111 (AI kapalı kısım) | **Kod yazıldı, doğrulanmadı** | `DocumentVaultManualBankPaymentDocumentValidationPortV1`: dekont Documents kasası üzerinden doğrulanır. Bugün port yalnız `Unavailable` yanıt verdiği için hiçbir banka ödemesi dekont adlandıramıyordu. AI okuma/ayrıştırma kapsam dışı. |
| Fiziksel yazıcı | **Yapılmadı (kapsam dışı)** | Yalnız `IPrinterDispatchPortV1` + üretimde görünür hata veren adaptör + test adaptörü. |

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
3. `FinanceModuleExtensions.cs` → `CreateManualBankPaymentService`: `bankEvidence: …` argümanından sonra
   `receiptAutoPrint: FinanceReceiptAutoPrintRegistration.Resolve(provider)` (yardımcı: `FinanceReceiptAutoPrintRegistration.cs`).
   Bu satır yokken olay hiç yayımlanmaz.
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
- `tests/GoymenERP.Finance.UnitTests/ManualBankPaymentServiceTests.ReceiptAutoPrint.cs` — yalnız seçilmemiş aday nokta
  yapılandırıldığında: ilk dekontta tek olay (tutar/IBAN/cari yok), replay ve aynı belgeyle yeniden kayıt olay üretmez, farklı
  belge ikinci olay, reddedilen dekontta olay yok; anahtar kapalı **veya tetikleme noktası `None`** iken olay yok. (`ManualBankPaymentServiceTests.cs` harness'ına isteğe bağlı parametre eklendi.)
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
- OPEN-PRINT-03 (koordinatör Sinan'a iletti): banka ödemesi, masraf ödemesi ve banka tahsilatında hangi komut "onaya
  başarıyla gönderme" sayılır? Banka ödemesinde ayrı "onaya sun" komutu yok (Taslak → Onay → Kayıt). Taslak kaydı aday olarak
  yazıldı ama **seçilmedi**; varsayılan nokta `None`.
- OPEN-PRINT-01/02/04/05/06: ADR-PRT-001'de.
