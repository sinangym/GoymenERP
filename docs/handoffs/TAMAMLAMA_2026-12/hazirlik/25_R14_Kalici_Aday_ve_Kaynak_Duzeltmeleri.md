# R14 — kalıcı aday planı, banka gönderimi, mutabakat riski, G düzeltmesi (20 Aralık 2026)

Kaynak: Sinan'ın R14 talimatı (doğrudan; 20 Ara ~10.25 UTC). **R14 yeni kullanıcı onayı içermez.** §1'deki beş madde
öneridir ve KARARLAR'a karar olarak geçmez. Bu dosya tek R14 kaydıdır; R14 tekrar gelirse yalnız fark eklenir.

Okuma anı 20 Ara 10.30 UTC (13.30 TR):

| Uç | SHA |
|---|---|
| main | `e0917ca4db55dbd1796c0c48115b00602cb51dc6` |
| claude/tren-13 | `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` |
| Doküman dalı (R14 öncesi) | `7fec1221ce6ea14df295e6f109a45f751ab1b98c` |
| `claude/mimari-koruma-1445-1797800000` | uzakta yok (yerel 70de79aa yalnız yazar beyanı) |
| #1492 / #1494 / #1495 / #1496 | 3529ddc7 / b77904e1 / e695294a / df739cec |
| #1476 / #1493 / #1498 / #1497 | 8b8a4e64 / b381efb9 / 8d9951e4 / d5f9d78c |
| #1477 | a0bd4214 |

Açık PR 53 (49 taslak). Bu sayı işlem kuyruğu değildir.

## 1. Gerçekleşen işlemler

- PR açılmadı, CI tetiklenmedi, tren/main işlemi yok. Geçici deneme hakkı kullanımı **0/2**.
- İki kayıtlı dal uzakta yok. 21.02 UTC'de #1441 yazarı yalnız tabanı doğrulayıp dalı yayımlayacak (R12 koşulu; R13'te
  PR açılmayacağı kesinleşti). Dal kopyalanmaz, hak yeniden verilmez.

## 2. Öneriler (karar değil) ve teyit durumu

| # | Öneri | Durum |
|---|---|---|
| 1 | Tek kalıcı K3 aday, iki bağımsız tam inceleme, tek PR, yalnız ilk otomatik kontroller | Sinan teyidi bekliyor; R13 bekletmesi sürer |
| 2 | Banka gönderimi için tek dar Finance migration | #1189/7884498226 aktarılan kart; doğrudan teyit yok; migration ve gönderim kodu açılmaz |
| 3 | Yerel derleme, birim ve sentetik gerçek SQL testi | #1189/7884524977 aktarılan kart; doğrudan teyit yok; önceki sınır sürer |
| 4 | Aktarılan kartın teyit sayılma ölçütü | Sinan'a bırakıldı |
| 5 | G: yalnız AG-177'nin iki dosyası ve doğrudan testleri | Teyit bekliyor; dosya bekletmesi sürer |

**Kart kaynakları (ayrım):**

| Yorum | Zaman (UTC) | Taşıyan | İçerik | Not |
|---|---|---|---|---|
| 7884479685 | 09.48.31 | Finans | NEEDS-SINAN, A önerisi: eski taslaklar geriye dönük işaretlenmez ve **bugünkü gibi doğrudan onaylanabilir kalır** | Öneri |
| 7884498226 | 09.49.58 | Koordinatör | Seçilen A: yeni durum + gönderen/zaman, forward-fix, Onaylarım yalnız gönderilmişleri gösterir, eski taslaklar geriye dönük işaretlenmez | Eskilerin doğrudan onaylanabilirliği yazılı değil; R14 önerisi eskilerin de açıkça gönderilmesi. İki kural birbirinden çıkmaz |
| 7884524977 | 09.52.02 | Koordinatör | "Yerel test serbest"; yalnız container içi build, unit, gerçek SQL; Actions, tren, main hariç | Başlama zamanı teyitle işaretlenecek; önceki izinsiz koşu geriye dönük onaylanmaz |

Ortak GitHub hesabındaki yorum tek başına yetki sayılmaz. #1189/7884088731'deki "yalnız ilgili kayıt" / "farklı grup"
ayrımı genişletilmez.

## 3. Kalıcı K3 aday — teknik plan (uygulama §2 öneri 1'e bağlı)

