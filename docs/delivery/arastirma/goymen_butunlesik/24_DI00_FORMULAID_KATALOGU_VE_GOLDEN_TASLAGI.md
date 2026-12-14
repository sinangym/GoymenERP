# 24 — DI-00: EK-26 FormulaId kataloğu ve golden örnek taslağı (10 Aralık 2026)

> **Güncelleme 14 Aralık 2026:** Sinan S-0…S-9'da seçim yaptı (Issue #1189 yorum 7696935018); S-3 ve S-7 aynı gün yorum 7697199223 md.1–2 ile
> yeni seçeneklerle değişti. Seçimler §5'te. Golden
> satırları kodlamadan önce ChatGPT formül şeridince onaylanır. Kodlama "hemen, kapalı anahtarla" başlayabilir;
> 19–20 Aralık prova dondurması ve canlı önceliği geçerlidir. KPI aktivasyonu yine ayrı insan kararıdır.
>
> **Durum: TASLAK, yalnız doküman.** Sinan 10 Aralık'ta DI-00'ı A sınıfına aldı (Issue #1189, yorum 7579722274):
> "FormulaId kataloğu, yalnız doküman". Bu belge hesaplayıcı kodu, endpoint, migration, izin veya eşik **eklemez**,
> KPI'ları **etkinleştirmez** (EK-26: "aktivasyon yok") ve hiçbir `OPEN-*`'ı kapatmaz.
>
> Her formülde iş politikası olan noktalar **"Seçim"** diye ayrı yazıldı. Bu noktalar D-17 kararıdır (C sınıfı);
> Sinan 14 Aralık'ta, provadan önce seçti (§5). Kod golden onayından sonra yazılır: DI-01 `IKpiCalculatorV1`, K3 (formül +
> cross-module contract), iki bağımsız review.
>
> Şerit: DI-00, `18_…` ve `20_…`'de ChatGPT formül/golden şeridine verilmiştir. Bu taslağı araştırma oturumu
> (Claude) Sinan'ın 10 Aralık isteğiyle hazırladı; golden satırları ChatGPT formül şeridi gözden geçirir ve onaylar.
>
> Golden örnekler **sentetik**. Gerçek şirket, cari, kişi veya tutar yoktur; sayılar elle hesaplanıp kontrol edildi.
>
> Etiketler: **[D]** kodda veya kararda doğrulandı (yol verilir) · **[Ön]** öneri · **Seçim** = onay gerektiren
> politika noktası.

## 0. Dayanak

| Kaynak | Ne diyor | Yer |
|---|---|---|
| EK-26 (No 124) | KPI v1 ekran eşlemesi: D-01, D-03, D-04, PR-01, F-01 (SRC), M-01 (SRC). "Her KPI `FormulaId` ile calculator'da, sahip modülün okuma portundan"; aktivasyon yok | `docs/decisions/SINAN_KARARLARI_2026-10-21.md` §3.7 [D] |
| No 128 | Zamanlanmış rapor: D-01/D-03/D-04 anlık görüntü; M-01/F-01 v1'de zamanlanmaz | aynı dosya [D] |
| AGENTS.md | Formül, UI ve rapor aynı deterministik backend hesaplayıcısını kullanır; ekranda yeniden hesap yok | `AGENTS.md` "Mimari değişmezler" [D] |
| Ortak servis planı | KPI sonuç sözleşmesi (`value`, `asOf`, `completeness`, `aiDataClass`…), DI-01…DI-08 | `18_ORTAK_DATA_INTELLIGENCE_PLANI.md` §3, §5 |
| Mevcut formül kataloğu | 83 FormulaId (MAT, SLT, WND, BAL, WGT, PRICE…) ve golden şablonu. KPI FormulaId'leri bu kataloğa **eklenecek** satırlardır; golden satırları `GOLDEN_TEST_SABLONU.csv` sütunlarına çevrilir (TestId, FormulaId, FormulaVersion, Senaryo, GirdiJSON, BeklenenCiktiJSON, Birimler, Yuvarlama, Tolerans, Kaynak, Onaylayan, Durum) | `docs/formulas/FORMUL_KATALOGU.csv`, `docs/formulas/GOLDEN_TEST_SABLONU.csv` [D] |
| Kütle dengesi motoru | BAL-003 (kategorili kütle farkı), BAL-004 (fire %), URT-D6 (işaretli fark yüzdesi), master v3 §28.9 | `src/backend/Modules/Manufacturing/GoymenERP.Modules.Manufacturing.Domain/Engines/Balance/MassBalanceEngineV1.cs` [D] |
| Mevcut hesaplayıcılar | OTIF (YOL-D29), alacak/borç yaşlandırma (YOL-D30), stok yaşlandırma (YOL-D39), yüzde metni yardımcısı | `src/backend/Modules/Reporting/GoymenERP.Modules.Reporting.Domain/ReportingCalculatorsV1.cs` [D] |

