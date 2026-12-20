REVIEW claude/pay-talep-kilit-20261220 ac84098f0623f3a4695d059f0550759aa45f84d4 VERDICT: CHANGES

## Kapsam
- Aralık: 507943f12443005ab258921eb249856eb6a6723d..ac84098f0 (21 commit, 55 dosya). Bölüm 2/2: API endpoint'leri, frontend `src/sales`,
  `tests/GoymenERP.Sales.UnitTests` (+ entegrasyon testi var mı), `docs/release-knowledge`.
- Okunanlar (tam): SalesEndpoints.ContractCommitments.cs, .ShipmentRequests.cs, .RevisionWithdrawal.cs, SalesEndpoints.cs diff;
  salesContractCommitment.ts, salesShipmentRequest.ts, iki panel + iki Text dosyası, SalesContracts.tsx / SalesDraftDetailPage.tsx diff;
  RK-SATIS-BAGLANTI-VE-TALEPLER.md, KAPSAM.csv geçmişi (ef6e2f882).
- Kısmen okunan (endpoint→servis eşlemesini doğrulamak için): SalesShipmentRequestService.cs (98-200, 320-400),
  SalesContractCommitmentService.cs (335-425, 465-530, 639-660, 735-760), SalesDraftService.RevisionWithdrawal.cs (tam),
  SalesDraftService.RevisionRequestFit.cs (tam), SalesShipmentRequestContractsV1.cs (JSON okuyucular), SalesShipmentRequestLedger.cs
  (RequireLine, Of, HoldOf başlığı), SalesDraftJson.Options (Disallow + RespectRequired + RespectNullable doğrulandı).
- Testler: yeni test sınıflarının yalnız metot adları + SalesShipmentRequestCustomerAcceptanceTests 88-176 + iki değişen testin diff'i okundu.
  Gövdelerin çoğu OKUNMADI. Frontend test dosyalarında yalnız `it(...)` başlıkları okundu.
- OKUNMADI / DOĞRULANMADI: domain gövdeleri, store'lar, migration'lar, Designer/snapshot, R18 SQL, AG110 senaryo dosyasının tamamı
  (yalnız grep), Infrastructure DI kaydı, `.claude/skills/frontend-screen-states` metni (desen mevcut panellerden çıkarıldı).
  Hiçbir build/test/npm koşulmadı (brief gereği). OpenAPI JSON eksikliği bilinen ve tren başına ertelenmiş; bulgu sayılmadı.
- Sayım: yeni HTTP yüzeyi 14 rota (bağlantı 7 POST + 2 GET, sevk talebi 3 POST + 1 GET, revizyon geri çekme 1 POST); brief'teki "13" ile fark var.

## Bulgular

### P2-1 — Beyan edilmemiş 422 problem kodları (bağlantı ve sevk talebi rotaları)
- `SalesContractCommitmentService.cs:400-403` ve `SalesShipmentRequestService.cs:178-187` genel `catch (SalesRuleException)` ile domain kodunu
  doğrudan üst düzey `code` olarak 422 döndürüyor. Domain bu yollarda `sales_contract_reason_required` / `sales_contract_reason_too_long`
  atıyor (`SalesContractCommitment.cs:712,721`, `SalesShipmentRequestLedger.cs:358,367`), sevk talebinde ayrıca `sales_unit_mismatch`
  (`SalesShipmentRequestLedger.cs:309`).
- Endpoint metadata'sı bunları beyan etmiyor: `SalesEndpoints.ContractCommitments.cs` `ProducesErpUnprocessableEntity(...)` (MapCommitmentCommand)
  ve `SalesEndpoints.ShipmentRequests.cs` `ProducesErpUnprocessableEntity(...)` (MapShipmentRequestCommand) — sevkte UnitMismatch de yok.
