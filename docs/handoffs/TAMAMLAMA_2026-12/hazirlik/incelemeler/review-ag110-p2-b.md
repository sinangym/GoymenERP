REVIEW claude/pay-talep-kilit-20261220 ac84098f0623f3a4695d059f0550759aa45f84d4 VERDICT: CHANGES

## Kapsam
- Aralık: 507943f12443005ab258921eb249856eb6a6723d..ac84098f0 (21 commit, 55 dosya). Bu rapor PART 2/2: API uçları, frontend satış panelleri, birim testleri, release-knowledge.
- Okunan (tam): `SalesEndpoints.ContractCommitments.cs`, `SalesEndpoints.ShipmentRequests.cs`, `SalesEndpoints.RevisionWithdrawal.cs`, `SalesEndpoints.cs` diff'i, `RequestProblem`/`DraftProblem` yardımcıları; `salesContractCommitment.ts`, `salesShipmentRequest.ts`, `SalesContractCommitmentPanel.tsx`, `SalesShipmentRequestsPanel.tsx`, her iki `.test.tsx`, `SalesContracts.tsx` ve `SalesDraftDetailPage.tsx` diff'leri, `*Text.ts` problem haritaları; `RK-SATIS-BAGLANTI-VE-TALEPLER.md`.
- Çit/eşleme için okunan servis kısımları: `SalesContractCommitmentService.cs` (Propose/Approve/Reject/IncreaseAsync, ChangeAsync, Get*, FiguresAsync, View, Replayed/Terminal/Require/Guarded/Store), `SalesShipmentRequestService.cs` (Request/Revise/Withdraw, ChangeAsync, ShippedAsync, Replayed/Terminal), `SalesDraftService.RevisionWithdrawal.cs`, `SalesDraftService.RevisionRequestFit.cs`; ledger'ın `RequireLine`/`HoldOf`/`RevisionInForce` kısmı.
- Backend testleri: yalnız test adları ve grep (fence/replay/403/503 araması) — gövdeleri satır satır okunmadı.
- OKUNMADI / DOĞRULANMADI: domain sınıflarının tamamı, store'lar (`SalesStore.*`), migration'lar ve Designer/snapshot, `SalesDbContext.*`, `SalesShipmentRequestHoldReadPort.cs`, `SalesContractCommitmentRegistration.cs` (DI), R18 SQL, senaryo MD'nin tamamı (yalnız grep). Hiçbir şey derlenmedi/koşulmadı (brief gereği). OpenAPI JSON'un 14 uç için eksikliği bilinen/ertelenmiş — yalnız not.
- Uç sayımı: 14 uç var (bağlantı 7 POST + 2 GET, sevk talebi 3 POST + 1 GET, revizyon geri çekme 1 POST); brief 13 diyor.

## Bulgular

