# R16 — Kalıcı tren adayı, banka/kasa gönderimi, yerel kontroller (20 Aralık 2026)

Tek R16 kaydı. Sonradan gelen karar veya kanıt aynı dosyada tarihli ek olarak eklenir. R15 kaydı (`hazirlik/26`) zaman
kesiti olarak korunur; düzeltmeler orada §10'a tarihli ek olarak yazıldı.

## 0. Zaman kayıtları (bilinmeyen saate değer verilmedi)

| Olay | Zaman |
|---|---|
| Sinan'ın 1–3 yanıtlarını verdiği an | Bilinmiyor ("bu görüşmede"; saat verilmedi) |
| R16 metninin orkestrasyona iletimi | Bilinmiyor; orkestrasyonda en geç 20 Ara 11.48 UTC görüldü |
| İlk uygulama (iç kanal bildirimleri) | 20 Ara 11.49–11.51 UTC (aşağıda §5) |
| Okunan doküman ucu | `d0c331f7011a973ac3aa35885790871f3868fd0f` |
| main / tren-13 (11.48 UTC) | `e0917ca4db55dbd1796c0c48115b00602cb51dc6` (CI 50543386778 başarılı) / `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` (doğrudan koşu yok) |
| Açık PR (11.48 UTC) | 57, 53 taslak |

## 1. Sinan'ın doğrudan yanıtları (R15 öneri numaraları)

1. **ONAYLANDI — kalıcı tren adayı.** "Geçici plan kalksın. Tek aday hazırlansın, iki bağımsız tam incelemeden sonra tek PR
   ve ilk otomatik koşulara izin veriyorum." R12 karar 1'in iki geçici PR planı kalktı; 0/2 kullanımla kapandı, devreden hak
   yok. §2'deki dokuz dosya için tek kalıcı K3 adayı; koşullar sağlanınca tek PR ve açılışla başlayan otomatik işler.
   Birleştirme bu izne dahil değil. R12'nin diğer kararları ve dondurma sürer.
2. **ONAYLANDI — banka ve kasa.** "Banka ve kasa için açıkça onaya gönderme şartı olsun. #1501 taslak olarak korunsun." Eski
   ve yeni banka ödeme taslakları ile kasa tediyesinde açık gönderim gerekir; onaylanmış/kaydedilmiş geçmiş korunur. #1501
   açık ve taslak kalır. Önceki migration, PR açılışı, CI ve yerel koşumlar geriye dönük yetki almaz. Veritabanında uygulama
   veya birleştirme talimatı değildir.
3. **ONAYLANDI — yerel kontroller.** "Derleme, birim ve sentetik gerçek SQL testlerine izin veriyorum." Karardan sonraki
   yetkili yazılım işlerinde, kendi izole ortamında; yeni kaynak yazma yetkisi doğmaz. Kayıt: SHA, kapsam, komut, exit,
   geçen/kalan/atlanan, gerekiyorsa izole DB kimliği; düzeltilmiş tekrar ilk toplu koşumdan ayrı. Dışarıda: GitHub Actions,
   tren, main, gerçek veri, ortak DB, tarayıcı provası, ücretli kaynak, Mikro, baskı, canlı kabul, O-5. Tek PR'ın ilk
   otomatik işleri madde 1'in ayrı iznidir.
4. **BEKLİYOR** — koordinatör kartlarının teyit sayılma koşulu. Ortak hesaptan aktarılan yorum tek başına yeni yetki değil.
   1–3'ü bekletmez. 7884498226 ve 7884524977 aktarımları bu kararlarla ayrıca teyitli sayılmadı; yalnız yukarıdaki metinler.
