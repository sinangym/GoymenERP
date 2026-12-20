REVIEW claude/kalan-gelecek-tedarik-20261220 4440dea19956b46fffed099c86f2debaf2b862f3 DELTA VERDICT: APPROVE

## Kapsam
- Delta dfd849c5c..4440dea19 (tek commit 4440dea19), 1 dosya: src/backend/GoymenERP.Api/Endpoints/SalesEndpoints.cs (+3/-1).
- Checkout HEAD = 4440dea19956b46fffed099c86f2debaf2b862f3 doğrulandı. Build/test koşulmadı (brief gereği); derlenebilirlik okuyarak değerlendirildi.

## Doğrulananlar
- Satır 663-665: `.WithIdempotencyContract([StateCommandStatus, 409, .. releasesFutureDemand ? new[] { 422 } : []])`.
  WithIdempotencyContract imzası `params int[] replayableStatusCodes` (ErpOpenApiContract.cs:400-411); collection expression
  int[]'e hedef tiplenir, açık dizi olarak params'a geçer. Koşullu ifadede `new[] { 422 }` doğal tipi int[], `[]` ona hedef
  tiplenir; aynı spread deseni aynı metotta ProducesErpConflict/ProducesErpUnprocessableEntity'de (string[]) zaten kullanılıyor.
  Collection expression içindeki yorum satırı geçerli C#. Metot Distinct().Order() uyguladığı için sıra önemsiz.
- Yalnız onay 422 alır: satır 510-512 approval `releasesFutureDemand: true`; satır 513-515 rejection parametreyi vermez → varsayılan
  false → [200, 409] (değişmedi). RequestRemainderChange (satır 610) [200, 409] olarak kaldı.
- Semantik: accepted-revision rotasının (satır ~2127-2130, hasFutureDemandReduction ? [200,409,422] : [200,409]) deseniyle aynı;
  onay ProducesErpUnprocessableEntity'de FutureDemandUnprocessableCodes (ReleaseSelectionInvalid, UnitConversionUnavailable)
  beyan ettiğinden replay kontratı artık 422'yi kapsıyor. Önceki delta review A/B P2-1 kapandı.
- Başka değişiklik yok (diff --stat: 1 dosya, 3+/1-).

## Bulgular
- Yok (P0/P1/P2/P3 yok). Not: OpenAPI pin'i tren başında yeniden üretilecek (GOV-D8/D9); pin eksikliği bulgu sayılmadı, elle hash yok.

## Karar uyumu
- S15=a: değişiklik yalnız idempotency metadata'sı; onayın aynı işlemde bırakması ve terminal Inventory 422'lerinin aynı anahtarla
  replay edilmesi artık kontratta beyanlı. Uyumlu.
- S16=b / S24=a / uygulama yorumu: bu delta dokunmuyor; önceki review'lardaki değerlendirme geçerli.
