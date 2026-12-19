# R8 — Tek seferlik izole derleme ve hedefli test sonucu (19 Aralık 2026 akşamı, R8 izniyle)

Bu bir prova değildir. Gerçek SQL, tarayıcı, fiziksel baskı, K3 incelemesi veya işletme kabulü yerine geçmez. Sonuç yalnız aşağıdaki
üç sabit sürüm içindir; dal uçları ilerlerse aktarılmaz. A–H oturumlarına çalıştırma izni geçmez.

## Sabit sürümler (yürütmeden önce `git rev-parse` ve `ls-remote` ile doğrulandı)

| | Commit | Ağaç |
|---|---|---|
| Taban (`claude/tren-13`) | `507943f12443005ab258921eb249856eb6a6723d` | `b515337405a43cf8e8a2076c917ba8f3fe0be840` |
| A (`claude/baglanti-talepler-20261220`) | `a073e3ac341286cf615dd3f0beb16fc2463963d7` | `6e2b35c1639de52625aa6fb6d7647a0e9fde64e0` |
| B (`claude/belge-yazdirma-20261220`) | `584da96ce51266900afad9887cfb66f1b184f5e2` | `143c0a03b7bd6b7a40555c271c5a03c2f37a70ac` |

A ve B tabanın üstünde; değiştirdikleri dosyalar kesişmiyor (A 38, B 42 dosya). Yamalar çakışmasız uygulandı.

## Ortam
- Yeni boş klasör, ayrı yetkisiz hesap, `env -i`, `git archive` kopyası (`.git` ve kimlik bilgisi yok), özel NuGet/npm önbelleği.
- Kurulum: .NET SDK 10.0.300 (27 sn), NuGet geri yükleme + dotnet-ef 10.0.8 araç geri yüklemesi + `npm ci` (43 sn); Node v22.23.5, npm 10.9.9. Sonra ağ kapatıldı: derleme, şema üretimi ve test ayrı ağ ad alanında; her betik dış ağa erişimin **başarısız** olduğunu doğruladı. Testler için yalnız yerel geri döngü açıldı.
- **Yalıtım düzeltmesi:** ilk derleme denemesinde geri yükleme adımından kalan MSBuild düğümlerinin (ağa açık ad alanında) yeniden kullanılabileceği görüldü. Deneme geçersiz sayıldı. Derleme düğüm yeniden kullanımı kapalı (`-nodeReuse:false`, `MSBUILDDISABLENODEREUSE=1`) yeniden başlatıldı; taban Api ayrıca `--no-incremental` ile yeniden derlendi. **R7 notu:** R7 derlemesinde düğüm yeniden kullanımı kapatılmamıştı; R7'nin "derleme sırasında ağ kapalı" iddiası bu açıdan kesin değildir (`hazirlik/15`).
- Süre: kurulumdan şema üretimine yaklaşık 25 dakika (geçersiz deneme dahil).

