REVIEW claude/pay-talep-kilit-20261220 2b8bb76bea8e991c7dad9d6da102a21fc934d8f7 VERDICT: CHANGES

## Kapsam
- Aralık: `ac84098f0..2b8bb76b`, 5 commit (6e9e2516d, a95be3ff2, 057ea19c8, f4a6ada88, 2b8bb76be), 21 dosya (+964/−13). Tam head'de, detached checkout (`/tmp/claude-0/s/957463723222/scratchpad/rv-s16b`) üzerinde okundu.
- `ac84098f` öncesindeki AG-110 commit'leri kapsam dışı; onları incelemedim. Bulgu listesinde "önceden var" diye işaretlenenler yalnız bu aralıktaki kodun bağlamı için anılıyor.
- Yalnız okuma yaptım. Build, test ve SQL koşmadım; real-SQL fact'lerin geçtiğini doğrulamadım. Pin'ler (guard fingerprint, recovery, release manifest, OpenAPI) bu dalda beklenmiyor, bulgu saymadım. Diff'te elle yazılmış hash yok. `git diff --check` temiz. Migration yok.
- Okuyarak doğrulayamadıklarım: Drafts satırının RowVersion concurrency token'ı (talep ile kalan onayı yarışında başvurulan koruma). S15 dalının bu daldaki kilit sırasıyla etkileşimi (S15 kodu bu dalda yok).

## Bulgular

### P2-1: S16'nın servis katmanı bağlantısını hiçbir test kilitlemiyor
- Yer: `SalesContractCommitmentService.cs:530-561` (measured, `OpenRequestsAsync`, `target with { OpenRequested = … }`, release ayarı, fence listesi) ve `:630-667` (`OpenRequestsAsync`, deliveries yoksa 503).
- Senaryo: Kararın örneği "18 t açık talep → pay 10 t'ye inemez" yalnız domain seviyesinde test ediliyor (`SalesContractAllocationOpenRequestTests`, `OpenRequested` elle veriliyor). S16 real-SQL fact'i servisi atlıyor: store'u doğrudan çağırıyor ve `SalesContractBindableLine.Of(...)` satırını `OpenRequested = 0` ile kuruyor. `ReviseAllocationAsync` ve `WithdrawAllocationAsync` için hiçbir servis testi yok (`grep` tests: 0 eşleşme). Şu değişikliklerden herhangi biri yapılsa test paketi yeşil kalır ve ürün 18 t açık talepli satırda payı 10 t'ye indirir:
  - `target = target with { OpenRequested = open[openLine].Open }` silinirse,
  - `OpenQuantity` yerine 0 dönerse,
  - release `Math.Max(...)` ayarı silinirse,
  - deliveries yokken atılan 503 kaldırılırsa.
