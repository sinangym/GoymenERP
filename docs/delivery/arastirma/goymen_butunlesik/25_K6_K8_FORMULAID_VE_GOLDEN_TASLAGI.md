# 25 — K-6 brüt marj ve K-8 işletme sermayesi / yönetim gelir tablosu: FormulaId ve golden taslağı (12 Aralık 2026)

> **Güncelleme 14 Aralık 2026:** Sinan §5'teki seçimleri cevapladı (Issue #1189 yorum 7696935018). S-W7 (DIO kaynağı) seçilmedi; OPEN-008'e
> bağlı kalır. Kısa kapatılan satır için "sevk edilen kadar" seçildi (S-G2 (c)). Golden satırları kodlamadan önce
> ChatGPT formül şeridince onaylanır; kodlama "hemen, kapalı anahtarla" başlayabilir; prova dondurması geçerlidir.
> Gelir tablosu eşlemesi yine mali müşavir teyidine bağlıdır. Etkinleştirme ayrı insan kararıdır.
>
> **Durum: TASLAK, yalnız doküman.** Sinan 12 Aralık'ta K-6 ve K-8'i kapsama aldı (Issue #1189, yorum 7657574848
> md.3 ve md.5). İkisi için de "FormulaId ve golden gerekir" dedi. Kullanım/aktivasyon zamanı canlı sonrası, Ocak 2027'dir (yorum
> 7660186861 md.2); 14 Aralık kararıyla kodlama kapalı anahtarla daha önce başlayabilir. Bu belge hesaplayıcı kodu, endpoint, migration, izin, eşik veya hesap eşlemesi **eklemez**, hiçbir
> raporu **etkinleştirmez** ve hiçbir `OPEN-*`'ı kapatmaz.
>
> Her formülde iş politikası olan noktalar **"Seçim"** diye ayrı yazıldı; 10 Aralık taslağında öneri verildi, seçim yapılmadı; seçimler §5'te. Golden satırları
> ChatGPT formül şeridi gözden geçirir ve onaylar; Seçim cevapları Sinan'dadır. K-8 yönetim sınıflaması ayrıca mali
> müşavir teyidi ister (`11_…` K-20).
>
> Golden örnekler **sentetik**. `Şirket-1`/`Şirket-2`, `Müşteri-1`/`Müşteri-2`, kalem `A`/`B`/`C`; gerçek şirket,
> cari, kişi veya tutar yoktur. Sayılar elle hesaplandı ve ayrıca kesin ondalık aritmetikle yeniden kontrol edildi.
>
> Etiketler: **[D]** kodda veya kararda doğrulandı (dosya adı verilir) · **[Ön]** öneri · **Seçim** = onay gerektiren
> politika noktası.

## 0. Dayanak

| Kaynak | Ne diyor | Yer |
|---|---|---|
| K-6 (Sinan, 12 Aralık) | Müşteri ve ürün bazında brüt marj; satır marjını hesaplayan **aynı** backend hesaplayıcısından. Genel gider dağıtımlı ayrıntılı maliyet ertelemede kalır | Issue #1189 yorum 7657574848 md.3 [D] |
| DEC-PRDCT-009 | Enerji, işçilik, genel gider, ayrıntılı maliyet ve kârlılık ertelenir; ham olay verisi toplanır | `docs/decisions/KARAR_SICILI.md` [D] |
| K-8 (Sinan, 12 Aralık) | DSO/DIO/DPO ve mizandan yönetim sınıflamasıyla gelir tablosu; sınıflama mali müşavirle; rapor "resmî değildir" etiketi taşır | Issue #1189 yorum 7657574848 md.5 [D] |
| Zaman ve AI sınıfı | Canlı şartı değil, Ocak 2027. Tutardan türeyen oranlar (brüt marj %, DSO/DIO/DPO) Confidential, yalnız yerel | yorum 7660186861 md.2 ve md.4 [D]; AI-D64 (`SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md`) [D] |
| Satır marjı hesaplayıcısı | `SalesLineMarginCalculator` (SAT-D247/D259/D261/D265/D275/D426/D438); tek hesap yeri, `Explain` aynı yolu adım adım döner | `SalesLineMargin.cs` [D] |
| Marj golden'ı | G01–G13 ve SAT-D426 döviz ek golden'ı | `docs/decisions/SAT_S12_SATIS_MARJI_FORMUL_GOLDEN_V1.md` [D] |
| Yaşlandırma ve açık kalem | YOL-D30; Finance açık kalemleri, tarihli okuma (`ReadAsOfAsync`) | `ReportingSourcesV1.cs`, `ReportingOwnerSourcesV1.cs`, `ReportingCalculatorsV1.cs` [D] |
| Mizan | Accounting `AccountingTrialBalanceServiceV1`; para birimleri çevrilmez ve netleşmez; makbuzda `SourceVersion` | `TrialBalanceV1.cs`, `AccountingTrialBalanceReader.cs` [D] |
| Resmî defter | Resmî defter ve e-belge mevcut resmî sistemdedir (Mikro); operasyonel cari ve açık kalem GöymenERP'dedir | DEC-FIN-001, DEC-INT-001, OPEN-016 (`KARAR_SICILI.md`, `ACIK_KARARLAR.md`) [D] |
| Stok değerleme | Değerleme ve üretim maliyet yöntemi bilinçli ertelendi | OPEN-008 KISMEN (`ACIK_KARARLAR.md`) [D] |
| Eşikler | Düşük marj ve vadesi geçen alacak uyarı eşiklerini Sinan Ayarlar'a girer; kodda sabit eşik yok | YOL-D70 (`SINAN_KARARLARI_2026-12-02_KAPANIS_SORULARI.md`) [D] |
| Ortak kurallar | KPI sonuç sözleşmesi, DI-01…DI-08; DI-08 = DSO/DIO/DPO | `18_ORTAK_DATA_INTELLIGENCE_PLANI.md` §3, §5; `24_…` §1 |