### P1-1 — 14 uç ve iki yeni servis için çit/replay/problem-kodu/şirket testi YOK
- Dosyalar: `tests/GoymenERP.Sales.UnitTests/*` (yeni 9 dosya) — hepsi domain düzeyinde (ledger, commitment, hold, batch, constraint). `SalesContractCommitmentService`, `SalesShipmentRequestService`, `SalesDraftService.WithdrawPendingRevisionAsync`, `RequireRevisionRequestFitAsync` için tek test yok; `GoymenERP.Api.IntegrationTests` altında yeni HTTP testi yok.
- Senaryo (mutasyon): `SalesContractCommitmentService.RequireAsync` içindeki `!ErpPermissions.IsKnown(permission)` → 503 satırı silinse, `IncreaseApprovePermission` yerine `WritePermission` yazılsa (maker≠checker'ın yetki yarısı gider), `ReplayedAsync` refusal dalı kaldırılsa, `TerminalAsync` kaydı atlansa, `ShipmentRequestService` 404 yerine başka şirketin siparişini okusa ya da endpoint `ApplyReplayHeaders`'ı unutsa — hiçbir test kırılmaz.
- AGENTS.md PR kabul kapısı "CompanyId ve yetki testleri" + K3 "yeni davranış testi" ister. GOV-D9 testlerin trende KOŞULMASINI erteler, YAZILMASINI değil.
- Öneri: en az servis düzeyinde (k3-command-skeleton deseni): 401/403/kapsam dışı şirket 403, `permission_unregistered` 503 (approve+reject artışı), aynı anahtar replay (başarı + kayıtlı ret, `IsReplay`/`OriginalCorrelationId`), farklı gövde aynı anahtar 409 `same_key_payload_mismatch`, `version_conflict` kayıt + replay, `RevisionRequestFit` 409 `sales_revision_conflicts_requests` (D2 senaryosu) ve 503 `revision_impact_unavailable`. Uç düzeyinde: 400 `command_metadata_invalid` (anahtar yok/çift), 415, 400 `validation_failed` (fazla anahtar), replay başlıkları, 201+Location (record).

### P2-1 — AG-110 Seçenek 3 ekranda erişilemez: panel yalnız `approvalState === approved` iken bağlanıyor
- `src/frontend/goymen-erp-web/src/sales/SalesDraftDetailPage.tsx` (diff hunk @@ -423): `{outcome.data.draft.approvalState === APPROVAL_STATE.approved ? <SalesShipmentRequestsPanel/> : null}`.
- Backend `HoldOf`: `LineRevisionPending`/`CommonTermsRevisionPending` ancak yürürlükteki revizyon bir arşivse (mevcut revizyon onaylı DEĞİLKEN) döner. O anda `approvalState` approved olmadığından panel hiç çizilmez.
- Senaryo: onaylı sipariş, A satırı 20 t; B satırında miktar revizyonu açılıp onaya gönderilir → karar "değişmeyen A satırı talep almaya devam eder, B bekler ve nedeni gösterilir" der; ekranda sevk talebi paneli tümden kaybolur. `holds` dalı ve `T.hold[...]` metinleri ölü kod olur; test yalnız sunumsal view'u besleyerek bunu gizler.
- Öneri: mount koşulunu sunucunun hold cevabına bırakın (ör. `approvalState === approved || revision !== REV_0`; `NotOpen` satırlar zaten formsuz). Container düzeyinde "bekleyen revizyonda panel görünür, B satırı hold notu, A satırı form" testini ekleyin.

### P2-2 — C5 yeniden kontrolü bağlanmamış; 409 `sales_revision_conflicts_requests` sözleşmede ve UI'da yok
- `SalesDraftService.RevisionRequestFit.cs:14,25`: `.WithRevisionRequestFit(...)` hiçbir yerde çağrılmıyor (`git grep` yalnız tanımı buluyor). Bu head'de revizyon onayı açık talebin/bağlı payın altına inmeyi REDDETMİYOR.
- Bağlandığında var olan onay/müşteri-kabulü uçlarının `ProducesErpConflict` listesi bu kodu içermiyor (Api'de `git grep` sonuç vermiyor). Onay ekranının metin haritasında da karşılığı yok.
- Senaryo (D2): A 20 t, 12 t sevk talebi; A → 10 t revizyon başkasınca onaylanıyor → bu head'de onay geçer, 12 t talep 10 t satırı aşar (sevk talebi ledger'ı "talepler satırı aşmaz" değişmezi bozulur).
- Öneri: tren hand-off listesine "bağlama + onay/müşteri-kabulü uçlarına 409 kodu + UI metni + servis testi" maddesini açıkça yazın. Bağlamadan merge edilirse PR gövdesinde "C5 kapalı" olarak beyan edin.

### P2-3 — Problem-kodu eşlemesi: bildirilmemiş 422 kodları ve yanlış alan adı
- `SalesShipmentRequestService.cs:178-187`: genel `catch (SalesRuleException)` her kodu 422 olarak geçiriyor. Ledger'dan `sales_unit_mismatch` (`RequireLine` :310), `TooManyLines` (:277), `DuplicateLineId` (:147), `ContractReasonRequired/TooLong` (:358,:367) gelebiliyor. `SalesEndpoints.ShipmentRequests.cs` `ProducesErpUnprocessableEntity` yalnız `validation_failed, ExceedsLine, QuantityInvalid, AboveDetermination, AddressTooLong, Unchanged` bildiriyor.
- `SalesContractCommitmentService.cs:579-582` (ChangeAsync) aynı desen: `ContractReasonRequired/TooLong`, `TooManyLines`, `DuplicateLineId`, `SnapshotCompanyMismatch` bildirilmemiş. Ayrıca `SnapshotCompanyMismatch` alan `"quantity"` ile 422 dönüyor. Şirket uyuşmazlığı bir doğrulama hatası değil; 403/503 (fail-closed, kodsuz) olmalı.
- `IncreaseApprovalFactsAsync` 409 `sales_contract_increase_recheck_unavailable` bildirilmiş, fakat frontend `T.problem` haritasında yok (genel "conflict" metnine düşer; bilgi kaybı). P3 düzeyi.
- Senaryo: aynı sevk talebi satırına birim değişmiş bir revizyon → 422 `sales_unit_mismatch`. OpenAPI üretildiğinde bu kod sözleşmede olmayacak; frontend `failedWithCode` gösterir.
- Öneri: kodları bildirin ya da açık eşleyin. `SnapshotCompanyMismatch` için 403/503 kodsuz yapın.

### P2-4 — Yetki sırası: doğrulama yetkiden önce
- `SalesShipmentRequestService.RequestAsync/ReviseAsync` (`ParseQuantity` :45,:58) ve `SalesContractCommitmentService.ProposeIncreaseAsync` (`ParseQuantity` :178) `RequireAsync`'ten ÖNCE ayrıştırıyor. Endpoint lambdaları da gövdeyi (`Read*`) servis çağrısından önce ayrıştırıyor.
- Senaryo: izni olmayan kullanıcı bozuk miktar gönderir → 403 yerine 400 `validation_failed`. Alışılmış "önce çit" iskeletinden sapma; sızıntı düşük, ama K3 iskeleti (k3-command-skeleton) çiti ilk adım ister. Aynı çağrıda `permission_unregistered` 503'ü de maskelenir (approve/reject gövdesi bozuksa 400).
- Öneri: miktar ayrıştırmayı `RequireAsync` sonrasına taşıyın. Mevcut contract uçlarının da aynı sırayı kullandığı doğrulanırsa P3'e indirilebilir; ben karşılaştırmadım.

### P3-1 — KAPSAM.csv satırları yok; RK notu güncel değil
- `docs/release-knowledge/KAPSAM.csv` dalda değişmemiş (`1deff8aea` ekledi, `ef6e2f882` "dosya sınırı" gerekçesiyle geri aldı) → `check_ai_knowledge_coverage.py` trende 14 yeni uç için kırmızı verir. Hand-off'ta olduğundan P3; ama AI araç kataloğu satırı da (veya `-`) hand-off listesine yazılmalı.
- `RK-SATIS-BAGLANTI-VE-TALEPLER.md`: `kanit` yalnız 2 uç gösteriyor. R6 artış önerisi/onayı ve önerilen `sales.contracts.commitment.increase.approve` izni, ürün belirleme tavanı, AG-110 hold'ları, C9 revizyon geri çekme ve T/Ü/S gösterimi anlatılmıyor. "Ayrı yetki adları açılmadı" cümlesi artık eksik.

### P3-2 — Frontend fail-open/kilit ayrıntıları (yalnız UI; sunucu çiti var)
- `SalesShipmentRequestsPanel.tsx`: `holds` içinde satır yoksa `'None'` varsayılır → form gösterilir. `decodeOrderShipmentRequests` holds'un her satırı kapsadığını ve tekrar olmadığını denetlemiyor. Fail-closed için eksik/tekrarlı hold → malformed.
- Her iki panel: 503 "bilinmeyen sonuç" sayılıp anahtar saklanıyor ve `locked` tüm paneli kilitliyor. Deterministik 503 `permission_unregistered` (artış kararı) kullanıcıyı sayfa yenilenene kadar kilitli bırakır; vazgeç düğmesi yok. Karar butonu şimdilik yetenek kapalı olduğu için gizli.
- `fetchSalesContractCommitment`: her 404 "bağlantı yok" sayılıyor; sunucu sözleşme yok/başka şirket için de 404 verir → kayıt formu açılır. Kart yalnız etkin sözleşmede çizildiği için etkisi düşük.
- Frontend testleri yalnız sunumsal view'u sınıyor. Transport testleri yok: 2xx-farklı-durum → malformed, `replayed`/`replayCorrelationId` uyuşmazlığı → malformed, record 201, holds decoder'ı bilinmeyen hold değerini reddeder, 503 bekleyen yol.
- Sunucu `Text` biçimi `"0.###"` (`SalesContractCommitmentContractsV1.cs:283`) Lojistik'ten gelen >3 ondalıklı sevk miktarını sessizce yuvarlar (sevk talebi görünümü dahil). Commitment ölçeği 3 ile sınırlı; sevk tarafı doğrulanmadı.

### P3-3 — Rapor ucu
- `GetRemainingReportAsync`: `MaximumListed` ile sessiz kesme (sinyal yok). `FiguresAsync` her sözleşme ve tahsis için ayrı okuma yapıyor (N+1). Bulunamayan sözleşme no'su 0 basılıyor.

## Doğrulanan olumlu noktalar (bu alanda)
- 14 ucun hepsi grup düzeyinde `RequireAuthorization().RequireCompanyContext()` taşıyor. İzin, satış deseniyle servis içinde ölçülüyor (`RevalidatePermissionScopeAsync`, company-wide + aktör eşleşmesi). Her okuma/yazma sonrası `RequireStillAsync` var. Yalnız UI'ya dayanan kontrol yok.
- Artış onay/ret, kayıtlı olmayan `sales.contracts.commitment.increase.approve` adıyla `ErpPermissions.IsKnown` → 503 `permission_unregistered` (kodsuz 503) veriyor. Rol tahmini yok. Frontend karar yeteneği de yayınlanmamış.
- Replay: başarı ve kayıtlı ret, `ApplyReplayHeaders` ile dönüyor (`RequestProblem` refusal replay'inde başlık + orijinal korelasyon). Hash, sunucunun ürettiği yeni kimlikleri içermiyor (aynı anahtar → aynı kayıt). 401/403/404/503 kodsuz.
- Decoder'lar tam anahtar, GUID, miktar regex'i, sürüm, revizyon sayısı = dizi uzunluğu, istenen kimliğe bağlama ve shipped/null eşliği denetliyor. Malformed durumda kapalı kalıyorlar.

## Karar uyumu
- S15 (AG-058-41, kalan onayında gelecek tedarik ayırmasını aynı işlemde bırakma): bu alanda (uç/UI/test) S15'e ait kod veya test görmedim. Senaryo MD "R12 madde 6: `ReduceForAcceptedRevisionAsync` bağlantısı" maddesini açık listeliyor. Uygulanmamış sayıyorum; `PhysicalReleaseUnavailable` kodu da uç sözleşmelerinde yok. Yeni izin için rol ataması yok (uygun).
- S16 (b: açık talep ≤ yeni pay, karşı defter sürümü, satır kilidi): bu head'de yok. Senaryo MD "R12 madde 3 (a/b/c)" açık bırakıyor. Revize/Geri çek tahsis uçlarında açık talep kontrolü ya da ilgili problem kodu bildirimi yok. 18 t talep / 10 t pay örneğini kilitleyen test yok. Dal adı (`pay-talep-kilit`) S16'yı vaat ediyor; bu head'de uygulanmamış.
- S24 (R18 17 SQL örneği + S5 gerçek-SQL fact, `tools/relational_inventory/sales.txt`): `sales.txt` dalda değişmemiş. R18 yalnız `Scenarios/R18_*.sql` dosyası ve unit test olarak var. Gerçek-SQL fact yok (part 1 alanı; burada yalnız not).
- Orkestrasyon yorumu (revizyon onayı açık talebin ve bağlı payın altına düşemez → 409 `sales_revision_conflicts_requests`): kararlarla çelişmiyor. C5 (19 Ara, "çakışmada otomatik kabul yok") ve S16=b'nin yönüyle uyumlu.
  - SAT-D314 ret davranışını geri getirmiyor. SAT-D314 Stok gelecek-tedarik AYIRMASINI otomatik bırakmayı söyler; kontrol yalnız Satış içi sevk talebi ve bağlantı ürün belirlemesine bakıyor, Stok ayırmasına bakmıyor.
  - Notlar: (a) kod "açık talep" yerine `RequestedQuantity` (sevk edilmiş kısmı da içeren toplam) ile karşılaştırıyor. Sevk tabanı zaten ayrı kontrol edildiğinden pratikte eşdeğer, ama yorumdan daha katı. (b) Birim değişen revizyonda birim kontrolü yok (part 1'e bırakıldı). (c) Bu head'de BAĞLI DEĞİL (P2-2), dolayısıyla yorum fiilen uygulanmıyor.

APPROVE için: P1-1 ve P2-1…P2-4 kapanmalı (ya da P2-2 açıkça tren hand-off'u olarak kabul edilmeli).
