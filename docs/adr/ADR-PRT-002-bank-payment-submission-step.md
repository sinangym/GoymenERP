# ADR-PRT-002: Banka ödemesinde "Kontrol ettim ve onaya gönder" adımı ve dekont otomatik baskısı (öneri)

- Durum: **Öneri; iş kuralları Sinan R8 ile karara bağlandı (20 Aralık 2026).** Finance kodu yazılmadı; Finance durum
  geçişleri değiştirilmedi. Uygulamayı Finans (FX/DBS/kart) oturumu yapar (R9: atandı; kabul ve yazma onayı bekliyor).
- Tarih: 2026-12-20
- Karar sahibi: Sinan Göymen. Yazan: Claude Code oturumu (belge-yazdirma şeridi). Bu belge sunum içindir.
- İlgili kararlar: K-05; Sinan R6 ve R7 (OPEN-PRINT-03); FNS-D87, FNS-D118, FNS-D206, FNS-D208, FNS-D216; R47 (manuel
  banka ödemesi); ADR-PRT-001; AG-111, AG-112, AG-113.
- Erken derleme kapsamı: `b0c592cba6a37935da136ee61d4a79c2670aa21f`. Bu belge o kapsamın dışındadır.

## R7 kararı (özet)

- **Banka ödemesi.**
  - Hazırlayanın açık "Kontrol ettim ve onaya gönder" adımı bir iş kuralıdır.
  - Yalnız başarıyla gönderilmiş **güncel sürüm** onaylanabilir.
  - Mevcut bağımsız onay korunur; ikinci bir yönetici onayı yoktur.
  - Hazırlayanın kontrolü, ödemenin yapıldığının kanıtı değildir.
- **Dekont.**
  - Orijinal dekont gönderim anında mevcut ve doğrulanmışsa tek bir otomatik baskı işi oluşur.
  - Dekont banka işleminden sonra oluşuyorsa boş belge veya ERP özeti basılmaz.
  - Taslak kaydı baskı üretmez. Aynı belge ikinci kez otomatik basılmaz.
- **Masraf ödemesi.** Her işlemde banka dekontu şartı yoktur; banka ve kasa masraflarının belge gereksinimleri ayrıdır.
  Doğrulanmış gönderim adımı ve orijinal dekont yoksa otomatik baskı kapalıdır.
- **Banka tahsilatı.** Otomatik baskı şimdilik kapalıdır. Bu, tahsilat işlevini kapsam dışına çıkarmaz.
- **Fiziksel yazıcı.** Bağlanmaz.

## 1. Dosya sahibi ve dosya listesi

Kural: Finance durum geçişleri, migration ve onay kuralı **Finans (FX/DBS/kart) oturumunun** işidir (Sinan R9, 20 Aralık: **atandı; sorumluluk kabulü ve sınırlı yazma onayı
bekliyor** — atama tek başına yazma izni vermez, koordinatör işler) (K-02: Codex yalnız bağımsız incelemecidir, yazar değildir). Ekranlar
**Claude ön yüz şerididir**. İzin, yetenek, OpenAPI, KAPSAM ve pin'ler koordinatörün tren adımındadır. Printing tarafı
**bu şerittir (belge-yazdirma)**. Gönderim adımı migration ve para onay kuralı içerdiği için **K3** sınıfındadır: iki
bağımsız exact-head inceleme ve gerçek SQL kanıtı gerekir.