`docs/formulas/FORMUL_KATALOGU.csv` bugün marj, yaşlandırma veya devir hızı FormulaId'si içermez (83 satır: MAT, CUT,
SLT, WND, TUB, PNT, CR, BAL, INV, WGT, GR, VAR, PRICE, SIM). Satış marjının golden'ı ayrı karar belgesindedir. [D]

## 1. Ortak kurallar

`24_…` §1'in 1–4. ve 8. maddeleri aynen geçerlidir: FormulaId + sürüm, sunucu tarafı `CompanyId` filtresi ve başka
şirket negatif testi, "yok sıfır değildir" (`null`/`unavailable`/`partial`), iki ondalık `AwayFromZero` ve yalnız
sonucun yuvarlanması, Europe/Istanbul iş günü. Ek kurallar:

1. **Hesaplayıcı yeniden yazılmaz.** K-6, `SalesLineMarginCalculator` satır sonuçlarını toplar; marj formülünü KPI
   içinde tekrar kurmaz (`24_…` §3.5 MASSBAL ilkesi). DSO/DPO, Finance açık kalemlerinin sahip modül okumasını kullanır.
2. **Para.** K-8'de para birimleri çevrilmez ve toplanmaz; sonuç para birimi başına verilir (`24_…` §1.7). K-6'da
   çevrimi KPI yapmaz: hesaplayıcı dövizli satırı siparişin iç onayda dondurduğu kurla TL'ye çevirir (SAT-D426), KPI
   yalnız TL sonuçları toplar. Kur bulunamayan satır hesaplayıcıda zaten "kullanılamıyor"dur. [D: `SalesLineMargin.cs`]
3. **Eşik ve uyarı yok.** Bu FormulaId'ler yalnız değer döner. Düşük marj veya yüksek DSO uyarısı YOL-D70/DI-06
   konusudur; eşikler Ayarlar'a şirket bazında girilir, tahminle seçilmez.
4. **AI.** Bütün FormulaId'ler `Confidential` sınıfındadır: tutar, müşteri adı veya tutardan türeyen oran içerirler
   (yorum 7660186861 md.4). Dış AI servisine gitmez; LLM finansal hesap yapmaz, yalnız hesaplayıcı sonucunu okur.
5. **Resmî değildir.** K-8 sonuçları sözleşmede sabit bir `officialStatus = notOfficial` alanı ve ekranda/dışa aktarımda
   "Yönetim raporudur, resmî değildir" metni taşır. [Ön]

## 2. Katalog

| FormulaId | Ekran/Rapor | Kısa formül [Ön] | Birim | Sahip port (gerekli) | Mevcut dayanak | AI sınıfı |
|---|---|---|---|---|---|---|
| `KPI-K6-GM` v1 (`groupBy`: şirket, müşteri, ürün) | Brüt marj görünümü | Σ satır marjı (TL) ; Σ marj × 100 ÷ Σ net satış (TL) | TL ; % | Sales marj toplama portu (yeni) | `SalesLineMarginCalculator` + iç onay maliyet anlık görüntüsü [D]; toplama portu **yok** | **Confidential** |
| `KPI-K8-DSO` v1 | İşletme sermayesi | dönem sonu açık alacak ÷ dönemde kabul edilen alacak faturaları × gün | gün | Finance dönem toplamı portu (yeni) + mevcut tarihli açık kalem okuması | `ReadAsOfAsync` alacak [D]; dönem fatura toplamı portu **yok** | **Confidential** |
| `KPI-K8-DPO` v1 | İşletme sermayesi | dönem sonu açık borç ÷ dönemde kabul edilen borç faturaları × gün | gün | Aynı iki Finance okuması, borç yönü | `ReadAsOfAsync` borç [D]; dönem toplamı portu **yok** | **Confidential** |
| `KPI-K8-DIO` v1 | İşletme sermayesi | dönem sonu stok değeri ÷ dönem satılan malın maliyeti × gün | gün | Inventory değer ve SMM toplama portları (yeni) | Ortalama maliyet ve sevk maliyet damgası tek tek var [D]; toplu kaynak **yok**; OPEN-008 | **Confidential** |
| `KPI-K8-YGT` v1 | Yönetim gelir tablosu | her yönetim satırı = eşlenen hesapların dönem hareketi toplamı (işaret kuralıyla) | TL | Accounting mizan (mevcut) + Ayarlar yönetim eşlemesi (yeni) | `AccountingTrialBalanceServiceV1` [D]; eşleme **yok** | **Confidential** |

