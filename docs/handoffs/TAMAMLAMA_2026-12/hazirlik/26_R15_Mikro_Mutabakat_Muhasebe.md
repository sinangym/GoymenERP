# R15 — kalıcı aday sınırı, Mikro (#1499), mutabakat, Muhasebe ret olayları, iade (20 Aralık 2026)

Kaynak: Sinan'ın R15 talimatı (doğrudan; 20 Ara ~11.05 UTC). **R15 yeni kullanıcı onayı içermez.** §1'deki yedi madde
öneridir; KARARLAR'a geçmez, On birinci karar seti açılmaz. Bu dosya tek R15 kaydıdır; tekrar gelirse yalnız fark eklenir.

Okuma anı 20 Ara 11.10 UTC (14.10 TR):

| Uç | Tam SHA |
|---|---|
| main | `e0917ca4db55dbd1796c0c48115b00602cb51dc6` |
| claude/tren-13 | `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` |
| Doküman dalı (R15 öncesi) | `fb9333bdab5bb0b744282534648eb5509fe88425` |
| `claude/mimari-koruma-1445-1797800000` | uzakta yok |
| #1476 → tren | `8b8a4e6491aa565be64317956e5c7c6b960b1618` |
| #1477 → tren | `a0bd4214a5b049928827c2b7edc7477e3e0054b6` |
| #1493 → #1476 dalı | `b381efb993a78594c44c467860b411fd4596be8b` |
| #1498 → #1493 dalı | `8d9951e4b508ce3c1eeadb0e4de0cb4d51ad54c5` |
| #1497 → #1498 dalı | `d5f9d78c87e565cedbba28e65a1238e70c4f429f` |
| #1499 → #1477 dalı | `2bede305e7f9d6f85c77f0a8ed4c4dc32cf55af0` |
| #1492 / #1494 / #1495 / #1496 | `3529ddc7…` / `b77904e15375360ed4a3d53b44410f11be72a957` / `e695294ab7ccd8835c5d8fc7578993fa4434033a` / `df739cecde023cd8d56f7bb3df56ac49373987d0` |

Açık PR 55 (51 taslak).

## 1. Gerçekleşen işlemler ve öneriler

- PR, CI, tren/main işlemi **yok**. Geçici deneme hakkı **0/2** (kullanılmadı; R13 bekletmesi). #1499 bu hakların dışında,
  geliştirici PR'ı.