| Parça | Dosya | Şerit |
|---|---|---|
| Satır alanları | `Finance.Infrastructure/Persistence/FinanceRows.cs` (`ManualBankPaymentRow`: `SubmittedBy`, `SubmittedAtUtc`, `SubmittedVersion`) | Finans (FX/DBS/kart) oturumu — atandı, kabul ve yazma onayı bekliyor |
| Model ve check | `Finance.Infrastructure/Persistence/FinanceDbContext.cs`: `CK_ManualBankPayments_Submission`. Alanların üçü birlikte ya dolu ya boştur; `SubmittedVersion = Version` ancak durum `Draft` ise anlamlıdır. | Finans (FX/DBS/kart) oturumu — atandı, kabul ve yazma onayı bekliyor |
| Migration | `Finance.Infrastructure/Persistence/Migrations/<ts>_AddManualBankPaymentSubmission.cs` + Designer + Snapshot. `Down`, gönderilmiş taslak varken `THROW 5xxxx` verir (ileri düzeltme). | Finans (FX/DBS/kart) oturumu — atandı, kabul ve yazma onayı bekliyor |
| Sözleşme | `Finance.Contracts/ManualBankPaymentV1.cs`: `SubmitManualBankPaymentRequest(PaymentId, ExpectedVersion, CheckedConfirmed)`, `IManualBankPaymentService.SubmitAsync`, view'da `SubmittedBy/SubmittedAtUtc`. `ManualBankPaymentValidator.CanApprove` gönderilmiş güncel sürümü ister. | Finans (FX/DBS/kart) oturumu — atandı, kabul ve yazma onayı bekliyor |
| Komut | `Finance.Infrastructure/ManualBankPaymentService.cs` (`SubmitAsync`; `DraftSaveAsync` gönderimi düşürür; `ApproveAsync` kontrolü) | Finans (FX/DBS/kart) oturumu — atandı, kabul ve yazma onayı bekliyor |
| Onay güvenliği | `Finance.Infrastructure/ManualBankPaymentService.ApprovalSafety.cs` ve `GuardedManualBankPaymentService` (gönderim de aynı sahip sınırında) | Finans (FX/DBS/kart) oturumu — atandı, kabul ve yazma onayı bekliyor |
| İş kutusu | `Finance.Infrastructure/WorkInbox/FinanceManualBankPaymentWorkInboxSourceV1.cs` (`:57`; yalnız gönderilmiş taslak) ve `.Decision.cs` (`:30-33`) | Finans (FX/DBS/kart) oturumu — atandı, kabul ve yazma onayı bekliyor |
| Eylem ve izin | `Finance.Contracts/ManualReceiptV1.cs` `FinanceAction.SubmitManualBankPayment`; `FinancePermissionNames.cs`; `FinancePermissionPort.cs`. **R8 (1): yeni ad yok.** Gönderim mevcut taslak kaydetme izniyle yapılır; yalnız yetkili hazırlayan kendi güncel taslağını gönderir. | Finans (FX/DBS/kart) oturumu — atandı, kabul ve yazma onayı bekliyor + koordinatör (`ErpPermissions`) |
| Olay | `Finance.Infrastructure/FinanceReceiptDocumentOutboxV1.cs` (hazır), `Finance.Contracts/FinanceReceiptDocumentEventsV1.cs` (`FinanceReceiptAutoPrintTriggerV1.ManualBankPaymentSubmitted` eklenir) | Finans (FX/DBS/kart) oturumu — atandı, kabul ve yazma onayı bekliyor; Printing tarafı bu şerit |
| Bileşim | `FinanceModuleExtensions.cs` `CreateManualBankPaymentService`: `receiptAutoPrint: FinanceReceiptAutoPrintRegistration.Resolve(provider)`; `TrainCompletionHostComposition` yayın listesi | Koordinatör (tren) |
| HTTP | `GoymenERP.Api/Endpoints/FinanceEndpoints.cs`: `POST /api/v1/finance/manual-bank-payments/{id}/submit`; OpenAPI pin'i | Finans (FX/DBS/kart) oturumu — atandı, kabul ve yazma onayı bekliyor + koordinatör |
| Work karar host'u | `GoymenERP.Api/WorkRuntime/WorkDecisionHostV1.ManualBankPayment.cs` (karar yalnız gönderilmiş güncel sürüme) | Finans (FX/DBS/kart) oturumu — atandı, kabul ve yazma onayı bekliyor |
| Ekran | `src/frontend/goymen-erp-web/src/finance/ManualBankPaymentPages.tsx`, `manualBankPaymentContract.ts`, `manualBankPaymentText.ts`, `port.ts`/`httpPort.ts`; "Kontrol ettim ve onaya gönder" düğmesi ile onay kutusu | Claude ön yüz |
| Yetenek | `src/frontend/.../shell/capabilities.ts`, `FinanceShellCapabilityProvider.cs`, `ShellCapabilityRegistryAuthorities` | Koordinatör (Oturum A sırası) |
| Kasa doğrulaması | `GoymenERP.Api/DocumentsRuntime/DocumentVaultManualBankPaymentDocumentValidationPortV1.cs` (hazır, bağlanmadı) | Bu şerit (yazıldı) |
| Testler | `tests/GoymenERP.Finance.UnitTests/ManualBankPaymentServiceTests*.cs`, `tests/GoymenERP.Api.IntegrationTests/FinanceSqlServerRelationalAcceptanceTests*.cs`, `tools/relational_inventory/finance.txt`, `src/frontend/.../finance/*.test.tsx`, E2E | Sahip şeritler |
| Pin'ler | kurtarma envanteri, `PlatformTenantQueryFilterBypassGuardTests.cs` (`ManualBankPaymentService.cs` parmak izi), OpenAPI | Koordinatör (tren) |

