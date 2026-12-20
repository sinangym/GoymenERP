# AG-110 + bağlantı miktar gösterimi — test senaryoları (yazıldı, ÇALIŞTIRILMADI)

Kaynak: koordinatör aracılığıyla iletilen Sinan kararı, 19 Aralık 2026 (AG-110 = Seçenek 3, "yalnız etkilenen satırları
beklet"; bağlantı miktar gösterimi T/Ü/S). Bu dosya kabul senaryolarıdır; kod henüz bu kararı UYGULAMIYOR (aşağıdaki
"Kodla fark" bölümü). Kimlikler ve miktarlar sentetiktir.

Kısaltmalar: **T** = sözleşme (bağlantı) toplamı, **Ü** = onaylı net ürün belirleme, **S** = net kesin sevk.

## A. Miktar gösterimi (bağlantı)

"Bağlantı kalanı" tek başına gösterilmez. Üç sayı birlikte gösterilir; açık sevk talebi ve tahsis ayrı satırdır, toplamdan
ikinci kez düşülmez.

| # | Başlangıç | Olay | Beklenen ürün belirlenmemiş (T−Ü) | Beklenen belirlenmiş sevk edilmemiş (Ü−S) | Beklenen toplam sevk edilmemiş (T−S) |
|---|---|---|---|---|---|
| A1 | T=100, Ü=40, S=15 | — | 60 | 25 | 85 |
| A2 | A1; B kalitesi 20→25 revizyonda (bekliyor) | A kalitesinden 5 t kesin sevk | 60 | 20 | 80 |
| A3 | A2 | B revizyonu ONAYLANIR | 55 | 25 | 80 |
| A4 | A2 | B revizyonu REDDEDİLİR | 60 | 20 | 80 |
| A5 | Ü=22 (tek satır), S=12, kalan 10 t talep geri çekilmiş | Geçerli tam sevk iptali (12 t) | 78 | — (Ü sabit 22 ise 22) | 100 |

A5 ek beklentiler: açık talep 0 t; geri çekilmiş talep yeniden AÇILMAZ; ürün belirlemesi ayrıca iptal edilmeden silinmez
(Ü ancak ayrı iptalle 22 → 0 olur ve o zaman T−Ü = 100); stok ters hareketi tek seferlik; mal fiilen çıktıysa dönüş
doğrulanmadan stok yaratılmaz. NOT: kararın "ürün belirlenmemiş 78 t" ifadesi Ü'nün 22 kaldığı durumla tutarlıdır;
"toplam sevk edilmemiş 100 t" ise S=0'dır — tablo bu okumayı yazar.

A6 (gösterim): açık sevk talebi ve tahsis ayrı alanlarda gösterilir; T−Ü, Ü−S, T−S hesabına girmez (aynı miktar iki kez
düşülmez).

## B. Talep ürün belirlemeyi aşarsa (+2 t)

| # | Başlangıç | Olay | Beklenen |
|---|---|---|---|
| B1 | Ü(satır)=20 | Sevk talebi 22 t istenir | Sistem +2 t ürün belirleme için AÇIK ONAY ister; iki adım aynı ekranda yönetilir |
| B2 | B1, +2 t onay bekliyor | 22 t'lik talebin yüklenmesi/sevki | Ek 2 t onaylanmadan sevke AÇILMAZ (yalnız onaylı 20 t sevke açık) |
| B3 | B1 | +2 t onaylanır | Ü=22; yalnız 2 t fark bir kez işlenir; T−Ü 2 azalır |
| B4 | B1 | +2 t reddedilir | Ü=20 kalır; talep 20 t ile sınırlı kalır ya da kullanıcıya düzeltme söylenir; otomatik kabul yok |

## C. AG-110 — onaylı siparişte bekleyen revizyon (Seçenek 3)