## 3. Formül ayrıntısı, seçim noktaları ve golden örnekler

Dönem aksi yazılmadıkça `2027-01-01 … 2027-01-31` (31 takvim günü), `asOf = 2027-01-31`.

### 3.1 `KPI-K6-GM` — müşteri/ürün brüt marjı

- **Satır hesabı [D, değişmez]:** `Marj = NetSatış(TL) − BirimMaliyet × Miktar`. NetSatış iskonto sonrası, vade farkı
  öncesi, KDV hariçtir (SAT-D259, SAT-D275). Maliyet, Stok'un şirket geneli ağırlıklı hareketli ortalama **alış**
  maliyetidir (SAT-D263, SAT-D272); **iç onay anında** satır revizyonuyla sabitlenir (`SalesMarginCostSnapshot`,
  migration `AddSalesMarginCostSnapshots`). Dövizli satış onayda dondurulan kurla çevrilir (SAT-D426, migration
  `AddSalesMarginSaleRates`). Maliyet yoksa, üretilen kalemse (`ProducedItem`, OPEN-008), birim veya kur kararsızsa
  satır `Unavailable` olur; sıfır sayılmaz. Hesap sipariş satırı başınadır; fatura satırında marj yoktur.
  Okuma izni `sales.orders.margin.read`'dir. [D: `SalesLineMargin.cs`, `SalesOrderDraft.MarginCosts.cs`,
  `SalesDraftService.MarginCosts.cs`, `SalesPermissionManifestV1.cs`]
- **Formül:** grup (şirket, müşteri veya ürün) içindeki `Computed` satırlar için
  `Tutar = Σ marj_kesin`, `Yüzde = Σ marj_kesin × 100 ÷ Σ netSatış_TL_kesin`. İki değer hesaplayıcının aynı koşusundan
  (`Explain` adımları `margin_exact`, `net_sale_functional`/`net_sale`) gelir; yalnız sonuç yuvarlanır. `Unavailable`
  satır pay ve paydaya girmez, grup `partial` olur ve dışlanan satır sayısı nedenleriyle döner. Σ netSatış ≤ 0 ise
  yüzde `null`.
- **Seçim S-G1 (taban):** (a) iç onaylı sipariş satırları, son onaylı revizyon, maliyet onay anında sabit (bugün
  hesaplanan tek marj budur; etiketi "sipariş brüt marjı"); (b) faturalanan miktar ve fatura net tutarı (fatura satırına
  marj girdisi ve yeni port ister; hesaplayıcı aynı kalır ama girdi kuralı yeni bir karardır). Öneri (a).
- **Seçim S-G2 (dönem ve kapsam):** dönem tarihi (a) iç onay günü, (b) sipariş tarihi. İptal edilen sipariş sayılmaz.
  Kısa kapatılan satır (a) onaylı miktarla kalır, (b) dışlanır, (c) kapatıldığı (sevk edilen) miktarla sayılır;
  sevk edilmeyen kısım marja girmez. (c) satır başına kapanış miktarı girdisi ister (DI-09); Sales bu miktarı satır kapatmada zaten saklar [D:
  `DraftLineClosureRow.ShippedAtClosure`, SAT-D17]. Net satışın ve maliyetin sevk edilen miktara nasıl indirileceği
  (hesaplayıcı sevk edilen miktarla mı çağrılır, sonuç mu oranlanır; satır iskontosu nasıl dağılır) girdi kuralıdır ve
  golden onayında ChatGPT formül şeridince kesinleşir; G-K6-10 oransal indirimi varsayar [Ön]. Öneri: iç onay günü.
  **Seçim (14 Aralık): iç onay günü; kısa kapatma (c).**
- **Seçim S-G3 (iade):** müşteri iadesi bugün marjı değiştirmez (`SalesCustomerReturnCalculator` marj üretmez) [D].
  (a) v1'de iade yansıtılmaz, rapor bunu yazar; (b) iade için ayrı kural (yeni karar). Öneri (a).
- **Seçim S-G4 (toplama):** (a) kesin satır marjları toplanır, bir kez yuvarlanır (SAT-D265(1) ile tutarlı); (b) ekranda
  görünen 0,01 TL'lik satır tutarları toplanır. Öneri (a). Satır yüzdelerinin basit ortalaması kullanılmaz (G-K6-1).
