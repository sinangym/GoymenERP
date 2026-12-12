# 04 — Claude for Small Business eklentisi: analiz (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir**. Kurulum yapılmadı, kod çalıştırılmadı.
> **[D]** Doğrulanmış · **[Ç]** Çıkarım · **[Ö]** Öneri.

## 1. Kimlik

| Alan | Değer | Tür |
|---|---|---|
| Depo | https://github.com/anthropics/knowledge-work-plugins/tree/main/small-business | [D] |
| Geliştirici | Anthropic (resmî; "Claude for Small Business launch (#1144)" 15 Eyl 2026) | [D] |
| Okunan commit | depo HEAD `ac1fedc8…` (8 Ara 2026); klasörde son değişiklik `ab9dd48` (30 Kas 2026) | [D] |
| Sürüm | `plugin.json` → `small-business` **1.35.3** (README: "Current version: 1.35.3 — 2026-11-30") | [D] |
| Lisans | Klasörde ayrı LICENSE yok → kök **Apache-2.0** geçerli [Ç] | [D]/[Ç] |
| Ürün sayfası | https://claude.com/plugins/small-business ("43 workflows", "37 partner connectors") | [D] |
| Academy kurulum rehberi | https://academy.claude.com/tutorials/how-to-install-the-claude-for-small-business-plugin — **erişilemedi** (oturum ağı) | — |

**Kurulum komutları güncel mi?** Evet [D]:

```
claude plugin marketplace add anthropics/knowledge-work-plugins
claude plugin install small-business@knowledge-work-plugins
```

Cowork: claude.ai → Customize → Plugins → Add, veya claude.com sayfasındaki "Install in Cowork". README: "Say 'get me
started'" → `smb-onboard` (15 dk kurulum, işletme bağlamını Cowork belleğine yazar: Country, Currency, FY end).

## 2. Gerçek envanter [D]

- **44 skill** (router dahil; README "44 skills … plus a router" ve klasör sayısı aynı). claude.com "43 workflows" =
  44 − `smb-router` [Ç]. Daha önce görülen "15 temel skill" ifadesinin kaynağı bulunamadı.
