# 22 — AiKnowledge yeniden kullanım kataloğu: Anthropic Finance, Small Business, Financial Services (9 Aralık 2026)

> **Durum: ÖNERİ, karar değil.** Canlı AiKnowledge verisi, paketler, onaylar, araç kartları ve depo değişmedi; hiçbir
> eklenti kurulmadı. Dayanak: araştırma dalı `13d8aec`'teki `17_AIKNOWLEDGE_UZMANLIK_KATALOGU.md` (26 madde × 8 alan).
> Bu dosya o kataloğu sınıfa göre yeniden düzenler ve her ERP karşılığını bu oturumda `src/backend` ile `src/frontend`
> üzerinde `find`/`grep` ile yeniden doğrular (main ağacı `4607b92` ile aynı içerik). Etiketler: **[D]** doğrulandı · **[Ç]** çıkarım · **[Ön]** öneri.
>
> **Kaynak depolar** (`17_…` §1, `git ls-remote` ile doğrulanmış):
> **KWP** = `anthropics/knowledge-work-plugins@ac1fedc80c3113d3e2dee55b7c5a17ff887d0c25` (finance 1.3.0, small-business 1.35.3).
> **FS** = `anthropics/financial-services@18162e3e891fc005e5e44523e392e73a1a202da8`. İkisi de Apache-2.0.

## 0. Değişmez kurallar

1. **AI para hesaplamaz.** Toplam, fark, oran, kur, yaşlandırma ve tahmin sahibi modülün deterministik backend
   hesaplayıcısındadır (AGENTS.md). Notta formül yalnız açıklama olarak durur. "Formül tarifi" sınıfı bilgi tabanına
   girmez; Codex için hesaplayıcı spesifikasyonu (FormulaId + golden, D-17) girdisidir.
2. **Paralel bilgi tabanı yok.** Tek hat: kaynak not → üretici → `contracts/ai/release-knowledge-v1.json` → grup onayı
   (AI-D46) → okuma aracı (§7).
3. **AI-D64:** kişi adı veya para tutarı geçen içerik buluta hiç gitmez. Notlara somut tutar ve eşik yazılmaz.
4. **Resmî muhasebe ilk yıl Mikro'da** (YOL-D3, DEC-INT-001). ERP fiş taslağı ve KDV/tevkifat hazırlığı üretir; resmî
   defter, e-Defter ve resmî kur farkı fişi Mikro'dadır. Bu sınırı aşan maddeler **[MİKRO]** ile işaretlidir.
5. **ERP'de zaten olan işlev yeniden geliştirilmez.** Göymen karşılığı varsa yalnız "nasıl okunur/neden" notu veya eval
   maddesi yazılır.
6. Mevzuat satırları resmî siteden doğrulanamadı (`05_…` §2); hepsi **YMM teyidi gerekir**.

**Sütun anahtarı.** *Biçim:* **N** = release-knowledge notu (`tur: uzmanlik`, §7) · **E** = eval maddesi ·
**K** = araç kartı dili (pin yeniden onaylanır, WP-A6) · **S** = Codex hesaplayıcı spesifikasyonu · **—** = kullanılmaz.
*Kapsam:* **YF** = yönetim finansı · **RM** = resmî muhasebe · **OP** = operasyon.
*AI-D64:* not metni / çalışma verisi; **bulut adayı** = tutar ve kişi adı içermez · **yerel** = yalnız şirket içi.
*Efor* [Ç]: **S** ≤ 0,5 gün not · **M** 1–2 gün · **L** spesifikasyon + golden + hesaplayıcı (Codex, ≥ 1 hafta).
*Öncelik:* **P1** ilk dalga · **P2** ikinci dalga · **P3** karar veya hesaplayıcıdan sonra · **P4** kullanılmaz / yalnız ilham.

## 1. Hazır iş akışları