Taban tren 7040b66c (değişmedi). Ürün, davranış, şema, yetki, iş akışı, test seçimi ve eşik değişmez. Dokuz dosya:

| # | Dosya | Yazar | Değişiklik |
|---|---|---|---|
| 9 | `tools/relational_inventory/finance.txt` | Tren | Beş RecordFirst adı, sıralı (577 → 582; 3.126 → 3.131) |
| 2–3 | `FinanceBankAccount…`, `FinanceDraft…SqlServerRelationalAcceptanceTests.cs` | #1441 yazarı | Tablo kümesine yalnız `ExpensePaymentRejections` (87 → 88); migration ve modelle ad ad |
| 4 (Finans) | `PlatformTenantQueryFilterBypassGuardTests.cs` | #1441 yazarı | İki kayıt + FinanceDbContext, FinanceModuleExtensions, ExpensePaymentService özetleri + finance.txt 258c22c9 |
| 4 (AI), 5 | aynı dosya (AiAskService) + `…TypedCallsTests.cs` | #1465 sahibi, 4'ün tesliminden sonra | Üç AI özeti; `.Find`'ın bellek içi katalog olduğu ayrı kanıt; model çağrısı yok |
| 8 → 1, 6, 7 | `generate_recovery_surface_inventory.py`, `contracts/recovery/…schema.json`, `tests/recovery_surface_inventory/…`, `tests/release_manifest/…` | Tren | `REVIEWED_LIVE_SOURCE_SHA256` iki ham özet; sonra üretici; şema const/min/max ve test sabitleri (2.140 → 2.145; 460 → 461; bağlam 21; kalıcı depo 78) |

- #1470 ve #1479 aynı iki tablo listesini güncelliyor; incelenen yamalarında `ExpensePaymentRejections` yok. Her
  birleşik adayda o günün migration kümesiyle ad ad doğrulanır.
- Tek sorumlu tren oturumu; her parça özgün yazar, teslim alınan ve bırakılan SHA ile izlenir. İki bağımsız inceleme son tam
  farkı ve AI kısmını kapsar; iki kayıtlı eski inceleme dokuz dosyayı kapsamaz.
- PR yalnız onay sonrası ve tüm düzeltmeler hazırken; ilk otomatik kontroller dışında tekrar yok. Recovery/release head SHA'sı
  ile SQL/içerik merge SHA'sı ayrı kaydedilir. SOURCE_ONLY/UNVERIFIED sonuç dağıtım izni değildir; tren yazımı ve tren →
  main ayrı R10 işlemleri.

## 4. Banka gönderimi ve kasa (Finans; baskı B)

- DBS-2 ve KK-2 Finans'ta; UX'e devir yok.
- Migration ve gönderim kodu teyit gelene kadar açılmaz. Teyit gelirse kontrol listesi (#1496 df739cec kaynakları;
  orkestrasyon bu turda satırları yeniden okumadı):
  - `FinanceDbContext.cs` ~1263, 1510, 3393–3414: hem `CK_ManualBankPayments_Status` hem kodun kabul ettiği geçişler.
    Akış: Taslak → Kontrol ettim ve onaya gönder → Onaylandı → Kaydedildi; para çıkışı yalnız kesin kayıtta.
  - `ManualBankPaymentService.cs` 87–105, 225+: **kasa tediyesi aynı hizmeti ve kaydı kullanıyor.** Kasa kuralları ve
    eski banka türü temsilleri korunur. Eski kayıtlar yalnız boş gönderen alanıyla ayrılmaz (yeni taslaklar da gönderilene
    kadar boş).
  - Work kaynağı (`FinanceManualBankPaymentWorkInboxSourceV1.cs` 57–58, 133; `.Decision.cs` 30–33): liste, ayrıntı,
    bekleyen karar, doğrudan onay ucu ve yetkili eylem aynı kuralı uygular; gönderilmemiş yeni banka kaydına doğrudan
    onay yolu açık kalmaz.
  - `WorkDecisionHostV1.ManualBankPayment.cs` 25–47: ApproveAsync sonrası PreparedAtUtc ile WaitingSinceUtc karşılaştırması.
    Yalnız liste zamanı değişirse başarılı onaydan sonra 503 riski. Farklı hazırlama/gönderim zamanı, tekrar ve geçmiş
    ödeme için sonuç kanıtlanır; güvence kaldırılmaz.
  - `ManualBankPaymentPages.tsx` / AG-058-54: 51. taslağa erişim (imleç, detay, şirket değişimi).
