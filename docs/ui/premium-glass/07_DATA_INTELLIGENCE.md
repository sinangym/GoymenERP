# 07 — Data Intelligence: KPI kataloğu ve veri kaynağı denetimi

> **Araştırma belgesi — karar değildir.** KPI etkinleştirmesi EK-26 / KLN-D127 kapsamında ayrıca karar ister. Hiçbir formül, eşik veya rol burada seçilmez.
> Kaynak: `src/backend/**` uç nokta taraması (9 Aralık 2026). Rota adları kodda doğrulandı; yetki adları ilgili uç noktanın manifest'inden alınmıştır, uygulamaya geçmeden her biri yeniden kontrol edilir.

## 1. Kısa cevap: mevcut ERP verisi yeterli mi?

**Kısmen.** Data Intelligence vitrininin istediği KPI'ların yaklaşık **üçte biri bugün sunucuda hesaplanan bir uç noktadan** okunabilir (onaylar, açık sipariş tonajı, yaşlandırma, stok yaşlandırma, kritik stok, OTIF, satış kontrol merkezi, mizan). Ciro, brüt kâr, nakit akışı, bütçe, kur riski, hat/vardiya performansı, makine duruşu, ölü stok, satış hedefi, ülke/bölge, HRC fiyat trendi **yok** ya da yalnız tek kayıt düzeyinde var. Bunlar için önce **sunucu tarafı toplama (aggregate) okuma portu + `FormulaId`'li hesaplayıcı** gerekir (Codex şeridi, K3). Ekranda "varmış gibi" gösterilmez.

## 2. Bağlayıcı kurallar (özet)

| Kural | Kaynak |
|---|---|
| Sunucu kaynağı/formülü/yetkisi olmayan sayı veya rozet gösterilmez; KPI dekoratif değildir. | `docs/features/ERP-000K_SHELL_CONTRACT_v1.md:349-356` |
| Sahte/mock KPI yasağı sürer. | KLN-D127 (`SINAN_KARARLARI_2026-12-08_ACILIS_HAZIRLIK_EK2.md:30-33`), ERP-000K §11 |
| Ana sayfada **rol bazlı iş kartları gerçek, yetki filtreli sayılarla**; sayı sunucuda, sahip modülün okuma portundan; istemci tahmini yok. İş kartı sayısı EK-26 KPI'ı değildir. | KLN-D127 (`SINAN_KARARLARI_2026-12-08_ACILIS_HAZIRLIK_EK2.md:143`) |
| v1 KPI listesi: D-01 günlük sevk tonajı, D-03 açık sipariş tonajı, D-04 kantar istisna oranı, PR-01 hat verimliliği + kütle dengesi sapması, F-01 vadesi geçmiş alacak (SRC), M-01 bekleyen/hatalı kayıt (SRC). **Aktivasyon yok**; her KPI `FormulaId` ile hesaplayıcıda. | EK-26 / No 124 (`SINAN_KARARLARI_2026-10-21.md:216`) |
| Her KPI işlem zincirine iner (drill-down); özet şeridi 3–6 karar KPI'ı. | `GOYMEN_ERP_MASTER_RAPOR_V3.md:65,140,256` |
| Açık sipariş: toleransta eksik sevk açık sayılmaz; müşteri kabulü bekleyen ayrı gösterilir. | SAT-D130, SAT-D137 |
| Sayfalı listeleri tarayıcıda toplayıp KPI yapmak = istemci tahmini → **yasak**. | KLN-D127 yorumu |

## 3. KPI kataloğu

Durum: **VAR** = sunucu hesaplı uç nokta · **KISMİ** = kayıt/sayfa düzeyinde var, şirket toplamı yok · **SPEC** = kararla tanımlı, uç nokta yok · **YOK**.

### 3.1 Yönetim

| KPI | Durum | Kaynak (rota) | Yetki | Birim | Güncelleme | Drill-down |
|---|---|---|---|---|---|---|
| Bekleyen / geciken / sahipsiz onay, geciken görev | **VAR** | `GET /api/v1/work/exception-home` (`knownCount`, `hasMore`) | her kaynağın onay yetkisi; `Work:ExceptionHome` seçeneği | adet | sayfa girişinde (`staleTime 0`) | Onaylarım / iş kutusu |
| Sabah özeti sayıları | **VAR** | `GET /api/v1/work/morning-summary` (`Counts[{kind,count}]`, 204 = özet yok) | kaynak yetkileri | adet | günlük | ilgili kuyruk |
| Açık sipariş tonajı (EK-26 D-03) | **VAR** (gruplu) | `GET /api/v1/sales/reports/open-orders` | `sales.reports.read` | t / kg | istek anında | sipariş satırı |
| Satış istisnaları (faturalanmamış sevk vb.) | **VAR** | `GET /api/v1/sales/control-center` | satış izinleri | adet, yaş (gün) | istek anında | belge |
| Ciro / satış tutarı | KISMİ | `GET /api/v1/sales/invoices` (liste), dışa aktarım | `sales.invoices.read` | TL / döviz | — | fatura |
| Brüt kâr | **YOK** (satır açıklaması var) | `…/lines/{lineId}/margin-explanation` | `sales.orders.margin.read` (yalnız GM/Admin) | TL | — | — |
| Tahsilat / ödeme | KISMİ | `GET /api/v1/finance/manual-receipts`, `/manual-bank-payments` (liste) | finans okuma | TL | — | belge |
| Banka bakiyesi | KISMİ (HTTP yok) | `IFinanceTreasuryBalanceReadV1` yalnız AI aracında | `finance.treasury-balance.read` | TL / döviz | — | hesap |
| Vadesi geçen alacak (EK-26 F-01) | KISMİ | `GET /api/v1/reporting/reports/party-aging?direction=receivable` | `finance.open-items.read` + `.amount.read` | TL / döviz | istek anında | cari |
| Günlük sevk tonajı (EK-26 D-01) | SPEC | — (sevk listeleri var, tarih toplamı yok) | — | t | — | irsaliye |
| Üretim tonajı | KISMİ | `GET /api/v1/manufacturing/orders` (emir bazında) | `manufacturing.orders.read` | kg | — | emir |
| Stok değeri | KISMİ | ortalama maliyet portu; şirket toplamı yok | `inventory.average-cost.read` | TL | — | etiket |

