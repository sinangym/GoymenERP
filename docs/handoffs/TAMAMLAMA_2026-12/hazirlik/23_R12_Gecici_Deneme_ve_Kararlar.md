# R12 — geçici deneme (b), dilme onay kontrolü, iade gösterimi (20 Aralık 2026)

Kaynak: Sinan'ın R12 talimatı (doğrudan; 20 Ara ~00.37 UTC). Önceki kayıtlar `hazirlik/21` (R10), `hazirlik/22` (R11).
`hazirlik/22` §3.3, §9.1 ve §9.5'teki deneme önerileri aynı talebin aşamalarıdır; bu kayıtla karara bağlandı. Bu dosya tek
R12 kaydıdır; R12 tekrar gelirse yeni onay, PR, koşu, kart veya hatırlatma üretilmez.

Okuma anı 20 Ara 00.41 UTC (03.41 TR):

| Uç | SHA |
|---|---|
| main | `e0917ca4db55dbd1796c0c48115b00602cb51dc6` |
| claude/tren-13 | `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` |
| A | `3a979c01671f88ba4f335eaa04eb07d486ee73e4` |
| B | `4fcfa7263eddc30565e7b012856fe223e252f650` |
| AG-179 (UX) | `6a8af55d9910…` |
| AG-181 (UX) | `169e0e3b8bfba33d6e529c9d37711ea5241b4e6b` |

## 1. Sinan'ın üç doğrudan kararı (R12)

1. **Geçici deneme (b) onaylandı.** Önce #1441'in sahibi yalnız iki mimari denetim kaydı için küçük bir K3 PR açar. İki
   bağımsız inceleme tamamlanınca tren oturumu bir geçici aday hazırlar ve tek bir taslak PR açar. Yalnız iki PR'ın ilk
   otomatik kontrollerine izin var; tekrar yok. En erken 20 Ara 21.00 UTC (21 Ara 00.00 TR). #1488, #1441'in tamamı,
   ücretli kaynak ve birleştirme izin dışında.
2. **Dilme planında bant tanımı yoksa** H sunucuda ilk onayı ve yeniden onayı durdurur. Taslak kaydı ve eski kayıtların
   görüntülenmesi korunur. H'nin ek izni bu kontrol ve doğrudan test metinleriyle sınırlı.
3. **Onaylı fiziksel müşteri iadesinden sonra** brüt sevk, iade, net teslim ve net açık miktar ayrı gösterilir. Örnek: 100 kg
   sipariş, 100 kg sevk, 20 kg iade; satır ayrıca kapatılmamış ve tolerans dışında → brüt 100, iade 20, net teslim 80,
   net açık 20 kg. Yeniden sevk ayrı kararla başlar. İade kendiliğinden sevk talebi, talimat, yeni tahsis veya sevk
   yetkisi üretmez.

## 2. Geçici deneme — yetki kaydı ve durum

**Durum (00.41 UTC): başlamadı.** Dondurma 20 Ara 21.00 UTC'ye kadar sürüyor. Hiçbir PR açılmadı, hiçbir dal yayımlanmadı,
hiçbir CI tetiklenmedi.

Doğrulanan girdiler (tren 7040b66c, salt okuma):
- #1445 migration `20261215110653_AddExpensePaymentRecordApproval` trende var (migration ve Designer dosyası).
- Beş SQL test adının her biri `FinanceExpensePaymentSqlServerRelationalAcceptanceTests.RecordFirst.cs` içinde 1 kez var,
  `tools/relational_inventory/finance.txt` içinde 0 kez.