## 1. Ortak kurallar (her FormulaId için)

1. **Kimlik.** `formulaId` sabit bir metindir; değişen her anlamda `formulaVersion` bir artar. Eski sürümün golden
   testleri silinmez. Ad biçimi `KPI-<ekran>-<kısa ad>` öneridir; `18_…` §4'teki yer tutucularla aynıdır. [Ön]
2. **Şirket.** `CompanyId` sunucuda zorunlu filtredir. Her FormulaId için bir "başka şirket" negatif testi yazılır
   (§4); tablolarda örnek olarak D-01 ve D-03'te gösterildi.
   Konsolide görünüm ayrı bir FormulaId'dir ve v1'de yoktur. [D: AGENTS.md]
3. **"Yok" sıfır değildir.** Payda sıfırsa oran `null` olur, uydurma `0` ya da `100` verilmez. Bu davranış mevcut
   `ReportingOtifCalculatorV1.Percent` ile aynıdır. [D] Kaynak modül cevap vermezse sonuç `completeness = unavailable`,
   `value = null` olur. Kaynak çalışıyor ve kayıt yoksa tonaj ve sayaç için `0` geçerli bir değerdir
   (`completeness = complete`).
4. **Yüzde yuvarlama.** İki ondalık, `MidpointRounding.AwayFromZero`. Mevcut `Percent(int part, int whole)` yardımcısı
   bu kuralı sayı oranları için uygular ve metin döner. [D] Sayım oranları (D-04, OTIF) bu yardımcıyı kullanır. kg
   oranları (PR-01) aynı yuvarlama kuralıyla decimal girdi alan bir karşılık ister; DI-01'de eklenir. Ara değer
   yuvarlanmaz, yalnız sonuç yuvarlanır.
5. **Tonaj.** Hesap kg cinsinden ve `decimal` ile yapılır, gösterim için t'ye çevrilir.
   **Seçim S-0:** t gösteriminde ondalık sayısı. Öneri 3 ondalık (kg hassasiyeti), `AwayFromZero`.
6. **Birim çevrimi yok.** Hesaplayıcı birim çevirmez. kg olmayan satır için D-03'teki S-3 seçimi geçerlidir. Bu kural
   mevcut OTIF hesaplayıcısının "quantities are never converted" ilkesiyle aynıdır. [D]
7. **Para.** Para birimleri çevrilmez ve toplanmaz; sonuç para birimi başına verilir. [D: `18_…` §3]
8. **İş günü.** `BusinessDate`, Europe/Istanbul takvim günüdür. Bu kural mevcut stok yaşlandırma hesaplayıcısında
   (`ReportingStockAgingCalculatorV1`, P7) yazılıdır. [D]
9. **AI sınıfı.** Tutar veya kişi adı içeren KPI `Confidential` sınıfındadır ve bulut rotasına girmez (AI-D64).
   Tutardan türeyen oranlar için `20_…` §9 K-4 önerisi Confidential'dır; karar Sinan'dadır.

## 2. Katalog