### 3.2 Finans

| KPI | Durum | Kaynak | Not |
|---|---|---|---|
| Alacak/borç yaşlandırma (notDue, 0-30, 31-60, 61-90, 90+, bilinmiyor) | **VAR** | `GET /api/v1/reporting/reports/party-aging?asOf&direction=receivable\|payable` | Satır = cari × para birimi; şirket toplamı sunucuda yok |
| Cari risk / kredi limiti / teminat kullanımı | **VAR** (hesap bazında) | `GET /api/v1/finance/party-credit-panel/parties/{p}/accounts/{a}`, `/finance/credit-limits`, `/finance/customer-instruments/risk` | Portföy özeti yok |
| Cari bakiyeleri | **VAR** (liste) | `GET /api/v1/finance/party-accounts`, `/party-balance`, `/party-ledger` | |
| Muhasebe kayıt istisnaları (EK-26 M-01) | KISMİ | `GET /api/v1/accounting/posting-queues` | Finance STOP kapsamında |
| Mizan | **VAR** | `GET /api/v1/accounting/trial-balance` | |
| Kurlar | **VAR** | `GET /api/v1/settings/exchange-rates` | Kur **riski** yok |
| Nakit akışı, ödeme takvimi, bütçe-gerçekleşen, finansman maliyeti, işletme sermayesi, kur riski | **YOK** | — | Yeni okuma portu + karar |

### 3.3 Üretim

| KPI | Durum | Kaynak | Not |
|---|---|---|---|
| Hat verimliliği + kütle dengesi (EK-26 PR-01) | KISMİ | `GET /api/v1/manufacturing/orders/{id}/mass-balance` (+`/explanation`) | Emir bazında; hat/vardiya toplamı ve `FormulaId` yok |
| Girdiden fazla çıktı kapanışları | **VAR** | `GET /api/v1/manufacturing/reports/output-above-input-closures` | |
| Üretim maliyeti | KISMİ | `…/orders/{id}/production-cost`, `-usd`, `/cost-trace` | Emir bazında |
| Fire/hurda | KISMİ | `GET /api/v1/manufacturing/scrap-prices`; etiket bazlı hurda | Oran yok |
| Kapasite | KISMİ | `GET /api/v1/settings/work-center-capacities`, plan kuyruğu | Kullanım oranı yok |
| Makine duruşu, vardiya performansı | **YOK** | — | Duruş modeli kodda yok |
| Termin performansı | KISMİ | satış OTIF var; üretim OTIF yok | |

### 3.4 Stok

| KPI | Durum | Kaynak | Not |
|---|---|---|---|
| Stok pozisyonu (hammadde/mamul, ürün/etiket/ebat filtreli) | KISMİ | `GET /api/v1/inventory/positions` | Sayfalı, toplam yok, değerleme yok |
| Kritik stok / tarihli eksik uyarısı | **VAR** | `GET /api/v1/inventory/shortage-warnings?onlyWarnings=true` | KLN-D42 (minimum stok yerine) |
| Stok yaşlandırma (kg, kova) | **VAR** (sayfa toplamı) | `GET /api/v1/reporting/reports/stock-aging?asOf` | `bucketKg:*` sayfa bazında |
| Eksi stok denemeleri | **VAR** | `GET /api/v1/inventory/negative-stock-attempts` | |
| Etiket izi / geri çağırma | **VAR** | `GET /api/v1/inventory/labels/{id}/trace`, `reporting/reports/recall` | |
| Stok değeri, devir hızı, ölü stok | **YOK** | — | 90+ yaş kovası geçici gösterge olabilir (karar gerekir) |

### 3.5 Satış ve ihracat