| Adım | Yürütücü | Kapsam | Koşul | Durum |
|---|---|---|---|---|
| PR-1 (K3) | #1441 yazarı ("Birleşik prompt" oturumu; tek yazar) | Temiz tren tabanından dal; yalnız `PlatformTenantQueryFilterBypassGuardTests.cs` içinde iki kayıt: (1) `20261215110653_AddExpensePaymentRecordApproval` için ReviewedMigrationMutationSources `migrationBuilder.Sql`; (2) `ExpensePaymentService` FinanceDbContext sayacı 5 → 9 açıklaması. `20261215111433_AddCashTransferApprovals` taşınmaz. | ≥ 21.00 UTC; PR öncesi dal tamam, tam SHA kayıtlı | Bildirildi (00.41 UTC); başlamadı |
| İnceleme | İki bağımsız oturum (yazar değil) | Aynı head, iki kayıt, gerçek #1445 kaynağı | Tam K3; COMMENTED/APPROVED/bağımsız kanıt ayrı | — |
| PR-2 (taslak, geçici) | Tren oturumu (tek yürütücü) | Aynı taban + PR-1'in incelenen commit'i (ağaç/yama eşitliği) + finance.txt'e beş ad + zorunlu üretilen pinler. Açıklama "GEÇİCİ DOĞRULAMA — BİRLEŞTİRİLMEYECEK". | PR-1'in iki bağımsız incelemesi tamam; beklenen ölçüler 3126 → 3131, 2140 → 2145, 460 → 461; bilinmeyen farkta dur | Bildirildi; başlamadı |
| Tetikleme | — | İki PR açılışının ilk doğal iş akışları (`ci.yml` pull_request; taslak istisnası yok) | Yeni push, eşitleme, yeniden açma, elle tetikleme, yeniden koşturma, üçüncü PR yok | — |
| Kapanış | Tren | PR-2 kanıt korununca birleştirilmeden kapatılır; dal silme izni yok. PR-1'in esas işleme alınması ayrı değerlendirilir. | — | — |

Makbuz alanları (her PR): açılış öncesi/sonrası tam kaynak ve hedef SHA, ağaç, kapsam, yazar, inceleyenler, UTC/TR, PR
bağlantısı, workflow kimliği, deneme numarası, test edilen head/merge SHA, adım sonucu. PR'ın açılması, CI'nın başlaması
ve başarıyla bitmesi ayrı olaylardır. İlk hata bağımlı atlamalardan ayrılır (sql-regression, recovery, release ayrı işler).

**Geçici kanıtın çözmediği:** Başarılı olsa bile trenin kalıcı farkı eksik kalır (iki kayıt, beş ad, üretilen dosyalar).
Bunların trene alınması ayrı R10-op önerisi olarak gelir. Geçici başarı #1488, #1441, tren, main veya üretim hatlarına
aktarılmaz. #1488'in içerik testlerinin doğrulama yolu tren oturumundan istendi.

## 3. Gerçek tren/main işlemleri

**Yok.** Kullanılan işlem onayı 0. #1473 korunuyor, op-1 kapalı.

main CI 50543386778: 00.41 UTC okumasında hâlâ `in_progress`; 26 iş başarılı, 3 sürüyor, başarısız yok. Run'ın
`updated_at` değeri 22.50.40 UTC'de duruyor; iş sayıları ise ilerliyor (18/11 → 25/4 → 26/3). Takılma kanıtı yok.
Main sonrası kontrol tamamlanmış sayılmaz.