- **Seçim S-G5 (NetSatış ≤ 0 satır):** tutarı olan ama yüzdesi olmayan satır (`NetSaleNotPositive`), (a) pay ve paydaya
  girer; (b) dışlanır, `partial`. Öneri (a).
- **Seçim S-G6 (izin):** (a) mevcut `sales.orders.margin.read` (öneri); (b) yeni rapor izni. Yeni izin ve grant insan
  kapısıdır.
- **Seçim S-G7 (hizmet satırı):** hizmet (HZM) satırı her zaman `Unavailable(ServiceLine)` olur. Bu sonucu
  hesaplayıcı değil, onu çağıran `ResolveLineMarginAsync` verir; hesaplayıcı çağrılmadan döner [D:
  `SalesDraftService.MarginCosts.cs`; neden kodu `SalesLineMargin.cs`]. DI-09 toplama portu aynı yolu kullanmalıdır,
  yoksa hizmet satırını ayırt edemez. (a) hizmet satırı mal brüt marjının kapsamı dışında sayılır: pay ve paydaya girmez, grubu
  `partial` yapmaz, rapor hizmet satırı sayısını ayrıca yazar (öneri; aksi halde hizmet satırı olan her müşteri hep
  `partial` görünür); (b) `partial` sayılır.

Girdi (Şirket-1, TL satırlar maliyet TL): L1 Müşteri-1/A net 10 000,00, 1 000 kg × 7,50 = 7 500,00 → marj 2 500,00 ·
L2 Müşteri-1/B net 4 000,00, 400 kg × 10,50 = 4 200,00 → −200,00 · L3 Müşteri-2/A net 6 000,00, 600 kg × 7,75 =
4 650,00 → 1 350,00 · L4 Müşteri-2/C EUR 1 000,00 × onay kuru 35,50 = 35 500,00 TL, 1 000 kg × 30,00 = 30 000,00 →
5 500,00.

| # | Girdi | Beklenen |
|---|---|---|
| G-K6-1 | L1–L4 | Şirket: marj **9 150,00**, net 55 500,00 → **16,49 %** · Müşteri-1: 2 300,00 / 14 000,00 → **16,43 %** · Müşteri-2: 6 850,00 / 41 500,00 → **16,51 %** · A: 3 850,00 / 16 000,00 → **24,06 %** · B: −200,00 → **−5,00 %** · C: 5 500,00 / 35 500,00 → **15,49 %** · satır yüzdelerinin basit ortalaması 14,50 % olurdu; **kullanılmaz** |
| G-K6-2 | G-K6-1 + L5 Müşteri-1/C net 2 000,00, maliyet `CostNoSource` | Değerler değişmez; Şirket, Müşteri-1 ve C **`partial`**, dışlanan 1 satır (`CostNoSource`) |
| G-K6-3 | G-K6-1 + L6 EUR satır, dondurulmuş kur yok | L6 dışlanır (`CurrencyConversionUndecided`), **`partial`**; bugünkü kurla çevrilmez |
| G-K6-4 | G-K6-1 + L7 Müşteri-1/A net 0,00 (numune), maliyet 50,00 | S-G5 (a): Şirket marj **9 100,00**, net 55 500,00 → **16,40 %** · Müşteri-1: 2 250,00 / 14 000,00 → **16,07 %** · A: 3 800,00 / 16 000,00 → **23,75 %** · (b): G-K6-1 değerleri, Şirket, Müşteri-1 ve A `partial` |
| G-K6-5 | Üç satır, her biri net 10,00, 1 × 4,995 (golden G05) | S-G4 (a): Σ kesin 15,015 → **15,02 TL**, **50,05 %** · (b): 3 × 5,01 = **15,03 TL**, **50,10 %** |
| G-K6-6 | Grupta yalnız L7 | Tutar **−50,00 TL**, yüzde `null` |
| G-K6-7 | G-K6-1 + Şirket-2'de A için 9 999,00 TL marjlı satır | Şirket-1 sonucu değişmez |
| G-K6-8 | Sales kaynağı cevap vermiyor | `value = null`, `unavailable` |
| G-K6-9 | G-K6-1 + L8 Müşteri-1 hizmet satırı (hizmet kalemi H), net 1 000,00 | S-G7 (a): G-K6-1 değerleri, `complete`, hizmet satırı sayısı 1; ürün kırılımında H grubu yok (yalnız hizmet satırı sayısı) · (b): G-K6-1 değerleri, Şirket ve Müşteri-1 `partial` |
| G-K6-10 | G-K6-1, ama L1 1 000 kg'dan 600 kg sevk edilip kısa kapatıldı (S-G2 c; oransal indirim varsayımı [Ön]) | L1: net 6 000,00, maliyet 600 × 7,50 = 4 500,00 → marj 1 500,00 · Şirket: 8 150,00 / 51 500,00 → **15,83 %** · Müşteri-1: 1 300,00 / 10 000,00 → **13,00 %** · A: 2 850,00 / 12 000,00 → **23,75 %**; sevk edilmeyen 400 kg marja girmez |

