REVIEW claude/kalan-gelecek-tedarik-20261220 dfd849c5cb33533b0ff21614d9de357b72a552ef DELTA VERDICT: CHANGES

## Kapsam
- Delta f5585e3f..dfd849c5: 1 dosya (src/backend/GoymenERP.Api/Endpoints/SalesEndpoints.cs, +11/-8). Yalnız okundu; build/test/SQL koşturulmadı.
- Kod yolu bağımsız olarak izlendi: SalesDraftService.RemainderChange.cs (request/approve/reject), SalesDraftService.cs (Store(), TerminalAsync, ReplayedAsync),
  SalesStore.RemainderDecisionSafety.cs, SalesFutureDemandReductionHostParticipant.cs, Inventory InventoryFutureAllocationPorts(.DemandReduction).cs,
  InventoryFutureAllocationEngine.cs, ErpOpenApiContract.cs (ProducesErpConflict/422/503, WithIdempotencyContract), DraftProblem.
- Doğrulanmadı: WorkDecisionHostV1 (iş kutusu) yüzeyinin kendi kod/statü beyanları (delta dışı; host kodu olduğu gibi geçiriyor), OpenAPI üretim çıktısı (tren başına ertelendi).

## Kod sayımı (bağımsız)
Request (RequestRemainderChangeAsync; katılımcı çağrılmaz):
- 400 validation_failed, sales_command_metadata_invalid · 404 kodsuz · 409 sales_version_conflict, sales_state_conflict (terminal, kayıtlı),
  same-key payload mismatch, concurrent_change (Store()) · 422 validation_failed (kural; ValueDoesNotFit dahil) · 503 kodsuz (DraftProblem 503'ü kodsuz döner).
- sales_remainder_blocked artık hiçbir yolda üretilmiyor (yalnız sabit + yorum kaldı). Beyan = üretim. ✔
Approve (DecideRemainderChangeCoreAsync + ReleaseRemainderDemandAsync + host katılımcı + Inventory):
- Satış: yukarıdakiler + 422 validation_failed.
- Katılımcı terminal (kayıtlı, replay edilir): 409 inventory VersionConflict / StateConflict / PhysicalReleaseUnavailable; 422 ReleaseSelectionInvalid / UnitConversionUnavailable.
- Katılımcı terminal-olmayan: 409 sales_order_line_busy, purchasing_line_busy (doğrudan veya Inventory ReleaseAsync içinden Engine.Error(409, busy.Code)),
  Inventory ConcurrentChange (DbUpdateConcurrency); Inventory 400/404 → 503; 503 RevisionImpactUnavailable / service_unavailable → HTTP'de kodsuz 503; 403 → kodsuz.
- FutureDemandConflictCodes (6) ve FutureDemandUnprocessableCodes (2) bu kümeyi tam ve fazlasız kapsıyor. ✔
Reject: katılımcı null geçiliyor (approving ? … : null) → gelecek-talep kodu üretemez; releasesFutureDemand varsayılan false, tek true çağrı approval. ✔
- releasesFutureDemand yalnız MapRemainderDecisionCommand'ın parametresi; iki çağrı noktası var, başka rotayı yanlış beyan edemez. ✔

## Bulgular
P2-1 — SalesEndpoints.cs:661 (`.WithIdempotencyContract(SalesDraftApiV1.StateCommandStatus, StatusCodes.Status409Conflict)` in MapRemainderDecisionCommand)
- Senaryo: approval → Inventory terminal 422 (ör. UnitConversionUnavailable / ReleaseSelectionInvalid). Catch bloğu (RemainderChange.cs ~l.191) bunu
  TerminalAsync ile anahtarın cevabı olarak KAYDEDER; aynı anahtar tekrar → ReplayedAsync isReplay:true 422 → ExecuteRemainderCommand Idempotency-Replayed /
  Original-Correlation başlıklarını yazar. Ama rota replay statülerini yalnız [200,409] beyan ediyor; OpenAPI 422 yanıtında bu başlıklar belgelenmez
  (ErpOpenApiContract.cs ~l.1101). Kardeş rotalar bunu zaten yapıyor: MapStateCommand hasFutureDemandReduction → [200,409,422]
  ("Accepted-revision reduction also stores the Inventory owner's terminal 422 answers under this key"); test pin'i
  OpenApiContractGenerationTests.cs:5352 `ApproveSalesOrderDraftV1 = [200, 409, 422]`, :5351 ise `ApproveSalesOrderDraftRemainderChangeV1 = [200, 409]`.
- Bu delta tam olarak "approval'ın artık cevaplayabildiği kodları beyan et" düzeltmesi; replay statüsü aynı sınıf metadata eksiği ve S15 ile yeni doğdu.
- Öneri: `.WithIdempotencyContract(releasesFutureDemand ? [StateCommandStatus, 409, 422] : [StateCommandStatus, 409])`; tren başında :5351 beklentisi
  `[200, 409, 422]` olur (yalnız Approve; Reject/Request [200,409] kalır).

P3-1 — SalesEndpoints.cs:675: approval rotası 422 sales_approval_reason_too_long beyan ediyor; approval reason'ı 400 ile reddeder (RemainderChange.cs ~l.140), bu kod
yalnız ret için üretilebilir. Önceden var olan paylaşılan beyan; delta kötüleştirmiyor. İsteğe bağlı: `allowReason` ile koşullandır.

P3-2 — SalesDraftServiceContracts.cs:343 `RemainderBlocked` sabiti ve doc'u ("Terminal for the key…") artık ölü; yanıltıcı doc. Kaldır veya "SAT-D314 ile emekli" not et.

## Not (bulgu değil; GOV-D8/D9 ile tren başına ertelendi)
- OpenApiContractGenerationTests.cs:7395/8449/8504 hâlâ `sales_remainder_blocked` bekliyor; Approve:422 beklentisi de 2 yeni kodu içermeli; Approve:409 6 yeni
  kod; contracts/openapi/goymen-erp-v1.json:177131/177497/177864. Elle hash yazılmamış — yalnız üreticiyle yenilenmeli.

## Karar uyumu
- S15=a: delta yalnız metadata; approval'ın aynı işlemde bırakma ve PhysicalReleaseUnavailable ret kodu artık 409'da beyanlı. Uyumlu (P2-1 hariç).
- S16=b: delta kapsamı dışı (bu dalda değerlendirilmedi).
- S24=a: delta kapsamı dışı.
- Uygulama yorumu (sales_revision_conflicts_requests): delta'da bu kod yok/beyan edilmiyor; değerlendirme delta dışı. SAT-D314 tahsis reddi geri gelmiyor:
  sales_remainder_blocked üç rotadan da kaldırıldı ve üretim yolunda yok. ✔