| FormulaId | Ekran (EK-26) | Kısa formül [Ön] | Birim | Sahip port (gerekli) | Mevcut dayanak | AI sınıfı |
|---|---|---|---|---|---|---|
| `KPI-D01-SHIP-T` v1 | D-01 Rol Bazlı Ana Sayfa | Σ iş günündeki sayılan sevklerin net kg'ı ÷ 1000 | t | Logistics toplama portu (yeni) | Sevk/irsaliye kayıtları; toplama portu yok | Internal |
| `KPI-D03-OPENORD-T` v1 | D-03 Yönetim Özeti | Σ API-41 satır `RemainingQuantity` (kg) ÷ 1000 | t | Sales toplama portu | API-41 open-orders raporu ("KPI No 124"), sayfalı [D: `SalesReportContractsV1.cs`] | Internal |
| `KPI-D04-WB-EXC` v1 | D-04 Operasyon Nabzı | istisnalı tartım sayısı ÷ tüm tartım sayısı × 100 | % | Logistics toplama portu | WGT-002 kantar farkı, tartım farkı kaydı ve tolerans ayarı [D: `FORMUL_KATALOGU.csv`, `LogisticsWeighingDifferenceStore.cs`, `SettingsUnitConversionPoliciesV1.cs`] | Internal |
| `KPI-PR01-EFF` v1 | PR-01 Üretim Ana Bakış | gerçek çıktı kg ÷ plan kg × 100 | % | Manufacturing toplama portu | `manufacturing.reports.read`; plan/gerçek kg tanımı VAR-001 ile aynı [D: `FORMUL_KATALOGU.csv`] | Internal |
| `KPI-PR01-MASSBAL` v1 | PR-01 | Mevcut BAL-003 farklarının ve fiilî girdilerinin dönem toplamı üzerinden URT-D6 yüzdesi (Σ FarkKg × 100 ÷ Σ GirdiKg) | % | Manufacturing toplama portu | `MassBalanceEngineV1` BAL-003 + URT-D6 [D]; tolerans Settings profilinde (URT-D6), KPI eşik uygulamaz | Internal |
| `KPI-F01-OVERDUE` v1 | F-01 Finans Genel Bakış (SRC) | Σ açık kalem kalan tutarı, yaşlandırmada "vadesi geçmiş" kovalarındakiler, para birimi başına | para | Finance (party-aging ile aynı kaynak, toplu) | `ReportingPartyAgingCalculatorV1` [D] | **Confidential** |
| `KPI-M01-PENDING` v1 | M-01 Muhasebe Kontrol Merkezi (SRC) | hatalı aktarım sayısı; bekleyen değerleme sayısı; toplam | adet | Accounting `GetPostingQueuesAsync` | `PostingQueuesV1(Exceptions, Pending)` [D: `AccountingApiV1.cs`] | Internal |
| `KPI-OTIF-30D` v1 (EK-26 dışı; S-9 ile eklendi, 14 Aralık) | Yönetim (İP-21) | OTIF satır sayısı ÷ değerlendirilen satır sayısı × 100 | % | Reporting (mevcut OTIF verisi, toplu) | `ReportingOtifCalculatorV1` [D] | Internal |

İP-21'deki ciro/tahsilat, nakit riski ve DSO bu katalogda **yoktur**. Tanımları D-15 kararına bağlıdır (go-live
sonrası); bu belge onlar için formül önermez.

## 3. Formül ayrıntısı, seçim noktaları ve golden örnekler

Golden tablolarındaki şirketler `Şirket-1` ve `Şirket-2`, kalemler `A`, `B`… biçimindedir; hepsi sentetiktir.
Ölçüm günü aksi yazılmadıkça `asOf = 2027-01-10`.

### 3.1 `KPI-D01-SHIP-T` — günlük sevk tonajı

- **Formül:** `Σ netKg(sevk)`. Toplama, `Şirket-1`'in seçilen iş günündeki sayılan sevkleri üzerinden yapılır;
  sonuç ÷ 1000 → t.
- **Seçim S-1a (sayılan durum):** (a) onaylı irsaliye; (b) araç çıkışı yapılmış irsaliye. İptal edilmiş irsaliye her
  iki seçenekte de sayılmaz.