| # | Durum | Olay | Beklenen |
|---|---|---|---|
| C1 | Onaylı sipariş, satır A ve B; revizyon yalnız B'nin miktarını değiştiriyor | — | Onaylı sipariş korunur; revizyon ayrı ÖNERİ olarak izlenir |
| C2 | C1 | A için yeni sevk talebi / yükleme / kesin sevk | İzinli; A onaylı miktarıyla yürür |
| C3 | C1 | B için yeni sevk talebi, yükleme veya kesin sevk | BEKLER (reddedilir), neden "B: miktar revizyonu onay bekliyor" olarak gösterilir |
| C4 | Revizyon müşteri, ortak fiyat, vade veya başka ortak koşulu değiştiriyor | Herhangi bir satır için talep/yükleme/sevk | Etkilenen BÜTÜN satırlar bekler; ekranda her satırın bekleme nedeni görünür |
| C5 | C1 | Revizyon onaylanırken | Son sürüm, kesin sevk, yükleme, açık talepler, tahsisler ve bağlantı bakiyesi YENİDEN kontrol edilir; çakışmada otomatik kabul YOK |
| C6 | B'den 12 t kesin sevk edilmiş | B'yi 10 t'ye düşüren revizyon | REDDEDİLİR (kesin sevk edilmiş miktarın altına düşülemez) |
| C7 | C1, B 20→25 | Onay | Yalnız +5 fark BİR KEZ işlenir (bağlantı/ürün belirleme/tahsis) |
| C8 | C1 | Ret | Eski onaylı B satırı AYNEN geçerli; bu sırada A'da yapılan sevkler geri ALINMAZ |
| C9 | Bekleyen öneri var | İptal istenir | Önce öneri geri çekilir, sonra iptal değerlendirilir (öneri varken doğrudan iptal yok) |
| C10 | Eşzamanlı onay ve ret (gerçek SQL) | İki istek aynı sürümle | Yalnız biri kaydedilir; diğeri sürüm çakışması; geçerli sürüm belirsiz kalmaz |

## Kodla fark (bu dalda, 19 Aralık, ikinci tur)

- UYGULANDI (derlenmedi, çalıştırılmadı): sevk talebinde satır bazlı bekletme — `SalesShipmentRequestLine.HoldOf`
  son onaylı revizyonu bugünkü satırla karşılaştırır; değişmeyen satır onaylı miktarla talep alır (C2), değişen/yeni satır
  `LineRevisionPending` ile bekler (C3), müşteri/hesap/para birimi/vade/para profili değişirse bütün satırlar
  `CommonTermsRevisionPending` ile bekler (C4); neden yanıtta (`holds`) ve ekranda görünür.
- UYGULANDI: bağlantı görünümü T, Ü, S ve T−Ü / Ü−S / T−S; açık sevk talebi ayrı alan (A1, A6). S Lojistik teslim
  portundan, satır başına tahsis miktarıyla sınırlı; okunamazsa S'ye bağlı alanlar null ("bilgi alınamadı").
- UYGULANMADI: yükleme ve kesin sevkin (Lojistik) satır bazlı bekletmesi; onay anında yeniden kontrol (C5); sevk edilmiş
  miktarın altına düşen revizyon reddi (C6); farkın onayda tek sefer işlenmesi (C7, revizyon akışı); öneri varken iptal
  sırası (C9); +2 t ürün belirleme açık onay adımı (B1–B4); A2–A5 senaryolarının revizyon/iptal tarafı.
- Bekleyen revizyon sırasında mevcut revizyon durum makinesi DEĞİŞTİRİLMEDİ (sipariş iç onayda yine "Hazırlanıyor"a döner);
  Seçenek 3 yalnız sevk talebi okumasında uygulanıyor.

## R6 (Sinan, 19 Aralık) — bu dalda

| # | Durum | Olay | Beklenen | Kod |
|---|---|---|---|---|
| R1 | T=100 t | 120 t artış önerilir | Tavan 100 t kalır; önerilen bağlantıya yeni bağlama 100'ü aşamaz | UYGULANDI (domain + test) |
| R2 | R1 | Hazırlayan kendi artışını onaylar | Reddedilir (maker≠checker), terminal ret kaydedilir | UYGULANDI |
| R3 | R1 | Başka yetkili onaylar | Sürüm ve "100'den başlıyor mu" yeniden kontrol; yalnız +20 t bir kez; T=120 | UYGULANDI; onay izni ÖNERİLEN ad, kayıtlı değil → 503 (NEEDS-SINAN rol) |
| R4 | R1 | Ret (gerekçe zorunlu) | T=100 korunur | UYGULANDI |
| R5 | Artış | — | Sipariş, sevk ya da stok hareketi üretmez | UYGULANDI (hiçbir başka kayda yazmaz) |
| R6 | Satır bağlı, Ü(satır)=20 | Sevk talebi 22 t | Reddedilir (`sales_shipment_request_above_determination`); önce tahsis 22'ye revize edilir, sonra yalnız +2 t işlenir | UYGULANDI (domain + test) |
| R7 | Uygun sipariş satırı yok | Ürün belirleme | Otomatik satır AÇILMAZ (DEC-SAL-002); ekran sipariş/revizyon sürecini başlatmayı söyler | UYGULANDI (yalnız metin; sipariş ekranına bağlantı yok) |

