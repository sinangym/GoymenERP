# 06 — Ortak deterministik KPI ve analitik servisi + Codex iş paketleri

> **Güncelleme (9 Aralık 2026):** güncel plan `18_ORTAK_DATA_INTELLIGENCE_PLANI.md`'dir (U-11); bu belge kayıt olarak kalır.
>
> **Durum: ÖNERİ.** EK-26 KPI v1 (`SINAN_KARARLARI_2026-10-21.md:216`) **SPEC, aktivasyon yok** [D]. Bu doküman
> EK-26 ve İP-21 ile birleşir; yeni KPI politikası, eşik veya FormulaId **seçmez**. FormulaId adları aşağıda
> yalnız öneri yer tutucusudur; onay ChatGPT formül golden şeridi + kullanıcı kararıdır.

## 1. İlke: aynı sayı tek yerden

Dashboard, rapor, uyarı (YOL-D70), e-posta/zamanlanmış rapor (No 128) ve AI cevabı **aynı** KPI çağrısını kullanır.
Ekranda, raporda veya AI katmanında yeniden hesap yasak (AGENTS.md "Fiyat/formül/toleransı ekran içinde yeniden yazma").
Bugün aynı toplam üç farklı yoldan üretilebilir [D]: sayfalı rapor uç noktası (ör. `sales/reports/open-orders`), AI okuma aracı
(ör. `logistics.pending-shipments.v1`), ön yüzde sayfa toplamı. Lab'daki stok tablosu bu riski gösterir: alt bilgi
"görünür satır toplamı — şirket toplamı değildir" der.

**Sayfalı sonuç şirket toplamı olarak gösterilmez.** Şirket toplamı yalnız KPI servisinin sunucu tarafı toplamasıdır.

## 2. Sözleşme (her KPI için zorunlu alanlar)

| Alan | Anlam |
|---|---|
| `kpiId` + `formulaId` + `formulaVersion` | Hesaplayıcıdaki deterministik formül (golden testli) |
| `sourceService` | Sahip modülün okuma portu (modül başka modül tablosuna yazmaz/okumaz; port üzerinden) |
| `permission` | Kaynak verinin mevcut okuma izni; yeni izin adı gerekiyorsa kayıt edilir, **grant insan kapısıdır** |
| `companyScope` | `CompanyId` sunucuda zorunlu filtre; konsolide görünüm ayrı formül (FNS-D133) |
| `unit` | `kg`/`t`/`adet`/`%`/`gün` — `Quantity`/`Unit` değer nesnesi |
| `currency` | Tutar KPI'larında para birimi; çoklu para biriminde para birimi başına ayrı değer + bilgi amaçlı TL toplamı (FNS-D163) |
| `asOf` | Veri tarihi/saati (iş günü `BusinessDate`); bayat veri durumu UI'da |
| `drillDown` | Kaynak listeye filtreli bağlantı (aynı filtre parametreleri) |
| `completeness` | `tam` / `kısmi` (ör. bir modül kapalı) / `yok`; "yok sıfır değildir" |
| `aiDataClass` | AI-D64: tutar veya isim içeren KPI `Confidential` → bulut rotasına girmez; AI yalnız sayaç/oran/tarih KPI'larını alabilir |

## 3. KPI kataloğu v1 (EK-26 + İP-21/YOL-D71)