### 3.2 `KPI-K8-DSO` — alacak tahsil süresi

- **Pay [D]:** dönem sonundaki açık alacak, Finance açık kalemlerinin tarihli okuması (`ReadAsOfAsync`, sonradan kapanan
  kalemler dahil, henüz kabul edilmemişler hariç). Açık kalem **KDV dahil, tevkif edilen KDV düşülmüş** tutardır
  (`FinanceInvoiceOpenItemAdmissionV1.cs`). Okuma teknik sınırı aşarsa (`WindowFull`) sonuç `unavailable` olur.
- **Payda:** dönemde kabul edilen alacak faturalarının ilk tutarı, aynı açık kalem defterinden. Bu toplam için port
  **yoktur**; Finance'ta yeni bir dönem toplamı okuması gerekir.
- **Seçim S-W8 (açılış kalemleri):** Mikro'dan gelen açılış alacağı dönem faturası değildir. (a) paya girer, paydaya
  girmez (bakiye tam; ilk aylarda DSO açılış bakiyesi kadar yüksek görünür, rapor bunu yazar); (b) paydan da çıkarılır
  (yalnız GöymenERP'de kesilen faturaların DSO'su); (c) ilk dönemler için DSO hiç verilmez. Öneri (b) ilk üç ay,
  sonra (a); geçiş ayında seri kırılır ve rapor bunu etiketler. (b) payı da değiştirir: açılış kalemi tarihli açık
  kalem okumasından da çıkarılmalıdır. Bugünkü yaşlandırma kalemi (`ReportingPartyAgingItemV1`) kaynak türü veya
  açılış işareti taşımaz [D: `ReportingSourcesV1.cs`]; (b) için bu ayrım ve dönem toplamında açılış ayrımı yeni port
  ister.
- **Seçim S-W9 (iade, alacak dekontu, avans):** müşteri iadesi ve alacak dekontu (a) paydadan düşülür (net fatura;
  öneri), (b) düşülmez. Avans ve eşleşmemiş tahsilat (a) paydan düşülmez, yaşlandırma ile aynı taban (öneri), (b)
  düşülür.
- **Seçim S-W1 (KDV tabanı):** (a) payda da KDV dahil fatura tutarı (pay ile aynı taban; öneri); (b) KDV hariç net satış
  (Sales'ten; taban farkı DSO'yu yaklaşık KDV oranı kadar şişirir, rapor bunu yazmalıdır).
- **Seçim S-W2 (yöntem):** (a) dönem sonu bakiye ÷ dönem satışı × gün (öneri); (b) ortalama bakiye
  `(başlangıç + son) ÷ 2`; (c) geriye sayım (countback): son ayın satışından geriye doğru bakiye tükenene kadar gün sayılır.
- **Seçim S-W3 (gün):** (a) dönemin takvim günü (Ocak 31; öneri); (b) sabit 30/360.
- **Seçim S-W4 (para birimi):** (a) para birimi başına ayrı DSO (öneri); (b) tek DSO, çevrim kuru seçilerek (kur
  politikası kararı ister).
- Kural [Ön]: payda 0 ise `null`.
  Sonuç iki ondalık gün; dönem gününden büyük olabilir, kırpılmaz.

| # | Girdi (Şirket-1) | Beklenen |
|---|---|---|
| G-DSO-1 | TRY açık alacak 31.01: 186 000,00 · Ocak alacak faturaları 240 000,00 | 186 000 ÷ 240 000 × 31 = **24,03 gün** |
| G-DSO-2 | G-DSO-1 + 01.01 bakiyesi 150 000,00, S-W2 (b) | 168 000 ÷ 240 000 × 31 = **21,70 gün** |
| G-DSO-3 | TRY açık alacak 300 000,00 · Ocak faturaları 240 000,00 · Aralık 200 000,00 (31 gün) | S-W2 (a): **38,75 gün** · (c): 31 + 60 000 ÷ 200 000 × 31 = **40,30 gün** |
| G-DSO-4 | G-DSO-1 + EUR açık 12 000,00, EUR Ocak faturaları 9 000,00 | TRY **24,03** · EUR **41,33 gün**; TRY ile EUR toplanmaz |
| G-DSO-5 | Ocak'ta alacak faturası yok | `null` |
| G-DSO-6 | G-DSO-1 + açılış kalemi 50 000,00 (Mikro 31.12) hâlâ açık | S-W8 (a): 236 000 ÷ 240 000 × 31 = **30,48 gün** · (b): **24,03 gün** · (c): `null` |
| G-DSO-7 | Finance `WindowFull` veya cevap yok | `null`, `unavailable` |
| G-DSO-8 | Şirket-2'de 999 999,00 açık alacak | Şirket-1 sonucu değişmez |
| G-DSO-9 | Açık alacak 31.01: 186 000,00 (dekont düşülmüş bakiye) · Ocak alacak faturaları 240 000,00 · Ocak'ta iade/alacak dekontu 10 000,00 | S-W9 (a): 186 000 ÷ 230 000 × 31 = **25,07 gün** · (b): **24,03 gün** |