| KPI | Durum | Kaynak |
|---|---|---|
| OTIF % | **VAR** (sayfa bazında) | `GET /api/v1/reporting/reports/otif?from&to` |
| Kaybedilen teklifler | **VAR** | `GET /api/v1/sales/reports/lost-opportunities` |
| Teklif sayıları | KISMİ | `GET /api/v1/sales/quotes` |
| Fiyat sapması | SPEC (`NoSource`) | `GET /api/v1/sales/reports/price-variance` |
| Müşteri/ürün/ülke/bölge kırılımı, satış hedefi, müşteri kârlılığı, ton başına kâr, ödeme performansı | **YOK** | Hedef ve ülke modeli kodda yok |

### 3.6 Satın alma

| KPI | Durum | Kaynak |
|---|---|---|
| Alış siparişleri, tutarlar, kur | KISMİ | `GET /api/v1/purchasing/orders`, `/{id}/totals`, `/{id}/exchange-rate` |
| Alış faturaları | KISMİ | `GET /api/v1/purchasing/invoices` |
| Hammadde ihtiyacı / gelecek arz | KISMİ | shortage-warnings (satın alma arz tarihleri), `/purchasing/requests` |
| HRC alış fiyat trendi, tedarikçi karşılaştırması, teslimat gecikmesi | **YOK** | Fiyat geçmişi modeli yok |

### 3.7 Raporlama modülü

Kapalı katalog: `stock-aging`, `otif`, `recall`, `intercompany`, `party-aging` (`ReportingCatalogV1.cs:55-146`); CSV/XLSX dışa aktarım; denetçi paketi (mizan dahil). Genel analitik/toplama uç noktası yok; `summary` dizileri sayfa bazındadır.

## 4. Bugün kurulabilecek ilk Data Intelligence kartları (gerçek veri)

1. Onay/görev istisnaları — `work/exception-home` (KLN-D127 iş kartının doğal kaynağı)
2. Sabah özeti — `work/morning-summary`
3. Açık sipariş tonajı (müşteri × ürün) — `sales/reports/open-orders`
4. Müşteri kabulü bekleyen miktar — aynı uç nokta
5. Satış kontrol merkezi istisnaları (önem derecesine göre) — `sales/control-center`
6. Alacak yaşlandırma kovaları — `reporting/reports/party-aging` (cari bazında tablo; şirket toplamı için sunucu toplamı gerekir)
7. Borç yaşlandırma — aynı, `direction=payable`
8. Stok yaşlandırma (kg) — `reporting/reports/stock-aging`
9. Kritik stok listesi — `inventory/shortage-warnings`
10. OTIF — `reporting/reports/otif` (dönem toplamı için sunucu toplamı gerekir)
11. Kaybedilen teklif nedenleri — `sales/reports/lost-opportunities`
12. Kayıt istisnaları (M-01, Finance STOP) — `accounting/posting-queues`

**Uyarı:** 6, 8 ve 10'da "şirket geneli tek rakam" göstermek için sunucu tarafı toplam gerekir; bugün yalnız sayfa/satır gösterilebilir. Bu kartlar ilk aşamada **tablo + mini dağılım** olarak tasarlanır, büyük tek rakam olarak değil.

## 5. Backend'den istenecek toplama portları (Codex şeridi, her biri ayrı karar/K3)

| Öncelik | Port | Neden |
|---|---|---|
| P1 | Günlük sevk tonajı (EK-26 D-01) — `FormulaId` | Yönetici ekranının birinci KPI'ı; kararı var, uç noktası yok |
| P1 | Açık sipariş tonajı **şirket toplamı** (D-03) | Bugün yalnız gruplu |
| P1 | Vadesi geçen alacak **şirket toplamı** (F-01) | Finance STOP kalkınca |
| P2 | Hat verimliliği / kütle dengesi toplamı (PR-01) | Üretim panosu |
| P2 | Banka/kasa bakiyesi HTTP okuması | Bugün yalnız AI aracında |
| P2 | Kantar istisna oranı (D-04) | Operasyon nabzı |
| P3 | Ciro/brüt kâr dönem toplamı, ton başına kâr | Margin yetkisi dar (GM/Admin) |
| P3 | HRC fiyat geçmişi / tedarikçi karşılaştırması | Fiyat geçmişi modeli yok |
| P3 | Nakit akışı / ödeme takvimi | Yeni model |

## 6. Görselleştirme kuralları

- Her kartta: başlık, değer + birim, karşılaştırma bağlamı (dönem), kaynak ve "son güncelleme" zamanı, drill-down bağlantısı, yetkisiz/boş/eski durum.
- Para ve miktar ayrı kartlar; para birimleri dönüştürülmeden toplanmaz (kaybedilen teklif kendi para biriminde).
- Grafik türü veri şekline göre: zaman serisi → çizgi/alan; kova dağılımı → yığılmış yatay çubuk; karşılaştırma → çubuk; oran → tek değer + hedef çizgisi (hedef kararı yoksa çizgi yok).
- Her grafiğin "tablo olarak gör" alternatifi ve özet cümlesi vardır.
- Grafik kütüphanesi rota bazlı tembel yüklenir (bkz. `08_YENIDEN_KULLANIM_MATRISI.md`).
- Design Lab'da yalnız **sentetik** veri kullanılır ve ekranda "Sentetik demo verisi" etiketi görünür.