## 2. Gönderim adımının durum geçişleri

Mevcut `Status` değerleri (`Draft`/`Approved`/`Recorded`) değişmez. Gönderim, `Draft` içinde bir **alt durumdur**. Yeni
bir onay kademesi değildir.

| Komut | Ön koşul | Sonuç |
|---|---|---|
| `DraftSave` (mevcut) | `Draft` | İçerik değişir, `Version + 1`. Gönderilmişse **gönderim düşer**: `Submitted* = null`. Bunu bir audit kaydı ("gönderim geri alındı: taslak değişti") ve iş kutusundan çıkış izler. Baskı üretmez. |
| `Submit` (yeni) | `Draft`, `ExpectedVersion = Version`, aktör hazırlayan ya da taslağı en son değiştiren (FNS-D118 düzenleyeni hazırlayan sayar), `CheckedConfirmed = true`, gönderilmemiş | `SubmittedBy/AtUtc`, `SubmittedVersion = Version + 1`, `Version + 1`, audit `finance.manual-bank-payment.submitted.v1`. Dekont bağlı **ve kasa doğrulaması o an Found** ise aynı kayıtta outbox olayı yazılır. Dekont yoksa olay yazılmaz; gönderim yine geçerlidir. |
| `Approve` (mevcut; kural sıkılaşır) | `Draft`, **gönderilmiş**, `ExpectedVersion = Version = SubmittedVersion`, onaycı ≠ hazırlayan ve ≠ düzenleyenler | `Approved` (bugünkü gibi). Gönderilmemiş taslak `422 finance_manual_bank_payment_not_submitted` alır. |
| `Record` (mevcut) | değişmez | değişmez. Hazırlayanın kontrolü ödemenin yapıldığının kanıtı değildir; banka sonucu teyidi `Record` adımında kalır. |
| İş kutusu | yalnız `Draft` ve gönderilmiş olanlar | Gönderim düşünce iş kalemi kapanır. |

## 3. Eski bekleyen taslaklar ve gönderimin düşmesi

- **Geçiş (migration).** Mevcut `Draft` satırlar **gönderilmemiş** sayılır: `Submitted* = null`, geri doldurma yapılmaz.
  - Sonuç: açılıştan önce bekleyen taslakları onaycı göremez. Hazırlayan her birini bir kez açıp "Kontrol ettim ve onaya
    gönder" demelidir.
  - Bu taslaklar için otomatik baskı, bu ilk gönderimde ve yalnız doğrulanmış dekont varsa oluşur.
  - Alternatif olarak mevcut taslaklar "gönderilmiş" sayılabilir. Bu, hazırlayan kontrolü olmadan onaya izin verir ve
    R7'ye aykırıdır; **önerilmez**.
  - Açılış öncesi bekleyen taslak sayısı tren raporunda verilmelidir.