| Ekran | KPI | Kaynak (mevcut) [D] | Formül özeti (öneri) | FormulaId (yer tutucu) | Birim | AI sınıfı |
|---|---|---|---|---|---|---|
| D-01 | Günlük sevk tonajı | Logistics sevk kayıtları (port gerekir) | Σ iş günü onaylı sevk net kg | `KPI-D01-SHIP-T` | t | Internal |
| D-03 | Açık sipariş tonajı | Sales API-41 open orders ("KPI No 124", `SalesReportContractsV1.cs:13-14`) | Σ açık satır kalan kg | `KPI-D03-OPENORD-T` | t | Internal |
| D-04 | Kantar istisna oranı | Logistics/kantar | istisnalı tartım ÷ tüm tartım | `KPI-D04-WB-EXC` | % | Internal |
| PR-01 | Hat verimi + kütle dengesi sapması | Manufacturing (`manufacturing.reports.read`) | gerçek kg ÷ plan kg; (girdi − çıktı − fire) ÷ girdi | `KPI-PR01-EFF`, `KPI-PR01-MASSBAL` | % | Internal |
| F-01 | Vadesi geçen alacak (SRC) | Reporting party-aging (cari bazında) | Σ vadesi geçmiş açık kalem, para birimi başına | `KPI-F01-OVERDUE` | para | **Confidential** |
| M-01 | Bekleyen/hatalı kayıt sayısı (SRC) | Accounting posting queues | sayım | `KPI-M01-PENDING` | adet | Internal |
| İP-21 | Ciro/tahsilat ayrımı, nakit riski (YOL-D71) | Finance + Sales | tanım bekliyor | — | para | Confidential |
| Öneri | DSO / ort. tahsilat gecikmesi | party-aging + tahsilat | 04 §4 formülleri | — | gün | Internal |
| Öneri | OTIF | Reporting `otif` (sayfa bazında) | zamanında ve tam satır ÷ tüm satır | — | % | Internal |

Lab yönetici ekranındaki her kart bu tablodaki kaynak durumunu (uç nokta var / toplama portu gerekli / kararla tanımlı) gösterir.

## 4. Codex iş paketleri (backend) [Ön]

| Paket | Kapsam | Sınıf | Bağımlılık | Kabul |
|---|---|---|---|---|
| **DI-01** KPI hesaplayıcı çekirdeği | `Kpi` modülü değil, Reporting içinde `IKpiCalculatorV1` + sözleşme (§2) + FormulaId kaydı; şirket filtresi; `asOf`; tamlık; denetim yok (salt okuma) | K3 (formül + cross-module contract) | EK-26 FormulaId onayı | Golden testler, CompanyId testi, OpenAPI sözleşmesi, sayfalama yok |
| **DI-02** Sahip modül toplama portları | Logistics (D-01, D-04), Sales (D-03), Manufacturing (PR-01), Finance (F-01), Accounting (M-01) için sunucu tarafı toplama okuma portları | K3 (cross-module) | DI-01 | Gerçek SQL testi; port başına izin testi |
| **DI-03** KPI uç noktaları | `GET /api/v1/kpis/{kpiId}` + toplu okuma; drill-down filtre eşleşmesi; problem kodları | K2 | DI-01/02 | OpenAPI regenerate, contract test |
| **DI-04** AI aracı | `kpi.read.v1` okuma aracı = DI-03'ün aynısı; `aiDataClass` ile Confidential KPI bulut rotasında reddedilir (02 §3) | K3 (AI egress) | DI-03, AI-1 | AI-D64 test maddeleri (07) |
| **DI-05** Zamanlanmış KPI anlık görüntüsü | No 128 (D-01/D-03/D-04 dışa aktarım), No 143 alıcının kendi izni | K2 | DI-03 | İzin testi |
| **AI-1** AI-D64 tek kural | 02 §3: tek yerel denetim, ana veri sözlüğü, sayı-kelime ayrıştırıcı, araç sonucu alan allowlist'i, `personal_data_detected` neden kodu | K3 (güvenlik) | — | 02 §4 matrisi + eval kategorisi |
| **AI-2** Eval koşucusu eksikleri | `expected_tool_call` puanlama, gecikme/token yakalama, AI-D64 ret metriği (07) | K2 | AI-1 | Rapor çıktısı |
| **AI-3** Test ağı taşıması | HttpClient taşıma (yalnız test ortamı, seçenek C), egress politika kaynağı, harici cevaplayıcı | K3 | Ağ seçeneği kararı (11) | Canlıda `NoEgress` kalır |

Claude şeridi (frontend): DI-03 tüketen generated-client, KPI kartı bileşeni (Lab'daki tasarım; tema kararı sonrası), drill-down, bayat/kısmi/yok durumları (`frontend-screen-states` skill).