- Matris: eski bekleyen banka taslağı, yeni taslak, önceden onaylı, kaydedilmiş, kasa tediyesi × düzenleme, gönderim,
  Onaylarım, doğrudan ve Work kararı, eski sürüm, tekrar. Dört göz kuralları, eşzamanlı gönderim, kayıp yanıt, eski anahtar.
  B: geçerli orijinal dekont başarılı kalıcı gönderime bir kez bağlanır; taslak, onay ve kesinleştirme yeniden baskı
  başlatmaz; cihaz çağrısı yok.
- Takvim: Finans 23 Ara sabahı durum bildirecek. Teyit gelmezse gönderim 25 Aralık'a sığmaz; 4 Ocak'ta bugünkü yol
  (taslağın doğrudan Onaylarım'a düşmesi) açık kalır.

## 5. Mutabakat zinciri — #1497 / #1498 statik riski (yeni)

- Zincir: #1476 (8b8a4e64, → tren) → #1493 (b381efb9) → #1498 (8d9951e4) → #1497 (d5f9d78c, hedef #1498 dalı).
- #1498 ile #1497 karşılaştırması **ayrık**: ortak ata b381efb9, iki tarafta birer commit (`1 1`). Hedef değişikliği
  birleşme kanıtı değil.
- #1498 `AccountingSubledgerReconciliationV1.cs` satıra geç kabul notu ekliyor (`AccountingSubledgerLateAcceptanceNoteV1`,
  `party_late_acceptance`). #1497 `reconciliationContract.ts` `LINE_KEYS` listesinde bu alan yok; `exactKeys` ek alanı
  reddediyor (doğrulandı). Alan geldiğinde satır çözülemezse **tüm rapor reddedilebilir.** Statik risk; canlı hata veya
  O-5 bulgusu değil.
- Mutabakat sahibine iletildi (aynı oturum #1476/#1477/#1493/#1497/#1498): gerçek serileştirme biçimi; alan yok, null,
  geçerli not, hatalı not, ilgisiz ek alan, yetkisiz tutar örnekleri; geçerli not raporu düşürmeden görünür; genel ek alan
  izni yok; 30 Kasım 1.440 TL örneğinde not yalnız açıklama; ekran/CSV/XLSX/kanıt özeti tutarlılığı.
- AG-059-02 (1.000 / 400 / 100 → 600 → 500 → 600; 60 açıkta 100 iade → 40 avans) #1476'daki bakiye okumasıyla aynı tarih
  kesitinde gösterilmeli; geç kabul notu bunu kapatmaz.
- #1477: #1189/7884027915'teki yıl bazında tekillik aktarımı ile `AccountingDbContext.MikroExport.cs` 91 (şirket +
  MikroVoucherNo) ve store 249–262, 287'de yıl ölçütünün görünmemesi ayrı doğrulanacak; şema veya Mikro işlemi açılmaz.
- Bu tren köklü PR'ların CI koşuları iptal edilmiş (50612102614, 50612399328); eski sonuç yeni uca taşınmaz.

## 6. Finans yığını

#1492 3529ddc7 → #1494 b77904e1 → #1495 e695294a → #1496 df739cec. Son üç ucun CI koşuları (50607179994, 50609415408,
50609409391) iptal (R14 okuması). İncelemeler COMMENTED; tam inceleme, delta, bağımsızlık ve resmî onay ayrı. #1496'daki
272b879 elle çözümünün son inceleme kapsamında olup olmadığı açık. #1469 bitmeden ikinci PartyLedgerService.cs yazarı yok.

## 7. Satın alma — R13 §6 düzeltmesi

