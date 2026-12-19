# #1473, erken yalıtılmış derleme ve prova-1 engelleri (R6, 19 Aralık 2026, 20:31Z okuması)

Yalnız okuma yapıldı; hiçbir işlem yürütülmedi.

## 1. PR #1473 — vite 8.3.7 (GHSA-p4f5-76q4-ffq7)
| Alan | Değer |
|---|---|
| Kaynak (head) | `d83458161a23a41bccfbf77dd283aafb2c7fbd7e` (`claude/vite-8-3-7-1797620000`) |
| Taban (main) | `ca8e2c6c978368757d06db7078b72c3fe6de09a4`; PR tabanı = güncel main (1 ileri / 0 geri) |
| Fark | 2 dosya: `src/frontend/goymen-erp-web/package.json` (+1/−1), `package-lock.json` (+203/−138) |
| Kural | Issue #1189 yorum 7872477426 (Sinan, "Doğrudan main'e, acil", #1415 emsali; yalnız sürüm + lockfile). Bağımlılık güvenliği: iki bağımsız exact-head review |
| Review | SEC-REVIEW-A APPROVE ve SEC-REVIEW-B APPROVE, ikisi de `d83458161a` üzerinde |
| Kontroller | 32 koşu: 20 success, **12 in_progress** (SQL ilişkisel A1–A3, B1–B4, C1–C3; backend api-2, api-3). Başlangıç 18:36Z; en uzun biten iş 43 dk. Bitmeyen başarı sayılmaz |
| Merge koşulu | 12 koşunun `success` bitmesi; merge anında head ve main SHA'sının yeniden doğrulanması |