### 3.3 `KPI-K8-DPO` — borç ödeme süresi

- **Formül:** DSO'nun borç yönü: `dönem sonu açık borç ÷ dönemde kabul edilen borç faturaları × gün`. Pay mevcut
  tarihli açık kalem okumasından (borç yönü) gelir [D]; payda için aynı yeni Finance dönem toplamı gerekir.
- **Seçim S-W5 (payda):** (a) dönemin borç faturaları, KDV dahil (pay ile aynı taban; öneri); (b) satılan malın maliyeti
  (KDV hariç ve DIO kaynağına bağlı); (c) Purchasing net alış tutarı (port yok).
- **Seçim S-W6 (kapsam):** (a) bütün borç kalemleri (mal, hizmet, masraf; öneri); (b) yalnız ticari mal tedarikçisi. (b) için
  açık kalemde kaynak türü ayrımı gerekir; bu taslakta doğrulanmadı.
- S-W2, S-W3, S-W4 DPO için de aynı cevabı alır. S-W8 ve S-W9'un borç karşılığı (açılış borcu, satınalma iadesi ve
  borç dekontu, verilen avans) da aynı cevabı alır. [Ön]

| # | Girdi (Şirket-1) | Beklenen |
|---|---|---|
| G-DPO-1 | TRY açık borç 31.01: 132 000,00 · Ocak borç faturaları 176 000,00 | 132 000 ÷ 176 000 × 31 = **23,25 gün** |
| G-DPO-2 | Ocak'ta borç faturası yok | `null` |
| G-DPO-3 | Şirket-2 kalemleri | Şirket-1 sonucu değişmez |

### 3.4 `KPI-K8-DIO` — stok devir süresi

- **Formül:** `dönem sonu stok değeri ÷ dönem satılan malın maliyeti × gün`, TL.
- **Kaynak durumu [D]:** Kalem ve depo bazında ortalama maliyet (`IInventoryAverageCostReadPortV1`), stok konumları
  (`IInventoryStockAgingReadPortV1`, değer içermez) ve sevk başına TL maliyet damgası (`IInventoryShipmentCostReadPortV1`,
  "Accounting/SMM tetiklemez") vardır. **Dönem sonu toplam stok değeri ve dönem SMM toplamı için kaynak yoktur; port
  gerekir.** Değerleme yöntemi OPEN-008 ile ertelenmiştir; DIO bu yöntem seçilmeden kesinleşemez.
- **Seçim S-W7 (kaynak):** (a) Inventory operasyonel: Σ miktar × şirket geneli ortalama maliyet
  (`IInventoryCompanyWideAverageCostReadPortV1` [D]; kalem/depo bazındaki `IInventoryAverageCostReadPortV1` değil) ve
  Σ sevk maliyet damgası (K-6 ile aynı maliyet tabanı; öneri); (b) mizan stok ve SMM hesapları, K-8 yönetim eşlemesiyle (GöymenERP
  defterinin ilk yıl Mikro ile mutabakatına bağlı, DEC-FIN-001).
- Maliyeti olmayan kalem (üretilen kalem, kaynak yok) stok değerine girmez, sonuç `partial` olur; tahmin edilmez.

| # | Girdi (Şirket-1) | Beklenen |
|---|---|---|
| G-DIO-1 | Stok değeri 31.01: 420 000,00 TL · Ocak SMM 310 000,00 TL | 420 000 ÷ 310 000 × 31 = **42,00 gün** |
| G-DIO-2 | G-DIO-1 + kalem C (üretilen, maliyet yok) 15 000 kg | **42,00 gün**, `partial`; C için değer uydurulmaz |
| G-DIO-3 | Ocak SMM 0 | `null` |
| G-DIO-4 | Inventory kaynağı cevap vermiyor | `null`, `unavailable` |

### 3.5 `KPI-K8-YGT` — yönetim gelir tablosu (resmî değildir)

- **Kaynak [D]:** `AccountingTrialBalanceServiceV1` dönem için hesap ve para birimi başına borç/alacak toplamı verir;
  para birimlerini çevirmez ve netleştirmez; `accounting.journals.read` yetkisini kullanır; makbuzda `SourceVersion`
  içerik özeti vardır. Rapor merkezi bu kaynağa denetçi paketi için zaten bağlıdır (YOL-D13). Hesap → yönetim satırı
  eşlemesi **yoktur**.