Açık: R6'daki "+2 t için açık onay" bu dalda kullanıcının tahsisi açıkça yeni sürümle artırmasıdır; ayrı bir ikinci kişi onayı
istenip istenmediği NEEDS-SINAN. Onay anında tahsis/sevk/ticari koşulların yeniden kontrolü artış için sürüm + başlangıç miktarı +
bağlı toplam ile sınırlıdır; sevk ve ticari koşul kontrolü yok.

## Üçüncü tur (koordinatör, 19 Aralık akşamı) — kod durumu

| # | Konu | Durum |
|---|---|---|
| C5 | Revizyon onayında yeniden kontrol | Mevcut onay akışı sevk/yükleme/fatura tabanını ve tahsis azaltımını zaten yeniden okuyor (SAT-D104/D112). EKLENDİ: açık sevk talepleri ve bağlantı tahsisi yeni satır miktarına sığmıyorsa onay 409 `sales_revision_conflicts_requests` ile reddedilir (otomatik kabul yok). `WithRevisionRequestFit(...)` çağrısı trende eklenene kadar KAPALI. |
| C6 | Sevk edilenin altına düşen revizyon reddi | ZATEN VAR: `sales_revision_below_shipped` / `sales_revision_below_loaded` (miktar revizyonu ve onay). |
| C7 | Fark onayda tek sefer | ZATEN VAR (talep azaltımı onay işleminde bir kez); bağlantıda tahsis ayrı sürümlü kayıt olduğu için revizyon onayı bağlantıyı kendiliğinden değiştirmez — fark yalnız tahsis revizyonu ile bir kez işlenir. |
| C9 | Öneri varken iptal | ZATEN REDDEDİLİYOR (yeniden onaydaki sipariş iptal edilemez). EKSİK: bekleyen revizyonu geri çekip son onaylı sürüme dönen komut yok; durum makinesi değişikliği gerektirir, bu dalda yapılmadı. |
| R6 onay | Artış onayında tam kontrol | EKLENDİ: ticari koşul bugün geçerli mi, kesin sevk (Lojistik) ve aktif tahsis (Stok) okunur; biri okunamazsa 409 `sales_contract_increase_recheck_unavailable` (alan adı nedeni söyler), onay yok. |
| HoldOf | Birim testi | YAZILDI: `SalesShipmentRequestHoldTests` (4 test, çalıştırılmadı). |

## R7 (Sinan, 19 Aralık akşamı) — 20→22 t

Üç miktar ayrıdır ve birbirinin yerine kullanılmaz: **onaylı ürün belirleme** (bağlantı tahsisinin son sürümü, Ü), **açık sevk
talebi** (AG-109 defteri) ve **fiziksel tahsis** (Stok). Aynı miktar iki kez düşülmez: T−Ü / Ü−S / T−S yalnız Ü ve S ile
hesaplanır; açık talep ve Stok tahsisi ayrı gösterilir.

Mevcut zincirin kontrolü: sipariş revizyonu (miktar) bağımsız onay zinciriyle (`sales.orders.approve`) onaylanır; satırın onaylı
miktarı bu zincirin sözüdür. Bu dalda ürün belirleme artışı o zincire BAĞLANDI: artış yalnız (a) satır onaylı ve bekleyen
revizyonda değişmemişse, (b) yeni toplam onaylı satır miktarını aşmıyorsa ve (c) siparişi onaylayan kişi artışı yapan kişi
DEĞİLSE kabul edilir. Sipariş onayının domain'inde onaylayan ≠ hazırlayan kuralı yok; (c) bunu ürün belirleme için ayrıca arar.
(c) sağlanmazsa ayrı bir ürün belirleme onay adımı GEREKİR — bu adım YAZILMADI; önerilen izin
`sales.contracts.allocation.increase.approve`, rol NEEDS-SINAN. Bugün bu durumda artış reddedilir
(`sales_contract_allocation_needs_independent_approval`).