- **Gönderimden sonra değişiklik.** Taslağın ödeme bilgileri, dekontu veya açıklaması değişirse gönderim düşer. Onaycı
  elindeki eski sürümü onaylayamaz: sürüm uyuşmazlığı `409` verir, gönderilmemiş sürüm `422` verir.
- **Kasadaki değişiklik.** Dekontun kasada yeni bir sürümü eklenirse, taslak eski sürümü adlandırmaya devam eder.
  `Approve` dekont sürümünü yeniden doğrular; uyuşmazlık `409 finance_manual_bank_payment_document_version_conflict`
  verir ve hazırlayan yeniden kaydedip yeniden gönderir. Bu, mevcut doğrulamanın onaya da uygulanmasıdır.

## 4. Dekontun sonradan gelmesi

- Dekont gönderim anında yoksa:
  - Gönderim yapılabilir; bu ödemenin yapıldığı anlamına gelmez.
  - Otomatik baskı oluşmaz. Boş belge veya ERP özeti basılmaz.
- Dekont banka işleminden sonra gelirse:
  - Kullanıcı, ödemenin kasa sahip bağı `finance.manual-bank-payment` (B-26, mevcut) ile dosyayı kasaya yükler.
  - Kayıtlı veya onaylı ödemede dosyayı eklemek finans kaydını değiştirmez.
  - Ödeme satırındaki `LinkedDocument` yalnız `Draft` durumunda değişir; sonradan gelen dekont satıra değil kasa bağına
    yazılır.
- Sonradan gelen dekont **otomatik basılmaz** (R7). Basılması ayrı bir karardır. Öneri:
  - Printing ekranında "Belgeyi bas" eylemi: `printing.jobs.reprint` ile aynı desen, ayrı yetki ve gerekçe, `Origin`
    için yeni bir değer (örneğin `ManualFirstPrint`).
  - Aynı belge için açık bir otomatik iş varsa uyarı gösterilir.
  - Bu eylem için yeni yetki adı gerekip gerekmediği insan kararıdır.
- Aynı dosya sonradan başka bir kayda bağlansa bile tetikleyici anahtarı belge başına tektir. İkinci otomatik iş oluşmaz.

## 5. Kabul senaryoları (yazılacak testler)

1. **Tekrar gönderim.**
   - Aynı `Idempotency-Key` ile ikinci `Submit` replay döner; ikinci olay ve ikinci iş oluşmaz.
   - Yeni anahtar ve aynı sürümle gelen `Submit` `422 already_submitted` verir.
   - Değiştir ve yeniden gönder: yeni olay yazılır, aynı belge olduğu için Printing `AlreadyQueued` yanıtı verir ve tek iş
     kalır. Farklı belge için yeni iş oluşur.
2. **Eski sürüm onayı reddi.**
   - Onaycı v3'ü açar, hazırlayan v4'ü kaydeder (gönderim düşer). v3 ile gelen `Approve` `409` verir; v4 ile gelen
     `Approve` gönderilmemiş olduğu için `422` verir. Hiçbir yan etki oluşmaz.
   - Gerçek SQL: `CK` ve sürüm kontrolü birlikte.
3. **Eşzamanlı onay.**
   - İki onaycı aynı gönderilmiş sürümü onaylar: biri başarılı, diğeri `409` alır, tek `Approved` kalır (mevcut sürüm
     belirteci).
   - Gönderim ile hazırlayanın `DraftSave` komutu yarışırsa biri kazanır. Gönderim kazanırsa sonraki kayıt gönderimi
     düşürür. Kayıt kazanırsa gönderim `409` alır.
   - Gerçek SQL ile kanıtlanır.
