REVIEW claude/pay-talep-kilit-20261220 ac84098f0623f3a4695d059f0550759aa45f84d4 VERDICT: CHANGES

# K3 bağımsız inceleme — AG-110 / AG-079 / AG-109 zinciri, bölüm 1/2 (backend domain, uygulama, kalıcılık, migration)

## Kapsam
- Aralık: `507943f12443005ab258921eb249856eb6a6723d..ac84098f0` (21 commit, 0d47a1284 → ac84098f0). 55 dosya değişti; benim alanımdaki 33 backend/test dosyasının hepsini okudum (Designer/Snapshot hariç).
- Satır satır okunanlar:
  - `SalesContractCommitment.cs`, `SalesShipmentRequestLedger.cs`, `SalesOrderDraft.RevisionWithdrawal.cs`
  - `SalesContractCommitmentService.cs`, `SalesShipmentRequestService.cs` (1–280), `SalesDraftService.RevisionRequestFit.cs`, `SalesDraftService.RevisionWithdrawal.cs`, `SalesDraftService.cs` diff'i
  - `SalesStore.ContractCommitments.cs`, `SalesStore.ShipmentRequests.cs`, `SalesStore.RevisionWithdrawal.cs`, `SalesShipmentRequestHoldReadPort.cs`
  - `SalesDbContext.ContractCommitments.cs`, `SalesDbContext.cs` / `SalesStore.cs` diff'leri, `SalesContractCommitmentRegistration.cs`
  - İki el yazısı migration (Up/Down), `Identity.cs` diff'i, hold port sözleşmesi
  - R18 birim testi ve SQL betiğinin başı, senaryo belgesi `AG110_BAGLANTI_TALEP_SENARYOLARI.md`
  - Testlerin yalnız adları ve iki test diff'i
- Designer ve ModelSnapshot satır satır okunmadı. Yalnız şunlar kontrol edildi:
  - Betikle karşılaştırma: dokuz CHECK metni (CK_ContractAllocationRevisions_Facts dahil), Snapshot, iki Designer ve C# sabiti arasında birebir aynı.
  - İlk Designer'da ShipmentRequest tabloları yok (R17 sırası doğru). `[Migration]` kimlikleri doğru.
  - `SalesPersistenceModelTests` migration sırasını sabitliyor.
- OKUNMADI / DOĞRULANMADI:
  - Okunmayan dosyalar:
    - `SalesDbContext.ShipmentRequests.cs`: yalnız sabitler okundu.
    - `SalesShipmentRequestService.cs` 280–403 (View yardımcıları).
    - Endpoint dosyaları ve sözleşme DTO'ları. Bunlar bölüm 2'de.
    - Test gövdeleri (adlarına bakıldı; mutasyon analizi örneklemeli).
  - Doğrulanamayanlar:
    - Mevcut Sales write guard / SaveChanges interceptor'ının `FenceOrderAsync`'in `UpdatedAtUtc` dokunuşunu kabul ettiği.
    - Work "Onaylarım" karar yolunun `StateCommandAsync` dışından onay verip vermediği. `ApproveV1` girişleri yalnız `StateCommandAsync` üzerinden görüldü.
    - Hiçbir şey derlenmedi ya da koşulmadı (brief gereği).
