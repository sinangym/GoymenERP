# 18 — Ortak Data Intelligence servis planı ve Codex iş paketleri (A6, U-11)

> **Durum: plan / öneri. Uygulama başlamadı.** Sinan 9 Aralık 2026 (U-11) şunu istedi: dashboard, yönetim raporları
> ve AI asistanı aynı deterministik hesaplama servislerinden beslensin; İP-21, EK-26 ve AI araç kataloğuyla uyumlu bir
> ortak servis planı hazırlansın; Codex'e verilecek backend paketleri yazılsın, henüz uygulanmasın.
> Bu belge `06_ORTAK_KPI_SERVISI_VE_CODEX_PAKETLERI.md`'yi genişletir ve onun yerine geçer.
>
> Bu belge yeni KPI politikası, eşik, tolerans, rol veya FormulaId **seçmez**. FormulaId adları yer tutucudur; onay
> ChatGPT formül golden şeridi ile kullanıcı kararıdır (rapor 12, D-17).
>
> Etiketler: **[D]** depoda doğrulandı · **[Ç]** çıkarım · **[Ön]** öneri.

## 1. Bugünkü durum [D]

| Konu | Bulgu | Kaynak |
|---|---|---|
| Rapor merkezi ilkesi | Hesap backend'de, rapor merkezi sayı saklamaz ve başka modülün tablosunu okumaz; her rapor sahip modülün okuma portuna bağlanır | `src/backend/Modules/Reporting/README.md` |
| Mevcut raporlar | `stock-aging`, `recall`, `party-aging`, `otif`, `intercompany` | aynı |
| Dışa aktarım | `POST /api/v1/reporting/reports/{id}/exports`. CSV/XLSX, en çok 5000 satır/sayfa. Aynı transaction'da `ExportRecords` + audit olayı yazılır. Formül enjeksiyonu engellenir | aynı, "Dışa aktarım" |
| Kayıtlı görünüm | Kişisel, rapor başına en çok 50. Idempotency, beklenen sürüm, audit; silme yok | aynı, "Kayıtlı görünüm" |
| KPI hesaplayıcı | **Yok.** `IKpi*` / `KpiCalculator` araması boş çıktı | `grep -rn "IKpi\|KpiCalculator" src/backend` |
| EK-26 | KPI v1: D-01, D-03, D-04, PR-01, F-01 (SRC), M-01 (SRC). "Her KPI `FormulaId` ile calculator'da, sahip modülün okuma portundan"; **aktivasyon yok**, durum SPEC | `SINAN_KARARLARI_2026-10-21.md:216` |
| İP-21 | Dışa aktarım ve kayıtlı görünüm, Raporlar menü grubu, dört proaktif uyarı ailesi, yönetim görünümleri (ciro/tahsilat, nakit riski), tarihli pozisyon. YOL-D69–D71, K2/K3 | `docs/delivery/KAPANIS_PLANI_v1.md:56` |
| AI araç kataloğu | 33 araç, hepsi READ. Dağılım: 25 Internal, 8 Confidential. Araçlar sahip modül okuma servislerini çağırıyor ve çoğu **sayfalı liste** döndürüyor (`scanLimit`) | `contracts/ai/tool-catalog-v1.json` |

**Ana risk [Ç].** Bugün aynı "toplam" sorusu üç farklı yoldan cevaplanabilir:

1. sayfalı rapor uç noktası,
2. sayfalı AI aracı,
3. ön yüzde görünen satırların toplamı.

AI'nın sayfalı bir listeyi toplayıp "şirket toplamı" diye sunması, AGENTS.md'deki "formül/UI/rapor aynı backend
calculator'ı kullanır" ilkesini bozar. Lab'daki stok ekranı bu nedenle "görünür satır toplamı — şirket toplamı
değildir" uyarısını gösteriyor.

## 2. Hedef mimari [Ön]

