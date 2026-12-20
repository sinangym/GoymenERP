REVIEW claude/pay-talep-kilit-20261220 2b8bb76bea8e991c7dad9d6da102a21fc934d8f7 VERDICT: CHANGES

## Kapsam
- Aralık: ac84098f0..2b8bb76b (5 commit: 6e9e2516, a95be3ff, 057ea19c, f4a6ada8, 2b8bb76b), 21 dosya (+964/−13). Diff ve çağırdığı kod
  okundu: SalesContractCommitmentService (ChangeAsync/ReleasesAsync/OpenRequestsAsync), SalesContractCommitment (Revise/Withdraw/Release),
  SalesShipmentRequestLedger (R6 Append, OpenQuantity, HoldOf), SalesStore.ContractCommitments/ShipmentRequests/LineLocks/SaveAsync,
  host lock (InventoryFutureAllocationHostPorts.cs: SalesOrderLineSerializationLock + HostBinder, Program.cs:529 kaydı),
  SalesDbContext.ContractCommitments (CHECK + unique index'ler), SalesDraftService.RemainderChange/RemainderRequestFit/RevisionRequestFit.
- Aralık dışı: daldaki önceki AG-110 zinciri (ac84098f'e kadar) bu reviewer tarafından İNCELENMEDİ.
- Doğrulanamayan: hiçbir build/test/SQL koşturulmadı (brief gereği). Aşağıdaki SQL davranış çıkarımları şema ve kod okumasına dayanır.
  S16 kararının (20 Aralık) yazılı metni repoda bulunamadı; brief'teki özet esas alındı.
- Pin'ler (guard fingerprint, recovery, release manifest, OpenAPI) bu dalda beklenmiyor; bulgu sayılmadı. Elle yazılmış hash görmedim.

## Bulgular

### P1-1 — R18 gerçek-SQL fact'i kendi kabul satırlarında unique index'e çarpar (deterministik kırmızı)
- tests/GoymenERP.Api.IntegrationTests/SalesCommitmentRequestSqlServerRelationalAcceptanceTests.cs:55-91
- INSERT `[Revision],[Sequence]` ikisine de `@revision` veriyor ve 17 satırın hepsi aynı `@contract`'a yazılıyor. Tabloda
  `UX_ContractAllocationRevisions_Sequence` (CompanyId, ContractId, Sequence) UNIQUE (SalesDbContext.ContractCommitments.cs:201,
  migration 20261220090000'de de var).
- Senaryo: kabul satırları sırayla Sequence 1, 2, 4, 3 → geçer; 5. kabul satırı "withdrawal to 0" (rev 3 → Sequence 3) → 2601
  unique ihlali → `Assert.Equal(1, await insert())` SqlException ile düşer. 6. satır (release, rev 3) da aynı. Ret satırlarının da
  bir kısmı aynı Sequence'lere düşüyor; 547 yerine 2601 gelirse yanlış sebeple "ret" sayılma riski var (CHECK Assert'i genellikle önce
  değerlendirilir ama bu fact'in kanıt değeri ona bağlı kalmamalı).
- Etki: S24=a'nın istediği "R18'in 17 örneği tren CI'da gerçek-SQL fact" kanıtı tren CI'da kırmızı çıkar; sales.txt'ye eklenmiş
  olduğundan relational shard'ı kırar.
- Öneri: her satıra benzersiz Sequence ver (ör. dizi indeksi + 1, Revision'dan bağımsız) — Sequence yalnız `>= 1` CHECK'ine tabi.
  Ret satırlarında da ayrı Sequence kullan ki tek olası hata 547 olsun.

### P1-2 — S16 kuralı "açık talep"e göre ölçüyor; pay ise sevk edileni de taşıyor → kısmi sevkli satırda bağlantı miktarı fazla iade edilir
- SalesContractCommitment.cs:445-448 (Revise → RequireAboveOpenRequests(amount, line.OpenRequested)), :482 (Withdraw),
  SalesContractCommitmentService.cs:551-557 (release okuması `Math.Max(Kept, Math.Min(alloc, open))`), OpenRequestsAsync
  (`OpenQuantity(shipped)` = talep − sevk).
- Aynı kod tabanındaki öteki kurallar payı "sevk edilen dahil toplam" olarak okuyor: R6 (SalesShipmentRequestLedger.cs:280)
  `RequestedQuantity(toplam) + delta ≤ determined`; kapalı satır serbest bırakması pay'da **sevk edileni** tutar (ReleasesAsync:707);
  bu aralıktaki RemainderRequestFit de toplam talebi ölçer ve "toplam = açık ≤ yeni − sevk" eşdeğerliğini kendisi yazar.
- Senaryo: pay 18 t, talep 18 t, sevk 8 t (açık 10 t). Payı 10 t'ye indir → kabul edilir (10 ≥ 10). Sonuç: bağlantı kalanına 8 t döner
  ama satırda 8 t sevk edilmiş + 10 t açık talep = 18 t kullanılmış; o 8 t başka satıra bağlanabilir (aynı miktar iki kez, K-04).
  Ayrıca R6 değişmezi bozulur (talep toplamı 18 > belirlenen 10). Kapalı satırda serbest bırakma da aynı: sevk 8, açık 10, pay 20 →
  tutulan max(8, 10) = 10, tutarlı değer min(20, 8+10) = 18.
- Öneri: azaltma/geri çekme/serbest bırakma sınırını `sevk + açık talep` (pratikte talep toplamı, sevk talepsiz aşan kısım dahil
  max(talep toplamı, sevk)) olarak ölç; ya da kararın gerçekten "yalnız açık talep" demek istediği düşünülüyorsa bu fark için
  `NEEDS-SINAN` yaz. Kısmi sevkli birim testi + bir gerçek-SQL örneği ekle (mevcut testler hep sevk = 0).

### P3-1 — Withdraw açık talebi `target?.OpenRequested`'tan alıyor
- SalesContractCommitmentService.cs:159-160. `target`, sipariş taslağı okunamazsa null olur ve açık talep 0 sayılır; oysa
  `open[targetLineId]` aynı akışta hesaplanmış ve ledger fence'i alınmış. Withdraw'a doğrudan `open[allocation.OrderLineId].Open`
  verilmesi daha sağlam (taslak okunamayan uç durumda S16 atlanmaz).

### P3-2 — Satır kilidi yarış fact'inde yalnız olasılıksal olarak kilitleniyor
- S16 fact (…AcceptanceTests.cs:129-172): fence'ler kaldırılırsa test deterministik kırılır (iyi); ama kilit kaldırılıp fence'ler
  kalırsa iki yazma aynı anda fence okuyup ikisi de commit edebilir — bu yalnız zamanlamaya bağlı yakalanır. Ayrı bir transaction'da
  `sp_getapplock` tutup yazmanın beklediğini/`concurrent_change` döndüğünü gösteren deterministik bir fact önerilir.

### P3-3 — Kalan-değişikliği C5/S16 kontrolü host'ta bağlı değil
- `WithRevisionRequestFit` Program.cs'de çağrılmıyor (grep: yalnız birim testleri). RemainderRequestFit kuralı (ve C5 re-check)
  üretimde etkisiz; `HasRevisionRequestFit` hiçbir testte kullanılmıyor. Tasarım gereği "OFF until composed" yazıyor; tren öncesi
  bağlanma adımının izlenmesi gerekir.

### Doğru bulunanlar (kısa)
- Kilit sırası: her iki yazma da önce `sp_getapplock` (Exclusive, Transaction owner, artan GUID sırası) sonra karşı defteri yeniden
  okur; ReadCommitted/RCSI altında kilit sonrası okuma taze. Talep yolu belirleme fence'ini, pay yolu ledger sürüm fence'ini kilit
  altında okuyor; her iki yönde ikinci yazma 409 `concurrent_change`. Idempotency replay kilitten önce; ret yolunda `await using`
  rollback, terminal kayıt ayrı çağrıda. Kilit host'ta kayıtlı (Program.cs:529), SalesStore isteğe bağlı parametreyle DI'dan alıyor;
  kayıtsız host'ta 503 fail-closed.
- `FindLineDeterminationAsync` ile `RequireDeterminationAsync` aynı sorgu (fence tutarlı). Teslim sahibi yoksa açık talep 0 varsayılmıyor
  (503).
- RemainderRequestFit: azaltmada toplam talep ve belirlenen pay ile ölçüyor, store hatası 503, kayıt yok; birim testleri ret/kabul
  sınırlarını ve onayda yeniden ölçümü kilitliyor. Talep yazımı sipariş satırına `UpdatedAtUtc` dokunduğu için talep ↔ kalan onayı
  yarışı rowversion ile kapanıyor.
- relational_inventory/sales.txt: 5 satır ordinal sıralı, dosyadaki 5 [SqlServerFact] ile birebir. Tablo listesi pin'leri yeni
  migration tablolarıyla tutarlı.

## Karar uyumu
- S15 (AG-058-41, a): bu aralıkta S15 uygulaması yok; RemainderRequestFit "gelecek tedarik/fiziksel tahsis reddetmez" sınırını
  koruyor (yeni tahsis reddi eklenmemiş). S15'in kendisi bu reviewer tarafından incelenmedi.
- S16 (b): kural + karşı defter sürüm koşulu + satır kilidi (KLN-D65 deseni) uygulanmış; 18 t açık / 10 t pay örneği reddediliyor;
  eşzamanlı yarış korunuyor. AÇIK: P1-2 — kısmi sevkli satırda "açık talep" ölçüsü payın sevk edileni de taşıdığı R6/serbest bırakma
  okumasıyla çelişiyor.
- S24 (a): 5 fact + sales.txt kaydı var; ancak R18 fact'i (P1-1) yazıldığı haliyle gerçek SQL'de geçmez → karar henüz karşılanmış
  sayılmaz. S5 fact'i rowversion değişmezliği ve terminal kaydı doğru ölçüyor.
- Orchestration uygulama yorumu (kalan değişikliği talep toplamı ve bağlı pay altına düşemez → 409 sales_revision_conflicts_requests):
  C5 ve S16=b ile çelişmiyor; SAT-D314 tahsis reddini geri getirmiyor (yalnız sevk talebi + bağlı pay ölçülüyor). Bir Sinan kararı
  değil, kod ve senaryo dokümanında böyle etiketli. Not: host'ta bağlı olmadığından şu an etkisiz (P3-3).
- Ayrı yorum (release okuması, kod içinde "NOT A SINAN DECISION" etiketli): iptal/kapalı satırda açık talep kadar payın tutulması
  karar metninde yok; iptal edilen siparişte açık talepler geri çekilene kadar bağlantı miktarı tutulu kalır. P1-2 düzeltmesiyle
  birlikte (sevk + açık) değerlendirilmeli; gerekirse `NEEDS-SINAN`.