| # | Durum | Olay | Beklenen | Kod |
|---|---|---|---|---|
| R7-1 | Satır onaylı 20 t (başka kişi onayladı), Ü=20 | Sevk talebi 22 t | Ret `sales_shipment_request_above_determination`; önce sipariş revizyonu 20→22 bağımsız onaylanır, sonra Ü 22'ye revize edilir (yalnız +2 t bir kez), sonra talep 22 t | UYGULANDI (domain + test) |
| R7-2 | R7-1, sipariş revizyonu bekliyor | Ü'yü 22'ye çıkarma | Ret (satır bekleyen revizyonda değişti; AG-110 Seçenek 3) | UYGULANDI |
| R7-3 | Satırı onaylayan = ürün belirleyen | Ü artışı | Ret `sales_contract_allocation_needs_independent_approval` (ayrı onay adımı yok) | UYGULANDI (ret); onay adımı YOK |
| R7-4 | Satır onaylı 22 t, Ü=22, talep 20 t | Talep 20→22 | Yeni ticari onay ARANMAZ; mevcut sevk talebi yetkisi yeter; yalnız +2 t; satır toplamı/Ü sınırı kontrol edilir | UYGULANDI |
| R7-5 | Ü toplamı tavanda (100) | Ü artışı | Ret `sales_contract_commitment_exceeded`; ayrı ticari artış revizyonu (100→120, yalnız onaylı +20 bir kez) | UYGULANDI |
| R7-6 | Eşzamanlı: iki kişi aynı bağlantıda artış yapar | Aynı sürümle iki komut | Biri kaydedilir; diğeri sürüm çakışması (409), terminal ret kaydı; onay anında yeniden doğrulama | UYGULANDI (sürüm belirteci); gerçek SQL testi YAZILMADI |
| R7-7 | Eşzamanlı: sipariş revizyonu onaylanırken satırda talep/Ü artışı | — | Revizyon onayı talep/Ü yeni miktara sığmıyorsa reddedilir (C5) | UYGULANDI (kapalı: `WithRevisionRequestFit` trende) |
| R7-8 | Talep 22, yükleme ve Stok tahsisi var | Kontrol | Net sevk, diğer açık talepler, yüklemeler, tahsisler aynı miktarı iki kez düşmez | KISMİ: talep satır toplamı + Ü sınırı var; yükleme/Stok tahsisi kontrolü Lojistik/Stok tarafında (devir) |

## R8 (Sinan, 20 Aralık)

- Onay mercii: mevcut satış sipariş onay yetkilisi. Kapsam kanıtı: artışı karşılayan onay, GEÇERLİ revizyonun (satır bekleyen
  revizyonda değişmemiş) onayıdır; onaylı satır miktarı yeni toplamı kapsar; onaylayan ne artışı yapan ne de o revizyonu hazırlayan
  kişidir. Kanıt (revizyon no + onaylayan) tahsis sürümüne yazılır (`CoveredByOrderRevision`, `CoveredByApprover`; SQL kontrolü:
  yalnız artışta, onaylayan ≠ kaydeden). Kapsam yoksa 422 metni yolu söyler: sipariş revizyonunu başlat ve sipariş onay
  yetkilisine onaylat; onaydan sonra yalnız fark bir kez işlenir. Ayrı ürün belirleme onay adımı GEREKMEDİ (sipariş revizyonu yolu
  her zaman var); `sales.contracts.allocation.increase.approve` önerisi yalnız bu yol yetmezse kullanılmak üzere listede kalır.
- Doğrulama (R8-2): gösterilen S satır başına `min(tahsis, sevk)` (bağlı pay önce sevk edilir varsayımı); bu yüzden eski onay
  kontrolü `S > Ü` hiç tetiklenemezdi (ölü kontrol). DÜZELTİLDİ: artış onayı her bağlı satır için HAM sevki satır miktarıyla
  karşılaştırır (satır üstü sevk veya satırı aşan tahsis → ret); bağlı satırlardan birinin olgusu eksikse ret.
  Örnek 1: tamamı bağlı 20 t satır, 21 t sevk → ONAY REDDEDİLİR (test). Örnek 2: 30 t satır, 20 t bağlı, 21 t sevk → satır aşılmadı,
  onay sürer; gösterilen S=20 hangi payın sevk edildiğine dair VARSAYIMDIR (NEEDS-SINAN: kısmi bağlı satırda sevk önce bağlı paydan
  mı düşer?). Stok tahsisi: Sales yalnız okunabilirliği arar; rezervasyon sınırı Stok sahibinin değişmezidir (kg; bağlantı birimi
  değil); artış tahsisi değiştirmez.
- C9 (bekleyen revizyonu hazırlayanın geri çekmesi): YAZILMADI — ayrı bir durum makinesi işi; tasarım devir notunda.

## R9 (Sinan, 20 Aralık) — kod durumu