- **Seçim S-1b (kg kaynağı):** (a) kantar net ağırlığı, kantar yoksa belge miktarı; (b) yalnız belge miktarı.
- **Seçim S-1c (gün):** sevkin iş günü (irsaliye tarihi mi, araç çıkış anı mı); S-1a ile birlikte seçilir.

| # | Girdi (Şirket-1, gün 2027-01-04) | Beklenen |
|---|---|---|
| G-D01-1 | A onaylı, çıkış yapılmış 12 450 kg · B onaylı, çıkış yapılmamış 8 730 kg · C iptal 5 000 kg · D 2027-01-05 onaylı 3 000 kg | S-1a (a): 21 180 kg → **21,180 t** · S-1a (b): 12 450 kg → **12,450 t** |
| G-D01-2 | O gün hiç sevk yok, kaynak çalışıyor | **0,000 t**, `complete` |
| G-D01-3 | Logistics kaynağı cevap vermiyor | `value = null`, `unavailable` (0 gösterilmez) |
| G-D01-4 | G-D01-1 + Şirket-2'de aynı gün 9 999 kg | Şirket-1 sonucu değişmez |

### 3.2 `KPI-D03-OPENORD-T` — açık sipariş tonajı

- **Formül:** API-41'in satır başına `RemainingQuantity` değeri (kg) toplanır, sonuç ÷ 1000 → t. Kalan miktarı sahip
  modül hesaplar: onaylı, kapanmamış ve iptal edilmemiş siparişler; müşterinin kabul ettiği revizyon (kabul gerekmiyorsa
  son onaylı revizyon); SAT-D5 toleransı içinde kalan satır 0 sayılır; fazla sevk eksiye düşmez. Kabul bekleyen revizyonun
  eklediği miktar (`AwaitingAcceptanceQuantity`) açık tonaja **girmez**, ayrı gösterilir. KPI bu tanımı yeniden yazmaz.
  [D: `SalesReportContractsV1.cs`]
- **Seçim S-3a:** kabul bekleyen miktar KPI kartında ayrı bir ikinci değer olarak mı gösterilsin, yoksa yalnız
  açılır listede mi kalsın?
- **Seçim S-3 (kg olmayan satır):** (a) satır hariç tutulur ve sonuç `partial` işaretlenir; (b) onaylı birim
  çevrim politikasıyla kg'a çevrilir. (b) bir birim çevrim politikası seçimidir; 10 Aralık önerisi (a).
  (c) tonaj yalnız kg'lı satırlardan hesaplanır, adetli satırlar ayrı bir adet değeri olarak gösterilir, birim çevrilmez.
  **Seçim (14 Aralık, yorum 7697199223 md.1): (c).** Adetli satır tonajı `partial` yapmaz, ayrı değerde görünür [Ön].
  **Genişletme (14 Aralık, yorum 7697418724 md.1):** kg ve adet dışındaki birimler (metre, m², rulo vb.) de her biri
  kendi toplamıyla ayrı değer olarak gösterilir; birim çevrilmez.
- **Ölçülemeyen satır ve grup [Ön]:** API-41'in ölçmediği ve nedenini döndürdüğü satırlar (`PendingReapproval`,
  `TolerancePolicyUnavailable`, `DeliveryAnswerInvalid`) ve `TooManyOrders` durumundaki gruplar (toplam yok) sonucu
  `partial` yapar; onlar için tahmini miktar eklenmez. API-41 sayfalıdır; KPI bütün sayfaları okur. Kaynak cevap
  vermez veya sayfalar tamamlanamazsa sonuç `unavailable` olur, kısmi toplam gösterilmez. [D: `SalesReportContractsV1.cs`]