- Pin dosyası değişikliği yok. Elle yazılmış hash yok (diff'te 40–64 hex taraması boş). `git diff --check` temiz.

## Bulgular

### P1-1 — Bu head'de özellik bağlı değil: servisler DI'da yok, C5 kancası KAPALI
- **Yer:**
  - `SalesEndpoints.cs:+310-312` üç endpoint grubunu map ediyor. Bu grupların `[FromServices] ISalesShipmentRequestService` / `ISalesContractCommitmentService` kayıtları yalnız `SalesContractCommitmentRegistration.AddSalesContractCommitmentsAndShipmentRequests()` içinde. Bu metodu çağıran yer yok (grep: yalnız tanım).
  - `SalesDraftService.WithRevisionRequestFit(...)` da hiç çağrılmıyor. `RequireRevisionRequestFitAsync` iki depo null olduğu için erken dönüyor (`SalesDraftService.RevisionRequestFit.cs:38`).
- **Senaryo 1:** bu ağaç main'e girerse `POST /api/v1/sales/drafts/{id}/lines/{lineId}/shipment-requests` → servis çözülemez → 500.
- **Senaryo 2:** servisler bir şekilde kaydedilse bile, şu akış hiçbir ret almadan onaylanır ve açık talep satır miktarını aşar (AG-110 C5 "çakışmada otomatik kabul yok" ihlali):
  1. Satırda 12 t talep var.
  2. Miktar revizyonu 20 → 10.
  3. Başka bir kişi onaylar.
- **Öneri:** R10 bağlama tarifi (AddSalesModule içinde tek çağrı + fabrika zincirinin sonuna `.WithRevisionRequestFit(...)`) tren entegrasyon commit'inde yapılmalı. Ardından D1–D7 gerçek-DI senaryoları koşulmalı. Bu yapılıp doğrulanmadan train→main yok. GOV-D8 gereği dalda kabul edilebilir, ama açık kapı olarak kayda geçmeli.

### P2-1 — Lojistik cevabında başka birimdeki sevk sessizce atlanıyor (fail-open)
- **Yer:**
  - `SalesContractCommitmentService.cs:268` (R8 artış onayı ham sevk)
  - `:631` (kapanan satırın serbest bırakılması)
  - `:723` (gösterilen S)
  - `SalesShipmentRequestService.cs:143` (talep revizyonu / kalan geri çekme için atfedilen sevk)
- **Sorun:** Port sözleşmesi toplamları "satır ve kaydedildiği birim" ile gruplar (`ISalesOrderDeliveryReadPortV1.cs`). Kod, bağlantı/satır birimi dışındaki satırları filtreleyip 0 sayıyor. Ev deseni bunun tersi: `SalesDraftService.DeliveryProgress.cs:150` sıfır olmayan başka-birim toplamını `DeliveryAnswerInvalid` ile reddediyor.
- **Senaryolar:**
  - Tamamı bağlı 20 t satıra Lojistik 21 000 kg kaydetmiş.
    - Artış onayı `Shipped = 0` görür, R8 kontrolü geçer ve onay verilir (R8 örnek 1'in tam tersi).
    - Satır kapanınca `kept = min(20, 0) = 0` olur; 20 t bağlantı kalanına geri açılır (Ü yanlış düşer).
  - 10 t talep, 6 t kg ile sevk edilmiş. `WithdrawRemainder` sevki 0 görür ve talebi 0'a indirir. Satırın 10 t hakkı yeniden açılır; aynı miktar ikinci kez talep edilebilir (K-04 "aynı miktar iki kez kullanılmaz").
- **Öneri:** Sıfır olmayan başka-birim toplamında dört yolun hepsi fail-closed olmalı:
  - Onay için 409 `increase_recheck_unavailable`.
  - Release yapılmamalı.
  - S = null.
  - Talep için 503.
- Her yol için birim testi yazılmalı.

### P2-2 — İptal/kapama serbest bırakması tembel; okuma ve rapor bayat Ü gösteriyor
- **Yer:**
  - `ReleasesAsync` yalnız `ChangeAsync` içinden çağrılıyor (`SalesContractCommitmentService.cs:~595`).
  - `GetCommitmentAsync` (`:425`), `GetRemainingReportAsync` (`:440`) ve `IncreaseApprovalFactsAsync` saklı tahsisleri serbest bırakmadan kullanıyor.
- **Senaryo:**
  - Başlangıç T=100, Ü=40 (20 t'si sipariş X'te). Sipariş X iptal edilir.
  - Bağlantıda yeni bir bağlama/revizyon olana kadar rapor Ü=40 ve T−Ü=60 gösterir. Doğrusu Ü=20, T−Ü=80 (AG-079 "iptal/kapama kalanını geri açar"; senaryo A5).
  - Artış onayı da iptal edilmiş satırı bağlı sayar.
- Ayrıca `ReleasesAsync` belge yorumu "order that no longer exists here → 0" diyor, kod ise `continue` ediyor (`:602-605`).
- **Öneri:** İki seçenek var:
  - (a) Okuma tarafında aynı release hesabını görünümde uygulamak (kayıt değil, gösterim).
  - (b) Sipariş iptal/kapama komutunun aynı işlemde bağlantı release'ini yazması (SAT-D314 deseni).
- Hangisi seçilirse seçilsin, belge/kod uyumsuzluğu düzeltilmeli.

### P2-3 — Pay azaltma/geri çekme açık talebi kontrol etmiyor; talep, belirlemeyi işlem dışında okuyor (S16=b uygulanmamış)
- **Yer:**
  - `SalesContractCommitment.Revise` / `Withdraw` (`SalesContractCommitment.cs:420`, `:462`): açık talep kontrolü yok.
  - `SalesShipmentRequestService.cs:137`: `FindLineDeterminationAsync` talep kaydının işlemi dışında okunuyor.
  - Karşı defter sürümü yok, satır kilidi yok.
- **Senaryo (S16 örneği):** 18 t açık talep varken pay 10 t'ye indirilir ve kabul edilir. Eşzamanlı yarışta da durum aynı: talep Ü=22'yi okur; pay 22→10 commit edilir; talep 22 commit edilir.
- Senaryo belgesi bunu "R12 madde 3 (a/b/c) — kayıt dışı" diye açık bırakıyor. S16 artık bağlayıcı karar.
- **Öneri:** S16 commit'i bu dala girmeden merge yok:
  - Açık talep ≤ yeni pay kuralı.
  - Karşı defter sürümü koşulu.
  - Satış satırı kilidi (KLN-D65 deseni).
  - Gerçek-SQL yarış testi.

### P2-4 — K3 iskeletinin servis/mağaza/gerçek-SQL testleri yazılmamış
- **Eksik testler:**
  - `SalesContractCommitmentService`, `SalesShipmentRequestService`, `WithdrawPendingRevisionAsync` ve `RequireRevisionRequestFitAsync` için hiç test yok. Kapsanmayan konular: izin çiti ve yeniden ölçüm, replay, terminal ret kaydı, ConcurrentChange→replay, 503 yolları.
  - Testler yalnız statik `CompletesRevision` / `TargetFence` yardımcılarını sınıyor.
  - Gerçek-SQL tarafında hiçbiri yok:
    - THROW 52621 / 52622 Down guard testi.
    - Order fence yarışı (R11/R12, C10, R7-6).
    - R18 betiği SqlServerRelationalAcceptanceTests fact'i olarak.
    - S5.
  - `tools/relational_inventory/sales.txt` değişmemiş.
- **Mutasyon örnekleri** (her biri hiçbir testi kırmaz):
  - `FenceOrderAsync` çağrısı silinirse.
  - C5 kancasındaki `requested` karşılaştırması ters çevrilirse.
- GOV-D9 "yazılır, koşulmaz" der; burada yazılmamış.
- **Öneri:** ef-migration-forward-fix ve k3-command-skeleton skill'lerindeki test listesi eklenmeli. S24 için R18'in 17 örneği ve S5 fact olarak eklenmeli.

### P3 bulguları
1. **Hold port sözleşmesini ihlal edebiliyor.** `SalesShipmentRequestHoldReadPort.cs:51` yalnız `SalesDraftStoreException or InvalidOperationException` yakalıyor. `DbException` / `TimeoutException` fırlar; oysa sözleşme "port never throws for a store problem" diyor. Okuma hatası Unreadable dönmeli.
2. **C5 kancasında yanlış durum kodu.** `RevisionRequestFit.cs:69` yalnız `SalesDraftStoreException`'ı 503'e çeviriyor. `Restore`'un `InvalidOperationException`'ı (bozuk defter) 500 olur.
3. **C9 sonrası kapsama kanıtı yanlış ad verebilir.** `RevisionWithdrawal.cs:130` `Approval = approved.Approval` ile Rev.N, Rev.N−1'in onaylayanını taşıyor. Sonraki bağlamalar `CoveredByOrderRevision = N` ve N−1 onaylayanını yazar; N'yi kimse onaylamadı. İçerik eşit olsa da R8 kanıtı yanlış revizyonu adlandırıyor. Ya Archive revizyonunu kanıt olarak yazın ya da belgelendirin.
4. **C9'da dilim kontrolü ön kontrolde yok.** Dilimlerin toplamı geri yüklenen miktarı aşarsa `ReplaceQuantity` (`:114`) mutasyonun ortasında `InternalInvariant` fırlatır ve sonuç 422 `internal_invariant` olur. Neden adlandırılmıyor.
5. **Geri çekilen tahsis satırı kalıcı olarak kilitliyor.** Geri çekilen/serbest bırakılan tahsisin son sürümü 0'dır. `FindLineDeterminationAsync` (`SalesStore.ContractCommitments.cs:258`) 0 döndürür. Satırın yeni talebi `above_determination` ile kalıcı reddedilir; oysa `DeterminedQuantity` belgesi "null = bağlı değil" diyor. Niyet NEEDS-SINAN; değilse 0 son sürümde null dönülmeli.
6. **Satır ikinci bağlantıya bağlanamıyor ve hata yanıltıcı.** `UX_ContractAllocationRevisions_Line` (Revision = 1 filtreli, sözleşmeden bağımsız) yüzünden bir satır geri çekmeden sonra da başka bağlantıya bağlanamaz. Hata unique ihlali olarak gelir, yanıltıcı 409 `concurrent_change`'e eşlenir ve retry döngüsü oluşur. Domain'de açık kod verilmeli.
7. **R8 "revizyonu hazırlayan" kontrolü eksik.** Kontrol yalnız `SubmittedBy` ile yapılıyor (`SalesContractCommitment.cs:637`). Revizyonu açan (`ArchivedBy`) farklıysa kontrol dışında kalıyor.
8. **Ölü koşul.** `ApproveIncrease` içindeki `AllocatedQuantity > pending.ToQuantity` (`:235`) her zaman false (Allocated ≤ Committed < To).
9. **SQL append-only tetikleyici yok.** Yeni APPEND-ONLY tablolarda (`ContractAllocationRevisions`, `*Attempts`, `ShipmentRequestRevisions`) ve olgusu değişmez satırlarda SQL tetikleyicisi yok; ev deseni `TR_*_Guard` (AddSalesContracts, AddCustomerReturns, SignedApprovals). Yalnız EF write guard koruyor. Emsal tutarsız (AddSalesApprovalRequests'te de yok), bu yüzden P3.
10. **Rapor sınırı ve maliyeti.** `GetRemainingReportAsync` sözleşme numarasını en fazla 200 sözleşmeden eşliyor; fazlası `0` görünür. Ayrıca bağlantı başına N teslim okuması yapılıyor.

### Doğrulanan ve doğru görülenler
- **Migration'lar:**
  - Up yalnız DDL.
  - Down `THROW 52621` / `52622` ile, kayıt varken geri alınmıyor. Ebeveyn tablolar ve deneme tabloları yokluk açısından kontrol ediliyor; çocuk tablolar FK ile ebeveyne bağlı, yeterli.
  - THROW numaraları başka yerde kullanılmıyor.
- **CK_ContractAllocationRevisions_Facts (R18):**
  - Pozitif delta: iki kanıt da ayrı ayrı NOT NULL, revizyon ≥ 0, onaylayan boş değil ve BIN2 ile işlemi yapandan farklı.
  - Negatif delta: ikisi de NULL.
  - Domain bunu sağlıyor: Bind ve artışta `RequireIndependentCover`; Withdraw/Release/azaltmada null.
  - SQL betiğindeki 6 kabul + 11 ret = 17 örnek.
- **Bağlantı defteri:**
  - Sürüm belirteci ve RowVersion var. Komut başına tam bir sürüm adımı, store tarafından doğrulanıyor.
  - Delta aritmetiği Restore ile yeniden oynatılıyor.
  - `CK_ContractCommitments_Quantity` 0 ≤ Ü ≤ T.
- **Maker≠checker (R6):** artış kararında domain + `CK_ContractCommitmentIncreases_MakerChecker` + store aktör kontrolü. En çok bir bekleyen öneri: filtreli unique index.
- **R12:** çit, domain değişikliği kabul ettikten sonra uygulanıyor; terminal retler sipariş satırını yazmıyor.
- **R11 `RevisionInForce`:**
  - Müşteri kabulü gerekiyorsa yürürlükteki revizyon kabul arşivi; hiç kabul yoksa NotOpen.
  - `HoldOf`, bağlantı kapsama kanıtı ve hold portu aynı okumayı kullanıyor.
- **C9:** yalnız hazırlayan, gerekçe ve beklenen sürümle geri çeker. Başlık/satır kümesi değişmişse veya müşteri kabulü gerekiyorsa adlandırılmış 422 ile durur. Taban = max(sevk, yük) ve hizmet faturası; okunamazsa 503. Sayaç geri alınmaz; denetim izi önceki onay/ret olgularını taşıyor (R10).
- **Fark tek sefer:** bağlantı tahsis revizyonu ve talep revizyonu yalnız deltayı işliyor.
- Hiçbir yol stok veya para hareketi yazmıyor.
- CompanyId sorgu filtresi her yeni tabloda var; mağaza `RequireResolvedCompany` ve şirket eşlemesi yapıyor.

## Karar uyumu
- **S15 (kalan onayı gelecek tedarik ayırmasını aynı işlemde bırakır):**
  - Bu aralıkta UYGULANMADI. Kalan değişikliği yoluna dokunulmamış.
  - Çelişki yaratan bir değişiklik de yok.
  - Not: C5 kancası yalnız `ApproveV1` / `RecordCustomerAcceptanceV1` üzerinde. Kalan onayı (`ApproveRemainderChangeV1`) kapsanmıyor.
- **S16 (pay azaltmada açık talep ≤ yeni pay, karşı defter sürümü, satır kilidi):** UYGULANMADI → P2-3. Merge öncesi zorunlu.
- **S24 (R18'in 17 örneği + S5 tren CI'da gerçek-SQL fact):**
  - Kısmi. 17 örnekli betik var ve CHECK metni sabitle birebir (birim testi bunu sabitliyor).
  - Ama fact değil, `sales.txt` güncellenmemiş, S5 yazılmamış → P2-4.
- **Orkestrasyon uygulama yorumu** (kalan değişikliği onayı satırı açık talebin ve bağlı payın altına düşüremez → 409 `sales_revision_conflicts_requests`):
  - **Açık talep kısmı:** C5 ("çakışmada otomatik kabul yok"), K-04 ("aynı miktar iki kez kullanılmaz") ve S16=b ile tutarlı. Çelişki görmüyorum.
  - **Bağlı pay kısmı:** AG-079 / SAT-D524 metniyle GERİLİM var. "iptal/kapama kalanını geri açar" ve kodun kendi `Released` tanımı (kapanan satır → sevk edilene kadar otomatik serbest bırakma) azaltmada reddi değil, otomatik bırakmayı öngörüyor. Kalan iptali bir "kapama" sayılırsa yorum bu kuralla çelişir.
  - **SAT-D314 ile ilişki:** SAT-D314 / KLN-D28 Stok gelecek tedarik ayırmasıyla ilgilidir; yorum bunu GERİ GETİRMİYOR. S15 o ayırmanın aynı işlemde bırakılmasını zaten söylüyor. Bu aralıkta Stok tahsisi için yeni bir ret eklenmemiş (C5'in "determined" kontrolü Satış bağlantı payıdır, Stok tahsisi değil).
  - **Öneri:** bağlı pay için ret mi, otomatik release mi olacağı `NEEDS-SINAN` olarak sorulmalı. Karar gelene kadar yalnız açık talep reddi uygulanmalı.
- **AG-110 C2/C3, yükleme ve kesin sevk için:** hold read portu yazılmış ama Lojistik tüketicisi yok. Senaryo belgesi bunu "UYGULANMADI" diye açıkça yazıyor. Karar yalnız talep tarafında uygulanıyor; açık kapı olarak izlenmeli.

## Rapor kapanışı
APPROVE için açık P0/P1/P2 olmamalı. Şu an 1 adet P1 ve 4 adet P2 açık → CHANGES.