```
 sahip modüller (Sales, Logistics, Manufacturing, Finance, Accounting, Inventory, Purchasing)
   └─ toplama okuma portları  I<Modül>AggregateReadPortV1   (CompanyId sunucuda; izin sahip modülde)
          │
 Reporting modülü (yeni modül yok)
   ├─ IKpiCalculatorV1  ── FormulaId kaydı + sürüm + golden test
   ├─ IReportingServiceV1 (mevcut raporlar)
   └─ KPI sonuç sözleşmesi (§3)
          │
   ┌──────┼──────────────┬──────────────────┬──────────────────┐
 REST KPI uçları   Rapor/dışa aktarım   Zamanlanmış özet     AI aracı kpi.read.v1
 (dashboard)       (mevcut, audit'li)   (No 128 / No 143)    (aynı calculator;
                                                              aiDataClass kapısı)
```

İlkeler:

- **Tek hesap yeri.** Dashboard, rapor, dışa aktarım, uyarı ve AI aynı `IKpiCalculatorV1` çağrısını kullanır.
  Ekranda, raporda ve AI katmanında yeniden hesap yapılmaz.
- **Reporting'in içinde kalır.** Ayrı bir "Kpi" modülü açılmaz. Rapor merkezinin mevcut kuralı geçerlidir: sayı
  saklamaz, başka modül tablosunu okumaz.
- **Sayfalı sonuç toplam değildir.** Şirket toplamı yalnız sahip modülün sunucu tarafı toplamasıyla üretilir. AI
  sayfalı liste araçlarından toplam üretmez; toplam soruları `kpi.read.v1`'e gider (§5).
- **"Yok" sıfır değildir.** Sonuçta `completeness` alanı tam / kısmi / yok değerlerinden birini taşır.
- **AI-D64.** Tutar veya isim içeren KPI `Confidential` sınıfındadır ve bulut rotasına girmez. AI yalnız
  Internal KPI'ları alabilir: sayaç, tonaj, tarih ve tutardan türemeyen oranlar. Tutardan türeyen oran/gün KPI'ları
  (DSO, marj %, sapma %) için öneri Confidential'dır (`17` S5; karar Sinan'da).
- **Muhasebe 1. yılda Mikro'da (DEC-INT-001).** M-01 yalnız GöymenERP'deki aktarım kuyruğunu sayar. Defter KPI'ı
  üretilmez.

## 3. KPI sonuç sözleşmesi (her KPI için zorunlu) [Ön]

| Alan | Anlam |
|---|---|
| `kpiId`, `formulaId`, `formulaVersion` | Deterministik formül (golden testli) |
| `value` | `Quantity`, `Money` (para birimi başına) veya `Ratio` değer nesnesi; birim zorunlu |
| `perCurrency[]` | Tutar KPI'larında para birimi başına değer. Para birimleri çevrilmez ve toplanmaz (YOL-D30 ile aynı) |
| `asOf` | Veri anı (`BusinessDate` + saat, Europe/Istanbul). Bayatlık UI'da gösterilir |
| `companyScope` | Sunucuda zorunlu `CompanyId`. Konsolide görünüm ayrı formüldür |
| `completeness` | `complete` · `partial` (bir kaynak 503 veya `not-connected`) · `unavailable` |
| `drillDown` | Kaynak rapor veya listeye aynı filtre parametreleriyle bağlantı |
| `requiredPermissions` | Kaynak okuma izinleri. Yeni izin adı kayıt edilir, **grant insan kapısıdır** |
| `aiDataClass` | `Internal` / `Confidential` (katalogdaki sınıflandırmayla aynı) |
| `sourcePorts[]` | Hangi sahip modül portları kullanıldı (denetim ve açıklama için) |

## 4. Eşleştirme: EK-26 + İP-21 → ortak servis → tüketiciler