| # | Girdi (Şirket-1) | Beklenen |
|---|---|---|
| G-D03-1 | API-41 kalanları: L1 6 000 kg · L2 fazla sevk, açık ve kabul bekleyen miktarı yok, listede yok · L3 iptal edilmiş sipariş, listede yok · L5 kalan 0, kabul bekleyen 1 500 kg | 6 000 kg → **6,000 t**, `complete`; kabul bekleyen 1 500 kg tonaja girmez |
| G-D03-2 | G-D03-1 + L4 birimi "adet", 50 adet açık | S-3 (c, seçilen): **6,000 t**, `complete`; ayrı adet değeri **50 adet** · (a), seçilmeyen: **6,000 t**, `partial` |
| G-D03-2b | G-D03-1 + L6 ölçülmedi (`TolerancePolicyUnavailable`) | **6,000 t**, `partial`; L6 için tahmin eklenmez |
| G-D03-2c | G-D03-1 + ikinci grup `TooManyOrders` | **6,000 t**, `partial`; o grup için toplam yok |
| G-D03-2d | Sales kaynağı ikinci sayfada cevap vermiyor | `value = null`, `unavailable` |
| G-D03-3 | Açık satır yok | **0,000 t**, `complete` |
| G-D03-4 | Şirket-2'de açık 7 000 kg | Şirket-1 sonucu değişmez |

### 3.3 `KPI-D04-WB-EXC` — kantar istisna oranı

- **Formül:** `istisnalı tartım sayısı ÷ tüm tartım sayısı × 100`, iki ondalık, `AwayFromZero` (§1.4).
- **Seçim S-4a (istisna tanımı):** (a) tolerans dışı kaydedilen tartım farkı; (b) elle düzeltilen tartım; (c) ikisinden
  biri. Tolerans değeri Settings'teki mevcut ayardan gelir; KPI kendi eşiğini taşımaz.
- **Seçim S-4b (dönem):** (a) iş günü; (b) son 7 gün; (c) ay başından bugüne.

| # | Girdi | Beklenen |
|---|---|---|
| G-D04-1 | 200 tartım, 7 istisna | 7 × 100 ÷ 200 = **3,50 %** |
| G-D04-2 | 7 tartım, 3 istisna | 42,857… → **42,86 %** |
| G-D04-3 | 8 tartım, 1 istisna | 12,5 → **12,50 %** |
| G-D04-4 | Dönemde hiç tartım yok | `value = null` (0 % değil) |

### 3.4 `KPI-PR01-EFF` — hat verimi

- **Formül:** `gerçek çıktı kg ÷ plan kg × 100`, iki ondalık.
- **Seçim S-5a (plan tabanı):** (a) üretim emrindeki plan miktarı; (b) onaylı plan revizyonundaki miktar.
- **Seçim S-5b (kapsam):** (a) dönemde tamamlanan emirler; (b) dönemde üretim kaydı olan bütün emirler (devam edenler
  dahil).
- **Seçim S-5c (çıktı):** yalnız mamul çıktısı; yan ürün ve fire çıktıya girmez (öneri).

| # | Girdi | Beklenen |
|---|---|---|
| G-PR01E-1 | Plan 20 000 kg, gerçek 18 500 kg | **92,50 %** |
| G-PR01E-2 | Plan 12 000 kg, gerçek 12 600 kg | **105,00 %** (100 ile kırpılmaz) |
| G-PR01E-3 | Plan 0 kg | `value = null` |

### 3.5 `KPI-PR01-MASSBAL` — kütle dengesi sapması

- **Dayanak [D]:** kütle farkını mevcut `MassBalanceEngineV1` hesaplar (master v3 §28.9). KPI yeni bir kütle dengesi
  tanımı **yazmaz**; motorun çıktısını toplar.
  - BAL-003: `Fark = Fiilî Girdi − (İyi Ürün + İkinci Kalite + Geri Kazanılabilir Yan Ürün + Hurda + Stok Dışı Proses
    Kaybı + Kalan WIP + Onaylı Ölçüm Düzeltmesi)`. İşaretlidir; açıklanamayan fark otomatik fire olmaz.
  - URT-D6: `Fark × 100 ÷ Fiilî Girdi`, işaretli. İşaret motorda zaten korunuyor; ayrı bir seçim değildir.
  - Kategorilerden biri eksikse motor "eksik" döner; 0 sayılmaz.