5. **BEKLİYOR** — G'nin AG-177 için PurchaseOrder.cs, PurchaseAcceptanceParticipant.cs ve doğrudan testleri; payda. Yazım kapalı.
6. **BEKLİYOR** — Mikro numara tekilliğinde yılın kaynağı (#1499 tercihi: muhasebe tarihinin takvim yılı). R15 son mesajında
   anılmaması teyit değil.
7. **AÇIK SORU** — Sinan: "Eksik fişte hemen düzenlenmesi mantıklı olur mu". Anında düzeltme + hazırları ayrıca seçebilme
   yalnız öneri (§4). Kalanların otomatik aktarımı, paketin tümünü bekletme veya uygulama izni bu sorudan çıkarılmadı.

R10 yetki sınırı aynen: her tren/main işlemi ayrı orkestrasyon kararı ve tam kayıtla; tren → main kendi kararı.

## 2. Kalıcı K3 adayı (yürütücü: tren oturumu)

Taban `claude/tren-13 @ 7040b66cf6d22e2faa124efeea4e60d0d8696d9d`; ilk işlemden, her devirden ve PR'dan hemen önce doğrulanır.
Dokuz dosya ve yazar dağılımı (R14 §3 / R15 §2 sabit yerleri geçerli; isimler aday ağacında doğrulanacak):

| Pay | Dosya | Yazar | Not |
|---|---|---|---|
| A | tools/relational_inventory/finance.txt | Tren | 5 RecordFirst adı, sıralı, 33 yorum korunur; 919ab6da → 258c22c9 (bellek hesabı, kanıt değil); 577 → 582, envanter 3.126 → 3.131 |
| B | FinanceBankAccount…/FinanceDraft…SqlServerRelationalAcceptanceTests.cs | #1441 yazarı | 87 + finance.ExpensePaymentRejections = 88; #1441'in 90'ı kopyalanmaz |
| C | PlatformTenantQueryFilterBypassGuardTests.cs (Finans) | #1441 yazarı | Üç Finans özeti tam farkla; Down 52596/52597 |
| D | aynı dosya (AI) + …TypedCallsTests.cs | #1465 sahibi | C tesliminden sonra; `.Find` bellek içi katalog kanıtı; model çağrısı yok |
| E | tools/generate_recovery_surface_inventory.py, sonra şema, recovery ve release testleri | Tren | ExpensePaymentService d390142e → 361fedc5, FinanceFinancialMovementOutboxV1 c0483f75 → eccc5ffc; 2.140 → 2.145, migration 460 → 461 |

- 70de79aa parçası ve varsa `claude/mimari-koruma-1445-1797800000` aynı adayda yalnız bir kez değerlendirilir; silinmez,
  ek dal / geçici PR / eski plan koşusu yok.
- PR şartı: iki bağımsız tam inceleme, tek ve aynı son tam SHA'nın tabana göre bütün farkı (Finans + AI), olumlu ve açık engel
  yok. Yazarın kendi imzası ve aynı incelemenin kopyası sayılmaz. Sonra hedef tren-13 tek PR; GitHub resmi inceleme durumu
  ayrıca kaydedilir.
- İlk otomatik koşular kullanıcı istisnasıdır: GOV-D8 gerekçesiyle iptal edilmez. `ci.yml` aynı ref için `cancel-in-progress`
  kullandığından açılıştan sonra push, elle başlatma, rerun, kapat-aç veya ikinci PR yok. Her iş akışı: kimlik, baş, varsa
  merge SHA, durum (bekliyor/çalışıyor/başarılı/başarısız/atlandı/iptal); SQL keşfi, SQL-B tablo doğrulaması, mimari denetim
  ve kurtarma kontrollerinin ulaştığı nokta. Başarısızlıkta ilk gerçek hata ve ayrı öneri. Birleştirme yok.
- Kapsam dışı: #1441'in tamamı, #1488, banka gönderim migration'ı, #1499 (9 → 12 sayacı), #1500 ek tabloları, #1501 SQL testi,
  #1502 ayarları, A/B/G/H/UX işleri.

### 2.1 Durum (20 Ara 11.51 UTC)

| Kalem | Durum |
|---|---|
| Aday dalı / tam SHA | Yok (henüz hazırlanmadı) |
| İki bağımsız tam inceleme | 0/2 |
| PR | Açılmadı |
| İlk otomatik koşular | Yok |
| tren/main işlemi | 0 |
| `claude/mimari-koruma-1445-1797800000` | Uzakta yok (11.48 UTC `git ls-remote`) |
| #1465 sahibinin erişimi | **Engelli**: #1465 dalı (`claude/ai-planlayici-yetki-suzgeci`) AI arka uç oturumunda. Oturum boşta ve bağlantısız; Sinan'ın 19 Ara "Gönderip beklesin" bekletmesi altında, Sinan'a açık sorusu var. Kapalı AI çalışmasını açmamak için oturuma mesaj gönderilmedi. D payı için ya bu bekletmenin D ile sınırlı kaldırılması ya da başka bir yazar Sinan'dan gerekir. |

## 3. Finans — #1501, banka ve kasa

- #1501 `8790547a4dd89d6ecf208ea907df6a63940c4aa5`, taban #1496 `df739cecde023cd8d56f7bb3df56ac49373987d0` (taslak, 11.48 UTC).
  11.11.32 UTC açılışı önceki yetki sınırının dışındaydı (hazirlik/26 §10). Kuyruğa giriş ve oturuma teslim için iki anlatım
  var; Finans'tan kanıt istendi.
- **Düzeltme:** PR açıklamasındaki "GitHub CI tetiklenmedi" ifadesi yanlış. Açılışta 50617603264 (CI), 50617603297 (UI),
  50617603289 (C006), 50617603354 (E2E) başladı ve iptal edildi. Bu dört koşu kalıcı adayın tek PR izninden düşülmez.
- Beyanlar ayrı: SQL 222/223 + hata düzeltildikten sonra tek test tekrarı; OpenAPI 41/42; mimari 421/424. Tek seferde tam başarı
  değildir; izinsiz yerel koşum olduğundan kanıt sayılmaz.
- İncelemeler 6429837574 / 6429841088: aynı tam SHA, GitHub'da COMMENTED, beş P3. Gerçek bağımsızlık ayrıca gösterilmedi.
  #1494/#1495/#1496 son uçlarındaki dar incelemeler zincir onayı değildir.
- Kabul (karar 2 ile): Taslak → "Kontrol ettim ve onaya gönder" → Onaylandı → Kaydedildi; düzenleme gönderimi sıfırlar;
  gönderim ve onay para hareketi üretmez; kesin kayıt bir kez. Migration 20261220095747_AddManualBankPaymentSubmission
  (Down 52598); ortak/canlı DB'de migration yok. FNS-D118 ile FNS-D206/D209/D216–217 ilişkisi Finans'tan istendi.
- Açık kaynak soruları (Finans'a iletildi): PreparedAtUtc ile gönderim zamanı ve 503; Submission.cs 27–69'da A/B/A/B
  örneğinde önceki yalnız-göndericinin onay hakkı; kasa kaydında ortak detayın "Banka sonucu gerçekleşti" teyidi
  (ManualBankPaymentPages.tsx 242–265, 402, 449–452, 504–546); AG-058-54 sunucu imleci + durum filtresi yalnız öneri.
- B'nin baskı bağlantısı açık; gönderim kararı kasa için otomatik baskı, cihaz, rol veya yetki kararı değildir. DBS-2, KK-2 Finans'ta.

## 4. Mikro (AG-035) ve muhasebe

- #1499 `2bede305e7f9d6f85c77f0a8ed4c4dc32cf55af0` taslak, taban #1477 `a0bd4214`. R15'teki "incelemeler sürüyor" satırının
  güncellemesi: B 6429871152 REQUEST-CHANGES (üç engelleyici P2), A 6429882671 APPROVE; ikisi de GitHub'da COMMENTED. İş
  kararları itirazları kapatmaz. Yazarın GOV-D8 iptal gerekçesi kalıcı adayın ilk koşu iznini geçersiz kılmaz.
- İstenen kanıtlar (sahibe iletildi): etkinleşmemiş/eski eşleme sürümü etkisi; cari gerektiren ama tanınmayan satır örnekleri;
  9 kayıt / 12 `new(` farkı; gerçek FinanceMikroSourcePartyReaderV1 davranışı (izin/sağlayıcı sorunu eksik kod gibi
  gösterilmez); yıl ayrımı örnekleri (31.12.2026 / 02.01.2027, iki yıl aynı numara, aynı yıl tekrar, başka şirket, eski veri).
- Düzeltme akışı (madde 7 cevaplanana kadar öneri): fiş/şirket/eksik neden; doğru kaynağı açan yetkili eylem; kesin fiş korunur;
  sunucuda yeniden doğrulama; Reprepare yalnız Rejected; 200/1.000 pencere sınırı ve 1.001. satır; CreateBatchAsync 203–229
  hep-ya-hiç; seçimden sessiz satır düşürme yok; eşleme ekranı yayında kapalı (AccountingShellCapabilityProvider 216–217,
  232–236), açık çözüm yolu yoksa sorumlu ve bekleme sebebi bildirilir.
- Şema sırası #1476 → #1477 → #1499; gerçek Mikro bağlantısı, veri aktarımı yok.

## 5. Mutabakat, durdurma, masraf beyanı

- **#1497 yeni baş** `154abd2b96457cfdc8b8ed8dd3585dd5393d6f26` (11.44 UTC, ebeveynler d5f9d78c + #1498 8d9951e4: "lateAcceptance
  in the screen and the file"). Açılan koşular: UI 50620741071 başarılı; CI 50620741115, C006 50620741073, E2E 50620741099
  iptal. Kaynak farkı bu kayıtta okunmadı; 13 → 14 argüman, lateAcceptance çözümlemesi, CSV/XLSX kanıtı ve yeni uçta iki tam
  inceleme bekleniyor. Eski iki inceleme yalnız #1498'i kapsar.
- **#1502** `3aeee44ae02e54f8b04c395319052cce516e0713`: kasa tediyesinin Banka+Cari grubuna bağlanması, Onaylarım haritası, tarihli
  raporun bugünkü durdurmayı tetikleme riski — kaynak karşılaştırması, gerçekleşmiş durdurma veya karar değil. Ayar açma yok.
  #1189/7885736810 ve 7884088731: bekletme, paket ayırma ve grup durdurma ayrı kararlar; cevap yoksa karar üretilmez.
- **#1500** `fff772dc9b41dec91d8f71228722b5b376737078`: A 6429839711, B 6429839178 değişiklik istiyor; bağımlılık döngüsü kaynak
  bağlantısı (DocumentsModuleExtensions 101–116 → … → FinanceExpenseClaimHostV1 20–23, 80–81) gerçek kurulumda kanıtlanmalı.
  #1189/7885648616 aktarılmış kart; doğrudan teyit değil.

## 6. C, E, Finans — O-5 R15 etkisi; G; satış/üretim

O-5 R15 bitti (tarihsel: 507943f1 / OpenAPI 06ba069b; 62 kimlik = 22 P1 + 34 P2 + 6 öneri; AG-058-13: 3 + 78 + 49 = 130).
Yeniden tarama yok. Oturum dosyalarına R16 ekleri yazıldı: C (AG-007 / AG-059-05; AG-067), E (AG-176.1/.2, #1469 sahipliği,
AG-058-56 önerisi, O189498/O190062), G (madde 5 bekler), H (22–24 Aralık sırası), D (yalnız karar 3). AG-058-56 ve AG-058-55
62'ye eklenmedi.

## 7. 23 Aralık Prova-2 hazırlığı (ayrı kayıt kalemleri)

Mikro kaynak dökümleri, mali müşavir eşlemesi, MRK-246, MRK-257, MRK-043, MRK-399, izole ortam, sabit aday, yedek ve geri
yükleme kanıtı ayrı izlenir. Gerçek belge GitHub'a veya yapay zekâya taşınmaz. İki başarılı prova, ilgili P0/P1 kapanışı ve
operatör kabulü olmadan hat açılmaz. Soğuk hadde kapsam dışı.

## 8. İç kanal bildirimleri (teslim ≠ alındı)

| Alıcı | Teslim (UTC) | Alındı teyidi |
|---|---|---|
| Tren (karar 1 + 3, 21.05'te eski plan yok) | 11.49 | 11.49 alındı; 21.05 kontrolü kaldırıldı |
| #1441 yazarı (karar 1 + 3, 21.02 push'u yapma, B/C payı) | 11.49 | 11.49 alındı; push yok, hatırlatma silindi |
| Koordinatör (ilk otomatik koşu istisnası, cancel-in-progress, karar 2–3) | 11.49 | 11.49 alındı |
| Finans (karar 2–3, #1501 taslak, açık sorular) | 11.49 | 11.49 alındı |
| Mutabakat/Mikro sahibi (karar 3, 6/7 bekliyor, #1497/#1499/#1502) | 11.49 | 11.49 alındı |
| Masraf oturumu (#1500, karar 3) | 11.49 | Bekleniyor |
| A, B, UX/menü (karar 3) | 11.50 | 11.50 üçü de alındı |
| #1465 sahibi (AI arka uç) | Gönderilmedi | §2.1 engel |

21.05 UTC zamanlanmış R10 değerlendirmesinin metni R16'ya göre güncellendi (eski plan için işlem yok; önce 21.02/21.05'te
gerçekleşeni doğrula).

## 9. Tarihli ek — 20 Aralık 11.53 UTC (yanıtlar)

- **#1441 yazarı:** `claude/mimari-koruma-1445-1797800000` uzağa hiç push edilmedi; yalnız yerelde: taban `7040b66cf6d22e2faa124efeea4e60d0d8696d9d`,
  head `70de79aa3cdecd5762f520e8888d430e741c9c05`, ağaç `4fd21757b0b2fd4890562b5f412380e81c8b5605`. Silinmeyecek; B/C sırasında
  bir kez değerlendirilir. (#1189'a kayıt önerisi: R12–R16 sınırı gereği #1189 yorumu yazılmadı.)
- **Tren:** aday dalı `claude/tren-13-k3-1445-aday` (7040b66c'den), sıra A+E → B/C → D; her devirde taban/uç doğrulaması.
  Orkestrasyon onayladı; D (#1465 sahibi) Sinan kararına kadar başlamaz, D olmadan inceleme ve PR yok.
- **Koordinatör:** karar 2 kapsamını #1501 oturumuna iletti; kart kayıtları R16 metniyle değiştirilmiş sayılacak.
- **Mutabakat/Mikro:** #1497 CI 50620741115'i GOV-D8 gereği kendisi iptal etti (pin'ler iş PR'ında üretilmiyor; PR yorumu
  7886110054); 154abd2b sonrası küçük metin düzeltmesi gelecek, iki tam inceleme o başta. #1499'da B'nin üç P2'si ve A'nın
  P3-1'i (farklı 120 alt hesabı) düzeltiliyor; yeni başta iki tam inceleme.
- **Finans (kaynak gözlemi, kod değişikliği yok):**
  - A hazırlar / B gönderir / A düzenleyip gönderir / B onaylar: kaynakta karar yok. Kod: düzenleme gönderimi temizler; onaydan
    hazırlayan, düzenleyenler ve yalnız SON gönderen dışlanır; önceki gönderen yalnız audit'te → B onaylayabilir.
    **NEEDS-SINAN: Önceki gönderen de onaylayamaz mı?**
  - Kasa kaydında ortak onay kutusu (ManualBankPaymentPages.tsx:545) türe bakmadan "Banka sonucu gerçekleşti" diyor; sunucu
    BankResultConfirmed=true istiyor (ManualBankPaymentService.cs:400). #1501'den önce de var (E-35). Öneri: kasada "Kasa çıkışı
    gerçekleşti" — izin verilmedi.
  - PreparedAtUtc: Work kaynağı ve karar sahibi aynı alanı okuyor; 503 tahmini oluşmuyor (yerel 3 DelegationLease SQL beyanı,
    izinsiz dönemden; ayrı beyan). Gönderim zamanına göre sıralama ayrı karar konusu.
  - FNS-D118: hazırlayan tarafına gönderen eklendi. Kasa: FNS-D206 değişmedi, FNS-D209 numara yalnız kayıtta, FNS-D216/217
    tarih denetimi taslak ve kesin kayıtta; gönderim hareket/numara/tarih üretmez.
  - R14 zaman kanıtı: 10.31.33 UTC kuyruğa girdi ve teslim edildi, 11.12.33'te okundu; #1501 11.11.32'de açıldı. İhlal kaydı geçerli.
- **A:** kod yok; fe2cc35b üzerinde derleme/birim ve mümkünse S5 sentetik SQL koşusu istendi.
- **B:** .NET SDK, SQL Server, node_modules yok. Orkestrasyon yorumu: kendi konteynerine SDK/npm ci kurulumu ve Docker varsa
  geçici sentetik SQL Server karar 3 kapsamında; yoksa SQL "atlandı". Bu yorum Sinan'a bildirildi.
- **UX/menü:** ag179-181 @ 1483e060 üzerinde tsc, lint, manufacturing Vitest; sonuç bekleniyor.

## 10. Tarihli ek — 20 Aralık 11.54 UTC (tren, yalnız yerel, push yok)

- Taban 7040b66c doğrulandı. A: `8fcf3a8cd5f5885ccf80723b14903d198bafb3a4` — finance.txt beş ad, 919ab6da → 258c22c9 (beklenenle
  eşit), BROAD_DISCOVERY_COUNT 3.131. E: `3b057dd98fdb089e7dd7bd6ecf1122dd4ef34de7` — dosya 8/1/6/7; riskli yüzey 2.140 → 2.145,
  migration 460 → 461, iki blob beklenenle eşit, bağlam 21 ve kalıcı depo 78 değişmedi; fark kaynağı yalnız #1445 (70b657cb).
  Toplam 5 dosya, +19/−12. Üretici ve recovery/release birim koşuları sürüyor (yerel, karar 3; sonuç gelince ayrı yazılır).
  Bu SHA'lar uzakta değil; inceleme kanıtı değildir.

## 11. Tarihli ek — 20 Aralık 11.56 UTC (B yerel koşu kaydı, karar 3)

- Kurulum kendi konteynerinde: .NET SDK 10.0.300 (global.json), ön yüz npm ci (exit 0). Gerçek SQL atlandı (Printing SQL olgusu yok).
- İlk toplu koşu, taban 4fcfa726: Printing birim testleri exit 1 — 89 geçti, 2 kaldı (A_claimed_dispatch_is_not_stopped_its_trace_stays,
  Guarantee_4; aynı DbContext'te izlenen eski satır nedeniyle eşzamanlılık hatası). FinanceReceiptDocumentOutboxV1Tests exit 0 —
  10/10. print Vitest exit 0 — 19/19.
- Düzeltilmiş tekrar (ayrı): B kendi dalına `5255bb604bd55d8d6e1134abaffe76c4ba5de121` (PrintJobService.DropStaleTracking; test
  beklentisi değişmedi) — Printing exit 0, 91/91. Bu, B'nin önceden yetkili AG-111…113 kapsamında kendi dalı; yeni kapsam değil.
  Yerel koşu; inceleme veya CI kanıtı değildir.

## 12. Tarihli ek — 20 Aralık 11.58 UTC (A yerel koşu kaydı, karar 3; kod değişikliği yok)

- SHA `fe2cc35b564a990a58f92aac4d08292d3c7291b4`, Release, .NET SDK 10.0.405 (kendi konteyneri). Derleme: Sales.UnitTests ve Api exit 0, 0 uyarı.
- İlgili birim filtre (sözleşme bağlantısı, sevk talebi, revizyon, müşteri kabulü): exit 0 — 63/63.
- Tam Sales birim paketi: exit 1 — 3.350 geçti, 4 kaldı, 0 atlandı. Aynı dört test taban 507943f1'de 4/4 geçti → bu dalın regresyonu:
  (a) Withdrawn sabit mutasyon listesinde yeni WithdrawPendingRevision yok; (b) iki yeni migration (20261220090000, 20261220100000)
  TakeLast(12) pin'ini ve snapshot'ı bozuyor; (c)(d) aynı kök: HasPendingModelChanges (snapshot/designer üretilmedi).
- S5 sentetik SQL atlandı: Docker daemon yok; S5 testi yazılı değil.
- Orkestrasyon: (a) kendi dalında, yöntemin Withdrawn'ı reddettiği doğrulanırsa izinli; düzeltilmiş tekrar ayrı yazılacak.
  (b)–(d) snapshot/designer üretimi migration/şema yüzeyi → **Sinan'a soruldu**, devirde bekler.
- **11.59 UTC düzeltilmiş tekrar (ayrı kayıt):** Kaynak doğrulandı (WithdrawPendingRevision yalnız Draft + Preparing/PendingApproval/
  Rejected kabul eder; Withdrawn → StateConflict). Yalnız SalesOrderDraftApprovalTests.cs değişti (listeye ad + Withdrawn ret
  doğrulaması); A dalı `addbdfaa40e9a12ed870732e6f95fa8aa3402a80` (önceki fe2cc35b). Derleme exit 0; filtre exit 0 — 64/64; tam
  paket exit 1 — 3.351 geçti, 3 kaldı (b/c/d, Sinan yanıtı bekleniyor). SQL atlandı (Docker daemon yok).

## 13. Tarihli ek — 20 Aralık 12.03 UTC (UX/menü yerel koşu kaydı, karar 3; Actions yok)

- AG-179 @ 6a8af55d: tsc -b exit 0, lint exit 0, Vitest src/manufacturing exit 0 — 49 dosya, 942/942.
- AG-181 ilk koşu @ 169e0e3b: tsc exit 2 (PlanCreatePage önizleme kolunda null daraltması), Vitest 941 geçti / 2 kaldı (test hatası).
  Düzeltilmiş tekrar (ayrı) @ 09a387be (tsc + iki test düzeltmesi): tsc 0, lint 0, Vitest 943/943.
- Birleşik aday `claude/ux-menu-20261208-ag179-181` @ `9682a92cf02e2dd14f5a8926de91daaf30c8b711` (1483e060 + 09a387be merge, çakışmasız):
  tsc 0, lint 0, Vitest src/manufacturing 955/955. Tam ön yüz paketi, build ve CI koşulmadı.
- Not (değiştirilmedi): oluşturma sayfasında kayıt reddi mesajı değer düzeltilince değil, sonraki denemede temizleniyor; sayfanın
  diğer retleriyle aynı davranış.

## 14. Tarihli ek — 20 Aralık 12.17 UTC
- §2.1'deki #1465 sahibi engeli R17 karar 8 ile çözüldü (yalnız üç AI kaydı). §12'deki A sonuçları tarihsel olarak korunur; devamı `hazirlik/28`.