- **Formül:** her yönetim satırı `Y` için `Y = Σ işaret(Y) × (alacak − borç)`, `Y`'ye eşlenen hesaplar üzerinden.
  İşaret **satır başınadır**, hesap başına değil: gelir ve net satırlarında `+1`, gider satırlarında `−1` (gider pozitif
  gösterilir). Bir hesabın satırı artırıp azaltması (ör. satış iadesi 610 net satışı azaltır) `alacak − borç` farkından
  kendiliğinden gelir; hesaba ayrıca işaret verilmez.
  Ara toplamlar (brüt kâr, faaliyet kârı, dönem sonucu) eşlemede tanımlanan satırların işaretli birleşimleridir.
  "Eşlenmemiş" satırının işareti `+1`'dir (`alacak − borç` olduğu gibi); dönem sonucuna eklenmez, ayrı gösterilir ve
  sonucu `partial` yapar. Rapor eşleme sürümünü ve
  mizan `SourceVersion`'ını taşır.
- **Eşleme = mali müşavir kararı.** Hesap → satır eşlemesi Ayarlar'da şirket bazında, sürümlü ve yapılandırılabilir
  tutulur; kodda hesap kodu yoktur. Yeni bir `OPEN-*` kimliğiyle işaretlenir [Ön; numarayı sicil sahibi verir].
  Mali müşavir teyidi (K-20) gelmeden rapor etkinleşmez.
- **Seçim S-Y1 (eşleme biçimi):** (a) hesap bazında açık eşleme; eşlenmemiş hesap "Eşlenmemiş" satırına düşer ve sonuç
  `partial` olur (öneri: yeni hesap sessizce bir satıra kaymaz); (b) hesap kodu öneki kuralı. Mizan satırı yalnız `AccountId` taşır,
  hesap kodu taşımaz; (b) hesap planından kod okuması ister.
- **Seçim S-Y2 (para birimi):** (a) yalnız fonksiyonel para birimi (TL) satırları toplanır; başka para birimi satırı
  ayrı listelenir ve sonuç `partial` olur (öneri); (b) çevrim kuru politikası seçilir.
- **Seçim S-Y3 (kapanış fişleri):** dönem sonu kapanış fişleri gelir-gider hesaplarını dönem kâr/zarar hesabına
  (690/692 benzeri) aktarıp sıfırlar. Yalnız bu **kapanış** kayıtları dışlanır. 7/A'daki **yansıtma** kayıtları
  dışlanmaz: faaliyet giderlerini (63x) ve finansman giderini (66x) onlar doldurur; üretim maliyetleri (710/720/730)
  önce stoğa (15x), oradan stok çıkışıyla SMM'ye (62x) gider. Yansıtma dışlanırsa giderler eksik çıkar. Yansıtma yalnız
  yıl sonunda yapılıyorsa aylık raporda 63x/66x boş görünür; yansıtma sıklığı mali müşavir teyidindedir. (a) kapanış fişleri ayırt edici bir alanla dışlanır (öneri; alan bugün mizan okumasında yoktur, eklenmesi
  gerekir); (b) rapor yalnız kapanış öncesi dönemler için verilir. Hizmet üretim maliyeti (740) stoğa uğramadan
  741 yansıtmasıyla 622'ye gider; bu kayıt da dışlanmaz. Hesap planının 7/A mı 7/B mi olduğu mali müşavir
  teyidindedir.
- **Seçim S-Y4 (defter tabanı):** resmî defter Mikro'dadır (DEC-FIN-001). (a) GöymenERP'nin kendi mizanı, Mikro
  mutabakatı yapılmış dönemler için; (b) Mikro mizanının içe alımı (OPEN-016, entegrasyon yok). Öneri (a), etiketle.

Örnek eşleme (yalnız sentetik golden içindir, **politika değildir**; TDHP benzeri önekler örnek olarak kullanıldı):
Net satış (`+1`) = 600, 610 · SMM (`−1`) = 620 · Faaliyet giderleri (`−1`) = 631, 632 · Finansman net (`+1`) = 642, 660.
Brüt kâr = Net satış − SMM; faaliyet kârı = brüt kâr − faaliyet giderleri; dönem sonucu = faaliyet kârı + finansman net.

| # | Girdi (Şirket-1, Ocak, TL; dönem hareketi) | Beklenen |
|---|---|---|
| G-YGT-1 | 600 alacak 500 000,00 · 610 borç 20 000,00 · 620 borç 380 000,00 · 631 borç 15 000,00 · 632 borç 45 000,00 · 642 alacak 3 000,00 · 660 borç 8 000,00 | Net satış **480 000,00** · SMM **380 000,00** · Brüt kâr **100 000,00** (**20,83 %**) · Faaliyet giderleri **60 000,00** · Faaliyet kârı **40 000,00** · Finansman net **−5 000,00** · Dönem sonucu **35 000,00** · `officialStatus = notOfficial` |
| G-YGT-2 | G-YGT-1 + eşlenmemiş 689 borç 1 000,00 | Satırlar değişmez; "Eşlenmemiş" **−1 000,00**; `partial` (S-Y1 a) |
| G-YGT-3 | G-YGT-1 + 600 alt hesabında EUR satırı | TL satırları değişmez; EUR satırı ayrı listelenir; `partial` (S-Y2 a) |
| G-YGT-4 | Eşleme sürümü yok (mali müşavir teyidi yok) | Rapor üretilmez: `unavailable`, neden "yönetim eşlemesi tanımlı değil" |
| G-YGT-5 | Accounting cevap vermiyor veya yetki düştü | `null`, `unavailable` |
| G-YGT-6 | Şirket-2 mizanı | Şirket-1 sonucu değişmez |