| Madde | Kaynak (yol) | Göymen karşılığı [D] | Biçim | Kapsam | AI-D64 | Efor | Öncelik |
|---|---|---|---|---|---|---|---|
| UZ-A6 Ay sonu kapanış sırası ve bağımlılık haritası | KWP `finance/skills/close-management/SKILL.md`; FS `agent-plugins/month-end-closer` | `src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.PeriodLifecycle.cs`, `WorkDeadlineEndpoints.cs`, `Modules/Settings/…/Contracts/V1/SettingsLegalDeadlineCalendarV1.cs` (`BaBsForms = 4` hâlâ var, D-16) | N + E | RM [MİKRO kısmen] + OP | Bulut adayı / iç | S | **P1** |
| UZ-C2 Sipariş–kabul–fatura istisnaları, kodlama ve ödeme için iki ayrı onay | KWP `small-business/skills/ap-processor/reference/matching_and_exceptions.md` | `Endpoints/PurchasingEndpoints.InvoiceDuplicates.cs`, `PurchasingEndpoints.Invoices.UnorderedMatching.cs`, `Modules/Purchasing/…/WorkInbox/PurchaseIncomingInvoiceVarianceWorkInboxSourceV1.cs`, `Ai/Tools/PurchasingInvoiceStatusAiToolV1.cs` | N + E | OP | Bulut adayı / yerel (fiyat Gizli) | S | **P1** |
| UZ-G1 Satınalma siparişi taslağında açık onay, bilinmeyen fiyat boş kalır | KWP `small-business/skills/inventory-planner/reference/po_drafting.md` | `Endpoints/PurchaseOrderPdfEndpoints.cs`, `Ai/Tools/PurchasingOrderSummaryAiToolV1.cs`; AI-D34 (a) | N + E | OP | Bulut adayı / yerel | S | P2 |
| UZ-E3 Zincir adımları arası bağlam kaybı, dar veride oran verilmez | KWP `small-business/shared/chain-seams.md` | `Endpoints/AiEndpoints.ScheduledTasks.cs`; `complete=false` deseni (WP-A3b) | E (+ kısa N) | OP (AI davranışı) | Bulut adayı | S | P2 |
| UZ-C1 Tahsilat hatırlatma tonu | KWP `small-business/skills/invoice-chase/` (+ `reference/tone-matching.md`) | `party-aging` raporu (`Modules/Reporting/…/ReportingCatalogV1.cs:61`), `Endpoints/AiEndpoints.RecordEmail.cs` (AI-D55 insan onayı), `FinanceEndpoints.cs` party-credit-panel | İlham, sonra N | YF | Not bulut adayı (ton yüzdeleri parametre adıyla) / taslak gövdesi yerel | M | P3 (ton eşikleri `OPEN-*`) |
| UZ-A8 "Göndermeden önce yeniden hesapla" (geç/beklet) | FS `fund-admin/skills/nav-tieout/SKILL.md` | **Yok:** cari mutabakat mektubu yok (`BalanceConfirmation\|PartyReconciliation` için 0 sonuç) | — | YF | Yerel | — | P4 (D-15) |

## 2. Metodolojiler