R13 §6'daki "#1093 iki dosyada kendi farkını taşıyor" gerekçesi **yanlıştı.** Ölçüm: iki dosyanın Git nesneleri #1093 head
(c8bbafa5), #1101 head (ca1e35e0) ve #1101 main birleşimi (a13a6e69) üzerinde aynı: `PurchaseOrder.cs` 265c3a1d,
`PurchaseAcceptanceParticipant.cs` df8e0044. Tren a13a6e69'un 252 commit ilerisinde, 0 gerisinde; trendeki dosyalar
(c71d5df1, 49288739) sonradan geliştirilmiş. R13'teki hata, #1093'ü trenle eski ortak atası üzerinden kıyaslamaktı.
- Bu iki dosyada #1093'ten taşınacak ayrı eski fark yok. Eski metin geri getirilmez. #1093 kapatılmaz, değiştirilmez.
- Yazma izni: §2 öneri 5'e bağlı; karar gelene kadar iki dosya bekler, bağımsız işler sürer.
- AG-177 örnekleri ve KLN-D45 / ALS-D114/116/117 ayrımı (10.050 / 10.100 / 10.150 / 10.200 / 10.250 ayar sürümüyle)
  G.md'deki gibi; ön yüz F/#1451 sonrası.

## 8. O-5 R13

Sabit 507943f1: 1.107/1.107 işlem (1.013 yol; 502 GET, 566 POST, 38 PUT, 1 PATCH); son 229'un A/D/K/S/U/H dağılımı
108/41/59/1/14/6. Sicil 22 P1 + 34 P2 + 6 öneri = 62; 78 zorunlu görevle toplanmaz. AG-058-13: 130 aday (84 GET + 46 POST).

| Kimlik | Eşleme | Not |
|---|---|---|
| AG-059-05 | Muhasebe + Finans sahipleri | FinanceJournalSourceV1 aboneliğinde üç ret karşı olayı yok; kaynak → ret → karşı hareket → olay → Muhasebe kabulü → fiş → ters taslak → onay → mizan izi istenecek |
| AG-058-55 (yeni P2) | Finans, salt okuma | Gecikmiş ciro listesi 200, komut 100; 101 → 422; 99/100/101/200/201 |
| AG-058-51/-52 | F #1451 / O-4 | İçe aktarmanın yedi işlemi K; #1451 a1d45aae invoiceDetail'i açıyor |
| #1454 | Muhasebe | GetAccountingJournalReversalProposalV1 tekil GET adayı; eski 1.107'ye eklenmez; ret tüketimi anlamına gelmez |
| AG-058-53, -50, -54 | G/AG-031; G; Finans | R13'teki gibi |

## 9. Satış ve üretim

R13'teki gibi: A fe2cc35b, B 4fcfa726, UX 1483e060. 30 t / 18 t ve AG-058-41 ayrı K3 aday; yazma izni yok. #1478 sonrası Sales
bağlantısı yalnız UX'te. E: AG-058-48/-44 önceliği; AG-058-49 rapor satırı düşmez. H: 22 MRK-181 (+ AG-058-22), 23 AG-180
+ dar dilme, 24 AG-182, sonra AG-041 kalanı.

## 10. Sınırlar

#1189 yorumu, dış ileti, rol, grant, silme, ücretli kaynak, canlı işlem, baskı yok. 13 oturum; C/D/E 21, G/H 22 Aralık;
F/O-4, O-7, O-8, AI kapalı. Hiçbir hat P0/P1 kapanışı, iki prova ve operatör kabulü olmadan açılmaz; soğuk hadde kapsam dışı.

## 11. Sonraki kanıt (20 Ara 10.31 UTC; oturum bildirimleri, onay değildir)

- **#1441 yazarı:** R14 sınırını aldı; 21.02 adımı aynı; kalıcı aday payını teyit gelmeden yazmıyor.
- **Tren — sabitlerin yerleri (salt okuma, 7040b66c; orkestrasyon yeniden okumadı):**
  - `generate_recovery_surface_inventory.py`: :49 bağlam 21; :78 migration 460; :92 kalıcı depo 78; :164 riskli kaynak 2140;
    :168 riskli kaynak özeti; :1973 outbox c0483f75; :2021 ExpensePaymentService d390142e.
  - `recovery-surface-inventory-v1.schema.json`: :41/:44/:47 const 21/460/78; :53–54, :82–83, :223–224 min/maxItems.
  - `test_generate_recovery_surface_inventory.py`: :723 sayılar; :2307–2308 21/460; :617/:733/:739 78.
  - `test_generate_release_manifest.py`: :84 sayılar.
  - Beklenen değişim yalnız 2140 → 2145 ve 460 → 461 (+ riskli kaynak özeti). 21 ve 78'in sabit kalacağı üretici çıktısıyla
    teyit edilecek.