Main'e squash sonrası otomatik çalışacaklar (`on: push: branches: main`): `ci.yml`, `c01-real-browser-e2e.yml`, `cari-c02-link-acceptance.yml`, `ui-catalog-validation.yml` (ilk üçü yol filtreli; frontend dosyaları filtreye girer). GitHub-hosted koşucu, depo herkese açık: ücret yok. Deploy, environment veya secret yüzeyi yok.
tren-13'e yazma: tren dalına push hiçbir iş akışını tetiklemez (yalnız PR ve main push). tren head'inde CI yine koşmamış kalır.
Geri dönüş: main'de squash commit'inin geri alınması ayrı PR + ayrı onay ister (main'e doğrudan push yasak). tren-13'te merge commit'inin geri alınması ayrı onay ister.

## 2. Erken yalıtılmış derleme planı (yürütülmedi)
| Dal | Son SHA | Bağlanmamış satırlar | Şema yardımcıları |
|---|---|---|---|
| A `claude/baglanti-talepler-20261220` | `d78dbab5625773bbdb72abf4b66269547db15026` | `services.AddSalesContractCommitmentsAndShipmentRequests();` (AddSalesModule sonu); SalesDraftService fabrikasında `.WithRevisionRequestFit(...)`; izin `sales.contracts.commitment.increase.approve` (kayıt şart; diğer üçü isteğe bağlı); yetenekler `sales.orders.shipment-requests`, `sales.contracts.commitment.increase-approve`; 13 KAPSAM satırı (RK notu dalda var) | 2 migration (20261220090000, 20261220100000) Designer + ModelSnapshot yok |
| B `claude/belge-yazdirma-20261220` | `b0c592cba6a37935da136ee61d4a79c2670aa21f` | slnx'e Printing projeleri ve test projesi; Api.csproj referansı; `PrintingHostComposition` çağrısı; 4 izin adı; yetenek + rota; KAPSAM.csv; tetik `None` | `InitialPrinting` elle yazıldı, Designer + Snapshot yok |

Geçici kopya şartı: bağlantılar ve Designer/Snapshot yalnız tek kullanımlık bir derleme kopyasında yapılır; dallara geri yazılmaz.
İlk hedefli testler: `GoymenERP.Sales.UnitTests` (bağlantı/talep), `GoymenERP.Printing.UnitTests`, Finance `FinanceReceiptDocumentOutboxV1Tests`, Vitest `src/sales`, `src/print`.

| Etki | Ne olur | Süre |
|---|---|---|
| Kurulum | .NET 10 SDK + npm paketleri tek kullanımlık ortama | Ölçülmedi |
| Derleme | Çözüm derlemesi + `dotnet ef` ile Designer/Snapshot üretimi | Ölçülmedi |
| Test | Yalnız yukarıdaki hedefli birim + Vitest; gerçek SQL yok | Ölçülmedi |
| CI | Yok (PR açılmaz, main'e yazılmaz) | — |
| Migration | Hiçbir veritabanına uygulanmaz | — |

Masraf oturumunun "8.543/8.543 geçti" beyanı sürüm ve ham kanıt olmadan doğrulanmış sayılmaz.

## 3. Prova-1 engelleri
- Zorunlu kontrolleri geçmiş, kesimi temsil eden sabit aday **yok**: tren-13 head'inde hiç CI koşmadı; main `ca8e2c6c` kesimi temsil etmez.
- main tabanlı sınırlı teknik prova şunları dışarıda bırakır: tren-13'teki 149 commit (finans ekranları, masraf ödemesi ve ret karşı kaydı, açılış partileri, 3 migration), A ve B'nin işleri, AG-176.
- Eksik: ortam, yürüten, bağımsız onaylayan, veritabanı ayrımı, yedek ve geri yükleme kanıtı; O-8 yürütme onayı ve test DB migration onayı (ayrı).
- Takvim ayrı tutulur: 23 Aralık gerçek döküm, 25 Aralık kesim, 26–27 Aralık prova-2, 4 Ocak kullanım. İki başarılı prova, zorunlu review'lar, P0/P1 kapanışı ve ayrı canlıya geçiş onayı korunur.

## 4. R7 — #1473 inceleme durumu (21:05Z okuması)
- Head `d83458161a23a41bccfbf77dd283aafb2c7fbd7e`, main `ca8e2c6c978368757d06db7078b72c3fe6de09a4` yeniden doğrulandı (PR tabanı = main).
- Kontroller: 25 success, 7 in_progress (SQL ilişkisel A1–A3, B2–B4; backend api-3). Hiçbiri yeniden tetiklenmedi.
- **GitHub resmî durumu:** main dalında koruma kuralı ve ruleset yok (API: "Branch not protected", ruleset listesi boş); GitHub zorunlu onay istemiyor. İki review kaydının ikisi de `sinangym` hesabından `COMMENTED` durumunda; **resmî APPROVED sayısı 0**. Yorumlardaki APPROVE metni resmî onay sayılmaz.
- **Proje kuralı:** ajanlar tek GitHub hesabını paylaştığı için review, exact head'e bağlı COMMENT review olarak yazılır ve ilk satır geçerlidir (review-signatures §3; ASSUMPTION-MERGE-1: bağımsızlık, yazarın bağlamını taşımayan ayrı ajan oturumuyla sağlanır). Sinan'ın 19 Aralık kararı (Issue #1189 yorum 7872477426): "tam CI ve iki bağımsız review'dan geçip main'e girer".
- **Kayıtlar:** SEC-REVIEW-A (review 6425698806, 18:50Z) ve SEC-REVIEW-B (review 6425850874, 19:26Z) ikisi de ilk satırda `APPROVE d83458161a23a41bccfbf77dd283aafb2c7fbd7e`; ikisi de aynı head'e bağlı, açık P0/P1/P2 yok, ikisi de onayı zorunlu CI'ın aynı head'de yeşil bitmesine bağlıyor. B metni "diğer review'lar okunmadan yazıldı" diyor; A metninde açık bağımsızlık beyanı yok.
- **Doğrulanamayan:** İki review'un farklı ajan oturumlarınca yazıldığı GitHub kaydından kanıtlanamaz (aynı hesap). Oturum dökümlerinde PR yazarı "Birleşik prompt" oturumu, review'ları başlatan koordinatör "S-1…S-9 soru-cevap" oturumudur; review'ları yazan iki oturumun kimliği dökümlerde bulunamadı. Merge eden koordinatör, makbuza iki review oturumunun ayrı olduğunu yazmalıdır.
- **Takvim çatışması:** GOV-D21 (SINAN_KARARLARI_2026-12-10_ACILIS_HAZIRLIK_EK4) "Prova günleri (19–20 Aralık) merge dondurulur" der. #1473 kararı "acil, doğrudan main" der ama dondurmayı açıkça kaldırmaz. Onay metni bu istisnayı açıkça içermelidir.

## 5. R8 sonrası gelişme (21:45Z okuması) — bu oturum yapmadı
- #1473 **birleştirildi:** 19 Aralık 21:42:47Z (TR 20 Aralık 00:42), squash `e0917ca4db55dbd1796c0c48115b00602cb51dc6`, head `d83458161a…`, önceki main `ca8e2c6c97…`. Birleştiren: başka bir koordinatör oturumu (paylaşılan hesap); makbuz Issue #1189 yorum 7875220404.
- Makbuzun dayanağı: Issue #1189 yorum 7873315091 (19 Aralık 19:27Z, "SINAN-CEVAP", AskUserQuestion kartı): "Testler bitince hemen"; GOV-D21'e yalnız #1473 için tek seferlik istisna. Bu kayıt R8'deki "GOV-D21 için istisna vermiyorum" kararıyla **çelişiyor**; hangisinin geçerli olduğu Sinan'ın kararıdır. Geri alma ayrı PR ve ayrı onay ister; bu oturum hiçbir şey yapmadı.
- Birleştirme anında head'deki 35 kontrol `success` (35/35). İki inceleme aynı hesaptan COMMENTED (GitHub APPROVED sayısı 0); bağımsızlık oturum kayıtlarıyla kanıtlanamadı.
- Main'deki birleştirme sonrası koşu (21:45Z): 1 success, 7 sürüyor.
- **2. işlem de yapıldı (bu oturum değil):** `claude/tren-13` → `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` (ebeveynler `507943f124…` ve `e0917ca4db…`, 21:43:06Z). Tren deltası main deltasıyla bayt düzeyinde aynı (yalnız package.json ve package-lock.json).
- R8 erken derleme sabit tabanı (`507943f124…`) bilinçli olarak eski kaldı; sonuç yeni tren başına aktarılmaz.