- **Formül:** dönemdeki ölçüm birimleri (bobin/emir) için `Σ FarkKg × 100 ÷ Σ FiilîGirdiKg`, iki ondalık. Eksik sonuç
  veren birim toplama girmez ve sonuç `partial` olur.
- **Seçim S-6 (toplama):** (a) toplamlar üzerinden tek oran, girdi ağırlıklı (öneri); (b) birim yüzdelerinin basit
  ortalaması. İkisi farklı sonuç verir (G-PR01M-1).
- **Seçim S-6b (birim ve dönem):** bobin mi, üretim emri mi; dönemde kapanan mı, kaydı olan mı. `GetMassBalanceAsync`
  bugün bobin bazında sunar.
- **Kapsam dışı:** BAL-004 fire %. "Fire"nin hangi kategorileri kapsadığı ayrı bir iş kararıdır; bu KPI onu seçmez.
- **Eşik yok.** KPI yalnız oranı verir. Tolerans Settings'teki üretim tolerans profilindedir (URT-D6) ve emir kapanışında
  uygulanır; uyarı ayrı bir karardır; eşikler tahminle seçilmez ve koda yazılmaz (YOL-D91 ilkesi: eşik değerleri depoya yazılmaz,
  şirket bazında Ayarlar'a girilir).

| # | Girdi (BAL-003 kategorileri, kg) | Beklenen |
|---|---|---|
| G-PR01M-1 | Bobin A: girdi 10 000; iyi 9 000, ikinci 200, yan ürün 100, hurda 480, proses kaybı 50, WIP 0, düzeltme 0 → fark +170 (1,70 %) · Bobin B: girdi 5 000; iyi 4 700, hurda 250, WIP 100, düzeltme −20, diğerleri 0 → fark −30 (−0,60 %) | S-6 (a): 140 × 100 ÷ 15 000 = 0,9333… → **0,93 %** · (b): (1,70 + (−0,60)) ÷ 2 = **0,55 %** |
| G-PR01M-2 | Bobin A + hurda bilgisi eksik bir bobin C | C toplama girmez → **1,70 %**, `partial` |
| G-PR01M-3 | Dönemde ölçüm birimi yok | `value = null` |

### 3.6 `KPI-F01-OVERDUE` — vadesi geçmiş alacak (SRC, Confidential)

- **Formül:** açık alacak kalemlerinin kalan tutarları, mevcut `ReportingPartyAgingCalculatorV1.Bucket` sonucu
  `overdue0To30`, `overdue31To60`, `overdue61To90` veya `overdue90Plus` olanlar, para birimi başına toplanır.
  `notDue` sayılmaz. `dueUnknown` ayrı bir değer olarak döner; toplama katılmaz, tahmin edilmez. Seçilen S-7 ile
  vadesi bugün olan kalemler de toplama katılmaz, ayrı "vadesi bugün" değeri olarak döner (G-F01-2).
- **Mevcut kuralla tutarlılık [D]:** yaşlandırma hesaplayıcısında `asOf − vade = 0` gün `overdue0To30` kovasına düşer.
  Vadesi bugün olan kalem "vadesi geçmiş" sayılır. KPI farklı bir sınır kullanırsa ekran ile rapor ayrışır.
  **Seçim S-7:** (a) mevcut kural aynen (10 Aralık önerisi); (b) vade günü dahil edilmez. (b) seçilirse yaşlandırma
  raporu da değişmelidir.
  **Seçim (14 Aralık, yorum 7697199223 md.2), (c) olarak anılır:** "vadesi bugün" ayrı kova/değer olur; "vadesi geçmiş" yarından başlar.
  Bu, ileride `ReportingPartyAgingCalculatorV1`'in kova sınırını değiştirecek bir kod işidir (K3, iki review); bu
  belge kod eklemez. Bugün bu hesaplayıcıyı yaşlandırma raporu, ana sayfa yaşlandırma grafiği ve denetçi paketinin cari yaşlandırma
  bölümleri (`BuildAuditorPackageAsync`) kullanır [D:
  `ReportingServiceV1.cs`]. Finance evrak riski ayrı kural kullanır (`CustomerInstrumentRisk.StateOf`, `dueOn < asOf`;
  vadesi bugün olan evrak zaten vadesi geçmiş sayılmaz) [D: `CustomerInstrumentV1.cs`]. Yorumda adı geçen etkilenen
  yerler (rapor, ana sayfa grafiği KLN-D139, risk) K3 işinde ayrı ayrı denetlenir; KLN-D139 henüz karar sicilinde yok.
  KPI ayrı sınır uygulamaz, hesaplayıcının sonucunu kullanır [Ön].
- **AI:** Confidential. `kpi.read.v1` bulut rotasında reddetmelidir [Ön] (araç henüz yok, `18_…` §4). No 128 gereği v1'de zamanlanmaz.

| # | Girdi (Şirket-1, asOf 2027-01-10) | Beklenen |
|---|---|---|
| G-F01-1 | TRY A 15 000,00 vade 2027-01-02 · TRY B 4 250,50 vade 2026-12-01 · TRY C 500,00 vade 2027-01-10 · TRY D 8 000,00 vade 2027-01-15 · EUR E 1 200,00 vade 2026-11-20 · TRY F 3 000,00 vade yok | S-7 (a), seçilmeyen eski kural: TRY **19 750,50** (A+B+C) · EUR **1 200,00** · vade bilinmiyor TRY **3 000,00** · D sayılmaz |
| G-F01-2 | G-F01-1'in girdileri (DI-01'de G-F01-1 silinse de girdiler bu satıra taşınır), S-7 (c) | Vadesi geçmiş TRY **19 250,50** (A+B) · vadesi bugün TRY **500,00** (C) ayrı değer · EUR **1 200,00** · vade bilinmiyor TRY **3 000,00** · D sayılmaz |
| G-F01-3 | Kısmi tahsil: kalem 10 000,00, tahsil 2 500,00, vadesi geçmiş | Kalan **7 500,00** sayılır |
| G-F01-4 | Para birimi dönüşümü | Yapılmaz; TRY ile EUR toplanmaz |