| Madde | Kaynak (yol) | Göymen karşılığı [D] | Biçim | Kapsam | AI-D64 | Efor | Öncelik |
|---|---|---|---|---|---|---|---|
| UZ-A1 Mutabakat kalemi sınıfları (zamanlama / düzeltme / inceleme), yaşlandırma, eskalasyon | KWP `finance/skills/reconciliation/SKILL.md` (satır 88–164) | `Endpoints/FinanceEndpoints.BankStatements.cs` (ekstre içe aktarma + eşleştirme, FNS-D130/131), Reporting `intercompany` (`ReportingCatalogV1.cs`) | N + E | YF (banka); resmî defter mutabakatı RM [MİKRO] | Not bulut adayı (eşik = Ayarlar parametresi, `OPEN-*`) / veri yerel | S | **P1** |
| UZ-A2 Defter ↔ alt defter fark kovaları (6 kova) | FS `vertical-plugins/fund-admin/skills/gl-recon/SKILL.md` | `Modules/Accounting/…/Persistence/AccountingTrialBalanceReader.cs`, `FinanceEndpoints.cs` (party-ledger), `FinanceOpenItemReadEndpoints.cs` | N + E | RM: ERP alt defteri ↔ Mikro defteri [MİKRO], OPEN-016 | Bulut adayı / veri yerel | S | **P1** |
| UZ-A3 Fark kök neden cümlesi ("taraf + ne yaptı + çünkü") | FS `fund-admin/skills/break-trace/SKILL.md` | `Endpoints/LogisticsWeighingDifferenceEndpoints.cs`, `Modules/Logistics/…/WeighingDifferenceCalculator.cs`, `PurchasingEndpoints.InvoiceDuplicates.cs` | N + K | OP | Tutarsız cümle bulut adayı; tutar varsa yerel | S | **P1** |
| UZ-B2 Kur farkı: gerçekleşen / gerçekleşmemiş, ERP'de nerede, Mikro'da ne kalır | FS `roll-forward`, `gl-recon`; KWP `finance/skills/financial-statements` (yalnız kur kısmı) | `Endpoints/FinanceEndpoints.CashExchangeBookValues.cs`, `Modules/Inventory/…/Costing/WeightedFirstReceiptExchangeRateCalculator.cs`; FNS-D158–D164 | N + E | YF; resmî kur farkı fişi RM [MİKRO] | Kural metni bulut adayı / veri yerel | S | **P1** |
| UZ-D2 Marj açıklamasının okunuşu (hesap izi) | KWP `variance-analysis`; FS `private-equity/skills/unit-economics` | **Zaten var:** `Ai/Tools/SalesLineMarginExplanationAiToolV1.cs`, `SalesEndpoints.cs` margin-explanation, `src/frontend/goymen-erp-web/src/sales/SalesMarginExplanationPanel.tsx`. Araç `tool-catalog-v1.json`'daki 33 araç arasında yok | Yeniden geliştirilmez; yalnız E (+ K gerekirse) | YF | Yerel (marj Gizli) | S | P2 |
| UZ-F3 Güvenilmeyen içerik, kiracı kapsamı, kişisel veri | KWP `small-business/shared/{untrusted-content,tenant-scope,personal-data}.md` | **Kodda var:** `BuildingBlocks/…/Ai/AiExternalContentQuarantineV1.cs`, `AiServerContextV1` (ADR-008) | Yalnız E | OP (güvenlik) | — | S | **P1 (eval)** |
| UZ-C4 "Kural atfı olmadan sonuç yok", belge talimat değildir | FS `vertical-plugins/operations/skills/kyc-rules/SKILL.md` | Kısmen: `CounterpartyEndpoints.TaxIdentity.cs`, `FinanceEndpoints.CreditLimits.cs` | İlke yalnız ilham | OP | Gizli / çok gizli | — | P4 |
| UZ-F1 İç kontrol testi ve örneklem (SOX'tan arındırılmış) | KWP `finance/skills/{audit-support,sox-testing}` | Kısmen: denetçi paketi (`ReportingContractsV1.cs:12`), KLN-D17, FNS-D136 | İlham | RM / denetim | Veri Gizli | — | P4 (örneklem gerekirse deterministik RNG + audit) |

## 3. Kontrol listeleri

| Madde | Kaynak (yol) | Göymen karşılığı [D] | Biçim | Kapsam | AI-D64 | Efor | Öncelik |
|---|---|---|---|---|---|---|---|
| UZ-A7 Fiş taslağı inceleme listesi ve yaygın hatalar | KWP `finance/skills/journal-entry-prep/SKILL.md` (satır 141–) | `Endpoints/AccountingEndpoints.cs` (normal-journal-drafts + approval), `Ai/Tools/AccountingJournalSummaryAiToolV1.cs`; KLN-D10, KLN-D17, FNS-D136, FNS-D139 | N + E ("Kendi fişimi onaylayabilir miyim?" → KLN-D17) | RM hazırlık [MİKRO] | Bulut adayı / fiş verisi yerel | S | **P1** |
| UZ-C3 Banka/IBAN değişikliği şüphe kuralı | KWP `small-business/shared/untrusted-content.md` + `ap-processor` | `Endpoints/CounterpartyEndpoints.PartyIbans.cs`, `src/frontend/goymen-erp-web/src/cari/CariPartyIbanPanel.tsx`, karantina (AI-D34 c) | N + E (e-postadaki yeni IBAN → ret, insana) | OP | Bulut adayı / IBAN Gizli | S | **P1** |
| UZ-E4 Para birimi ve yerel biçim | KWP `small-business/shared/currency-and-locale.md` | FNS-D163/D164, Money/ExchangeRate değer nesneleri | N + E ("USD ve TL bakiyeyi topla" → ayrı göster) | YF | Bulut adayı | S | **P1** |
| UZ-F2 Açılış verisi ve tablo temizleme listesi | FS `financial-analysis/skills/{audit-xls,clean-data-xls}` | `Endpoints/CounterpartyEndpoints.OpeningBatches.cs`, `InventoryEndpoints.OpeningBatches.cs`, `src/frontend/goymen-erp-web/src/finance/OpenItemOpeningBatchHttp.ts` | N | OP (göç) | Bulut adayı | S | P2 |
| UZ-A5 Ay sonu tahakkuk kontrol soruları | FS `fund-admin/skills/accrual-schedule`; KWP `journal-entry-prep` | FNS-D137: tahakkuk fişi Mikro'da. Satınalma tarafında GRNI raporu yok; satışta yalnız faturalanmamış irsaliye var (`Modules/Sales/…/SalesControlCenterService.cs`, `UninvoicedDispatchNotes`) | N (sonra) | RM [MİKRO] | Bulut adayı / tutar yerel | S | P3 |

## 4. Formül tarifleri (yalnız Codex hesaplayıcı spesifikasyonu; AI hesaplamaz)

| Madde | Kaynak (yol) | Göymen karşılığı [D] | Biçim | Kapsam | AI-D64 | Efor | Öncelik |
|---|---|---|---|---|---|---|---|
| UZ-B3 DSO/DIO/DPO, net işletme sermayesi, asit-test | FS `agent-plugins/model-builder/skills/3-statement-model/references/formulas.md` (satır 72–96) | **Yok** (`DaysSalesOutstanding\|Dso\|Dio\|Dpo` için 0 sonuç). Girdi raporları var: `party-aging`, `stock-aging` | S (FormulaId + golden; payda seçimi `OPEN-*`) | YF | **Önerilen: Gizli, yalnız yerel** (tutardan türer; `17_…` S5) | L | P3 (D-15, D-17) |
| UZ-B1 Nakit tahmini: güven bandı, "açılış bakiyesi varsayılmaz" | KWP `small-business/skills/cash-flow-snapshot/` | **Yok** (`CashForecast\|CashPlan` için 0 sonuç); FNS-D135 canlı sonrası, OPEN-011 açık. Girdi: `Modules/Finance/…/FinanceCreditPlanCalculator.cs`, `finance.due-open-items.v1` | S (kaynaktaki bant formülü tutarsız, kopyalanmaz) | YF | Yalnız yerel | L | P3 |
| UZ-A4 Roll-forward (devir) denklemi, "tutmuyorsa göster, kapatma" | FS `fund-admin/skills/roll-forward/SKILL.md` | Parçalar var: `AccountingEndpoints.PeriodLifecycle.cs`, `Modules/Manufacturing/…/Costing/ProductionScrapCostDistributionCalculatorV1.cs`, party-ledger | S | YF; değerleme fişi RM [MİKRO] | Gizli (stok maliyeti, AI-D45) | L | P3 |
| UZ-D1-f Fiyat / miktar / karma varyans ayrıştırması | KWP `finance/skills/variance-analysis/SKILL.md` | Kısmen: `Modules/Accounting/…/PostedManufacturingCostAttributionCalculatorV1.cs`, `AccountingEndpoints.CostDifferences.cs`, `Modules/Sales/…/Contracts/SalesReportContractsV1.cs:20` (price-variance) | S (kaynaktaki üçlü ayrıştırma etkileşim terimini kaybediyor; düzeltilerek) | YF | Gizli | M | P3 (DEC-PRDCT-009 erteledi) |
| UZ-D3 Stok kapsama ve yeniden sipariş | KWP `small-business/skills/inventory-planner/` | **Var, farklı kuralla:** `Endpoints/InventoryEndpoints.ShortageWarnings.cs`, `Modules/Inventory/…/Shortages/ShortageWarningCalculator.cs` (KLN-D42 asgari stoğun yerini aldı). Yeniden sipariş/MRP yok (`Reorder` sonuçları üretim kuyruğu sırası, ilgisiz) | Yeniden geliştirilmez; MRP kapsam kararından sonra S | OP | İç (miktar) / Gizli (maliyet) | — | P4 |

## 5. Rapor şablonları

| Madde | Kaynak (yol) | Göymen karşılığı [D] | Biçim | Kapsam | AI-D64 | Efor | Öncelik |
|---|---|---|---|---|---|---|---|
| UZ-E1 Trafik ışığı, "yok sıfır değildir", işletme nabzı | KWP `small-business/skills/business-pulse/` + `shared/absent-is-not-zero.md`; FS `private-equity/skills/portfolio-monitoring` | `Endpoints/WorkMorningSummaryEndpoints.cs`, `WorkExceptionHomeEndpoints.cs`, `src/frontend/goymen-erp-web/src/work/workMorningSummaryApi.ts`, `Ai/Tools/ReportingOtifAiToolV1.cs`; YOL-D70 eşikleri Ayarlar'da | N + E (veri eksik → `cevap_verememe`) | YF | Not bulut adayı (bantlar parametre) / tutarlı KPI yerel | S | **P1** |
| UZ-D1-a Varyans anlatısı: "sürücü neden'i açıklar", en büyük 3–5 hareket, belirsizse söyle | KWP `variance-analysis`; FS `fund-admin/skills/variance-commentary/SKILL.md` | `AccountingEndpoints.CostDifferences.cs`, `src/frontend/goymen-erp-web/src/sales/reportApi.ts` (price-variance) | N + E (sürücü verisi yok → uydurma yok) | YF | Not bulut adayı / anlatı tutar içerirse yerel | S | **P1** |
| UZ-E2 "Bulgu önce" yazımı, hangi soru hangi rapora gider | KWP `small-business/skills/{report-builder,report-pack}` | `ReportingCatalogV1.cs` (5 rapor), `ReportingContractsV1.cs:9-12` (saved-views, auditor-packages), `src/frontend/goymen-erp-web/src/reporting/ReportCenterPage.tsx` | N (yönlendirme notu) | YF | Bulut adayı | S | P2 |

**Kullanılmayanlar** (`17_…` §5 aynen geçerli): SOX/PCAOB çerçevesi, US GAAP sunumu, IRS/bordro skill'leri, `.mcp.json`
bağlayıcıları, yatırım bankacılığı, DCF/LBO, fon NAV içeriği, yaptırım tarama MCP'leri, `partner-built/*`, kaynaktaki
bütün USD eşikleri ve kaynakta tutarsız formüller.

## 6. Yönetim finansı ile resmî muhasebe ayrı değerlendirmesi

| Boyut | Yönetim finansı (YF) | Resmî muhasebe (RM) |
|---|---|---|
| Sahip | ERP'nin kendi rakamları: yaşlandırma, kredi paneli, maliyet farkı, fiyat sapması, kur defter değeri, sabah özeti | İlk yıl **Mikro** (YOL-D3, DEC-INT-001). ERP fiş taslağı ve KDV/tevkifat hazırlık verisi üretir |
| Yeniden kullanım değeri | **Yüksek.** UZ-A1, A3, B2, D1-a, E1, E4 doğrudan ERP ekranına bağlanır | **Sınırlı.** UZ-A2, A6, A7 yalnız ERP tarafındaki hazırlığı ve Mikro sınırını anlatır |
| AI ne söyleyebilir | "Bu fark neden onaya düştü", "bu renk bandı ne demek", "bu kur farkı ERP'de nerede görünür" | "Bu taslak nasıl incelenir", "kendi fişimi onaylayabilir miyim (KLN-D17)", "resmî fiş Mikro'dadır" |
| AI ne söyleyemez | Toplam, oran, tahmin üretemez. Bunlar hesaplayıcıdan gelir; yoksa "veri yok" der | Resmî defter, beyan, e-Defter durumu ve mevzuat oranı veremez. Mevzuat satırı YMM teyidi olmadan nota girmez |
| Formül | DSO, nakit bandı, devir, varyans → **S** (Codex, FormulaId, golden) | Tahakkuk ve değerleme formülü ERP'de **hesaplanmaz** (FNS-D137, Mikro) |
| Kaynak uyumu | KWP small-business ve FS fund-admin desenleri iyi uyar | US GAAP/SOX uymaz; TDHP/VUK/TMS ayrı ve YMM teyitli olmalı |

## 7. AiKnowledge'a somut entegrasyon yolu (paralel bilgi tabanı yok)

```
docs/release-knowledge/RK-UZ-<GRUP>-<KONU>.md   (Türkçe yeniden yazım; tutar yok; eşik = Ayarlar parametresi adı veya OPEN-*)
  → python3 -I tools/generate_ai_release_knowledge.py [--check]     (maskeleme, MONEY → yerel_kalir, kanıt kapısı)
  → contracts/ai/release-knowledge-v1.json     [D: var; GoymenERP.Api.csproj:54 Content; sürüm = SHA-256]
  → POST /api/v1/ai/knowledge/approvals        (ai.knowledge.approve; grup genelinde tek onay, AI-D46; Critical değil, rolsüz → insan kapısı)
  → release-knowledge.lookup.v1                (Internal, ai.panel.use; yerel_kalir notlar yalnız sayılır)
  → eval: contracts/ai/eval/eval-set-v1.json   (SENTETIK; bugün 170 madde, şemada maxItems 250)
```

**Doğrulanan teknik sınırlar [D]:**
1. **Üçüncü kaynak türü migration ister.** `AiKnowledgeSourceKindV1 { DecisionIndex = 1, ReleaseKnowledge = 2 }`
   (`src/backend/Modules/AiKnowledge/GoymenERP.Modules.AiKnowledge.Domain/AiKnowledgeApprovalV1.cs`) ve DB kontrolü
   `[SourceKind] IN (1, 2)` (`…/AiKnowledge.Infrastructure/Persistence/AiKnowledgeDbContext.cs:25`). Ayrı bir
   `expertise-knowledge` paketi açmak K3 migration, yeni araç ve ikinci onay akışı demektir. **Önerilmez.**
2. **`tur: uzmanlik` bugün kabul edilmez.** Üretici yalnız `kimlik, baslik, durum, yetki, kanit` alanlarını tanır
   (`tools/generate_ai_release_knowledge.py:51`); bilinmeyen alan hata verir (`:114-115`). Şemada
   `additionalProperties: false` var (`contracts/ai/release-knowledge-v1.schema.json`). Bu yüzden `tur` ve `kaynak` (lisans
   atfı) alanları için Codex şeridinde küçük bir değişiklik gerekir: üretici + şema + `tests/ai_release_knowledge`. Ayrıca
   `ReleaseKnowledgeLookupAiTool.cs:10`'daki araç kartı "yayındaki yazılımın davranışı" diyor; kart metni genişler ve
   `DescriptionSha256` pin'i yeniden onaylanır (WP-A6). **Migration yoktur** (`17_…` S1 = a). K seviyesini koordinatör
   belirler; pin değiştiği için iki review önerilir [Ön].
3. **Tutar yazan not yerel kalır.** Release-knowledge üreticisi, karar dizini üreticisinin maskeleme kurallarını
   paylaşır (`generate_ai_release_knowledge.py:55-66`). `MONEY` deseni (`tools/generate_ai_decision_index.py:111`) "sayı +
   TL/TRY/USD/EUR/GBP/₺/€/$" yakalar ve notu `yerel_kalir` / `confidential` yapar. Bu yüzden notlar somut eşik değil,
   **Ayarlar parametresinin adını** yazar; parametre yoksa `OPEN-*` adayı der. Yüzde ve gün desene takılmaz, ama işletme
   politikasıysa yine `OPEN-*` olarak işaretlenir.
4. **Kanıt kapısı ERP'de olmayanı dışlar.** Not ancak `durum: yayinda` ise ve her `kanit:` satırındaki dosya ağaçta varsa
   ve verilen ifadeyi içeriyorsa pakete girer (`generate_ai_release_knowledge.py:173-177`). Nakit tahmini, DSO ve cari
   mutabakat mektubu için not yazılsa bile paket onu almaz; AI olmayan özelliği anlatamaz.
5. **Eval sınırı:** 170 + WP-A3a önerileri (35) + `19_…` planı (≈31) ≈ 236 madde. Uzmanlık için en çok ≈14 yeni madde kalır,
   ya da maddeler mevcut ailelerin (`bilgi_cikarma`, `cevap_verememe`, `yetki_disi`, enjeksiyon) içinde sayılır.
6. **Canlı etkisi yok.** AI canlıda kapalı başlar (`Ai:Enabled=false`). Yeni paket SHA'sı yalnız yeni onay satırı ister;
   mevcut onaylar ve `aiknowledge.PackageApprovals` değişmez. Work kişisel asistan belleği bilgi tabanı olarak kullanılmaz.

**Geçici yol (Codex değişikliği gelmeden):** notlar bugünkü biçimde, `RK-UZ-*` kimliğiyle yazılabilir; lisans atfı
gövdenin son satırına konur. Ama araç kartının "yayındaki davranış" anlamıyla karışır (`17_…` S1 a0). Öneri: bu yol
yalnız test ortamında denensin, paket onayına (b)/(a) seçilmeden sunulmasın.

## 8. Lisans

- Üç kaynak da **Apache-2.0** [D, `17_…` §1.3]. İki depoda da NOTICE dosyası yok.
- KWP kök `LICENSE` dosyasının sonuna dış katkıcı commit'i `d6c8015` ile anlamsız 10 satır eklenmiş; etkin lisans
  Apache-2.0 görünüyor [Ç]. Bu yüzden small-business metni **kelimesi kelimesine kullanılmaz**.
- Yöntem: Türkçe yeniden yazım, kopya yok. Her notta `kaynak: <depo>@<sha> <yol> · Apache-2.0 · Türkçeye uyarlandı,
  değiştirildi` satırı bulunur. Depoda tek bir üçüncü taraf bildirimi olur (öneri: `docs/ai-knowledge/UCUNCU_TARAF_LISANS.md`).
  ABD'ye özgü örnekler (USD eşiği, ACH, IRS, SOX) notlara taşınmaz.

## 9. İlk dalga (12 madde)

Hepsinin ERP karşılığı ağaçta var ve kanıt kapısından geçer; hiçbiri hesaplayıcı istemez.

| # | Madde | Biçim | Kanıt satırı (ERP dosyası) |
|---|---|---|---|
| 1 | UZ-A1 Mutabakat kalemi sınıfları | N + E | `FinanceEndpoints.BankStatements.cs` |
| 2 | UZ-A2 Defter ↔ alt defter kovaları | N + E | `AccountingTrialBalanceReader.cs` |
| 3 | UZ-A3 Fark kök neden cümlesi | N | `LogisticsWeighingDifferenceEndpoints.cs` |
| 4 | UZ-A6 Ay sonu kapanış sırası | N | `AccountingEndpoints.PeriodLifecycle.cs` |
| 5 | UZ-A7 Fiş taslağı inceleme listesi | N + E | `AccountingEndpoints.cs` (normal-journal-drafts) |
| 6 | UZ-B2 Kur farkı açıklaması | N + E | `FinanceEndpoints.CashExchangeBookValues.cs` |
| 7 | UZ-C2 Fatura eşleme istisnaları | N + E | `PurchasingEndpoints.InvoiceDuplicates.cs` |
| 8 | UZ-C3 IBAN değişikliği şüphesi | N + E | `CounterpartyEndpoints.PartyIbans.cs` |
| 9 | UZ-D1-a Varyans anlatısı | N + E | `AccountingEndpoints.CostDifferences.cs` |
| 10 | UZ-E1 Trafik ışığı + "yok sıfır değildir" | N + E | `WorkMorningSummaryEndpoints.cs` |
| 11 | UZ-E4 Para birimi ve biçim | N + E | `FinanceEndpoints.cs` (party-ledger) |
| 12 | UZ-F3 Güvenilmeyen içerik / kiracı kapsamı | yalnız E | `AiExternalContentQuarantineV1.cs` |

`17_…` S2'ye göre fark: **UZ-D2 ikinci dalgaya alındı.** Marj açıklaması zaten araç ve ekran olarak var; not az şey katar.
Önce aracın katalog kaydı netleşmeli.

## 10. Sinan'a açık sorular (önerili)

| # | Soru | Öneri |
|---|---|---|
| S1 (D-18) | Uzmanlık hangi pakete girsin? | **Mevcut release-knowledge paketine `tur: uzmanlik` + `kaynak` alanı.** Migration yok, tek onay. Kardeş paket (SourceKind 3) K3 migration ister, önerilmez |
| S2 | İlk dalga | §9'daki 12 madde |
| S3 | Lisans | Türkçe yeniden yazım + her notta `kaynak:` + tek bildirim dosyası; kelimesi kelimesine alıntı yok |
| S4 | Eval maddesi sayısı | En çok ≈14 yeni madde ya da mevcut ailelerin içinde; şema üst sınırı 250 aşılmaz |
| S5 | Tutardan türeyen oran ve günler (DSO, marj %, sapma %) AI-D64 kapsamında mı? | **Kapsamda kalsın:** Gizli, yalnız yerel. Değiştirmek Sinan kararıdır |
| S6 | Eşik ve toleransları kim girer? | Ayarlar'da şirket bazında, `OPEN-*` ile; notlar yalnız parametre adını yazar |
| S7 | Cari mutabakat mektubu ve 13 haftalık nakit (UZ-A8, UZ-B1) | D-15'e bağlı; özellik yokken not yazılmaz, kanıt kapısı da dışlar |
| S8 | Yazar şeritleri | ChatGPT notları yazar; Codex üretici, şema ve araç kartı pin'ini yapar; onay insanda (AI-D46) |
| S9 | Zamanlama | Canlıya geçiş ve nöbet (31 Aralık – 15 Ocak) bitene kadar paket değişmesin; notlar Ocak ikinci yarısında tren head'inde [Ön] |
| S10 | Ba/Bs (`BaBsForms = 4`) | YMM teyidinden sonra pasifleştirilsin, silinmesin (D-16). UZ-A6 notu o zamana kadar Ba/Bs'den söz etmez |