| Gösterge / ihtiyaç | Karar | Sahip port (gerekli) | FormulaId (yer tutucu) | Dashboard | Rapor/dışa aktarım | AI | Sınıf |
|---|---|---|---|---|---|---|---|
| Günlük sevk tonajı | EK-26 D-01 | Logistics `ILogisticsShipmentAggregateReadPortV1` (yeni) | `KPI-D01-SHIP-T` | D-01 kartı | No 128 özeti | `kpi.read.v1` | Internal |
| Açık sipariş tonajı | EK-26 D-03 | Sales; mevcut open-orders raporu sayfalı ("KPI No 124") → toplama portu | `KPI-D03-OPENORD-T` | D-03 | No 128 | `kpi.read.v1` | Internal |
| Kantar istisna oranı | EK-26 D-04 | Logistics/kantar toplama portu | `KPI-D04-WB-EXC` | D-04 | No 128 | `kpi.read.v1` | Internal |
| Hat verimi + kütle dengesi sapması | EK-26 PR-01 | Manufacturing toplama portu (`manufacturing.reports.read`) | `KPI-PR01-EFF`, `KPI-PR01-MASSBAL` | PR-01 | rapor | `kpi.read.v1` | Internal |
| Vadesi geçmiş alacak (SRC) | EK-26 F-01 | Finance (party-aging ile aynı port, toplu) | `KPI-F01-OVERDUE` | F-01 | `party-aging` (mevcut) | bulut reddi; AI-D63 nedeniyle şirket içi model yok, v1'de AI erişimi yok (No 128) | Confidential |
| Bekleyen/hatalı kayıt (SRC) | EK-26 M-01 | Accounting `GetPostingQueuesAsync` (mevcut; AI aracı `accounting.posting-queues.v1` var) | `KPI-M01-PENDING` | M-01 | rapor | mevcut araç → KPI'ya bağlanır | Internal |
| Ciro / tahsilat ayrımı | İP-21 (YOL-D71) | Sales fatura + Finance tahsilat toplamaları | tanım bekliyor (D-15) | Yönetim | rapor | Confidential: bulut yok | Confidential |
| Nakit riski | İP-21 (YOL-D71) | Finance (vade + portföy + hazine) | tanım bekliyor (D-15; FNS-D135 canlı sonrası) | Yönetim | rapor | Confidential | Confidential |
| Proaktif uyarılar (4 aile) | İP-21 / YOL-D70 | aynı KPI'lar + eşik (OPEN: eşikler tahminle seçilmez) | — | uyarı kartı | e-posta özeti | açıklama | sınıfa göre |
| Tarihli pozisyon (WP14/P4) | İP-21 | Inventory/Finance `ReadAsOfAsync` (tarihli sahip kanıtı) | — | rapor | rapor | — | sınıfa göre |
| OTIF | YOL-D29 (rapor var) | mevcut `otif` raporu, KPI olarak toplu | `KPI-OTIF-30D` (öneri) | yönetim | `otif` | `kpi.read.v1` | Internal |
| DSO / tahsilat gecikmesi | öneri (17 katalog) | party-aging + tahsilat | — (D-15) | finans | rapor | sınıf açık (`17` S5) | **Confidential önerisi** (`17` S5: tutardan türeyen oran/gün AI-D64 kapsamında kalsın; karar Sinan'da) |

AI araç kataloğu ile ilişki [D/Ç]:

- **Mevcut 33 aracın hepsi kalır.** Bunlar satır ve durum soruları içindir ("şu sipariş nerede?").
- **Yeni araç `kpi.read.v1`.** Toplam ve oran sorularının tek yoludur. Katalogda `dataClass` alanı KPI'nın
  `aiDataClass`'ından türetilir. Confidential KPI bulut rotasında reddedilir; ret kodu adları (ör. `personal_data_detected`,
  `confidential_blocked`) **öneridir**, bugün kodda yok [Ön].
- **Açıklama kalıpları için yeni araç yok.** 17 numaralı uzmanlık kataloğundaki kalıplar ("DSO neden yükseldi"
  gibi) AiKnowledge kaydı olarak eklenir; sayılar yine yalnız `kpi.read.v1`'den gelir.

## 5. Codex iş paketleri [Ön] — uygulanmadı