### 3.7 `KPI-M01-PENDING` — bekleyen/hatalı kayıt (SRC)

- **Formül:** `hatalı = |Exceptions|`, `bekleyen = |Pending|`, `toplam = hatalı + bekleyen`. Kaynak:
  `PostingQueuesV1`. [D]
- **Seçim S-8:** (a) üç değer birlikte döner, kart toplamı gösterir ve iki değere iner (öneri); (b) yalnız toplam döner.
- **Sınır:** muhasebe ilk yıl Mikro'dadır (DEC-INT-001). Bu sayı yalnız GöymenERP'deki aktarım kuyruğudur; defter
  KPI'ı değildir.

| # | Girdi | Beklenen |
|---|---|---|
| G-M01-1 | 3 hatalı, 5 bekleyen | hatalı **3**, bekleyen **5**, toplam **8** |
| G-M01-2 | Kuyruk boş | **0 / 0 / 0**, `complete` |
| G-M01-3 | Accounting cevap vermiyor | `null`, `unavailable` |

### 3.8 `KPI-OTIF-30D` — zamanında ve tam (EK-26 dışı; S-9 ile eklendi)

- **Formül:** satır başına mevcut `ReportingOtifCalculatorV1.Evaluate` çalışır. YOL-D29: sipariş miktarının tamamı söz
  verilen güne kadar sevk edilmişse satır OTIF'tir; tolerans yoktur; kısmi sevk OTIF değildir. Oran mevcut `Percent`
  yardımcısıyla hesaplanır. [D]
- **Seçim S-9 (pencere):** (a) söz verilen günü son 30 gün içinde olan satırlar; (b) son 30 günde tamamen sevk edilen
  satırlar. Bu KPI EK-26'da yoktu; Sinan 14 Aralık'ta eklenmesini ve (a) penceresini seçti (§5).