- Senaryo: geri çekme gövdesi `{"expectedVersion":"3","reason":""}` → JSON okuyucu geçirir (yalnız null'ı reddeder) → domain
  ContractReasonRequired → 422 `sales_contract_reason_required`; sözleşmede olmayan kod, frontend `failedWithCode` ile ham kod gösterir.
- Öneri: revizyon geri çekmedeki gibi gerekçe kodlarını `422 validation_failed` + `errors[reason]` olarak eşle (ya da kodları
  `*ProblemCodesV1`'e alias'la, metadata'ya ve Türkçe metin dosyalarına ekle); sevk rotasına UnitMismatch'i ekle. OpenAPI tren başında
  bu metadata'dan üretileceği için şimdi düzeltilmeli.

### P2-2 — `sales_revision_conflicts_requests` (C5) sözleşmede ve ekranda yok
- Kod `SalesDraftService.RevisionRequestFit.cs:33` içinde servis sınıfı sabiti; `SalesDraftProblemCodesV1`'de değil.
- `SalesEndpoints.cs:527` (ApproveSalesOrderDraftV1) ve `:535` (RecordSalesOrderDraftCustomerAcceptanceV1) 409 listelerine eklenmedi
  (aralıkta SalesEndpoints.cs'e yalnız 3 Map satırı eklendi). Frontend'de kod için metin yok (grep: src/frontend'de 0 eşleşme).
- Senaryo: trende `WithRevisionRequestFit` bağlandığında 18 t açık talepli satırın 10 t'ye indiren revizyonu onaylanırken 409
  `sales_revision_conflicts_requests` döner; OpenAPI'de olmayan kod, onay ekranında genel "çakışma" metnine düşer ve kullanıcıya
  "önce talebi geri çek/revize et" yolu söylenmez.
- Öneri: kodu `SalesDraftProblemCodesV1`'e taşı, iki rotada `ProducesErpConflict`'e ekle, sipariş onay/müşteri kabul ekranının metin
  dosyasına Türkçe karşılığını (satır numaralı errors ile) ekle.

### P2-3 — Testler K3 davranışını kilitlemiyor (servis/HTTP katmanı boş)
- Aralıktaki tüm yeni testler domain düzeyinde (ledger, commitment, hold, constraint). `tests/GoymenERP.Api.IntegrationTests` içinde yeni
  rotalara dokunan test yok (grep: commitment/shipment-requests/revision-withdrawal → yalnız eski Purchasing/OpenAPI dosyaları).
- Hiçbir test şunları kilitlemiyor: yetki çiti (403, kayıtsız izin 503 — `IncreaseApprovePermission` önerilmiş ama kayıtsız), CompanyId
  (başka şirketin sözleşmesi/siparişi 404), idempotency replay + replay başlıkları, terminal ret kaydı (409 version/state/self-decision aynı
  anahtarla tekrar), same-key payload mismatch, 400 `command_metadata_invalid` / 415 / strict body 400. AGENTS "PR kabul kapısı":
  "CompanyId ve yetki testleri" zorunlu.
- Mutasyon düşüncesi: `RequireRevisionRequestFitAsync` içindeki `line.Quantity.Value < requested || ... < determined` karşılaştırmasını
  `<=`'ye çevirmek, removed-lines döngüsünü silmek ya da `conflicts.Count > 0` atışını kaldırmak hiçbir testi kırmaz; tek test
  (`The_C5_recheck_runs_at_the_command_that_brings_a_revision_into_force`) yalnız `CompletesRevision` tablosunu doğruluyor.
  `WithdrawPendingRevisionAsync` taban hesabı (`Math.Max(shipped, loaded)` vs fatura) da servis düzeyinde test edilmiyor; yalnız domain
  `A_floor_above_the_approved_quantity_stops...` var.
- Öneri: en az servis düzeyi sahte store/authority ile (a) 403/503 izin, (b) başka şirket 404, (c) replay + terminal ret tekrarı,
  (d) C5 çakışma 409 (satır < talep, satır < Ü, kaldırılan satır) ve 503 `revision_impact_unavailable`; (e) bir HTTP testi 415/400/replay
  başlıkları için. GOV-D9'a göre koşulmaları trende olabilir, ama yazılmış olmaları gerekir.

### P3-1 — Release-knowledge eksik/eski
- `RK-SATIS-BAGLANTI-VE-TALEPLER.md`: `kanit` yalnız 2 rota; R6 artış önerisi (maker≠checker), T/Ü/S rakamları, Option 3 bekletme (hold),
  C9 revizyon geri çekme, C5 onay reddi anlatılmıyor; `yetki` satırında `sales.orders.quantity.write` (C9) ve önerilen
  `sales.contracts.commitment.increase.approve` yok.
- KAPSAM.csv satırları ef6e2f882'de koordinatör sınırı gereği tabana döndürülüp devir listesine bırakılmış (10 satır). Şimdi rota sayısı 14:
  devir listesine `POST .../commitment/increases`, `.../increases/{proposalId}/approval`, `.../rejection` ve
  `POST /api/v1/sales/drafts/{id}/revision-withdrawal` eklenmeli; aksi halde `check_ai_knowledge_coverage.py` tren CI'da kırmızı olur.

### P3-2 — Frontend küçük boşluklar
- `salesContractCommitment.ts` `fetchSalesContractCommitment`: her 404 → "bağlantı yok" ve kayıt formu; backend 404'ü kodsuz olduğundan
  "sözleşme yok / başka şirket" ile ayırt edilemiyor (panel yalnız etkin kartta açıldığı için etki düşük). Test yok.
- `SalesShipmentRequestsPanel.tsx`: bekletilen (hold ≠ None) satırda "Yeni sürüm" düğmesi gösteriliyor; sunucu `RequireLine` ile 409
  `sales_state_conflict` döndürür, ekran genel metin gösterir. Düğme bekletilen satırda gizlenmeli/neden yazılmalı.
- Metin haritalarında yok: `sales_contract_reason_required`, `sales_contract_reason_too_long`, `sales_contract_increase_recheck_unavailable`,
  sevkte `sales_unit_mismatch`.
- C9 revizyon geri çekme rotasının ekranı yok (uç nokta-only; planlıysa KAPSAM satırı `uc-nokta` olarak yeter).
- Bağla formu sipariş/satır için ham GUID istiyor ve tablo ham GUID gösteriyor (UX; ekran beyanı yayınlanmadığı için şimdilik görünmez).
- Frontend testleri yalnız sunum bileşenini kapsıyor; container durumları (loading, 401, 403, offline, malformed, 404→null) test edilmiyor.

### Olumlu doğrulananlar
- Üç endpoint dosyası ev desenini izliyor: tek kanonik Idempotency-Key + çözülmüş korelasyon (400 `command_metadata_invalid`), 415, strict
  gövde (JsonException → 400 `validation_failed`; Options Disallow/RespectRequired/RespectNullable), replay başlıkları hem başarıda hem
  kayıtlı retlerde (`RequestProblem`), 401/403/404/503 kodsuz (`DraftProblem`), `no-store`, `.RequireAuthorization().RequireCompanyContext()`;
  izin çiti servislerde (`RequireAsync` + `RequireStillAsync`, kayıtsız izin 503). 201 kayıt için Location başlığı var.
- Frontend decoder'ları exact-key, GUID/quantity/version regex'li, cevap kimliğini istenen sözleşme/sipariş/satıra bağlıyor, replay bayrağı
  ile korelasyon tutarlılığını kontrol ediyor; bilinmeyen sonuç (offline/ağ/502-504/malformed) aynı anahtar ve gövdeyle yeniden deneniyor;
  hiçbir miktar ekranda hesaplanmıyor; Türkçe metinler ayrı `*Text.ts` dosyalarında.
- Elle yazılmış hash/pin görülmedi (bu alanda).

## Karar uyumu
- S15 (AG-058-41 kalan onayı + gelecek tedarik ayırmasını aynı işlemde bırakma, `PhysicalReleaseUnavailable`): bu aralıkta ilgili kod
  değişikliği yok; benim alanımda (endpoint/frontend/test/RK) değerlendirilecek yüzey yok. Uygulanmış sayılmamalı.
- S16 (pay azaltmada açık talep ≤ yeni pay + karşı defter sürümü + satır kilidi): bu aralıkta UYGULANMAMIŞ görünüyor. Grep ile
  SalesContractCommitmentService / SalesContractCommitment içinde tahsis revizyonunda/geri çekmede açık sevk talebi kontrolü bulamadım
  (servis talep defterini yalnız rapor rakamı için okuyor, ~744-755). Ters yön (talep ≤ Ü, `sales_shipment_request_above_determination`)
  var. Endpoint/frontend'de ilgili ret kodu ve metni de yok. Gövdeleri okumadığım için kesin kanıt değil; bölüm 1 doğrulamalı.
- S24 (R18'in 17 SQL örneği + S5, `tools/relational_inventory/sales.txt`): aralıkta `R18_ContractAllocationRevisionFacts.sql` senaryo dosyası
  ve bir unit test var; `tools/relational_inventory/sales.txt` ve gerçek-SQL fact'leri aralıkta değişmemiş. Alanım dışında; doğrulamadım.
- Orkestrasyon uygulama yorumu (kalan değişikliği onayı satırı açık talebin ve bağlı payın altına düşüremez → 409
  `sales_revision_conflicts_requests`): C5 kodu bunu revizyon onayında ve müşteri kabulünde uyguluyor (satır < toplam talep ya da < Ü,
  kaldırılan satırda talep/Ü > 0 → 409). C5 (19 Aralık) ve S16=b'nin yönüyle ÇELİŞMİYOR. Ancak: (i) senaryo dosyasının R9-4 notuna göre
  `WithRevisionRequestFit` DI'da bağlı değil → üretimde KAPALI; (ii) kod sözleşmede/ekranda yok (P2-2); (iii) SAT-D314 tahsis reddinin
  geri gelmediğini doğrulayamadım (domain okunmadı, bölüm 1).

## Hafızaya önerilecek yok.