4. **Dekontsuz gönderim.** Gönderim başarılıdır, olay ve baskı işi oluşmaz, onay mümkündür, `Record` değişmez. Ekran
   "dekont yok, otomatik baskı yapılmayacak" bilgisini gösterir.
5. **Doğrulanmamış dekont.**
   - Kasa doğrulaması gönderim anında `Denied`, `NotFound` veya `Unavailable` dönerse gönderim **reddedilir**.
   - Gerekçe: R7, doğrulanmamış belgeyle gönderime izin vermez. Dekontu kaldırıp dekontsuz göndermek kullanıcının seçimidir.
   - Bu ret davranışı **karar noktasıdır** (aşağıda).
6. **Yazıcı belirsiz sonuç.**
   - Gönderim sırasında adaptör yanıt vermezse iş "kuyrukta, gönderim yanıtsız" kalır. Otomatik yeniden basma olmaz.
   - Yalnız `printing.jobs.retry` yetkisi olan kişi yeniden kuyruğa alır. Bu, bugünkü kodda var
     (`PrintJobService.DispatchIfQueuedAsync`, `PrintJobTransitions.CanRetry`).
   - Finans kaydı etkilenmez.
7. **Taslak kaydı baskı üretmez.** `DraftSave` dekontla bile olay yazmaz.
8. **Şirket izolasyonu.** Başka şirketin ödemesi veya dekontu ile gönderim `404` verir; olay oluşmaz.

## 6. Masraf ödemesi ve banka tahsilatı (öneri sınırı)

- **Masraf ödemesi.**
  - Belge gereksinimi hazine türüne göre ayrılır (FNS-D206).
  - Kasa masrafı (`TreasuryKind=Cash`): banka dekontu yoktur, otomatik baskı yoktur. Makbuz ya da fiş varsa kasa bağıyla
    eklenir.
  - Banka masrafı (`TreasuryKind=Bank`): dekont bağlanabilir ama zorunlu değildir (R7).
  - Masraf ödemesi önce kaydedilir (FNS-D208); kayıt ile onaya geçiş aynı komuttur ve finansal kayıttır. R7'ye göre
    finansal kayıt tek başına baskı tetiği olamaz.
  - Bu yüzden ayrı bir hazırlayan gönderim adımı gerekir. Önce-kayıt sırası ile nasıl birleşeceği (kayıttan önce mi,
    sonra mı) ayrı bir karardır. Karar gelene kadar otomatik baskı kapalıdır; kod yok.
- **Banka tahsilatı.**
  - Onay adımı yoktur; otomatik baskı kapalıdır.
  - Tahsilat işlevi aynen sürer. Dekont kasa bağıyla (`finance.manual-receipt`) eklenebilir.

## Sinan R8 kararları (20 Aralık 2026)

Bunlar iş kuralıdır. Finance tarafını Finans (FX/DBS/kart) oturumu uygular (R9: atandı; kabul ve yazma onayı bekliyor); bu şerit Finance geçişlerine ve ortak
kayıtlara yazmaz.

1. **Yetki.** Mevcut taslak kaydetme yetkisi yeterlidir; yeni izin adı yoktur.
   - Yalnız yetkili hazırlayan **kendi güncel** taslağını açık teyitle gönderir. Onaycı farklı bir kişidir.
   - "Onaylarım" (Work kararı) ve doğrudan onay yalnız gönderilmiş güncel sürümü kabul eder.
2. **Önceki bekleyen taslaklar** gönderilmemiş sayılır.
   - Kendiliğinden gönderim, onay veya geriye dönük baskı yoktur.
   - Kullanıcıya tekrar gönderim gerektiği gösterilir.
   - Onaylanmış ya da kaydedilmiş ödemelerin durumu değişmez.
3. **Dekont.**
   - Dekont sonradan oluşacaksa dekontsuz gönderime **açık uyarıyla** izin verilir; baskı oluşmaz.
   - Bağlı ama doğrulanamayan bir belge varsa gönderim **reddedilir**. Bağlantı kullanıcıdan habersiz kaldırılmaz.
   - Başarılı dekontsuz gönderim de denetim izi bırakır.
