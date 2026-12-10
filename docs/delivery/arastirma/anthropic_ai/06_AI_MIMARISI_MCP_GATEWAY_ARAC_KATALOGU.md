# 06 — AI mimarisi: Gateway, MCP, Agent SDK, araç kataloğu ve ajan yapısı (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir**. Mevcut ADR-008, ERP-000J ve AI-D11/D19 mimarisini **değiştirmez**;
> Anthropic çözümlerinin bu mimariye nereden takılacağını gösterir. **[D]** Doğrulanmış · **[Ç]** Çıkarım · **[Ö]** Öneri.

## 1. Mimari seçeneklerin karşılaştırması (istem §14)

| Seçenek | Ne demek | GöymenERP'deki durumu | Uygunluk [Ç] |
|---|---|---|---|
| Mevcut ERP API + Tool Calling | Backend, Claude Messages API'yi çağırır; modelin araç planını kendi yetki/allowlist/pin hattında yürütür | **Kodda var** (`AiAskService`, `IAiGatewayV1`, 33+15 READ aracı); eksik: gerçek taşıyıcı + composer | **En uygun — ana yol** |
| Bağımsız AI Gateway (ayrı servis) | AI çağrılarını ayrı bir süreç/servis yönetir | Gateway **API host içinde** modül olarak var (modüler monolit) | Ayrı servise gerek yok; modüler monolit kuralı ve tek audit/transaction için içeride kalmalı |
| GöymenERP MCP Server | Araçları MCP protokolüyle dışa açar | Yok (WP-C8 dış okuma pilotu "MCP değil") | **Canlı için gereksiz.** Yalnız Claude Code/Cowork'te analist/geliştirici kullanımı istenirse, iç ağda, salt okunur, ertelenmiş (P5) |
| Claude Agent SDK | Claude Code harness'ı kütüphane olarak | Yok | **Canlı ERP için gereksiz** (§5) |
| Kontrollü RAG | Doküman/karar bilgisinden kaynaklı cevap | `decision-index-v1.json` + `release-knowledge-v1.json` (yapısal, vektörsüz) | Mevcut yapısal indeks yeterli; vektör DB **şimdilik gerekmez** (karar ve ekran bilgisi sınırlı ve yapısal) |
| Domain bazlı AI servisleri | Her modül kendi AI araçlarını sahiplenir | **Var** (`Modules/<M>/**/Ai/`) | Doğru desen; sürdürülmeli |
| **Hibrit** | Ana yol + modül araçları + yapısal bilgi tabanı + (ileride) iç MCP | — | **Önerilen** |

**MCP veya AI Gateway gerekli mi? (soru 11)** — AI Gateway **zaten var ve gerekli**; MCP canlı ERP için **gerekli değil**.
Messages API'nin MCP connector'ı yalnız **public HTTP** sunucuya bağlanır ve ZDR kapsamında değildir [D]; GöymenERP on-prem
ve yalnız VPN'li (YOL-D65/D90). Claude API'ye araçlar "client tools" olarak gönderilir, yürütme GöymenERP içinde kalır —
MCP'nin sağlayacağı ek değer canlıda yoktur. MCP'nin değeri, **Claude Code/Cowork** gibi hazır istemcilerin GöymenERP
araçlarını kullanmasıdır; bu da şirket verisinin Claude.ai/Cowork'e akması demektir (OPEN-020, AI-D64 kapsamı).

## 2. Hedef akış (mevcut kod üzerine) [Ö]

```
Kullanıcı (AiPanel / Command Center / PTT ses)
   │  soru (+ açık kayıt bağlamı)
   ▼
AiAskService ── server CompanyContext, aktör, oturum (DTO kimlik belirleyemez — ADR-008)
   │  ai.panel.use? → AI-D64 ön ret (kişi adı/tutar algılama) → veri sınıfı
   ▼
IAiGatewayV1 ── özellik anahtarı → görev × veri sınıfı rotası → bütçe rezervasyonu
   │
   ├─▶ PLAN (Claude, bulut): yalnız soru + araç kartları (pinli) + sistem talimatı
   │       çıktı: structured output / tool_use → güvenilmez, yeniden doğrulanır
   ├─▶ ERP READ araçları (sahip modül portları; kullanıcı yetkisi; alan allowlist; satır filtresi)
   ├─▶ COMPOSE:
   │       • tutar/kişi adı içermeyen sonuç → Claude doğal dil özeti (grounding validator)
   │       • tutar/kişi adı içeren sonuç   → deterministik Türkçe şablon (sunucuda)   ← AI-D64
   ├─▶ Kaynak kartı: kayıt bağlantısı, veri tarihi, filtreler, hesaplama yöntemi, belirsizlik
   └─▶ Audit (DEC-AI-005) + bütçe kapanışı + geri bildirim bağı
```

