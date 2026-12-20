REVIEW claude/kalan-gelecek-tedarik-20261220 4440dea19956b46fffed099c86f2debaf2b862f3 DELTA VERDICT: APPROVE

Kapsam: delta dfd849c5..4440dea1, 1 dosya (src/backend/GoymenERP.Api/Endpoints/SalesEndpoints.cs, +3/-1). Salt okuma; build/test/SQL koşturulmadı
(derleme statik akıl yürütmeyle değerlendirildi, doğrulanmış sayılmaz). Pin'ler (OpenAPI JSON / OpenApiContractGenerationTests) bu dalda beklenmez, bakılmadı.

Doğrulananlar:
- İmza: ErpOpenApiContract.cs:400 `WithIdempotencyContract<TBuilder>(this TBuilder, params int[] replayableStatusCodes)`;
  gövde `.Distinct().Order()` → IdempotentCommandMetadata (ErpOpenApiContract.cs:2075, yalnız OpenAPI üretimi :772 tüketir; runtime davranışı yok).
- Yeni ifade: `[StateCommandStatus(=200, SalesDraftContractsV1.cs:451), 409, .. releasesFutureDemand ? new[] {422} : []]` params int[]'e
  collection-expression olarak geçer (C# 12+). Koşullunun doğal türü int[] (`[]` hedef-türlenir); aynı spread-ternary deseni aynı metotta
  :676/:678 (string[]) ve kardeş MapStateCommand :2130-2132'de (ternary içinde collection expression) zaten derleniyor.
  Sonuç: approval (SalesEndpoints.cs:510-512, releasesFutureDemand: true) → [200,409,422]; rejection (:513, varsayılan false) → [200,409].
- Davranış gerekçesi: SalesDraftService.RemainderChange.cs:198-205 — onaylamada Inventory terminal reddi
  (SalesFutureAllocationReleaseException.Terminal) TerminalAsync ile 409 veya 422 olarak kaydedilir ve aynı anahtarla
  FindReplayAsync/ReplayedAsync ile tekrar oynatılır → 422 replay edilebilir statüdür. Ret yolu sahibe sormaz (release delegesi null, :195-196);
  rette 422'ler (ApprovalReasonTooLong, validation_failed) kaydedilmez (:357-359) → [200,409] doğru.
- Kardeş desen: MapStateCommand hasFutureDemandReduction ? [200,409,422] : [200,409] — semantik birebir aynı; 422 kod listesi
  FutureDemandUnprocessableCodes (ReleaseSelectionInvalid, UnitConversionUnavailable) ProducesErpUnprocessableEntity'de zaten approve'a özel.

Bulgular:
- P0/P1/P2: yok.
- P3 SalesEndpoints.cs:664 yorum yalnız release_selection_invalid'i anıyor; unit_conversion_unavailable da kaydedilen 422'dir. Kozmetik.
- P3 (önceden var, delta dışı, kardeşle aynı) 422 replayable listede olsa da aynı rotadaki validation_failed 422'si kaydedilmez;
  OpenAPI statü düzeyinde kod ayrımı yapmıyor — MapStateCommand ile tutarlı, bulgu değil not.

Karar uyumu (delta kapsamı): S15 (AG-058-41) — onayda sahibin terminal reddi kaydedilir ve onay tamamlanmaz; sözleşme artık bunu
replayable 422 olarak beyan ediyor, uyumlu. S16/S24/uygulama yorumu bu deltada dokunulmadı.