4. **Onayda yeniden doğrulama.**
   - Onay anında belge sahipliği, şirket, özgün sürüm, içerik özeti (SHA-256), erişim ve tarama durumu yeniden doğrulanır.
   - Taslak veya bağlı belge değişirse eski gönderimle onay verilemez; tekrar kontrol ve gönderim istenir.
   - Eski sürümün **bekleyen** baskısı güvenle durdurulur. **Gönderilmiş** baskının izi silinmez.
   - Şirket ve belge başına en çok bir otomatik iş kuralı korunur.
5. **"Belgeyi bas".** Sonradan eklenen, doğrulanmış orijinal için gerekçeli ve ayrı yetkili manuel ilk baskı kapsamdadır.
   - Tekrar baskı ayrı bir işlemdir.
   - Aynı belgeye ait bekleyen veya sonucu belirsiz iş çözülmeden ikinci baskı yapılmaz.
   - ERP özeti, boş belge ve otomatik yeniden basma yoktur.
6. **Masraf ödemesi.** Mevcut sıra (önce kayıt, sonra bağımsız karar) korunur; **yeni gönderim adımı eklenmez**.
   - Banka masrafına dekont bağlanabilir. Kasa masrafına banka dekontu şartı yoktur.
   - Masraf ödemesinde ve banka tahsilatında otomatik baskı kapalıdır. İki işlev de kapsamda kalır.

**Banka ödemesinde tek otomatik tetik:** hazırlayanın "Kontrol ettim ve onaya gönder" işleminin, doğrulanmış orijinal
dekontla başarıyla kalıcılaşması.
- Olay aynı işlemde yazılır; işlem geri alınırsa olay da oluşmaz.
- Baskı arızası başarılı finans kaydını bozmaz.
- "Kuyruğa alındı", "gönderildi" ve "basıldı" ayrı kalır.
- **Fiziksel yazıcı kanıtı gelene kadar otomatik baskı AÇILMAZ** (`Finance:ReceiptAutoPrint:Trigger = None`).

### R8'in öneriye yansıması (Finance tarafı, uygulanmadı)
- **§2 `Submit`.**
  - Bağlı dekont varsa ve kasa doğrulaması `Found` dönmezse **422**
    (`finance_manual_bank_payment_document_unverified`) döner.
  - Dekontsuz gönderim izinlidir; yanıt `receiptAbsent=true` taşır ve ekran uyarı gösterir.
  - `finance.manual-bank-payment.submitted.v1` audit kaydı iki durumda da yazılır.
  - Olay yalnız doğrulanmış dekontla yazılır. Gönderimde dekontun SHA-256 özeti de saklanır (`SubmittedDocumentSha256`).
- **§2 `Approve` ve Work kararı** (`WorkDecisionHostV1.ManualBankPayment.cs`): gönderilmiş güncel sürüm aranır. Dekontun
  sahipliği, şirketi, sürümü, özeti (gönderimde saklananla), erişimi ve tarama durumu yeniden doğrulanır.
- **R8 (4) durdurma.**
  - `DraftSave` gönderimi düşürdüğünde Finance, aynı işlemde yeni bir olay yazar:
    `finance.receipt-document.submission-withdrawn.v1` (sözleşmesi Finans (FX/DBS/kart) oturumunda).
  - Printing bu olayı alınca `IAutomaticPrintIntakeV1.CancelQueuedForSourceAsync` çağırır. Bu metot bu şeritte yazıldı;
    tüketici aboneliği olay tanımlanınca eklenecek.
- **R8 (2) ekran:** gönderilmemiş eski taslaklarda "Tekrar kontrol edip onaya gönderin" bilgisi (Claude ön yüz).