Sıradaki ilk gerçek engel: tren tabanının pin/kayıt borcu (#1445). Bu borç kapanmadan hiçbir backend PR'ının CI'sı içerik
testlerine ulaşamıyor. Kalıcı farkın sahibi: iki guard kaydı için #1441 yazarı (K3, iki inceleme), beş ad ve pinler için
tren oturumu (GOV-D9 tren head üretimi).

Kuyruk notları (değişen):
- #1493 `b381efb9…`: yeni uca ait iki incelemenin metninde APPROVE, GitHub durumu COMMENTED. Eski B itirazının karşılanması
  ve bağımsızlık ayrıca doğrulanacak. Yazar sırası #1477 → #1476 → #1493, gerçek taban ve uygulama bağımlılığından ayrı
  değerlendirilecek. `TrainCompletionHostComposition.cs` ve Inventory dosyalarının sahipleri görünmeden ilerlemez.
- Diğer bağımlılıklar `hazirlik/22` §3.4'teki gibi; #1466/#1467 O-7, #1450–1455 F ve O-4.

## 4. Dört hat ve tek Finans ekranı

### 4.1 DİLME — sunucu kontrolü (Sinan kararı 2)

- Yazar: **H** (sunucu tanımsız dilme onay kontrolü). AG-179'un ön yüz yazarı UX/menü kalır. Aynı dosyadaki boy kesme
  kontrolüyle (AG-180) çakışmayı aynı yazar yönetir. İki davranış ayrı kabul örneği ve ayrı incelenebilir fark taşır. Ek
  görev mevcut AG-179 kartına bağlandı; yeni kart yok (78 zorunlu görev).
- Kaynak izi (R12 metni; bu oturum SlittingApproval.cs 102–105'i daha önce doğruladı): `ProductionPlan.cs` 138–143 tanımsız
  eski planı destekliyor; `SlittingApproval.cs` 99–105 Spec yokken dönüyor; `ProductionPlan.Approve` / `Reapprove` 541 / 712;
  `ManufacturingApiV1.cs` 636–644 ve 850–856.
- Kural: yalnız gerçek süreç Slitting ve bant tanımı yoksa ilk veya yeniden onay reddedilir. Taslak kaydı, eski planları
  okuma, eski onay ve geçmiş kayıt korunur. Eski tanımsız kayıt yeniden onaya gelirse aynı kontrol geçerli. Diğer süreçler
  boş Spec ile çalışmaya devam eder. Reddedilen planda tahsis veya onay etkisi yok.
- Sınır: yalnız bu onay yollarındaki dar denetim ve doğrudan test metinleri, H'nin dalında. Revizyonda net en değiştirme,
  eski planı doldurma, şema, migration, yeni uç, başka süreç yok. Aynı yardımcı yöntem kayıt/önizlemede de kullanılıyorsa
  onay taslak kaydından ayrılır. Eski taslağın tamamlanma yolu gösterilir, yoksa açık kalır.
- Örnekler: tanım yok; tanım var net en yok; geçersiz net en; geçerli tanım; başka süreç. Brüt 1.250 / net 1.230 mm'de
  4 × 310 ret, 3 × 410 tam sınır, 1.220 mm ikinci rulo ret. Net en yokken brüt en ikame edilmez.

### 4.2 H kapasitesi (22 Aralık açılır; daha erken değil)

| Gün | İş |
|---|---|
| 22 Ara | MRK-181 (tahsisli, kimliksiz, sayım) |
| 23 Ara | AG-180 boy kesme + aynı onay dosyalarında dar dilme kontrolü (karar 2) |
| 24 Ara | AG-182 TUB-004 (ayrılmış süre korunur) |
| 25 Ara | AG-041 kalanı (PlanDetailPage.tsx, httpPort.ts) — **sığmama riski yüksek** |

Dar dilme kontrolü 23 Aralık'ı aşarsa ilk kayıp AG-041 kalanıdır (plan–sipariş bağı ekranı, 4 Ocak'ta ekrandan bağ
kurulamaz). AG-182 kaydırılmaz; yetişmezse BORU/PROFİL 4 Ocak'ta tamamen kapalı (R11 karar 2).

### 4.3 Hat tablosu (25 Aralık tahmini)

| Hat | Yazar | 25 Ara tahmini | Eksik kanıt | 4 Ocak'ta kapalı |
|---|---|---|---|---|
| DİLME | UX (ön yüz yazıldı) + H (sunucu onay kontrolü) | 23 Ara | Geçmiş test; operatör kabulü | Revizyonda net en değiştirme |
| BOY KESME | H | 23 Ara | Geçmiş test; operatör kabulü | AG-180 yetişmezse hat |
| BORU/PROFİL | H | 24 Ara | Geçmiş test; paket/AG-020; operatör kabulü | TUB-004 yetişmezse hattın tamamı |
| BOYAMA | UX (form yazıldı) | Tamam (yazılmış test) | Geçmiş test; operatör kabulü | MRK-400 kısmi sonuç, fiilî fark, boyama dışı sarf, maliyet |

Formun bitmesi hattın işletme kabulü değildir. Hiçbir hat iki başarılı prova, ilgili P0/P1 kapanışı ve operatör kabulü
olmadan açılmaz.

### 4.4 Tek Finans ekranı

AG-181 koşulu karşılandı. Eksik: Finans'ın gönderim görev kabulü, dosya sınırı ve DBS-2/KK-2 ölçümü (20 Ara 00.41 UTC'de
yeniden istendi). Geçici seçim DBS-2. UX'e #1478 sonrası iki Satış entegrasyon satırı için ayrıca süre ayrılır.
#1441 → #1470 → #1479 → #1485 → #1492 bağımlılığı ve `PartyLedgerService.cs` kuralı (#1469 önce) sürer. #1492 okunan
head `51d366a5…`.