| # | Girdi | Beklenen |
|---|---|---|
| G-OTIF-1 | Satır: sipariş 1 000, söz 2027-01-10; sevk 600 (01-08) + 400 (01-11) | söz gününe kadar 600 → **OTIF değil**; tam sevk günü 2027-01-11 |
| G-OTIF-2 | 40 satır, 34'ü OTIF | **85,00 %** |
| G-OTIF-3 | Pencerede satır yok | `null` |

## 4. Onaydan sonra Codex için kabul listesi (DI-01) [Ön]

- Her FormulaId ve sürüm için bu belgedeki bütün golden satırları birim testi olur. Seçimi yapılmayan alternatif
  satırlar silinir, seçilen sonuç kalır.
- Her FormulaId için başka şirket negatif testi ve kaynak çalışmıyor (`unavailable`) testi yazılır.
- Sayım oranları `ReportingOtifCalculatorV1.Percent` yardımcısını yeniden kullanır; kg oranları aynı yuvarlama kuralını
  decimal girdiyle uygular. Yuvarlama kuralı tek yerde kalır.
- PR-01 kütle dengesi `MassBalanceEngineV1` sonuçlarını toplar; BAL-003/URT-D6 yeniden yazılmaz.
- D-03, API-41'in `RemainingQuantity` değerini toplar; kalan miktar kuralı yeniden yazılmaz. API-41'in
  ölçmediği satır ve `TooManyOrders` grubu `partial`, tamamlanamayan okuma `unavailable` olur (G-D03-2b/2c/2d).
- KPI FormulaId'leri `docs/formulas/FORMUL_KATALOGU.csv`'ye eklenir, golden satırları `GOLDEN_TEST_SABLONU.csv`
  biçimine çevrilir (Onaylayan: ChatGPT formül şeridi + Sinan).
- F-01 yaşlandırma kovasını `ReportingPartyAgingCalculatorV1.Bucket` ile alır; sınır kodu kopyalanmaz.
- Ekranda, raporda ve AI katmanında hesap yapılmaz. Hepsi aynı `IKpiCalculatorV1` çağrısını kullanır (`18_…` §2).

## 5. Sinan'ın seçimleri (D-17; 14 Aralık 2026)

| Kod | Soru | Seçim (Sinan, 14 Aralık) |
|---|---|---|
| S-0 | Tonaj ondalık sayısı | 3 ondalık |
| S-1a/b/c | Sevk tonajında sayılan durum, kg kaynağı, gün | Onaylı irsaliye; kantar neti, yoksa belge; irsaliye tarihi |
| S-3 / S-3a | kg olmayan açık satır; kabul bekleyen miktarın gösterimi | Tonaj kg'lı satırlardan; adet, metre, m², rulo vb. her birim ayrı değer (c; yorum 7697199223 md.1, 7697418724 md.1); ayrı ikinci değer |
| S-4a/b | Kantar istisnası tanımı ve dönemi | Tolerans dışı fark kaydı; iş günü |
| S-5a/b/c | Verimde plan tabanı, kapsam, çıktı | Emir plan miktarı; tamamlanan emirler; yalnız mamul |
| S-6 / S-6b | Kütle dengesinde toplama yöntemi; ölçüm birimi ve dönem | Girdi ağırlıklı toplam; bobin, dönemde kapanan |
| S-7 | Vadesi bugün olan alacak | Ayrı "vadesi bugün" kovası; vadesi geçmiş yarından başlar (yorum 7697199223 md.2; hesaplayıcıda K3 kod işi) |
| S-8 | M-01 değerleri | Üç değer |
| S-9 | OTIF KPI'ı eklensin mi, penceresi | Evet; söz günü son 30 gün |

S-3 ve S-7 dışındaki seçimler 10 Aralık önerisidir (Issue #1189 yorum 7696935018); S-3 ve S-7 yorum 7697199223 ile değişti. DI-01'de seçilmeyen alternatif golden satırları silinir (§4).
Golden onayı (ChatGPT formül şeridi) gelene kadar FormulaId'ler **taslak** kalır. KPI aktivasyonu (EK-26 "aktivasyon
yok") ayrı bir insan kararıdır.