- Öneriler 1–5 R14'teki soru kaydıyla bekliyor (yeniden sorulmadı). Öneri 6 (Mikro yılı) R14'te Sinan'a soruldu.
  Öneri 7 (#1189/7885362903, fatura dışı fişte cari eşlemesi yoksa yalnız etkilenen fiş bekler) yeni; örnekle sorulacak.
  Birinci grubun onayı 6 ve 7'ye taşınmaz.

## 2. Tren — kalıcı aday sınırı

- Taban değişmedi. İki kayıtlı dal uzakta yok; 21.02 UTC'de #1441 yazarı koşullu yayımlayacak (R14 sınırı). Tetikleyiciler
  7040b66c'de yeniden kontrol edildi: `ci.yml` ve diğer iş akışları push'ta yalnız `main`; claude/* push iş akışı başlatmaz.
- **İptal kuralı (ilk PR'dan önce bildirilecek):** `ci.yml` `concurrency: group: ci-${{ github.ref }}`,
  `cancel-in-progress: true`. Aynı PR ref'inde yeni bir koşu başlarsa öncekini iptal eder. #1499'un dört koşusunun
  (CI 50615895585 dahil, head 2bede305) iptal nedeni bu turda belirlenmedi; atfedilmez. Kalıcı adayın tek koşusu için
  PR açıldıktan sonra o ref'e push yapılmamalı; iptal edilmiş koşu geçiş kanıtı değildir.
- Dokuz dosyalık plan, yazarlar ve sabit yerleri `hazirlik/25` §3 ve §11'deki gibi; tablo listeleri dosya 2 satır 111,
  dosya 3 satır 79. #1465 sahibinin (AI) erişimi teyit edilmedi; AI oturumu yeniden başlatılmaz, model çağrısı yok.

## 3. Mikro aktarımı — #1499 (AG-035)

- #1499 taslak, head 2bede305, taban #1477 dalı (a0bd4214). GitHub inceleme kaydı yok (11.10 UTC). Dört otomatik koşu
  iptal. Yazarın birim/SQL/sözleşme testi beyanları ayrı tutulur; #1477'nin imzası #1499'a aktarılmaz.
- **Yıl (doğrulandı):** migration `20261220094535_ApplyMikroExportDecisions` `MikroExportRows.AccountingYear` (int, NOT NULL,
  default 0) ekliyor, mevcut satırları `DATEPART(year, AccountingDate)` ile dolduruyor. Down THROW 52673 (bir numara birden
  fazla yılda) ve 52674 (K1b kuyruk nedeni veya önceki sahip sürümü var). Kural: CompanyId + AccountingYear + MikroVoucherNo.
  #1189/7884027915 md. 4 yalnız "yıl bazında" diyor; yılın muhasebe tarihinden alınması teyit edilmedi (öneri 6).
- Ayırıcı örnek isteniyor: işlem/belge 31.12.2026, muhasebe 02.01.2027, aynı numaralı 2026 ve 2027 fişleri; başka şirket,
  tekil geri yazma, aynı pakette iki yıl, düzeltme, eski veriye yıl doldurma. Mevcut SQL testi (…MikroExportDecisions.cs
  229–236) işlem ve muhasebe tarihini aynı gün veriyor.
- Sahiplik geçmişi (migration 64–70), cari satırı (store 587–620; V1 296–315, 380–403), FinanceMikroSourcePartyReaderV1'in
  yalnız kayıtlı manuel tahsilatta kaynak cariye ulaşması ve store 203–229'da tek bekleyen fişin tüm paketi reddetmesi
  sahibe soruldu. Cari eşlemesi bulunamazsa kod kontrolünün atlanabilmesi doğrulanacak; hesap kodu önekiyle rol tahmini yok.
- AG-035 / PANO'daki d3d68c1a63 ve "kod bulunamadı" eski kesit; güncel uçlar a0bd4214 (#1477) ve 2bede305 (#1499).
  Mikro örnek dosyası, mali müşavir eşlemesi, ERP fiş numarası ve kullanıcı yetkisi ayrı koşullar. Canlı Mikro yok.

## 4. Mutabakat

- #1476 ve #1477 ayrı ayrı tren tabanlı; yazarın sırası teknik bağımlılık değil. İki PR'ın şema etkisi: #1477 Mikro tabloları,
  #1499 yeni migration; aynı AccountingDbContext snapshot'ını değiştirebilirler → birleşim sırası migration ve snapshot
  üzerinden gösterilmeli (sahipten istendi).
- **Derleme riski (doğrulandı):** #1498 `AccountingSubledgerReconciliationLineV1` 14. parametre `LateAcceptance` (null
  olabilir, varsayılan yok). #1497 `AccountingSubledgerReconciliationExportTests.cs` 34–40 iki satırı 13 argümanla kuruyor.
  İkisi aynen birleşirse test projesi derlenmez.
- reconciliationContract.ts ek alan reddi; alan yok / null / geçerli / hatalı / beklenmeyen alan / yetkisiz tutar / eski
  istemci–sunucu örnekleri sahipte (`hazirlik/25` §11). Genel ek alan izni yok.
- 30 Kasım: fark 1.440, not 1.440; not açıklama. FinancePartyBalanceAsOfReadService.cs 135–154 açık kalem sayımında iki
  taksitin "iki fatura" yazılmaması; #1498 436–448'de yalnız notta para biriminin kaybolma ihtimali (inceleme A P3-6 ile
  aynı). CSV/XLSX testi (…SubledgerReconciliation.cs 312–322) aynı yazıcıyla üretip XLSX'te ilk iki baytı denetliyor; notun
  doğru hücrede olduğuna bağımsız kabul kanıtı istenir.
- #1498 incelemeleri 6429722129 / 6429782526: aynı SHA, metin APPROVE, GitHub COMMENTED, yalnız M1c farkı. İlkinin OpenAPI
  testi hatası ("vm" içeren metin) için tren OpenApiContractGenerationTests.cs makine adı alt dize denetimi ortam kaynaklı
  çakışma üretebilir (bilinen kapsayıcı ad sorunu); gerçek neden kanıtlanmadan geçti sayılmaz, koruma gevşetilmez.

## 5. Muhasebe ret olayları ve iade (C, E, Finans)

- **AG-007 / AG-059-05 (yeni kaynak kanıtı, doğrulandı):** `AccountingDbContext.FinanceJournalSources.cs:22`
  `CK_FinanceJournalSources_Source` yalnız dört normal türü kabul ediyor (expense-payment.recorded, cash-transfer.recorded,
  cash-exchange.recorded, cash-exchange.book-value-approved). Üç ret olayı bu tabloya yazılacaksa abonelik ve okuyucu
  yetmez; CHECK değişikliği (migration) gerekir. C, mevcut başka kalıcı kabul yolu olup olmadığını ve tam dosya/sahip
  listesini çıkaracak; AccountingDbContext*, snapshot ve migration sınırları sürer; #1476/#1477/#1499 şema etkileriyle
  uzlaştırılır. Banka migration'ı veya dokuz dosyalık aday genişlemez.
- WorkOutboxDispatcher 254–297: eşleşen abone yokken imleç ilerleyebiliyor; sonradan abone geçmişi getirmez. C'den geçmiş
  retlerin tamlığını ve tekil işlenmesini ölçen plan (imleç geri alınmaz, veri üzerinde işlem yok). #1454 tekil ters öneri
  GET'i zinciri kapatmaz. AG-067 iade faturası ayrı fiş kaynağı ister.
- **AG-176 / AG-059-01:** SAT-D412, KLN-D113 TK-1 karar içeriyor; yeni işletme kararı istenmez. Finans kabulünden sonra
  Satış kaydının yarıda kalması, İstanbul gün sınırı, taksit ön kontrolü, ilk ekonomik tarih.
- **AG-059-02:** 1.000 − 400 − 100 = 500 açık alacak; ekstre kapanışı 600 kalabilir. Sahibin "ayrım ekstrede var" ifadesi
  özgün iade kimliğiyle doğrulanacak. **Yeni risk:** FinancePeriodCarryForwardSession.cs 88–99, 166–183 kapanış bakiyesini
  devre, PartyLedgerService.PeriodCarry.cs 58–76 yeni dönem açılışına taşıyabilir; 600/500 farkı için örnek istenir,
  gerçek devir yok. Hak devri + iade (FinanceOpenItemReadService.EconomicDate.cs 39–43; 100 → 20/80, 30 iade → 0/70)
  tarihli okumayı durduruyor; kasıtlı olabilir. #1469 bitmeden PartyLedgerService.cs ikinci yazar yok.

## 6. O-5 R14 eşlemesi (507943f1; OpenAPI 06ba069b)

1.013 yol, 1.107 çift (502 GET, 566 POST, 38 PUT, 1 PATCH); 22 P1 + 34 P2 + 6 öneri = 62; 78 görevle toplanmaz.
AG-058-13: 84 GET + 46 POST; 3 işlemde kullanıcı adımı engellenebilir, 78 başka istemciyi etkileyebilir, 49 sınır/açıklama.

| Konu | Sahip | Not |
|---|---|---|
| O189498 / O190062 resmî iptal (`SalesEndpoints.OfficialCancellation.cs` 99, 115–120 yalnız expectedVersion+reason) | E | Ekran economicDate gönderirse 400; dış kanıt sağlayıcısı yoksa 503; O190380 boolean farkı |
| O20928 / O21270 (AG-058-55) | Finans | 200 gösterim, 100 komut; 101–200 → 422; öneri: seçimi 100'le sınırla, açık göster |
| O258618… → K (yedi kapalı, O260348 U) | F / #1451 | AG-058-51/-52'yi çözmez |
| AG-058-53, -50, -54 | G; G; Finans | R14'teki gibi; -54'te 101 taslak: liste son 50, Work en eski 50 → ortadaki taslağa erişim |

O-5 R15 ayrı, çevrimdışı.

## 7. Banka ve kasa (Finans)

- #1496 272b879 elle çözümü için 6429494875 / 6429495533: metin DELTA-OK, df739cec üzerinde COMMENTED; kapsam bir parmak izi,
  iki testin yerleşimi ve kayıttan önce yetki yeniden denetimi. Bunlar dar delta incelemesi; yeni başın tamamı için iki
  bağımsız K3 onayı sayılmaz.
- Migration ve gönderim teyit bekliyor (öneri 2). 23 Ara sabahı Finans durumu; teyit yoksa 4 Ocak'ta bugünkü yol (taslak
  doğrudan Onaylarım'a). Kaynak ayrımı ve kontrol listesi `hazirlik/25` §2 ve §4'teki gibi.

## 8. G, satış, üretim, Prova-2

- G: R14 düzeltmesi geçerli; öneri 5 teyidi olmadan iki dosya kapalı.
- A/B/UX/H/E: R14'teki gibi; dört hat değişmedi (22 MRK-181, 23 AG-180 + dar dilme, 24 AG-182).
- Prova-2 (23 Ara): Mikro kaynak dökümleri, mali müşavir eşleme kararı, MRK-246/257/043/399 durumu bu oturumda doğrulanmış
  değil; hazır beyanı yok. O-8 eksikleri sürer.

## 9. Sınırlar

Yeni oturum, rol, grant, ücretli kaynak, dış ileti, #1189 yorumu, gerçek ödeme, baskı, canlı işlem yok. 13 oturum; C/D/E
21, G/H 22 Aralık; F/O-4, O-7, O-8, CC-005 kapalı.

## 10. Sonraki kanıt (20 Ara 11.12–11.15 UTC)

- **#1501 açıldı (Finans; onaysız olay):** taslak, head `8790547a4dd89d6ecf208ea907df6a63940c4aa5`, taban
  `claude/fns-d201-card-fx` (#1496), açılış 11.11.32 UTC. Migration `20261220095747_AddManualBankPaymentSubmission` (+ Designer,
  snapshot). Dayanak olarak #1189 7884498226 ve 7884524977 (aktarılan kartlar) gösterildi. Orkestrasyonun "teyide kadar
  migration ve gönderim kodu açılmaz, yerel koşum yok" bildirimi (R14, ~10.31 UTC teslim) PR'dan önce teslim edilmişti;
  Finans mesajı PR'dan sonra işlediğini bildiriyor.
  - Açılış dört iş akışını tetikledi (CI 50617603264, UI catalog 50617603297, C006 50617603289, C-01 E2E 50617603354);
    hepsi 11.12 UTC'de **iptal** (Finans "iptal edildi" diyor). İptal edilmiş koşu kanıt değildir.
  - Finans'ın bildirdiği yerel sonuçlar (Finance unit 3398, gerçek SQL 223, frontend 16642, OpenAPI, pinler) yerel izin
    teyit edilmeden alınmış beyanlardır; kanıt sayılmaz, geriye dönük onaylanmaz.
  - İçerik (Finans beyanı, okunmadı): Draft → Submitted(3) → Approved → Recorded; Draft → Approved kaldırıldı; düzenleme
    Submitted → Draft; eski taslaklar da açıkça gönderilir (R14 önerisiyle aynı yön); `CK_ManualBankPayments_Submission`
    Status 1/2'de iki alan boş (eski) ya da dolu ve onaylayan ≠ gönderen; WaitingSinceUtc = PreparedAtUtc (503 riski yok
    beyanı); Work yalnız Submitted; kasa tediyesi aynı gönderim kuralına giriyor (FNS-D206/D216 değişmedi beyanı); outbox
    olayı yok. Kasa tediyesinin de gönderime tabi olması öneri 2'nin "banka" kapsamını aşan bir sonuçtur; teyitte ayrıca
    sorulacak.
  - Durum: #1501 taslak kalır; yeni push, birleştirme, yerel koşum yok. Kapatma kararı Sinan'da. Tren sırası değerlendirilmez.
  - Zaman çizelgesi (Finans): R14 mesajı sunucuda 10.31'de kuyruğa girdi, oturuma 11.12'de ulaştı (uzun SQL koşusu);
    PR 11.11'de açıldı. İhlal kaydına itiraz yok. Kasa: #1501 kasayı da gönderime tabi tutuyor; "yalnız banka" denirse kasa
    için ayrı dal (kasa Draft'tan doğrudan onay, Work ve CK ayrımı) gerekir.
  - #1501 incelemeleri (Finans bildirimi): A 6429841088, B 6429837574, head 8790547a; P0/P1/P2 yok, 5 × P3. Bağımsızlık ve
    GitHub durumu orkestrasyonca doğrulanmadı. P3'ler teyide kadar taşınmaz; push yok.
- **Finans R15 yanıtı:** #1494/#1495/#1496'da tam bağımsız K3 yalnız eski uçlarda (#1496 e69d342: A 6429365025, B
  6429361255); sonrası dar delta; birleştirme öncesi son uca iki tam inceleme gerekir. AG-059-02: devir ClosingBalance'ı
  SourceEndsOn'da okuyor; açılış köprüsü SourceEndsOn+1'den başlıyor → kapalı döneme geriye tarihli olay (iade, mahsup,
  devir) girerse 600/500 farkı oluşabilir; sentetik iki dönem SQL testi gerekir (yerel izin + #1469). Hak devri + iade durması
  kasıtlı (fail-closed kapsam sınırı). AG-058-54: ekran yalnız ilk 50'yi okuyor (ManualBankPaymentPages.tsx:209, nextCursor
  kullanılmıyor); öneri: "devamını yükle" + gönderim durumu filtresi, migration'sız — **izin verilmedi**, öneri.
  AG-058-55 kodu müşteri senedi şeridinde.
- **Mutabakat/Mikro sahibi R15 yanıtı:**
  - #1497: M2 birleşiminde 13 → 14 argüman düzeltilecek; yeni SHA bekleniyor. LateAcceptance itemCount açık kalem (taksit)
    sayısı; metin "açık kalem" olarak düzeltilecek. Bağımsız CSV/XLSX kanıtı (elle yazılmış beklenen CSV, XLSX hücre okuma)
    eklenecek. "vm": makine adı alt dize denetimi `GetSettingsBankCsvMappingsV1` ile çakışıyor; tren-13'te de aynı; kanıt
    GitHub-hosted CI'da.
  - #1499: CI'ı yazar GOV-D8 gerekçesiyle iptal etmiş. İki K3 inceleme 10.55'te başladı, yayımlanmadı. Yıl ayırıcı örneği
    birim testinde (31.12.2026 / 02.01.2027 → 2027). Sahiplik: önceki yürürlük tarihleri kurulamaz ama #1477 hiçbir ortamda
    yok, gerçek veri yok. **Cari satırı: eşleme yoksa satır cari tanınmıyor ve kod kontrolü atlanıyor (fiş kodsuz gidiyor) —
    sahip doğruladı.** Yetkili sürüm: herhangi bir eşleme sürümü sayılıyor; "yalnız etkin onaylı sürüm" incelemede. Tedarikçi
    ve gider ödemesi `counterparty_unresolved` ile bekliyor. Store 203–229 hep-ya-hiç: tek bekleyen satır paketi reddediyor.
  - Migration sırası zaman damgasıyla: #1476 20261219173625 → #1477 20261219174745 → #1499 20261220094535; ikinci giren
    snapshot'ı modelden yeniden üretir, elle birleştirme yok.

### §10 ek — 20 Aralık 11.51 UTC (R16 düzeltmeleri; eski kesitler korunur)

- #1501 açıklamasındaki "GitHub CI tetiklenmedi" ifadesi yanlıştır: açılışta 50617603264/297/289/354 başladı ve iptal edildi
  (yukarıdaki kayıt doğru). Bu koşular kalıcı adayın tek PR izninden düşülmez.
- #1499 "iki K3 inceleme sürüyor" satırının güncellemesi: B 6429871152 REQUEST-CHANGES (üç engelleyici P2), A 6429882671
  APPROVE; GitHub durumu ikisinde de COMMENTED.
- #1497 yeni baş 154abd2b (11.44 UTC, #1498 birleşimi); CI 50620741115 iptal, UI 50620741071 başarılı.
- R16 kararları 1–3 ve bekleyen 4–7: `hazirlik/27`.
