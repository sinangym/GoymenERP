# R7 — Tek seferlik izole erken derleme ve hedefli test sonucu (19 Aralık 2026)

Bu bir prova değildir. Geçici kopyanın sonucu dalların tek başına derlendiğini, gerçek SQL'i, fiziksel baskıyı, K3'ü veya işletme kabulünü kanıtlamaz.

## Sabit sürümler (yürütmeden önce doğrulandı)
| | Tam SHA | Ağaç |
|---|---|---|
| Taban `claude/tren-13` | 507943f12443005ab258921eb249856eb6a6723d | b515337405a43cf8e8a2076c917ba8f3fe0be840 |
| A | 62dc74122c1e3222454e43e1548c908c8b8022a7 | 94fe5daa35f18993d01ff1a8366d062f6bfe76df |
| B | b0c592cba6a37935da136ee61d4a79c2670aa21f | a743aad23f2536aa67d87b3b2a20733f6105faea |
A ve B tabanın üzerinde; A dalı sonradan d78dbab562'ye ilerledi, sonuçlar ona aktarılmaz.

## Ortam
Tek kullanımlık klasör, kimlik bilgisi taşımayan ayrı sistem kullanıcısı, boş ortam değişkenleri, `git archive` ile alınmış .git'siz kopyalar, ayrı paket önbellekleri. Kurulum: .NET SDK 10.0.300 (dot.net), dotnet-ef 10.0.8 (proje manifesti), npm ci (kilit dosyası), Node 22.23.5 (sistemde mevcut). Kurulum ve geri yüklemeden sonra derleme ve testler ağ ad alanı ayrılarak dış ağ kapalı çalıştı (yalnız yerel geri döngü açık). Gerçek veri, veritabanı, VPN, cihaz, yazıcı, Mikro ve dış servis kullanılmadı. Kaynak dallara, main'e, trene veya PR'a yazılmadı.

## Geçici bağlantılar (yalnız geçici kopyada; 10 dosya, 35 satır)
`GoymenERP.slnx` (Printing projeleri ve testi), `GoymenERP.Api.csproj` (Printing referansı), `Program.cs` (AddPrintingHost, AddDocumentVaultManualBankPaymentValidation, MapPrintingEndpoints, InitializePrintingModuleAsync), `TrainCompletionHostComposition.cs` (dekont olayı yayın satırı), `DatabaseSchemaCompatibilityHealthCheck.cs` (printing), `SalesModuleExtensions.cs` (AddSalesContractCommitmentsAndShipmentRequests), `ErpPermissions.cs` (5 izin sabiti; atama yok), `shell/capabilities.ts`, `shell/navigation.ts`, `shell/router.tsx` (`/baski-kuyrugu`). Baskı tetikleyicisi kapalı (None). Çakışma yoktu.

## Derleme
| Ağaç | Proje | Sonuç | Süre |
|---|---|---|---|
| Taban | GoymenERP.Api / Sales.UnitTests / Finance.UnitTests | Başarılı, 0 hata | 149 / 8 / 8 sn |
| Birleşik | Printing.UnitTests (Printing modülü dahil) | Başarılı | 2 sn |
| Birleşik | GoymenERP.Api, Sales.UnitTests, Finance.UnitTests | **Başarısız** | 46 / 6 / 4 sn |

İlk ve tek hata (A'nın dosyası): `SalesShipmentRequestService.cs(27,18): error CS9113: Parameter 'timeProvider' is unread` (uyarı hata sayılıyor). Bağımlılık: Sales.Application → Sales.Infrastructure, Finance.Infrastructure (Sales.Application'a bağlı) ve Api. Tanı amaçlı, uyarılar hata sayılmadan yapılan Sales derlemesinde başka hata yoktu; bu geçer sonuç sayılmaz.
Ön yüz `tsc -b`: taban 0 hata, birleşik 0 hata (89 / 89 sn).

## Designer / ModelSnapshot
Üretilemedi. `dotnet-ef` başlangıç projesi olarak Api'yi derlemek zorunda (EF Design paketi yalnız Api'de); Api yukarıdaki Sales hatası yüzünden derlenmedi. Bu engel A'nın iki migration'ını ve B'nin InitialPrinting'ini birlikte kapsar. Migration gövdelerine dokunulmadı, hiçbir veritabanına bağlanılmadı.

## Testler (bir kez)
| Paket | Geçen | Başarısız | Atlanan | Başlatılamayan |
|---|---:|---:|---:|---:|
| GoymenERP.Printing.UnitTests (64) | 63 | 1 | 0 | 0 |
| Sales.UnitTests — SalesContractCommitmentTests, SalesShipmentRequestLedgerTests | 0 | 0 | 0 | 21 (derleme hatası) |
| Finance.UnitTests — FinanceReceiptDocumentOutboxV1Tests | 0 | 0 | 0 | 4 test yöntemi, Theory vakalarıyla daha fazla (derleme hatası) |
| Vitest: src/sales iki panel + src/print iki dosya (4 dosya) | 27 | 0 | 0 | 0 |

Başarısız test: `PrintingPersistenceModelTests.The_checks_hold_the_status_origin_and_original_only_rules` — check constraint'ler çalışma zamanı modelinden okunuyor (`InvalidOperationException`, tasarım zamanı modeli gerekiyor). Test yazım hatası; beklenti değiştirilmedi.
İlk Printing denemesi, ağsız alanda yerel geri döngü kapalı olduğu için test süreci bağlanamadan durdu (0 test); geri döngü açılarak bir kez yeniden başlatıldı.

## Süre
Kurulum 10 sn, NuGet geri yükleme 36 sn, npm ci 8 sn, taban derleme 165 sn, birleşik derleme 58 sn, tanı derlemesi 14 sn, tsc 178 sn, Vitest 2 sn, Printing testleri 3 sn (+ durdurulan ilk deneme 91 sn). Toplam yaklaşık 17 dakika.

## Temizlik
Arka planda kalan derleme süreçleri durduruldu. Geçici klasörün silinmesi bu oturumun otomatik kip kuralıyla engelli (`rm -rf` yasak); klasör yalnız ayrı kullanıcıya açık (izin 700), içinde kimlik bilgisi yok. Silme ayrıca kullanıcı onayı bekler.

> **R8 notu (sonradan eklendi):** R7 derlemesinde MSBuild düğüm yeniden kullanımı kapatılmamıştı. Ağa açık geri yükleme adımından kalan
> düğümlerin ağ kapalı derlemede yeniden kullanılmış olma ihtimali dışlanamıyor; R7'nin "derleme sırasında ağ kapalı" ifadesi bu açıdan
> kesin değildir. R7 sonuçları yalnız karşılaştırma içindir. R8'de bu düzeltildi (`hazirlik/18`).