- Öneri: Servis düzeyinde in-memory testler ekleyin:
  - (a) Revise 20→10, ledger requested 18 / shipped 0 → 422 `sales_contract_allocation_below_open_requests`; 18 → kayıt.
  - (b) Kısmi sevk: requested 18, shipped 8 → open 10. 10 geçer, 9 reddedilir.
  - (c) Withdraw açık talep varken → 422.
  - (d) Talep var, deliveries portu null → 503 `service_unavailable`.
  - (e) Store'a giden `requestFences` doğru ledger sürümünü taşıyor (null = ledger yok).
  - (f) Release ayarı için bir kabul/ret örneği (P2-2'nin kararına göre).

### P2-2: İptal/kapalı satır release'i, kararı olmayan bir okumayla değiştirilmiş
- Yer: `SalesContractCommitmentService.cs:551-559`. Kodun kendi yorumu "ORCHESTRATION'S IMPLEMENTATION READING, NOT A SINAN DECISION" diyor.
- Senaryo: AG-079 "iptal/kapama kalanını geri açar" (`ReleasesAsync`) şunu yapıyordu: iptal edilmiş sipariş ya da kaldırılmış satır → 0 tutulur; kapalı sipariş/satır → sevk edilen tutulur. Yeni kod bunun yerine `max(eski kept, min(pay, açık talep))` tutuyor.
  - Örnek: sipariş iptal, pay 20 t, iptalden önce açılmış 18 t talep var. Bağlantıda 18 t kilitli kalıyor.
  - İptal ya da kapalı satırda o talepler hiç sevk edilemez.
  - `Withdraw` de açık talep yüzünden 422 veriyor.
  - Pay, biri talepleri tek tek geri çekene kadar bağlantı kalanını tüketiyor.
- Bu bir ticari miktar politikası seçimi. S16 kararı yalnız "pay azaltılırken" diyor; release (iptal/kapama) için karar yok. AGENTS.md'ye göre açık politika tahminle etkinleştirilemez.
- Öneri: İki yol var. (i) Issue #1189'a `NEEDS-SINAN` yazılır ve okuma kararlaşana kadar release AG-079 davranışında bırakılır; iptal/kapalı satırdaki açık talepler sevk edilemeyeceği için S16 değişmezine sayılmaz. (ii) Sinan bu okumayı açıkça onaylar ve onay kayda geçer. Her iki yolda da P2-1(f) testi eklenmeli.

### P3-1: S16 real-SQL fact'i engelsiz bir yarış; kilidi deterministik kanıtlamıyor
- Yer: `SalesCommitmentRequestSqlServerRelationalAcceptanceTests.cs:129-172`.
- Fact `Task.WhenAll` ile iki yazıyı serbest bırakıyor. Her iki fence ve kilit birlikte geri alınırsa kesin kırılır: iki yazı da commit eder, `Count(ok)` 2 olur.
- Yalnız kilit kaldırılırsa (fence'ler kalırsa) kırılma ihtimale bağlı: iki re-read de karşı commit'ten önce koşabilir ve ikisi de geçer. Yalnız bir taraftaki fence kaldırılırsa da sonuç sıraya bağlı.
- Öneri: Ayrı bir bağlantıda aynı kaynak adıyla `sp_getapplock` tutun. Yazıcıyı başlatın ve beklediğini gösterin (ör. kısa bir gecikmeyle hâlâ bitmemiş olması). Bu sırada karşı tarafın commit'ini yapın, kilidi bırakın ve 409'u assert edin. Böylece "önce kilit, sonra re-read" sırası kanıtlanır.

### P3-2: Hedef satır okunamazsa Withdraw açık talepleri 0 sayıyor
- Yer: `SalesContractCommitmentService.cs:160` (`line?.OpenRequested ?? 0m`).
- Senaryo: Taslak bulunamazsa `target` null kalır; `open[...]` hesaplanmış olsa bile açık talep 0 geçilir ve geri çekme kabul edilir.
- Öneri: `open[targetLineId]` doğrudan kullanılsın ya da target null iken withdraw reddedilsin.

### P3-3: Açık talepten küçük ilk Bind reddedilmiyor
- Yer: `SalesContractCommitment.Bind`.
- Senaryo: Satırda 18 t açık talep varken bağlantı 10 t ile bağlanabiliyor. Sonuç, S16 örneğinin yasakladığı durumla aynı: açık talep > pay. R6 (toplam talep ≤ belirlenmiş) de bozulur.
- Kararın lafzı yalnız azaltmayı kapsıyor, bu yüzden P3. Öneri: `NEEDS-SINAN` ya da Bind'de `RequireAboveOpenRequests` uygulanması.

### P3-4: Talep ve pay tarafı farklı ölçü kullanıyor
- Talep tarafı (R6, `SalesShipmentRequestLedger.cs:280`): TOPLAM talep ≤ belirlenmiş.
- Pay tarafı (S16): pay ≥ AÇIK talep.
- Senaryo: requested 90, shipped 60, open 30. Pay 30'a indirilebiliyor; sonra toplam 90 > 30 olur ve R6 değişmezi kalıcı olarak bozulur. Kararın lafzıyla ("açık talep") uyumlu, ama iki kuralın birlikte tutarlılığı açık bir soru.
- Ayrıca sevk iptali ya da geri alma (shipped azalır) açık talebi pay üstüne çıkarabilir. Ledger sürümü değişmediği için fence bunu görmez.

### P3-5: Belirleme fence'i, revizyonlar arasında MAX(Revision) okumasını miras alıyor
- Yer: `SalesStore.LineLocks.cs:511-523`. Önceden var olan `FindLineDeterminationAsync` ile aynı sorgu.
- Aynı satırda geri çekmeden sonra yeni `AllocationId` ile yeniden bağlama olursa, `OrderByDescending(Revision)` farklı tahsislerin revizyonlarını karıştırır. Eşit Revision değerinde sıra deterministik değildir: sahte 409 ya da yanlış belirleme çıkabilir.
- Öneri (train'de ayrı iş): Belirlemeyi "aktif tahsisin son revizyonu" diye tanımlayın ya da Sequence/RecordedAt ile sıralayın.

### P3-6: Ölü kod
- `SalesDraftService.HasRevisionRequestFit` hiçbir yerde kullanılmıyor. `GoymenERP.Modules.Sales.Application/Properties/AssemblyInfo.cs` içine eklenen `InternalsVisibleTo("GoymenERP.Api.IntegrationTests")` için de tüketici yok.
- Öneri: Kompozisyon testi eklenecekse ekleyin, yoksa ikisini de kaldırın.

### P3-7: `tools/relational_inventory/sales.txt` başlık notu eksik
- Dosya ordinal sıralı (`LC_ALL=C sort -c` OK), tekrar yok. Yeni test sınıfının 5 `[SqlServerFact]`'inin hepsi listede; eksik ya da fazla yok.
- Ancak diğer değişikliklerde olduğu gibi `# 20 December: +5 … facts; actual SQL NOT_RUN/executed` başlık satırı eklenmemiş, koşum durumu kayıtsız.

### P3-8: S15 ile train entegrasyonunda kilit sırası riski
- Bu daldaki C5 kalan kontrolü, sahiplenilmiş Serializable kalan kararı işleminde `ShipmentRequestLedgers` ve `ContractAllocationRevisions` üzerinde S range kilitleri alıyor.
- S15 dalı aynı işlemde (ayırma bırakırken) bu okumalardan SONRA satış satırı kilidini alırsa şu döngü oluşur: L'yi tutan talep yazıcısı ledger X kilidini beklerken kalan kararı L'yi bekler. Bu bir 1205 deadlock'tur. SQL Server bunu yakalar (sessiz değil), ama kurban 500/503'e düşebilir.
- Öneri: Train'de kalan kararı satır kilidini okumalardan önce almalı ya da bu sıra bir testle sabitlenmeli. S15 kodu bu dalda olmadığı için doğrulanamadı.

## Doğru bulduklarım (okuyarak)
- Kilit deseni KLN-D65 ile uyumlu:
  - Kendi ReadCommitted işlemi; açık bir işleme katılmayı reddeder.
  - Kilitler `Distinct().Order()` ile artan sırada alınır. Bu, Inventory'deki `LockDemandAsync` ve Purchasing batch prelock ile aynı Guid sırası; çok satırlı kilitleyiciler arasında sıra tutarlı.
  - `sp_getapplock` sahibi Transaction'dır ve 5 sn timeout vardır; busy → 409 `ConcurrentChange`.
  - Binder kayıtlı değilse kod `sales_line_lock_unavailable` olur ve 503'e eşlenir (fail-closed). Binder `Program.cs:529`'da kayıtlı.
  - Hata yolunda işlem dispose edilir, yani rollback olur. Commit yalnız `SaveAsync`'ten sonra yapılır.
- Sıra her iki yönde doğru: önce kilit, sonra re-read.
  - Talep yazıcısı belirlemeyi kilit altında yeniden okur.
  - Pay yazıcısı ilgili satırların ledger sürümlerini kilit altında yeniden okur ("none = still none" dahil).
  - RCSI altında, kilitten sonra koşan ifade karşı tarafın commit'ini görür.
- Idempotency replay kilitten önce ama işlem dışında yapılıyor; aynı anahtar yarışı unique key → `ConcurrentChange` → replay ile çözülüyor. Expected version ve order fence davranışı değişmemiş.
- Yeni ret kodu `sales_contract_allocation_below_open_requests` genel `SalesRuleException` dalında 422 ve `quantity` alanı olarak dönüyor; kayıt yazılmıyor. Diğer 422'lerle tutarlı.

## Real-SQL fact'ler: geri alma testi
- S16 fact'i bu aralıktaki üretim değişikliğini kilitleyen tek fact. Bütün fence'ler ve kilit birlikte geri alınırsa kesin kırılır; yalnız kilit kaldırılırsa kırılma ihtimale bağlı (P3-1).
- R18 (6 kabul + 11 ret = 17, `547`), S5, S3/S2 ve S7 bu aralıktan önce yazılmış davranışı kapsıyor: CHECK constraint, R11/R12 order fence, AG-110 hold, R11 müşteri kabulü. Bu aralığın değişikliği geri alınırsa bu fact'ler kırılmaz; yalnız yeni parametre yüzünden derleme kırılır. Yeni kapsam olarak değerli, ama S16'nın kanıtı değiller.
- Tablo listesi pin'leri (f4a6ada88), BIN2 sırasında yeni 7 tabloyu doğru yere koymuş.

## Karar uyumu
- **S16 = b:** Kilit ve karşı defter sürüm koşulu her iki tarafta uygulanmış. Domain'de "açık talep ≤ yeni pay" kuralı Revise azaltmasında ve Withdraw'da var. Eşzamanlılık okumada doğru. Eksikler: servis katmanı testi yok (P2-1); Bind (P3-3) ve hedef satırın null olduğu Withdraw (P3-2) boşlukları var.
- **S15 = a:** Bu aralıkta S15 kodu yok. Bu dal gelecek tedarik ya da fiziksel tahsis için yeni bir ret eklemiyor. `RequireAllocationsFitAsync` diff'te değişmemiş.
- **S24 = a:** R18'in 17 örneği ve S5 real-SQL fact olarak `sales.txt`'te; liste sıralı ve tam. Koşum kanıtı yok; ben de koşmadım (P3-7).
- **Uygulama yorumu (C5 kalan → 409 `sales_revision_conflicts_requests`):**
  - Kararlarla çelişmiyor. Ölçü yalnız sevk talebi toplamı ve bağlı bağlantı payı; SAT-D314/KLN-D28'in gelecek tedarik veya fiziksel "tahsis var" reddini geri getirmiyor.
  - "Toplam talep ≤ yeni miktar", yeni miktar ≥ sevk edilen olduğunda (taban zaten bunu zorluyor) "açık talep ≤ yeni − sevk" ile eşdeğer; kontrol ettim.
  - Sonuç olarak bağlı satırda kalan iptali (pay > yüklenen) önce payın elle düşürülmesini gerektiriyor. Bu C5 revizyon kuralıyla ve AG-079'un "pay ≤ satır" sınırıyla tutarlı, ama ürün davranışı olarak bir okuma; #1189'a not edilmesi önerilir.
  - Kontrol `WithRevisionRequestFit` bağlanana kadar KAPALI, C5 de öyle. Şu an üretimde etkin değil.
- **Ayrı okuma (release, P2-2):** Kararla desteklenmiyor, AG-079 davranışını değiştiriyor. `NEEDS-SINAN` ya da geri alma gerekir.

## Hafıza notu
Bu incelemede kullanıcı hafızasından hiçbir bilgi kullanmadım.