| # | Konu | Durum |
|---|---|---|
| C9-A | Hazırlayan kendi bekleyen revizyonunu gerekçe + beklenen sürümle geri çeker; son onaylı içerik Approved olarak geri gelir; revizyon sayacı geri alınmaz; arşiv ve bekleyen değerlerin izi (denetim olayı) kalır | YAZILDI (domain + servis + store + `POST /api/v1/sales/drafts/{id}/revision-withdrawal`); domain testi `SalesOrderDraftRevisionWithdrawalTests` (çalıştırılmadı). Şema/migration YOK: yalnız miktar/ticari/vergi ve onay ekseni sütunları yazılır. |
| C9-kapsam dışı | Revizyon başlığı ya da satır kümesini değiştirdiyse, müşteri kabulü gerekiyorsa | 422 `sales_revision_withdrawal_unsupported` (gerekçe adıyla), hiçbir şey değişmez — onay yetkilisi reddeder. Tam kapsam şema/tetikleyici incelemesi ister (sınır). |
| C9-taban | Son onaylı miktar sevk/yükleme/faturanın altındaysa | 422 `sales_revision_withdrawal_below_floor`; sahip okunamazsa 503 |
| C9-tekrar/yarış | Aynı anahtar ikinci etki doğurmaz; onayla yarışta sürüm belirteci tek kazanan seçer | UYGULANDI (store) |
| C9-ret/iptal | Geri çekme ret değildir; iptal ayrı karardır (geri çekme sonrası Approved sipariş kendi iptal kontrolleriyle iptal edilebilir) | UYGULANDI (ayrı komut) |
| R9-2 | Kısmi bağlı satır: tek bağlantı + serbest pay, başka dağılım yoksa önce bağlı pay (30/20/21 → bağlı kalan 0, serbest 9); tam bağlı 20 t'de 21 t gerçek aşım | UYGULANDI (gösterim min(tahsis,sevk) = bağlı pay önce; onay ham satır sevkini kontrol eder). Bir satır yalnız bir bağlantıya bağlanabilir (tekil indeks), çoklu bağlantı paylaştırması doğmaz. Açık sevk dağılım kaydı YOK; tersine işlem özgün payı ayrıca izlemez (yeni şema ister — sınır). |
| R9-3 | Kapsam yoksa metin gerçek ekran ve komutu adıyla söyler | UYGULANDI ('Revizyon oluştur', `POST .../quantity-revision`, 'Onaya gönder') |
| R9-4 | C5 bağlantısı | BULGU: `SalesDraftService.cs:1072` çağırıyor; `SalesDraftService.RevisionRequestFit.cs:38` bağımlılık yoksa erken dönüyor; `SalesModuleExtensions.cs:74` fabrika zincirinde `WithRevisionRequestFit` YOK → kontrol üretimde ETKİN DEĞİL. |
| R9-5 | 99/100/101/200/201 sipariş | UYGULANDI: 100'lük gruplar, her grup ve sipariş doğrulanır; boş liste geçerli, eksik cevap değil; herhangi bir grup hatasında kısmi onay/bırakma yok. Test: `SalesContractCommitmentDeliveryBatchTests`. |

## R10 (Sinan, 20 Aralık) — bağlama tarifi ve gerçek DI senaryoları (yazıldı, ÇALIŞTIRILMADI)

### Bağlama tarifi (tek entegrasyon yazarı uygular; bu oturum SalesModuleExtensions.cs'e yazmaz)
1. `AddSalesModule` içinde, `SalesStore` kaydından SONRA ve tek kez: `services.AddSalesContractCommitmentsAndShipmentRequests();`
   (`ISalesContractCommitmentStore`, `ISalesShipmentRequestStore`, `ISalesShipmentRequestReadPortV1` aynı kapsamlı `SalesStore`'a
   çözülür; servisler ve `ISalesShipmentRequestHoldReadPortV1` kayıt dosyasındadır).
2. Satır 74'teki zincir korunur ve SONUNA eklenir:
   `CreateDraftService(sp).WithRequestApprovalSafety()…WithRemainderDecisionSafety()`
   `.WithRevisionRequestFit(sp.GetRequiredService<ISalesShipmentRequestStore>(), sp.GetRequiredService<ISalesContractCommitmentStore>())`
   — iki depo da aynı kapsamın `SalesStore`'u; `WithRevisionRequestFit` `this` döndürür, güvenlik sarmalayıcılarını değiştirmez.