| Paket | Kapsam | K | Bağımlılık | Kabul kanıtı |
|---|---|---|---|---|
| **DI-00** Karar ön koşulu | FormulaId listesi + golden örnekler (ChatGPT şeridi), D-17 kullanıcı onayı | — | — | Onaylı FormulaId tablosu |
| **DI-01** `IKpiCalculatorV1` çekirdeği | Reporting içinde. FormulaId kaydı, §3 sözleşmesi, şirket filtresi, `asOf`, `completeness`, salt okuma | K3 (formül + cross-module contract) | DI-00 | Golden testler, CompanyId negatif testi, OpenAPI |
| **DI-02** Sahip modül toplama portları | Logistics (D-01, D-04), Sales (D-03), Manufacturing (PR-01), Finance (F-01), Accounting (M-01). Her port sahip modülde, izni sahip modülde, sunucu tarafı toplama | K3 (cross-module) | DI-01 | Gerçek SQL testi, port başına izin testi, `relational_inventory` kaydı |
| **DI-03** KPI uçları | `GET /api/v1/reporting/kpis/{kpiId}`, toplu okuma, drill-down eşleşmesi, problem kodları (403/503/`not-connected`) | K2 | DI-01/02 | OpenAPI regenerate, contract test |
| **DI-04** AI aracı `kpi.read.v1` | DI-03 ile aynı servis; katalog kaydı, `fieldAllowlist`, `aiDataClass` kapısı | K3 (AI egress) | DI-03, AI-1 | AI-D64 eval maddeleri (19 spec) |
| **DI-05** Zamanlanmış KPI özeti | No 128 (D-01/D-03/D-04 dışa aktarım), No 143 (alıcının kendi izni). Mevcut export audit hattını kullanır | K2 | DI-03 | İzin testi, audit kaydı |
| **DI-06** Proaktif uyarı kaynağı | İP-21'in dört ailesi için KPI'dan türetilen deterministik kural girdisi. Eşik değerleri OPEN, yapılandırılabilir | K2 | DI-03 + eşik kararı | Eşik yokken uyarı üretmeme testi |
| **DI-07** Tarihli KPI | `ReadAsOfAsync` olan kaynaklarda `asOf` parametresi; olmayanlarda `not-connected` | K3 | DI-02 | Bugünkü değeri geçmiş tarih diye göstermeme testi |
| **DI-08** Yönetim görünümü KPI'ları | Ciro/tahsilat, nakit riski, DSO/DIO/DPO | K3 | D-15 kararı, FNS-D135 sırası | Golden + Confidential testleri |
| **AI-1** AI-D64 tek kural | Yerel denetim, ana veri sözlüğü, araç sonucu alan allowlist'i (rapor 02 §3) | K3 | — | 02 §4 matrisi |

**Sıra:** önce DI-00, sonra DI-01 → DI-02 → DI-03, ardından paralel olarak DI-04, DI-05 ve DI-06; en son DI-07 ve DI-08.
Canlıya geçiş (1 Ocak 2027) öncesinde başlatılması **önerilmez** [Ön]. UAT 21–30 Aralık ve kod dondurma dönemiyle
çakışır; başlangıç Sinan kararıdır.

## 6. Claude (frontend) paketleri [Ön]

| Paket | Kapsam | Bağımlılık |
|---|---|---|
| FE-DI-1 | DI-03'ü tüketen generated-client ve sıkı decoder (`frontend-screen-states`) | DI-03 |
| FE-DI-2 | KPI kartı bileşeni: değer, birim, `asOf`, completeness rozeti, drill-down, kaynak çipi. Görsel dil Lab sonucuna ve UI kararına bağlı; o zamana kadar mevcut `UI_DESIGN_SYSTEM.md` | FE-DI-1 |
| FE-DI-3 | D-01/D-03/D-04/PR-01/F-01/M-01 ekran yerleşimleri | FE-DI-2 + EK-26 aktivasyonu |
| FE-DI-4 | Kayıtlı görünüm ve dışa aktarım UI'ının operasyon listelerine yayılması (İP-21) | mevcut Reporting uçları |

## 7. Açık noktalar

- **D-17:** EK-26 FormulaId'leri ve aktivasyon (öneri: DI-00 ile onay, flag arkasında).
- **D-15:** ciro/tahsilat, nakit riski ve DSO/DIO/DPO tanımları (öneri: madde madde, defter dışı olanlar önce).
- **Eşikler:** proaktif uyarı eşikleri OPEN kalır. Yapılandırılabilir; tahminle seçilmez.
- **Yeni izin adları:** `reporting.kpis.read` gibi bir ad gerekiyorsa kayıt edilir; grant insan kapısıdır.