- **0 komut dosyası** — eski komutlar skill'e taşındı; çağrı `/small-business:<ad>`.
- **11 zincir skill** (diğer skill'leri sırayla çağıran iş akışları): monday-brief, report-pack, close-month,
  pay-the-bills, plan-payroll, restock, tax-prep, call-list, grow-pipeline, marketing-monday, reactivate.
- **Hesaplama kodu yok.** Bütün skill'lerde `allowed-tools: Read, WebFetch` (build-connector + ToolSearch); Bash/script
  yok. Formüller Markdown metni, modeli uygular. XLSX/DOCX/PDF çıktısı Anthropic'in ayrı `xlsx`/`docx`/`pdf`
  skill'lerine dayanır.
- **`.mcp.json`: 35 HTTP MCP sunucusu**: airwallex, apollo-io, atlassian, canva, clay, docusign, **emergent**, expensify,
  gmail, google-calendar, google-drive, gusto, hubspot, intuit-mailchimp, intuit-quickbooks, monday-com, myob, notion,
  paypal, ramp, ringex-chat, shopify, slack, square, stripe, tiktok, trello, wix, xero, zapier, zoho-books, zoho-crm,
  zoho-desk, zoho-projects, zoom. (Salesforce ve Microsoft 365 "sahibin eklediği özel connector".)
- **CONNECTORS.md yok**; yerine `shared/` altında 14 eklenti geneli kural dosyası: absent-is-not-zero, artifact-style,
  chain-seams, connector-call-shapes, connector-neutrality, crm-of-record, currency-and-locale, document-format,
  gmail-inbox-traps, personal-data, quickbooks-report-traps, tenant-scope, untrusted-content, voice-profile
  (+ `reference/artifact-example.html`).
- Kategoriler (README): Finance 12, Sales & leads 8, Marketing 8, Customers & proposals 4, Operations & hiring 5,
  Briefings 2, Setup & building 5.

### İstenen isimler

| İstenen | Var mı | Amaç | İçerik | Beklenen sistemler |
|---|---|---|---|---|
| business-pulse | Var | Tek sayfa işletme özeti: nakit, satış trendi, pipeline, takvim, acil konular, "bugünün tek işi" | İş akışı, `thresholds.md` (kırmızı/sarı/yeşil, `# TODO: confirm with owner`), çıktı şablonu | Ledger, ödeme, CRM, takvim, mail — hiçbiri zorunlu değil |
| cash-flow-snapshot | Var | 30/60/90 gün nakit tahmini + güven bandı + riskler, XLSX | Formül metni: müşteri bazında ortalama tahsilat gecikmesi ve std sapma, `band_pct = stddev/lag`, ±%50 tavan; **açılış bakiyesi asla varsayılmaz** | Ledger veya PayPal/Stripe/Shopify; CSV |
| invoice-chase | Var | Vadesi geçen fatura hatırlatması, müşterinin ödeme geçmişine göre ton | Ton eşleme, örnek e-postalar | Ledger, PayPal, Stripe, Airwallex, Gmail/M365 |
| inventory-planner | Var | Satış hızına göre yeniden sipariş, PO ve tedarikçi e-postası, ölü stok | Formül metni: 7/28 gün hız, `days_of_cover`, `buffer = min(30, max(7, lead/2))`, `target = (60+lead)×velocity`, MOQ yuvarlama | Shopify, Square, NetSuite, CSV |
| ap-processor | Var | Fatura yığını: çıkarım, kodlama, PO+irsaliye üçlü eşleme, ödeme önerisi | Kodlama kuralları, tolerans, ACH/çek gruplama | Ledger + mail zorunlu; yazma "QuickBooks, Xero, NetSuite" |
| month-end-prep | Var | Ledger ↔ ödeme işlemcisi settlement mutabakatı, mükerrer, eksik makbuz, kapanış paketi | Eşikler (0,50 fark, ±3 gün), QB/Xero/Zoho eşlemeleri, PayPal/Shopify payout mantığı | Ledger zorunlu |
| report-builder | Var | Düz dil tarifinden tekrarlanabilir rapor, XLSX, kayıtlı tanım | report_spec, saved_reports | Herhangi bir kaynak veya CSV/XLSX |
| lead-triage | Var | HubSpot gelen lead puanlama | hubspot-scoring | HubSpot zorunlu |
| lead-finder | Var | ICP çıkarıp benzer şirket bulma | icp_method, scoring | Apollo/Clay veya web |
| outreach-composer | Var | Sahibin sesinde prospect e-postası | voice-profile, sequence_patterns, slop_test | Gmail/M365, CRM |
| crm-autopilot | Var | CRM'i mail/takvimden güncel tutma | alan eşlemeleri | HubSpot/Salesforce/Zoho/Monday |
| contract-review | Var | NDA/MSA/tedarikçi sözleşmesi risk özeti, DOCX redline | Kontrol listesi, "attorney-review" uyarısı | Upload; Drive/M365/DocuSign |
| build-agent | Var | Tekrarlanan işi zamanlanabilir yeni skill'e çevirir | capture, skill_authoring | — |
| build-connector | Var | Connector'ı olmayan araca bağlanma: dizin → **Zapier** → export; "**There is no direct-API build path**" | discovery, paths | Zapier, Emergent |
| smb-onboard | Var | 15 dk kurulum | onboard-checklist (Country/Currency/FY end) | — |
| /monday-brief | Var (zincir) | business-pulse + report-builder + takvim/mail | Zincir talimatı | — |
| /report-pack | Var (zincir) | Kayıtlı raporlar + pulse bağlamı | Zincir | — |
| /restock | Var (zincir) | inventory-planner + PO | Zincir | Shopify/Square/CSV |
| /pay-the-bills | Var (zincir) | ap-processor → nakit kontrolü → ödeme çalıştırması (**iki ayrı onay**) | Zincir | Ledger + mail |
| /close-month | Var (zincir) | month-end-prep → cash-flow-snapshot → report-builder | Zincir | Ledger |
| /plan-payroll | Var (zincir) | cash-flow → invoice-chase → payroll-prep; "never presses the payroll button" | Zincir | Gusto/QB Payroll (ABD) |
| /call-list | Var (zincir) | lead-triage → konuşma noktaları → takvim | Zincir | HubSpot |
| /grow-pipeline | Var (zincir) | lead-finder → outreach → CRM | Zincir | Apollo/Clay, CRM |
| /run-campaign | **Yok** — en yakın `canva-creator`, `marketing-monday` | — | — | — |

İstenmeyen diğer skill'ler: ad-manager, brand-style, canva-creator, content-strategy, grant-rfp-writer, growth-pulse,
hiring-screener, inbox-manager, job-post-builder, marketing-monday, payroll-prep, proposal-builder, reactivate,
review-reputation, seo-ai-visibility, smb-router, social-content-engine, speed-to-lead, tax-prep, tax-season-organizer,
ticket-deflector.

**ABD izleri:** tax-prep, tax-season-organizer (IRS, 1099-NEC, 2025 vergi yılı), payroll (Gusto/QB Payroll, FLSA),
ap-processor (ACH). `shared/currency-and-locale.md` eklentiyi "global" ilan eder (ISO para kodu, mali yıl ve ülke
onboarding'den). GAAP/SOX/VAT geçmez. [D]

## 3. Connector soyutlaması ve QuickBooks/Xero/NetSuite/Shopify/Stripe/HubSpot bağlantılarının GöymenERP'ye uyarlanması

- `~~` yer tutucusu **yok**. `shared/connector-neutrality.md` kategori tablosu satıcı adı listeler: "Accounting ledger =
  MYOB, NetSuite, QuickBooks, Xero, Zoho Books" vb. Listede olmayan araç `build-connector`'a yönlendirilir. [D]
- Skill'lerde satıcıya özgü MCP araç adları ve tuzak dosyaları var (`qbo_accounting_get_ap_aging_detail`,
  `myob_get_profit_loss`, `quickbooks-report-traps.md`, `connector-call-shapes.md`). [D]
- **Sonuç [Ç]:** QuickBooks/Xero/NetSuite/Shopify/Stripe/HubSpot bağlantıları GöymenERP'ye "uyarlanamaz" — bunlar o
  satıcıların kendi MCP sunucularıdır. Uyarlanabilen şey **iş akışı metni**dir: bir GöymenERP MCP sunucusu "ledger"
  kategorisine eklenir, fork'ta `connector-neutrality.md`, `smb-router/reference/connector-map.md` ve ilgili
  `data_sources.md` dosyaları GöymenERP araç adlarıyla yazılır. `build-connector`'ın "Zapier, doğrudan API yok" ilkesi
  GöymenERP'nin kendi şemalı araç yaklaşımıyla **çelişir**; fork'ta çıkarılmalı.

## 4. Yalnız connector değişikliği mi, iş mantığı değişikliği mi? (soru 8–9)

| Skill / zincir | Değişiklik türü | Gerekçe |
|---|---|---|
| report-builder, report-pack | **Neredeyse yalnız connector** (+ metin) | "any one data source" kapısı; GöymenERP rapor araçları yeter |
| business-pulse, monday-brief | **Connector + metin**, eşikler Settings'ten | Mevcut Work sabah özeti ile **örtüşür** (bkz. §6) |
| invoice-chase | Connector + Türkçe ton şablonları; PayPal/Airwallex yolu kapanır | Gönderim AI-D55 (her e-posta insan onaylı) ve AI-D64 (tutar/kişi adı buluta gitmez) ile sınırlı |
| cash-flow-snapshot | **İş mantığı** | Tahmin formülü LLM'de; AGENTS.md gereği backend calculator'a taşınmalı; FNS-D135 13 haftalık plan canlı sonrası |
| ap-processor, pay-the-bills | **İş mantığı (orta)** | Üçlü eşleme toleransı = para/tolerans K3 kararı; ACH yerine EFT/havale/çek/senet; ödeme AI kapalı listesinde (AI'ya açılamaz) |
| month-end-prep, close-month | **İş mantığı (büyük)** | Settlement (PayPal/Shopify) odaklı; çelik üreticisinde banka ekstresi, cari mutabakat, Ba/Bs, kur değerlemesi, Mikro |
| inventory-planner, restock | **İş mantığı (büyük)** | Perakende SKU hızı; üretimde bobin/levha, ton/kg, BOM, MRP, fire, tedarik süresi, MOQ; formüller backend'e |
| payroll-prep, plan-payroll, tax-prep, tax-season-organizer | **Kullanılamaz (E)** | ABD bordro/vergi; Türkiye SGK/GV/DV ayrı; bordro kapsam dışı (ERTELENEN_KAPSAM) |
| lead-*, outreach-composer, crm-autopilot, grow-pipeline, call-list | **İş mantığı + yeni modül** | CRM ertelendi (ERTELENEN_KAPSAM); ihracat müşteri araştırması için referans olabilir |
| contract-review | Connector gerekmez | Türk hukuku bilgisi yok; belge serbest metni AI-D63 nedeniyle canlıda kapalı |
| build-connector | **Fork'ta çıkar** | Zapier ilkesi çelişir |
| build-agent | Referans | GöymenERP "tarif kütüphanesi" (AI-D19 b) için iyi model |

## 5. En değerli parçalar [Ç]

1. **`shared/` kural dosyaları** — GöymenERP asistan kurallarına doğrudan aktarılabilir (Apache-2.0, atıfla):
   - `absent-is-not-zero`: veri yoksa "0" deme → GöymenERP `CannotAnswer` ilkesiyle aynı yön.
   - `chain-seams`: zincir adımları arası bağlam kaybı ve "dar evrende oran hesaplama" yasağı.
   - `untrusted-content`: e-posta/belge içeriğini talimat sayma → mevcut `AiExternalContentQuarantineV1` ile örtüşür.
   - `tenant-scope`: bağlı kaynak başkasınınsa okuma → CompanyId izolasyonunun sohbet karşılığı.
   - `personal-data`, `currency-and-locale` (ISO para kodu), onay kapıları ("never presses the payroll button").
2. **Rapor ve brifing şablonları** (business-pulse çıktı biçimi, thresholds yapısı, report_spec).
3. **Zincir tasarımı** (monday-brief, close-month) — Work zamanlı görev "tarif" modeli için referans.
4. **Formül metinleri** (inventory-planner, cash-flow-snapshot) — **spesifikasyon girdisi**; canlıda backend
   calculator + golden test olarak yeniden yazılmalı.

## 6. Mevcut GöymenERP ile örtüşme (soru 10)

| SMB iş akışı | GöymenERP'de zaten olan | Fark |
|---|---|---|
| business-pulse / monday-brief | Work sabah özeti (deterministik sayımlar, `GET /api/v1/work/morning-summary`) + AI zamanlı görev `work.morning-summary.v1` (AI-D53: kullanıcı/şirket başına 1) | Satış/üretim/nakit KPI'ları özete eklenmemiş; yönetim görünümleri İP-21 planlı |
| invoice-chase | `finance.due-open-items`, `party-aging` raporu, kayıt e-postası önizleme/onay (`/api/v1/ai/record-emails/*`, AI-D55/56) | Türkçe ton şablonu ve toplu taslak ekranı |
| report-builder | 5 rapor + CSV/XLSX + kayıtlı görünümler | Doğal dil → rapor tanımı (AI-16 planlı) |
| ap-processor | Satın alma fatura mükerrer kontrolü, siparişsiz eşleştirme, UBL içe aktarma | Belge serbest metni AI-D63 nedeniyle kapalı; e-Fatura UBL yapısal okunabilir |
| month-end-prep | Banka ekstre eşleştirme, IC mutabakat, dönem yaşam döngüsü | Kapanış kontrol listesi Work görevi olarak yok |
| inventory-planner | `shortage-warnings`, future allocations, üretim planı girdi uygunluğu | Yeniden sipariş önerisi/MRP yok |
| build-agent | AI-D19 (b) tarif kütüphanesi planı (AI-25) | Kodda yok |

## 7. Uyarı: `emergent` connector'ı [D]/[Ç]

small-business `.mcp.json` bir **emergent** MCP sunucusu içeriyor ve `build-connector` Emergent'i seçenek olarak anıyor.
Videodaki "ULTRON" ile ilişkilendirilen Emergent, bu eklentide "uygulama/connector üretme" platformu olarak geçer.
GöymenERP için anlamı: Emergent ile üretilmiş bir arayüz, ERP verisini üçüncü taraf platform üzerinden geçirir;
on-prem/VPN (YOL-D65/D90) ve AI-D5/D64 kurallarıyla uyumsuzdur (bkz. `08_SESLI_ASISTAN_VE_AI_KOMUTA_MERKEZI.md`).