## 4. Onaydan sonra Codex için kabul listesi [Ön]

- **DI-09 (yeni, K-6):** Sales sahibi toplama portu, `ResolveLineMarginAsync` yolu üzerinden `SalesLineMarginCalculator` sonuçlarını (kesin marj, TL net satış,
  durum ve neden) satır başına verir; kısa kapatılan satırda kapanışta sevk edilen miktarı da verir (S-G2 c); KPI bunları toplar. Marj formülü, maliyet okuması veya kur çevrimi yeniden
  yazılmaz; G-K6-* satırları birim testi olur. Satır marj golden'ı (SAT-S12) değişmez.
- **DI-08 (mevcut paket, DSO/DPO/DIO):** Finance dönem fatura toplamı okuması (alacak/borç, para birimi başına; açılış
  kalemi, iade ve dekont ayrı); pay için mevcut `ReadAsOfAsync`, açılış kalemi işaretiyle (S-W8: ilk üç ay (b), sonra (a)). DIO için Inventory dönem sonu değer ve SMM toplama portları; OPEN-008
  seçilmeden DIO `not-connected` kalır.
- **DI-10 (yeni, K-8 gelir tablosu):** Ayarlar'da şirket bazlı, sürümlü hesap → yönetim satırı eşlemesi (seed yok, boş
  başlar); hesaplayıcı mevcut mizan servisini okur, eşleme ve mizan sürümünü sonuca yazar.
- Her FormulaId için başka şirket negatif testi, `unavailable` testi, para birimi karışmama testi ve `partial` testi.
- Yüzde ve gün sonucu iki ondalık `AwayFromZero`; ara değer yuvarlanmaz; yuvarlama kuralı tek yerde kalır.
- Bütün sonuçlar `aiDataClass = Confidential`; bulut rotası reddeder. K-8 sonuçları `officialStatus = notOfficial`
  taşır ve ekran metni Türkçe kaynak dosyasından gelir.
- Yeni izin, grant ve eşik bu paketlerle açılmaz (insan kapısı). FormulaId'ler `FORMUL_KATALOGU.csv`'ye, golden
  satırları `GOLDEN_TEST_SABLONU.csv` biçimine eklenir (Onaylayan: ChatGPT formül şeridi + Sinan; K-8 eşleme için
  ayrıca mali müşavir).

## 5. Sinan'ın seçimleri (14 Aralık 2026)

| Kod | Soru | Seçim (Sinan, 14 Aralık) |
|---|---|---|
| S-G1 | Brüt marjın tabanı: sipariş mi, fatura mı | İç onaylı sipariş satırı ("sipariş brüt marjı") |
| S-G2 | Dönem tarihi ve kısa kapatılan satır | İç onay günü; kısa kapatılan satır sevk edilen miktarla (c) |
| S-G3 | İadeler marja yansısın mı | v1'de hayır, raporda yazılı |
| S-G4 / S-G5 | Toplama yöntemi; net satışı 0 olan satır | Kesin toplam, bir kez yuvarla; dahil et |
| S-G6 | Rapor izni | Mevcut `sales.orders.margin.read` |
| S-G7 | Hizmet satırı | Mal brüt marjı dışında, `partial` yapmaz, sayısı yazılır |
| S-W1…S-W4 | DSO taban, yöntem, gün, para birimi | KDV dahil fatura; dönem sonu bakiye; takvim günü; para birimi başına |
| S-W8 | Açılış alacağı DSO'ya nasıl girsin | İlk üç ay paydan da çıkar, sonra paya girer; geçiş etiketlenir |
| S-W9 | İade/alacak dekontu ve avans | Paydadan iade ve alacak dekontu düşülür; avans paydan düşülmez |
| S-W5 / S-W6 | DPO paydası ve kapsamı | Borç faturaları KDV dahil; bütün borç kalemleri (a) |
| S-W7 | DIO kaynağı | **Seçilmedi**; OPEN-008 (stok değerleme) kararına bağlı. Öneri: Inventory operasyonel |
| S-Y1…S-Y4 | Gelir tablosu eşleme biçimi, para birimi, kapanış fişleri, defter tabanı | Hesap bazında eşleme; yalnız TL; yalnız kapanış kayıtları hariç (yansıtma dahil); GöymenERP mizanı + Mikro mutabakatı |

S-W7 dışındaki bütün seçimler önerilen seçenektir; S-G2'de kısa kapatma (c) seçildi (Issue #1189 yorum 7696935018). Golden onayı (ChatGPT
formül şeridi) gelene kadar FormulaId'ler **taslak** kalır. K-8 eşlemesi mali müşavir teyidi ister. Etkinleştirme ayrı
bir insan kararıdır.