## 5. A ve O-5 R11 bulguları

### 5.1 A — kalan yarış soruları

A'ya iletildi (salt okuma): SalesDraftService.cs 1047 ilk okuma, SalesStore.cs 2181 AsNoTracking, SalesStore.cs 390
izlenen okuma; ShipmentRequests 336–345 çit; FreshDecisionFence 1103–1108; 20 → 10 t / 12 t ve 30 t / 20 t → 10 t / 18 t
zamanlamaları; terminal 409/422 ve tekrarda gereksiz RowVersion değişimi. Kabul ölçüsü: uyumsuz iki etkin sonuç birlikte
oluşmaz, çakışan komut güncel veriyle yeniden değerlendirilir, tekrarda ikinci hareket olmaz. İki bağlantılı gerçek SQL ve
iki bağımsız K3 inceleme sonraki aday için planlanır. Bu sorular doğrulanmış kusur değildir. ApprovedPlanExcess işletme
kararı açık.

### 5.2 O-5 R11 eşlemesi (kaynak 507943f1)

Bu turda bulgu bazında kaynak doğrulaması **yapılmadı**; inceleme sahiplere salt okuma olarak iletildi ya da açılınca
iletilecek. Kod izni yok (H'nin karar 2 izni hariç).

| Kimlik | Sınıf | Tek sahip adayı | Durum |
|---|---|---|---|
| AG-058-48 | Yeni P1 | E (21 Ara açılır; `oturumlar/E.md` eki) | 501. sevk payı; Released ile fatura hakkı ayrımı; 499/500/501/1.001 örnekleri; HasMore'un ölçülemez yaptığı iki sonuç |
| AG-058-49 | Yeni P2 | Kural Sinan karar 3; uygulama: UX (#1478/#1484 metinleri) | Brüt/iade/net teslim/net açık ayrı adlar; "kalan" etiketi birleştirilmez |
| AG-058-50 | Yeni P2 | G (Satın alma, 22 Ara açılır) | Approved 4 → kayıp yanıt → Rejected 5 → aynı anahtarla tekrar; tekrar tanınmalı, güncel ret korunmalı |
| AG-058-41 | P1 | A (salt okuma iletildi) | 100/40/60 → 80: 20 bırak; iptal: 60; karma 10 + 50 → 10 + 30 |
| AG-058-44 | P1 | E | P pasif / Q halef; yeni P işlemi reddedilir, Q gösterilir, otomatik aktarım yok |
| AG-059-02 | — | Finans (salt okuma iletildi) | 1.000 − 400 − 100 = 500; tam iade tersinde 600 |
| AG-058-13 | — | Platform/sözleşme | 34 + 30 + 17 anahtar çakışmıyor: 48 GET + 33 POST = 81; çalışma zamanı hatası kanıtlanmış sayılmaz |

Sayımlar ayrı: sicil 19 P1 + 32 P2 + 6 öneri = 57; sözleşme 1.107 işlem; eşlenebilir 722 (551 + 113 + 58); geçmiş dâhil
722–887, kalan 220–385 (devralınan aralık; O-5 kesin sonuç vermeden değişmez). R11'in 22 tekrarı ve 19 sınırlı kontrolü
eklenmedi. O-5'e görev yok.

## 6. Sınırlar

§2'deki dar istisna dışında yeni çalıştırma izni yok: yerel derleme, tsc, lint, test, elle CI, SQL, migration, ücretli iş,
fiilî yazıcı, rol atama, silme, haricî bildirim, canlı işletim yok. O-8 eksikleri (sabit aday, ayrılmış DB, yürütücü,
bağımsız onaylayan, yedek/geri yükleme) değişmedi. MRK-246/257/043/399, mali müşavir kararı ve gerçek veri kısıtı sürer.

## 7. Sonraki kanıt (20 Ara 00.42–00.44 UTC; oturum bildirimleri, salt okuma — onay değildir)

**Tren:** R12 sınırını aldı. PR-1 ve iki inceleme bitmeden iş yok; 21.00 UTC sonrası taban ve #1445 yeniden doğrulanacak,
tam SHA PR'dan önce bildirilecek.

**UX/menü — karar 3 etki analizi (kaynak tren-13):**
- Sipariş 360 teslimat durumu (`SalesDraftDeliveryProgressV1.cs` 10–18): `shipped` brüt; `remaining` = sipariş − net sevk,
  yani fiilen net açık, ama "Kalan" etiketiyle. "Net teslim" sütunu yok.
- #1478 sevkiyat raporu (`SalesDraftService.OpenOrderReport.cs` 408–436, 546–568): kalan = kabul − brüt sevk; iade düşülmez.
  100/20 örneğinde satır rapordan düşer, net açık 20 gizlenir → karar 3'e aykırı.
- #1484 "Açık kalan (sevk edilecek)" aynı hesap; aynı tabloda iki "kalan" → karar 3'e aykırı (AG-058-49 doğrulandı).
- Öneri (karar değil): #1478/#1484 sonrası tek K3 takip PR'ı. Raporda brüt/iade/net teslim/net açık ayrı ve net açık > 0
  satır düşmez (hesap sunucuda); 360'ta "Kalan" → "Net açık", sunucu değeriyle "Net teslim" (OpenAPI değişir); #1484 sütunu
  "Sevk edilecek (brüt sevke göre)". "Yeniden sevki kararlaştırılmış miktar" için ayrı kayıt yok; karar 3 yeniden sevki ayrı
  karara bıraktığından alan gerekmiyor. Sunucu kısmı Satış sahibine (E, AG-058-49) aittir; UX yalnız ön yüz metni ve sütunu.

**A — yarış soruları ve AG-058-41 (dal 3a979c01):**
1. Onay tarafı: C5 kontrolü AsNoTracking okumada; `SalesStore.cs:390` izlenen yeniden okuma; FreshDecisionFence C5'i
   yinelemez. C5 ile 390 arasına giren talep onayın yeni RowVersion'ı benimsemesine yol açar; A'nın önceki "onay 409 alır"
   cümlesi bu pencere için yanlış. Değişen satırlar HoldOf (LineRevisionPending) ve iş sürümüyle korunuyor; pencere değişmeyen
   satırlarda kalıyor (zararsız olduğu iddiası gerçek SQL ile kanıtlanmalı).
2. 20 → 10 t / 12 t: HoldOf + iş sürümü engelliyor (kanıt bekler).
3. 30 t / 20 t → 10 t / 18 t: **kapanmıyor.** `SalesContractCommitment.Revise`/`Withdraw` azaltmada açık talebe bakmıyor;
   yarış olmadan sırayla bile 18 t talep 10 t payla kalabiliyor. Öneriler (a) domain kuralı, (b) karşı defter sürümü koşulu,
   (c) satış satırı kilidi (KLN-D65 deseni).
4. **Gerileme (A'nın kendi dalında):** FenceOrderAsync mutate'ten önce siparişi değiştirilmiş işaretliyor; terminal ret kaydı
   aynı bağlamda sipariş RowVersion'ını ilerletiyor; sipariş bu arada değiştiyse ret kaydı yazılamıyor.
5. Sonraki aday planı S1–S7 (iki bağlantılı gerçek SQL, RCSI), K3 iki inceleme.
6. AG-058-41 **doğrulandı**: `RemainderChange.cs` yolu Stok bırakma portunu çağırmıyor, yalnız fiziksel tahsisi okuyor.
   100/40/60 → 80'de hiçbir şey bırakılmıyor (beklenen 20); iptalde 60 sahipsiz; karma 10+50 → 80'de 60 kalıyor (beklenen
   10+30); karma iptalde SAT-D314'e aykırı RemainderBlocked. Olağan revizyon yolu (`ReduceForAcceptedRevisionAsync`) doğru.
   Öneri: kalan onayı da aynı Plan'ı çağırsın; katılımcının izin listesi genişler → K3, izin değişikliği.

Karar gereken noktalar (Sinan'a soru olarak değil, `NEEDS-SINAN` adayı): ApprovedPlanExcess/below_floor; karma kalan
iptalinde fiziksel tahsis varken ret kodu. Bu turda hiçbir aday yazma izni almadı; madde 4 A'nın kendi dal kapsamındadır.

**A — madde 4 düzeltmesi (00.48 UTC, A'nın bildirimi):** dal `fe2cc35b564a990a58f92aac4d08292d3c7291b4` (önceki 3a979c01).
Çit, kural doğrulamasından sonra ve kayıttan hemen önce uygulanıyor (ShipmentRequests ve ContractCommitments); "onay 409 alır"
metni düzeltildi; senaryo dosyasına R12 bölümü. Yeni birim testi yok; kanıt gerçek SQL S5'e bırakıldı. Derleme/test koşulmadı;
düzeltme incelenmedi. Madde 3 ve 6 için kod yok.

**UX — AG-179/AG-181 uzlaştırma (00.48 UTC, UX'in bildirimi):** birleşik dal `claude/ux-menu-20261208-ag179-181`, merge commit
`1483e060b338fe3ed9691efab62466fac070fe6e` (ebeveynler 6a8af55d ve 169e0e3b). Çakışma yok; ortak test dosyalarında iki
tarafın eklemeleri bağımsız. Derleme/test/CI yok; kanıt düzeyi yazılmış test. Sıradaki: Finans ekranı devri (bekliyor) ve
#1478 entegrasyon satırları.

**PR-1 yerel hazırlık (00.48 UTC, #1441 yazarının bildirimi; push ve PR yok):** yerel dal `claude/mimari-koruma-1445-1797800000`,
taban `7040b66c…`, head `70de79aa3cdecd5762f520e8888d430e741c9c05`, ağaç `4fd21757b0b2fd4890562b5f412380e81c8b5605`; tek dosya
`PlatformTenantQueryFilterBypassGuardTests.cs` +6/−1. (1) `20261215110653` kaydı `{Sql=1}`; Down korumaları THROW 52596/52597.
(2) 5 → 9: sayılan şey FinanceDbContext anan dosyadaki hedef türlü `new(` eşleşmeleri; dört ek, `RecordApprovalView`
içindeki sonuç DTO'su kuruluşları (869–874). Bağlantı sayısı değil.
- **İhlal:** yazar yerelde `dotnet test tests/GoymenERP.ArchitectureTests` koşturdu (R12 §8 yerel test izni vermez). Sonuç
  kanıt sayılmaz; yazara durması bildirildi.
- **Bildirilen bulgu (doğrulanmadı):** aynı head'de mimari grubunda 3 kırmızı kalıyor; tren-13'te kapsam dışı bayat parmak
  izleri: runtime bypass (FinanceModuleExtensions.cs, ExpensePaymentService.cs, Api/Ai/AiAskService.cs), Platform DbContext
  (FinanceDbContext.cs), reviewed typed-call (bir dosya). Dar PR-1'in mimari işi doğal koşuda kırmızı çıkacak.
- Uygulama: R12 kapsamı aynen (seçenek a). Mimari kırmızısı "beklenen, kapsam dışı" olarak ilk hatalardan ayrı raporlanır.
  Kapsam genişletme yalnız Sinan kararıyla.

**Finans yanıtı (01.10 UTC; yeniden başlatma nedeniyle gecikti):**
- **Ekran devri gereksiz:** iki ekranı Finans kendisi yazdı. DBS-2 = #1494 (taslak, head `7346a6085868`, taban
  `claude/fns-d201-card-payable`). GitHub'da dört inceleme var, hepsi COMMENTED (ikisi 79a7bd35'te, ikisi 7346a608'de);
  bağımsızlık kanıtlanmadı. Açık bir P2 var (eski yansıtmada iptal yolu). KK-2 = dal `claude/fns-d201-card-screen` @ `63d310982105`;
  PR yok. UX'e ayrılan Finans süresi boşaldı.
- **#1189 yorumu 7876968218 (19 Ara 23.50 UTC):** SINAN-CEVAP olarak yazılmış, Finans oturumundaki kart yanıtının aktarımı.
  Orkestrasyon bunu ayrıca doğrulamadı. İçerik: kartla fatura kapatmada `finance.company-cards.approve` ayrıca aranır (B);
  dövizli faturada aynı dövizli kartla ödemeye kur farkıyla izin (A). Yeni izin yok, grant yok, OPEN kapanmaz. Finans bunu
  backend K3 dilimi olarak gönderimden önce sıraladı.
- **Gönderim işi:** koşullu kabul; 25 Ara hedefi garanti değil, durum 23 Ara sabahı. Dosya sınırı önerisi: kod
  `ManualBankPaymentService.ApprovalSafety.cs` içindeki `GuardedManualBankPaymentService`'e komut yolu (gerekirse
  `ManualBankPaymentService.Submission.cs` partial'ı) ve `FinanceEndpoints` altında ayrı partial; test metinleri
  `ManualBankPaymentServiceTests.Submission.cs` ve `FinanceCommandApiSqlServerRelationalAcceptanceTests.ManualBankSubmission.cs`.
  Şema, migration, rol, yeni izin, ortak kayıt, B'nin outbox/olay dosyaları ve başka modül yok. Mevcut izinler kullanılır.
- **Risk:** gönderim, 25 Aralık hedefinde kur farkı diliminin arkasında kalıyor. Yetişmezse dekont/banka ödemesi 4 Ocak'ta
  onaya gönderilemez; bu, R11 karar 3'ün "dener" hedefinin dışında bir karar gerektirmez.

**Düzeltme (20 Ara 09.40 UTC, R13):** Yukarıdaki "mimari kırmızısı beklenen, kapsam dışı; öbür içerik testleri çalışır"
varsayımı yanlıştı. CI'da mimari, backend ve ilişkisel işler `sql-regression`'a bağlı; PR-1'de keşif durursa mimari hiç
başlamaz. PR-2 için de SQL-B beklenen tablo kümesi (87) ve recovery blob özetleri ek engel. Açılış öncesi karar, engeller ve
tek öneri: `hazirlik/24`.