3. Doğrulanacak açık nokta: `With*Safety` sarmalayıcıları onay çağrısını `StateCommandAsync` dışında bir yola (ör. Work karar yolu
   `ApproveWorkDecision…`) yönlendiriyorsa `RequireRevisionRequestFitAsync` o yolda da çağrılmalı; bu oturum o yolu değiştirmedi.

### Gerçek DI senaryoları (Api entegrasyon testi; sahte yok, `WebApplicationFactory` + gerçek SQL)
| # | Kurulum | Olay | Beklenen |
|---|---|---|---|
| D1 | Bağlama yapılmış host; `ISalesDraftService` DI'dan çözülür | Bileşim | `SalesDraftService` içinde iki depo dolu (C5 etkin); `ISalesContractCommitmentService`, `ISalesShipmentRequestService`, `ISalesShipmentRequestHoldReadPortV1` çözülür |
| D2 | Onaylı sipariş, satır A 20 t; A'da 12 t sevk talebi | Miktar revizyonu A → 10 t, onaya gönder, başka kişi onaylar | 409 `sales_revision_conflicts_requests` (`lines[1]`); sipariş PendingApproval kalır |
| D3 | D2 + talebin kalanı geri çekilir (talep 0'a iner) | Aynı onay yeniden | Onay geçer |
| D4 | Onaylı sipariş, satır B bağlantıya 15 t bağlı | Satır revizyonuyla B kaldırılır, onay | 409 (`removedLines[2]`) |
| D5 | Satırda talep/tahsis yok | Revizyon onayı | Geçer (geçerli revizyon) |
| D6 | Sales deposu okuma sırasında hata | Revizyon onayı | 503 `revision_impact_unavailable`, onay yok |
| D7 | Aynı kurallar Work karar yolu (Onaylarım) üzerinden | D2/D4/D6 | Aynı sonuçlar (aynı kanca) |

### Kaynak soruları — kanıt
- **Ret sonrası geri çekme:** `Reject` başlık satırına onaylayanı ve ret gerekçesini yazar, kendi denetim olayını üretir ve revizyonun
  kaldırmalarını geri alır (`RevertRemovalsOf`). Geri çekme başlıktaki onay sütunlarını arşivdeki onayla DEĞİŞTİRİR; ret olgusu
  satırda kalmaz, iki yerde korunur: retin kendi denetim olayı + geri çekme denetim olayının önceki durumu (`approvalState`,
  `decidedBy`, `rejectionReason`, `submittedBy` — R10'da eklendi). Talep bekletmeleri: geri çekme sonrası sipariş Approved,
  `HoldOf` = None; talep defterleri değişmez. Aynı kişi: yalnız revizyonu açan (`ArchivedBy`) geri çeker; reddeden onaylayan
  farklıysa 409 `sales_revision_withdrawal_not_preparer`. Onay yarışı: başlık sürümü tek sonucu seçer. Tekrar: aynı anahtar kayıtlı
  sonucu verir; yeni anahtar 409 state_conflict (bekleyen yok). Ardından iptal: Approved sipariş kendi iptal komutuyla, kendi etki
  kontrolleriyle — ayrı karar.
- **Taban:** Lojistik sözleşmesi `delivered ≤ shipped ≤ loaded ≤ instructed` (SalesDraftCancellationContractsV1.cs:73-77) ve
  `ReadLoadingAnswerAsync` `Shipped > Loaded` cevabını reddeder; yani `Loaded` sevk edileni İÇERİR (kümülatif). `Math.Max(Shipped,
  Loaded)` = `Loaded`; toplama yok, çift sayma yok. Örnek: 6 t sevk + 4 t sevk edilmemiş yük → Loaded = 10, taban 10; 8 t'ye dönüş
  422 `sales_revision_withdrawal_below_floor` (gizleme yok). Hizmet satırı: aktif fatura miktarı ayrıca taban. Stoklu ürün
  faturası irsaliyeye (kesin sevke) bağlıdır; faturalanan ≤ sevk edilen ≤ yüklenen olduğundan `Loaded` tabanı onu da kapsar.
  Karşı örnek kurulamadı; talimat verilmiş ama yüklenmemiş miktar (`Instructed`) taban sayılmaz — talimat son onaylı tavana göre
  verildiği için (sözleşme: instructed ≤ onaylı miktar) son onaylı miktarı aşamaz; bu varsayım Lojistik tarafında sınanmalı.

## R11 — müşteri kabulü ve talep–onay yarışı (yazıldı, çalıştırılmadı)

**Bulgu 1 (müşteri kabulü).** Müşteri kabulü gereken siparişte iç onaylı ama müşterinin kabul etmediği revizyon yürürlükte
sayılmaz. Yürürlükteki revizyon, `CustomerAcceptance.Revision` numaralı arşivdir; müşteri hiç kabul etmediyse yürürlükte revizyon
yoktur ve sipariş talep almaz (`NotOpen`). `SalesShipmentRequestLine.RevisionInForce` bu okumayı tek yerde yapar. `HoldOf` ve
bağlantının kapsama kanıtı (`SalesContractBindableLine.ApprovedRevision/ApprovedBy/SubmittedBy`) aynı okumayı kullanır.
C5 yeniden ölçümü, revizyonu yürürlüğe sokan komutta çalışır (`SalesDraftService.CompletesRevision`):
- Kabul gerekmiyorsa: onayda.
- Kabul gerekiyorsa: onayda ve ardından müşteri kabulünde.

Kanca bağlanana kadar kapalıdır.

| # | Durum | Değişen satır | Değişmeyen satır | Yürürlükteki revizyon |
|---|---|---|---|---|
| A1 | Onaylı, hiç kabul yok | NotOpen | NotOpen | yok |
| A2 | Onaylı ve kabul edilmiş | None | None | güncel |
| A3 | Yeni revizyon onaylı, kabul bekliyor | LineRevisionPending | None | son kabul arşivi |
| A4 | A3 + müşteri kabulü | None | None | güncel (yeni onaylayan) |

**Bulgu 2 (yarış penceresi, şema yok).** Talep ve bağlantı bağlama/revize kaydı, hold'un okunduğu sipariş sürümünü
`SalesOrderVersionFence` olarak aynı kayda taşır. Mağaza sipariş satırını yeniden okur. Sürüm değiştiyse 409 concurrent change
döner ve hiçbir şey kaydedilmez. Değişmediyse satırın `UpdatedAtUtc` sütunu değeri değiştirilmeden "değişti" işaretlenir. Böylece
UPDATE mevcut `Version` ve `RowVersion` token'larını taşır:
- Okumadan sonra açılan veya onaylanan revizyon, talebi reddeder.
- ~~Siparişi talepten önce okumuş onay kendi kaydında 409 alır.~~ **R12 düzeltmesi: bu iddia yanlıştır.** Onay, kendi mağaza
  çağrısında sipariş satırını izlenen olarak yeniden okur (`UpdateDraftDecisionWithFenceAsync`) ve talebin bıraktığı RowVersion'ı
  benimser. C5 o işlem içinde yinelenmez. 409 yalnız talep, onayın izlenen okumasından sonra ve kaydından önce girerse oluşur.
  Değişen satırı HoldOf ve iş Version'ı korur (revizyon açmak Version'ı artırır). Değişmeyen satırda C5 çakışması doğmaz.
  Onay tarafındaki pencerenin kapatılması ayrı bir K3 adayıdır.

Yeni sütun, migration ya da trigger yoktur. Write guard `UpdatedAtUtc` sütununa zaten izin veriyor.

Yan etki: talep kaydı, siparişi aynı anda okuyan herhangi bir sipariş komutunu da 409 ile yeniden okumaya döndürür.
Gerçek-SQL kanıtı (iki bağlantıda yarış) tren üzerinde yazılacaktır.

ApprovedPlanExcess nedeniyle geri çekmenin `below_floor` ile durması işletme kararıdır ve değiştirilmedi.

### R12 — terminal retlerde sipariş satırı (yazıldı, çalıştırılmadı)

Çit artık domain değişikliği kabul ettikten SONRA, kayıttan hemen önce uygulanır (`FenceOrderAsync`; talep ve bağlantı
mağazaları). Bu nedenle aşağıdaki retlerde sipariş satırı izlenmeye alınmaz. Terminal ret kaydı siparişi UPDATE etmez ve
RowVersion değişmez:
- 409 version_conflict
- 422 exceeds_line
- 422 above_determination
- talep beklemede (StateConflict)

Tekrarlı istek çite hiç ulaşmaz. Başarısız kayıt tracker'ı temizler ve işlem geri alınır. Gerçek-SQL kanıtı S5'tir (sonraki
aday, koşulmadı). Beklenen: ret sonrası siparişin RowVersion'ı aynıdır ve ret attempt satırı yazılmıştır.

Kayıt dışı, yazma izni yok (yeni K3 adayları):
- R12 madde 3 (a/b/c): azaltmada açık talep kuralı, karşı defter sürümü, satır kilidi.
- R12 madde 6: kalan onayının `ReduceForAcceptedRevisionAsync`'e bağlanması ve katılımcı izin listesi.
- S1–S7 iki bağlantılı senaryolar.

## R18 — CK_ContractAllocationRevisions_Facts onay kanıtı (Sinan kararı 12)

Önkoşul: `20261220090000_AddContractCommitments` hiçbir veritabanına uygulanmamıştır. Dayanaklar:
- Migration yalnız bu dalda vardır (ilk commit `0d47a1284`); `origin/main` (e0917ca4d) ve `claude/tren-13` (7040b66cf) ağaçlarında yoktur.
- Daldan PR açılmadı, Actions koşusu yok.
- Depoda GitHub deployment kaydı yok.
- `docs/` altında bu adı geçen ortam kaydı yok.
- Production başlangıcı migration çalıştırmaz (CANLI_ORTAM_KURULUM_REHBERI_v1 E2); şema açık operatör komutuyla uygulanır.

Kural:

| Revizyon | Kanıt | Koşul |
|---|---|---|
| Pozitif (ilk bağ, artış, yeniden bağlama) | `CoveredByOrderRevision` ve `CoveredByApprover` | Her biri AYRI AYRI `IS NOT NULL`; revizyon ≥ 0; onaylayan boş değil ve işlemi yapandan farklı |
| Negatif (azaltma, geri çekme, serbest bırakma) | Yok | İkisi de NULL |

- Yalnız birinin dolu olması da reddedilir.
- Yeni sütun yok.
- Gönderici ≠ onaylayan kuralı ve onayın yeni toplamı kapsaması domain'de kalır; DB bunları doğrulamaz.

Kanıt:
- Birim testi: `SalesContractAllocationFactsConstraintTests`.
- Gerçek SQL: `Scenarios/R18_ContractAllocationRevisionFacts.sql`. Yalnız tempdb ve sentetik veri kullanır; 6 kabul, 11 ret durumu içerir.
  - Betikteki CHECK metni C# sabitiyle birebir aynıdır; bunu birim testi sabitler.
  - Koşulmadı: Docker daemon yok. Açık kalır.

## Kalan değişikliği: talep ve bağlı pay sınırı

Bu bölüm Orchestration'ın uygulama yorumudur, bir Sinan kararı değildir. Dayanağı C5 (19 Aralık) ve S16 = b'dir (20 Aralık).

- **Kural:** kalan değişikliğinin talebi ve onayı, yeni miktarı satırdaki kayıtlı sevk talebi toplamı ve bağlı pay (ürün belirleme) ile ölçer. Yeni miktar revize miktar ya da iptalde yüklenen toplamdır. Altına inen değişiklik 409 `sales_revision_conflicts_requests` ile reddedilir ve kaydedilmez. Önce talep ya da pay düşürülür.
- **Neden toplam:** kısmi sevkli satırda toplam talebi karşılaştırmak, "açık talep ≤ yeni miktar − sevk edilen" koşuluyla eşdeğerdir.
- **Bağlanma:** C5 yeniden kontrolü gibi bağlanana kadar kapalıdır (`WithRevisionRequestFit`). Store cevap veremezse 503 döner.
- **Sınır (SAT-D314 / S15):** kural yalnız sevk talebi ve bağlı pay içindir. Gelecek tedarik ve fiziksel stok tahsisi kalan değişikliğini reddetmez; "tahsis var" reddi geri gelmez.
- **Örnek:** 2,25 kg satır, 0,9 sevk. 1,8'e revize edilirse 2,0 talep ya da 2,0 pay reddedilir, 1,8 geçer. İptalde 0,95 talep reddedilir, 0,9 geçer. Onay, talepten sonra kaydedilen talepleri yeniden ölçer.

## S29 ve S30 kararları (Sinan, 20 Aralık 2026)

- **S29 (= a):** bağlı pay, satırda sevk edilenin ve açık sevk talebinin toplamının altına inemez; taban max(talep toplamı, sevk edilen). Azaltmada ve geri çekmede uygulanır. Örnek: pay 18 t, 8 t sevk, 10 t açık talep → 10 t'ye indirme ve geri çekme reddedilir.
- **S30 (= a):** iptal ya da kapanış kaynaklı serbest bırakma AG-079'a döner: iptal edilen sipariş ya da kaldırılan satır 0'a, kapanan sipariş ya da satır fiilen sevk edilene bırakılır. Pay tabanı serbest bırakmayı tutmaz.