### Printing tarafında yazılanlar (bu şerit; derlenmedi, çalıştırılmadı)
- **Durdurma.** `Cancelled` durumu ve `CancelQueuedForSourceAsync` eklendi.
  - Yalnız kuyrukta bekleyen ve gönderimi hiç sahiplenilmemiş otomatik iş durdurulur.
  - Sahiplenilmiş (sonucu belirsiz), gönderilmiş, basılmış ve hatalı işlerin izi kalır.
- **Belge başına tek açık iş.** `UX_PrintJobs_OpenPerDocument`: şirket ve belge başına en çok bir açık iş (kuyrukta, ya da
  gönderilmiş ama sonucu teyit edilmemiş).
  - Açık iş varken tekrar baskı, yeniden deneme ve "Belgeyi bas" `print_document_pending` ile reddedilir.
  - Açık iş varken otomatik iş eklenmez (`DocumentBusy`).
- **"Belgeyi bas"** (`PrintDocumentFirstAsync`, `POST /api/v1/printing/documents/{documentId}/print-first`).
  - Yetki önerisi: `printing.documents.print-first`.
  - Gerekçe 3–500 karakter.
  - Yalnız belge daha önce hiç basılmamışsa izinlidir; durdurulmuş iş basılmış sayılmaz.
  - Kasa doğrulaması `DocumentVaultPrintDocumentVerificationPortV1` ile yapılır: güncel sürüm, temiz, indirilebilir
    PDF/PNG/JPEG ve aktörün kendi okuması.
- **Testler.** `PrintJobServiceTests`, `PrintJobDomainTests`, `PrintingPersistenceModelTests`,
  `AutomaticReceiptPrintInboxConsumerTests` ve ön yüzde `printContract.test.ts`.

## Kalan karar noktası
R8 altı noktayı cevapladı; yeni karar noktası yok. Kalan işler uygulamadır:
- Finans (FX/DBS/kart) oturumunun sorumluluk kabulü ve yazma onayı,
- fiziksel yazıcı (OPEN-PRINT-01),
- çalışırlık kanıtı.

## Sinan R9 (20 Aralık 2026) — aktarım
- Finance sorumlusu: Finans (FX/DBS/kart) oturumu — atandı; sorumluluk kabulü ve sınırlı yazma onayı koordinatörde. Codex
  yalnız bağımsız incelemeci.
- Tek tetik: yalnız başarılı ve kalıcı "Kontrol ettim ve onaya gönder". Taslak kaydı, Work "Arrived", ekranın açılması ve
  olayın tekrar teslimi baskı üretmez. R8'deki dekontsuz uyarılı/baskısız gönderim, doğrulanamayan bağlı belgede ret ve eski
  sürümle onay reddi aynen. Masraf ödemesi ve banka tahsilatına otomatik baskı eklenmez.
- İki ayrı güvence: **belge başına tek otomatik iş** (`UX_PrintJobs_AutomaticTrigger`) ve **aynı anda tek açık iş**
  (`UX_PrintJobs_OpenPerDocument`). Ek olarak, belge daha önce bir kişi tarafından basılmışsa (durdurulmamış herhangi bir iş)
  geç gelen otomatik olay iş açmaz (`DocumentAlreadyPrinted`). İkinci fiziksel kopya yalnız gerekçeli tekrar baskıyla oluşur;
  yalnız hiç sahiplenilmemiş kuyruktaki iş iptal edilir.
- Altı durum ayrı test örneği: `tests/GoymenERP.Printing.UnitTests/PrintJobServiceTests.Guarantees.cs`
  (`Guarantee_1`…`Guarantee_6`: otomatik ilk iş; iptal edilmiş sahipsiz iş; tamamlanan manuel ilk baskıya geç otomatik olay;
  sonucu belirsiz gönderim; değişen belge sürümü; gerekçeli tekrar baskı).
- `printing.documents.print-first` öneri olarak kalır. Rol atama, gerçek yazıcı ve otomatik baskıyı açma yok (`Trigger = None`).