**"Planla-ve-göster" deseni (AI-D64 ile uyumlu finans AI'ı) [Ö]:** Model tutarları hiç görmeden araç seçer; tutarlar ERP
içinde hesaplanıp şablonla gösterilir. Mevcut tasarım (model yalnız `PlanAsync`, `AiGroundingValidator`, Fake composer)
bu desene zaten çok yakın. Gereken: (1) gerçek `HttpClient` taşıyıcı (veya resmî C# SDK), (2) **iki composer**:
"tutarsız doğal dil" (bulut) ve "deterministik şablon" (yerel), (3) AI-D64 ret kuralının ölçümü (eval setinde).
Açık soru: maskelenmiş yer tutucu (`{{TUTAR_1}}`) ile modele tutar bağlamı verilmesi AI-D64'e uygun mu → `NEEDS-SINAN`.

**Claude istemcisi:** Repo SDK'sız elle yazılmış `AnthropicMessagesProtocolAdapter` seçmiş [D]. Resmî C# SDK (`Anthropic`
13.x, Apache-2.0, GA) bir alternatif; eklenmesi NuGet tedarik zinciri, recovery envanteri ve architecture guard etkisi
yaratır → mimari karar (K3). Öneri: mevcut adaptörü koruyup altına SDK'sız gerçek `HttpClient` taşıyıcı yazmak en az
değişikliktir; SDK yalnız streaming/yeni özellik ihtiyacı netleşirse.

**Model seçimi (AI-D11, görev bazlı) [Ö]** — kesin seçim AI-D62 karşılaştırmasıyla (Şubat 2027):

| Görev | Aday | Gerekçe |
|---|---|---|
| Niyet sınıflandırma, basit tek araçlı soru, AI-D64 ön tarama yardımı | Haiku 5.5 | $0,10/$0,50; düşük gecikme |
| Çok araçlı plan, modüller arası soru, onay kartı özeti | Sonnet 5.5 (effort low/medium) | Maliyet/kalite dengesi |
| Haftalık yönetim raporu anlatısı, zor analiz | Opus 5.5 (effort medium/high) | Kalite; düşük hacim |
| **Kaçınılacak** | Fable/Mythos | Covered Model: 30 gün zorunlu saklama, ZDR'siz → AI-D5 ile çelişir |

Not: skill referansı önce **tek model + düşük effort** ölçülmesini önerir (tek önbellek ad alanı); çok model kademesi
ancak ölçümle. Opus/Sonnet 5.5'te forced `tool_choice` 400 döner → `auto` + `strict: true` + structured outputs.

## 3. Araç kataloğu: istenen örnekler ↔ mevcut araçlar

Mevcut katalog: `contracts/ai/tool-catalog-v1.json` (33 READ) + kodda ~15 açık kayıt aracı + 3 Work komutu [D]. İstemdeki
isimler örnektir; **mevcut sözleşmeler incelenmeden kesinleştirilmez** (istem §14). Önerilen adlar mevcut
`<modül>.<konu>.v1` adlandırmasını izler.

| İstem örneği | Mevcut karşılık | Eksik / öneri | Seviye |
|---|---|---|---|
| get_daily_sales_summary | `sales.order-status`, `sales.quote-status`, `sales.pending-approvals`; `GET /sales/control-center` | `sales.daily-summary.v1` (gün: sipariş adedi/ton, teklif; tutar alanları Confidential) | 1 |
| get_overdue_receivables | `finance.due-open-items` (Confidential), `party-aging` raporu | Var; AI-D64 nedeniyle tutar şablonla | 1 |
| get_cash_flow_forecast | — | **Önce deterministik servis** (FNS-D135 13 hafta, canlı sonrası) | 1 (sonra) |
| get_inventory_summary | `inventory.stock-positions`, `inventory.pending-stock-counts`, `inventory.negative-stock-attempts` | `inventory.slow-moving.v1` (yeni deterministik rapor gerekir) | 1 |
| get_production_summary | `manufacturing.order-status`, `manufacturing.plan-status`, `manufacturing.work-center-queue` | `manufacturing.daily-output.v1` (ton, hat, vardiya; fire oranı) | 1 |
| get_customer_risk | Finans `party-credit-panel`, `customer-instruments/risk`, `FinanceSalesPartyRiskReadPortV1` | `finance.party-risk-summary.v1` (limit aşımı bayrağı; tutar maskeli) | 1 |
| get_purchase_price_history | `purchasing.invoice-variances` (Confidential) | `purchasing.price-history.v1` (HRC ton fiyatı trendi; deterministik) | 1 |
| get_pending_approvals | `work.inbox-awaiting-me`, `work.overdue-approvals`, `sales.pending-approvals` | Var | 1 |
| get_shipment_delays | `logistics.pending-shipments`, `logistics.instruction-shipment-status`, `reporting.otif-page` | `logistics.at-risk-shipments.v1` (termin vs plan) | 1 |
| get_bank_reconciliation_status | — (ekstre içe aktarma/eşleştirme endpoint'leri var) | `finance.bank-reconciliation-status.v1` (eşleşmeyen satır sayısı, yaş) | 1 |
| get_product_profitability | `sales.line-margin-explanation` (açık kayıt) | `sales.margin-summary.v1` (SAT_S12 golden; ton başına marj; Confidential) | 1 |
| search_erp_records | `GET /api/v1/search` (AI'sız), `counterparty.party-lookup` | `search.records.v1` sarmalayıcı (yetki filtreli) | 1 |
| generate_management_report | — | Deterministik rapor paketi + AI anlatı (tutarsız) | 2 |
| create_email_draft | `/api/v1/ai/record-emails/preview` (AI-D55/56) | Var | 2 |
| prepare_purchase_order_draft | — (`ai.document-drafts.supplier-confirmation` var) | Satın alma talep taslağı (önizleme + insan onayı) | 2 |
| prepare_payment_request_draft | — | **Kapalı liste: ödeme AI'ya açılmaz** (`AiCommandClosedListV1`) → yalnız "ödeme talebi bilgi notu" taslağı, karar ayrı | 2 (kısıtlı) |

### Her araç için zorunlu tanım (standart) [Ö]

Mevcut `AiToolDescriptorV1` ve ERP-000J §7 bu alanların çoğunu taşır; yeni araç bu kontrol listesini doldurur:

| Alan | Kural (mevcut kaynak) |
|---|---|
| Input schema | JSON Schema, `additionalProperties:false`, `strict:true`; kimlik alanı (CompanyId, aktör) **yok** — sunucudan (ADR-008) |
| Output schema | Tipli; para `Money{amount,currency}`, miktar `Quantity{value,unit}`; başarısızlıkta payload/kaynak yok |
| Validation | Kanonik JSON (`AiCanonicalJson`), derinlik 32, enum/aralık |
| User identity | `AiServerContextV1` — server CompanyContext + aktör + oturum |
| Role permission | Araç izni + `ai.panel.use`; kullanıcının sahip olmadığı izin kazanılamaz |
| Record-level | Sahip modül portunun kapsam filtresi (şirket/saha/lokasyon/iş merkezi) |
| Field-level | Alan allowlist + veri sınıfı (`AiDataClassV1`); Confidential alanlar buluta gitmez |
| Audit log | `ai.tool.called` güvenlik olayı + AI audit bağlamı (DEC-AI-005) |
| Timeout | Araç başına politika kaydından (kod sabiti değil) |
| Rate limit | Kullanıcı/şirket başına; bütçe defteriyle birlikte |
| Idempotency | READ: gerekmez. DRAFT/WRITE: `ai:<previewId>` (sahip modül deposu) |
| Error handling | `Invalid` dışında alan adı sızdırılmaz; ağ hatası "etki yok" sayılmaz |
| Approval requirement | Seviye 0–1 yok; Seviye 2 önizleme; Seviye 3 kullanıcı onayı (+ gerekirse ikinci kişi + parola); Seviye 4 AI'ya kapalı |
| Pin | Araç kartı SHA-256 pin; değişince yeniden onay (`AiToolDescriptionPinV1`) |
| Golden test | Sonucu önceden bilinen sentetik veri ile (bkz. 11) |

## 4. MCP — ileride istenirse tasarım ilkeleri [Ö]

- **Ne zaman:** Analist/geliştiricinin Claude Code veya Cowork'te ERP verisiyle çalışması istenirse ve OPEN-020 +
  AI-D64 kararı buna izin verirse. P5.
- **Nasıl:** `ModelContextProtocol.AspNetCore` (Apache-2.0) ile API host'ta ayrı uç; **aynı** araç kataloğu, pin,
  yetki, egress, audit hattı (ikinci yetki yolu yok). Yalnız READ. OAuth/OIDC ile kullanıcı kimliği (servis hesabı
  değil). İç ağda; Anthropic "MCP tunnels" kullanılmaz.
- **Riskler:** MCP araç açıklaması zehirleme, aşırı yetkili sunucular, indirect prompt injection; Anthropic de "plugins'te
  hangi MCP sunucularının olduğunu kontrol etmiyoruz" der [D]. Üçüncü taraf MCP sunucuları ERP'ye **bağlanmaz**.

## 5. Agent SDK gerçekten gerekli mi? (soru 12)

**Hayır (canlı ERP için).** [Ç]
- Agent SDK, Claude Code binary'sini kütüphane olarak çalıştırır; dosya okuma/yazma, bash, web araçları getirir [D] —
  ERP için gereksiz ve riskli yüzey.
- Python/Node ikinci runtime; ERP .NET 10.
- Lisans: TS proprietary, Python kullanımı Commercial Terms'e tabi [D].
- GöymenERP'nin kendi araç döngüsü (plan → doğrula → yürüt → composer) daha sıkı kontrol sağlar ve zaten yazılmış.
- **Kullanılabileceği yer:** geliştirme otomasyonu (ör. CI'da doküman/karar indeks bakımı) — orada da Claude Code yeterli.

## 6. Ajan mimarisi (istem §15)

| Yaklaşım | Değerlendirme [Ç] |
|---|---|
| Tek merkezi asistan + modül araçları | **Önerilen** (AI-D15: "tek sistem yapay zekâsı, kullanıcının yetkisiyle"). Uzmanlık = araç grubu + görev talimatı (iç "skill"), ayrı ajan değil |
| Uzmanlaşmış iç skill'ler (Finance/Accounting/Sales/Export/Procurement/Production/Inventory/Logistics/Reporting/Document/Risk/Executive) | Asistanın sistem talimatına görev bazlı eklenen **talimat paketleri** olarak; Anthropic Skills dosya formatı (SKILL.md) iç sürümlü bilgi olarak kullanılabilir ama canlıda API Skills (ZDR değil) şart değil |
| Çoklu ajan (koordinatör + uzman ajanlar, AI-29) | **Şimdilik gereksiz**: maliyet ve hata birikimi artar; ölçülmüş tek-asistan kalitesi olmadan erken (AI-D21 kazanılmış otonomi ile çelişir). Yalnız uzun raporlarda paralel okuma gerekirse, deterministik orkestrasyonla |

**Geliştirme ajanları ↔ canlı ERP ajanları ayrımı:**

| | Geliştirme (Claude Code) | Canlı ERP asistanı |
|---|---|---|
| Kim kullanır | Geliştirici/ajan şeritleri | ERP kullanıcıları |
| Nerede çalışır | Claude Code (bulut/yerel), repo | GöymenERP API host (on-prem) |
| Veri | Kod, doküman, **sentetik** veri | Gerçek ERP verisi (yetki sınırında) |
| Araçlar | Bash, dosya, git, plugin/skill | Yalnız şemalı ERP araçları |
| Kurallar | AGENTS.md, `.claude/skills` | ADR-008, DEC-AI-*, AI-D* |
| Anthropic varlıkları | Plugins, Skills, LSP, review | Messages API (+ caching, structured outputs) |