## Geçici bağlantılar (yalnız geçici kopyada; `temporary-wiring.diff`)
R7 ile aynı 10 dosya, 35 eklenen satır; her satır `R8 gecici` işaretli, dalın kendi kodundan ayrı: slnx (Printing projeleri), Api.csproj
(Printing.Infrastructure), Program.cs (AddPrintingHost, AddDocumentVaultManualBankPaymentValidation, MapPrintingEndpoints,
InitializePrintingModuleAsync), TrainCompletionHostComposition (SubmittedForApproval yayını), sağlık kontrolü (printing), Sales DI
(`AddSalesContractCommitmentsAndShipmentRequests`), ErpPermissions (5 sabit), capabilities/navigation/router (`/baski-kuyrugu`).
Çakışma olmadı; taraf seçilmedi. İzin ataması yok; baskı tetikleyicisi kapalı (B'de `None`).
- **`WithRevisionRequestFit`:** A'nın kodunda tanımlı (`SalesDraftService.RevisionRequestFit.cs`), kaynakta **hiçbir yerde çağrılmıyor**. Derleme ve hedefli testler için gerekmediği için geçici kopyaya da eklenmedi; C5 yeniden kontrolü bu kopyada kapalı.

## Derleme (standart kurallar; uyarılar hata, bastırma yok)

| Kopya | Proje | Sonuç |
|---|---|---|
| Taban | GoymenERP.Api (`--no-incremental`) | 0 hata (146 sn) |
| Taban | Sales.UnitTests / Finance.UnitTests | 0 hata / 0 hata |
| Birleşik | GoymenERP.Api | 0 hata, 0 uyarı (272 sn) — R7'deki CS9113 artık yok |
| Birleşik | Sales.UnitTests / Finance.UnitTests | 0 hata / 0 hata |
| Birleşik | **Printing.UnitTests** | **1 hata — ilk engel:** `tests/GoymenERP.Printing.UnitTests/PrintingPersistenceModelTests.cs(35,41): error CS0246: 'IDesignTimeModel' bulunamadı` (B'nin son test düzeltmesi; büyük olasılıkla eksik `using`). Ürün koduna/teste müdahale edilmedi. |
| Taban / Birleşik | `tsc -b` | 0 hata / 0 hata |

## Testler (her biri bir kez; önce veritabanı/ağ/yazıcı kullanmadıkları doğrulandı: InMemory EF ve sahte bağımlılıklar)

| Kapsam | Keşfedilen vaka | Geçti | Kaldı | Atlandı | Başlamadı |
|---|---|---|---|---|---|
| SalesContractCommitmentTests | 13 (13 metot) | 13 | 0 | 0 | 0 |
| SalesShipmentRequestLedgerTests | 9 | 9 | 0 | 0 | 0 |
| SalesShipmentRequestHoldTests | 4 | 4 | 0 | 0 | 0 |
| SalesShipmentRequestHoldReadPortTests | 3 | 3 | 0 | 0 | 0 |
| FinanceReceiptDocumentOutboxV1Tests | 10 vaka (4 metot; Theory satırları dahil) | 10 | 0 | 0 | 0 |
| Printing.UnitTests | — (derlenmedi) | — | — | — | paketin tamamı |
| Vitest (2 satış paneli + 2 baskı dosyası) | 27 (4 dosya) | 27 | 0 | 0 | 0 |

R7 ile karşılaştırma (ayrı tutulur): R7'de Sales 21 vaka (12 + 9) ve Finance 4 metot **başlamamıştı**; Printing 64'te 63 geçmiş, 1 kalmıştı.
R8'de yeni keşfedilen vakalar: SalesContractCommitmentTests'e 1 (12 → 13), HoldTests 4, HoldReadPortTests 3. Printing'in R7'deki
63/64 sonucu bu sürüme aktarılmaz; bu sürümde Printing testleri başlatılamadı.

## Şema üretimi (çevrimdışı, veritabanına bağlanmadan, yalnız geçici kopyada)
`dotnet-ef migrations add --no-build` ile model, dalın mevcut snapshot'ına göre karşılaştırıldı; çıktı ayrı bir klasöre yazıldı.
Migration gövdelerine dokunulmadı; hiçbir şey uygulanmadı.
- **Sales (A):** üretilen tek fark, A'nın iki migration'ının (`20261220090000_AddContractCommitments` → `20261220100000_AddShipmentRequests`) birleşik gövdesiyle **anlamsal olarak aynı**: 15 işlem; tablo, sütun, anahtar, kısıt adları ve yabancı anahtar kümeleri eşit. Farklar yalnız biçim (sıra, dize birleştirme, DbContext sabitiyle kısıt). Üretilen Designer son modeli (yani ikinci migration'ın hedefini) ve yeni snapshot'ı verir. **Birinci migration'ın ara modeli için Designer çevrimdışı üretilemez:** model kodu iki değişikliği birlikte içerir; ara modeli üretmek kodu değiştirmeyi gerektirir, bu yapılmadı.
- **Printing (B):** `InitialPrinting` için 9 işlemin hepsi üretilenle anlamsal olarak aynı; Designer ve snapshot üretilebildi.
- Üretilen dosyalar hiçbir dala yazılmadı. Dallara Designer/snapshot eklemek tren adımıdır.

## Temizlik
Bkz. KARARLAR R8 ve kısa rapor. Kanıt özeti klasör dışında korundu (sürümler, ağaçlar, geçici bağlantı farkı, araç sürümleri, derleme/test/şema özetleri; ham ortam dökümü yok).