- **Mutabakat sahibi (10.32 UTC, salt okuma yanıtı):**
  - Serileştirme (#1498): satırda `lateAcceptance` zorunlu, null olabilir; nesne `{code, itemCount, amount}` (üçü zorunlu,
    amount işaretli kanonik ondalık).
  - #1497 düzeltmesi sürüyor: M2 ajanı #1498'i #1497'ye merge ediyor (rebase yok). Decoder davranışı: alan yok → malformed;
    null → not yok; geçerli not → satırda Türkçe not, rapor düşmez; hatalı not veya ilgisiz ek alan → malformed;
    Redacted/Denied tutarda satır "okunamadı". Yeni head'de iki inceleme ve PR açıklaması güncellemesi planlı. Bu, sahibin
    mevcut iş kapsamı; orkestrasyon yeni yazma izni vermedi. Alan yokken tüm raporun malformed sayılması bilinçli bir şema
    seçimi; sunucu ve istemci aynı sürümde olduğu sürece risk yalnız sürüm uyuşmazlığında.
  - Not yalnız açıklama: fark = mizan − alt defter; not farka, duruma, toleransa girmez (30 Kasım: fark 1.440, not 1.440).
  - Ekran/CSV/XLSX aynı servis cevabından; not kanıt özetinde; CSV/XLSX'e M2 merge'ünde eklenecek. Bu madde açık.
  - AG-059-02: #1476 cari okuması şirket geneli, para birimi bazında net bakiye veriyor. Belge bazında 1.000/400/100 zinciri
    ve 40 avans ayrımı mutabakat raporunda yok, cari ekstrede var. Yeni dilim açılmaz (izin yok); kaynak gösterildi.
  - **#1477 / K1b:** #1477 (a0bd4214) şirket + MikroVoucherNo üzerinde tekil, yıl ölçütü yok (doğrulandı). Sahibi, #1189
    7884027915 (09.14 UTC; koordinatörün aktardığı kart, madde 4 "Yıl bazında tekil") dayanağıyla ayrı K1b dalında
    (`claude/ip17-k1b-mikro-kararlar`, henüz yayımlanmadı) **yeni migration** hazırlıyor: `(CompanyId, Year, MikroVoucherNo)`,
    Down THROW 52673–52679. Orkestrasyon bu kararı doğrudan teyit almadı; K1b'nin trene girişi karar dayanağının doğrudan
    teyidine, hangi yılın esas alındığının (belge/fiş yılı) açıklanmasına ve K3 iki bağımsız incelemeye bağlı. Şema
    prova veya test veritabanına uygulanmaz.
- **Tren — aday bildirimi (10.59 UTC; onay talebi değil):** #1498 (İP-08 M1c, head 8d9951e4): geç kabul notu ve çek
  hesaplarının cari grubunda gösterimi; dayanak #1189/7884027915 md. 5–6 (aktarılan kart); bildirilen iki K3 incelemesi
  6429722129 ve 6429782526 (bağımsızlık orkestrasyonca doğrulanmadı); yazar beyanı: migration ve yeni izin yok. Yazarın
  önerdiği zincir #1477 → #1476 → #1493 → #1498; #1476 ve #1477 ayrı ayrı trene hedefli, aralarındaki sıra gerçek bağımlılık
  değil yazar tercihi. Ek: #1499 (İP-17 K1b, 2bede305, #1477 üstü; §11'deki üç şart), #1497 (M2 ekranı, M1c ile
  birleştiriliyor), M3 sürüyor.
  - Statik risk notu: `accounting/reconciliationContract.ts` tren, #1476, #1493 ve #1498'de yok; yalnız #1497 ile geliyor.
    Yani #1498 trene #1497'den önce girerse mevcut bir ekranı bozmaz; risk yalnız #1497'nin decoder'ında.
  - Değerlendirme yok: tren taban borcu kapanmadan (öneri 1) bu adayların CI'ı içerik testlerine ulaşmaz; R10 işlemi
    21.00 UTC öncesi başlamaz ve ayrıca karar ister. Bildirilen dayanak kartları doğrudan teyit bekliyor.

**Ek (20 Ara 11.10 UTC, R15):** #1499 yayımlı (2bede305; taban #1477 dalı); dört otomatik koşusu iptal (nedeni
atfedilmedi); GitHub inceleme kaydı yok. Ayrıntı ve R15 kaynak kanıtları `hazirlik/26`.
