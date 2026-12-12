# 01 — Mevcut GöymenERP durumu: iş modülleri ve AI katmanı envanteri (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir**. Kaynak: `main@e84972a` üzerinde salt okunur kod/doküman denetimi.
> Build veya test koşulmadı; "kodda var" = kaynak main'de mevcut demektir, canlıda çalıştığı anlamına gelmez.
> Etiketler: **[KOD]** kaynak kodda doğrulandı · **[DOK]** yalnız dokümanda · **[KARAR]** `docs/decisions` kaydı ·
> **[ÇIKARIM]** ajan yorumu.

Bu dosyanın amacı, istenen her AI özelliğini "yeni" diye sunmadan önce mevcut olanla karşılaştırmaktır
(istem §2, soru 10).

## 1. Bağlayıcı çerçeve (değiştirilmez)

| Kaynak | Özet | Bu araştırmaya etkisi |
|---|---|---|
| DEC-AI-001…009 (`KARAR_SICILI.md` l.132–139) [KARAR] | AI isteğe bağlı; ERP AI olmadan çalışır; AI kendini onaylayamaz/yetki veremez; ham SQL yok; her yazma önizleme + kullanıcı onayı + idempotency; OCR nihai kayıt yazmaz; bulut default-deny | Her öneri bu sınırların içinde |
| AI-D1…AI-D6 (`SINAN_KARARLARI_2026-11-03_AI.md`) [KARAR] | Dış AI veri politikası; hassas veri yalnız takma adla ve izinli türde; sağlayıcı saklamaz/eğitmez | Sağlayıcı seçimi ve egress |
| AI-D10…AI-D21 (`SINAN_KARARLARI_2026-11-22_AI.md`) [KARAR] | Model-bağımsız gateway (mevcut OpenAI/Anthropic adaptörleri), sürekli öğrenen bilgi tabanı, onaycı yardımı, kişisel asistan + zamanlı görev, kazanılan otonomi | Anthropic çözümleri bu mimariye **eklenti** olarak girer, yerine geçmez |
| AI-D51…AI-D54 [KARAR] | Geri bildirim nedenleri, aylık tekil sayım, sabah özeti sınırı (kullanıcı/şirket başına 1), `settings.ai-gateway.manage` | Business Pulse karşılaştırması |
| **AI-D62** (`SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md` l.231) [KARAR] | Karşılaştırmaya Anthropic ve OpenAI girer; 150–200 maddelik kişisel verisiz soru seti **Ocak 2027**; karşılaştırma **Şubat 2027** test ortamında Sinan'ın anahtarlarıyla; **AI canlıda kapalı başlar** | Bütün takvim bu tarihe göre kurulur |
| **AI-D63** (aynı dosya l.232) [KARAR] | Şirket içi model şimdilik yok; belge ve e-posta serbest metnini okuma kapalı | OCR/belge Skill'leri canlıda kullanılamaz |
| **AI-D64** (aynı dosya l.233) [KARAR] | Buluta **yalnız kişisel veri içermeyen** sorular gider; **kişi adı veya para tutarı geçen içerik buluta hiç gitmez**, sistem reddeder | Finans AI tasarımını kökten belirler (bkz. `06_AI_MIMARISI...md` §3 "planla-ve-göster") |
| YOL-D3 (`SINAN_KARARLARI_2026-11-22_YOL_HARITASI.md`) [KARAR] | "İlk yıl resmî muhasebe ve e-Defter Mikro'da kalır"; ERP fiş ve KDV/tevkifat hazırlık verisini Mikro'ya aktaracak biçimde hazırlar (OPEN-016) | Muhasebe AI'ı resmî defter üretmez |
| YOL-D87 [KARAR] | Canlı: **1 Ocak 2027**, önce yalnız GDC; kesinti 31.12–03.01; kullanıcılar 4 Ocak'ta | Canlı öncesi yalnız doküman/geliştirme araçları |
| YOL-D65/D90 [KARAR] | On-prem sanal sunucu; internete kapalı; yalnız VPN | Bulut sesli ajan platformlarının ERP'yi webhook'la çağırması mümkün değil |
| YOL-D95/D96 [KARAR] | e-Belgeler ilk gün Mikro entegratörüyle; entegratör seçimi Ocak 2027 sonu | e-Belge AI'ı canlı sonrası |
| OPEN-014, OPEN-018, OPEN-020, OPEN-021 (`ACIK_KARARLAR.md`) [KARAR] | Hepsi KISMEN; OPEN-020: sağlayıcı, sözleşme, KVKK, aktivasyon açık, "Bulut çağrısı default-deny kalır" | Hiçbir öneri bunları kapatmaz |
| OPEN-015 / DEC-PERF-001 [KARAR] | Eşzamanlı kullanıcı sayısı bilinmiyor | Maliyet senaryoları varsayımdır |

## 2. Mevcut AI katmanı — kodda olan

**Genel durum:** AI katmanı büyük ölçüde **yazılmış, testli ve main'de** (Tren-2 squash `cf2d298`, PR #1209, 2 Aralık
2026), ama **tamamen kapalı** gelir: `appsettings.json` → `Ai:Enabled=false`, `AllowedTools=[]`,
`External.Providers=[]`, hiçbir izin hiçbir role verilmemiş. [KOD]

| Bileşen | Durum | Yer |
|---|---|---|
| Gateway sözleşmesi (READ/DRAFT/PREVIEW/WRITE portları, kanonik JSON, önizleme kimliği, audit bağlamı) | Var | `src/backend/BuildingBlocks/GoymenERP.BuildingBlocks/Ai/*.cs` (12 dosya), ADR-008 |
| Çalışma zamanı (soru hattı, ERP-000J §8 politika sırası, güvenlik olayları) | Var | `src/backend/GoymenERP.Api/Ai/**` (~100 dosya), `Program.cs:282,287,679-687` |
| Model rolü | Model **yalnız READ araç çağrısı planlar** (`IAiModelProviderV1.PlanAsync`); çıktısı güvenilmez sayılıp yeniden denetlenir | `Ai/AiAskService`, `Ai/Gateway/AiGateway.cs` |
| Kaynaklılık (grounding) | **"Sayılar yalnız araçtan"**: cevaptaki her sayı kaynakta birebir yoksa `CannotAnswer` | `AiGroundingValidator` |
| Anthropic/OpenAI adaptörleri | **Elle yazılmış JSON adaptörleri**; SDK/NuGet yok. `AnthropicMessagesProtocolAdapter` (`x-api-key`, `anthropic-version` yapılandırmadan) | `Ai/External/AiExternalProtocolAdapters.cs:56,126` |
| Ağ taşıyıcısı | **Yok** — yalnız `NoEgressAiExternalTransport` (kapalı) ve test taşıyıcıları | `Ai/External/AiExternalTransport.cs` |
| Doğal dil cevap üretici | **Yalnız `FakeAiAnswerComposer`**; gerçek (dış) composer yok | `AiRuntimeServiceCollectionExtensions.cs` |
| Araç kataloğu | `contracts/ai/tool-catalog-v1.json` → **33 READ aracı**; kodda katalog dışı ~15 "açık kayıt bağlamı" aracı daha; 3 Work komut aracı | `Ai/AiToolCatalog.cs`, modül `**/Ai/` klasörleri |
| Araç kabulü | Yalnız `Ai:AllowedTools` listesinde **ve** SHA-256 pin eşleşirse | `AiToolDescriptionPinV1` |
| Yazma hattı | Önizleme (15 dk, SHA-256) → onay → isteğe bağlı ikinci onay (farklı kişi + parola) → `ai:<previewId>` idempotency ile yürütme; kapalı liste ödeme/onay/dönem kapanışı/rol/politika yayınını reddeder | `Ai/Commands/AiCommandPipeline.cs`, `AiCommandClosedListV1.cs` |
| Bütçe defteri | Rezervasyon → kapanış; Europe/Istanbul ayı; tavan yoksa `BudgetExhausted` | Settings `AiBudgetLedgerEntries` |
| Egress/maske | `AiPseudonymizerV1`, `AiEgressRulesV1`, `AiOutboundTextScreenV1` (serbest metinde reddeder), varsayılan `UnconfiguredAiExternalEgressPolicySource` (deny) | BuildingBlocks/Ai |
| Prompt injection karantinası | `AiExternalContentQuarantineV1` | BuildingBlocks/Ai |
| Bilgi tabanı | `contracts/ai/decision-index-v1.json` (2,3 MB; `tools/generate_ai_decision_index.py`, kişi adları maskeli, bulut-uygun/yalnız-yerel etiketli) + `release-knowledge-v1.json`; **embedding/vektör deposu yok** | `contracts/ai/` |
| Zamanlı görev | Tek amaç `work.morning-summary.v1`; Work döngüsünün devamı olarak çalışır, özet deterministik sayımlara dayanır | `Api/Ai/ScheduledTasks/*` |
| Geri bildirim defteri | Var (AI-D51/D52) | `Ai/Feedback/AiFeedbackServiceV1.cs` |
| Belge/OCR | PDF metin çıkarma yerel; OCR motoru **yok** (`UnavailableAiDocumentOcr`) | `AiPdfTextExtractor` |
| Değerlendirme (eval) | Runner + Fake composer + %10 insan örneklemesi; `contracts/ai/eval/eval-set-v1.json` (150 karar sorusu + 20 sevkiyat senaryosu) | `Ai/Evaluation/*`, `tests/ai_eval_set` |
| Endpoint'ler | OpenAPI'de **41 AI operasyonu** (`/api/v1/ai/ask`, `/capabilities`, `/document-drafts`, `/scheduled-tasks*`, `/work-commands/*`, `/preparations/*`, `/record-emails/*`, `/external-read-pilot/read`, ayarlar) | `contracts/openapi/goymen-erp-v1.json` |
| İzinler | `ai.panel.use`, `ai.decisions.read`, `ai.document-drafts.prepare`, `ai.document-drafts.supplier-confirmation`, `ai.knowledge.approve`, `ai.email.send`, `settings.ai-gateway.manage` — **kayıtlı, hiçbir role verilmemiş** | `ErpPermissions.cs:1652,1811–1898` |
| Testler | `tests/GoymenERP.Ai.UnitTests`, ~95 `Ai*Tests*.cs` entegrasyon (gerçek SQL dahil), modül `*AiReadToolsTests` | `tests/` |

**Frontend [KOD]:**

| Bileşen | Durum |
|---|---|
| Sağ AI paneli | **Var** — `ai/AiPanel.tsx`, `shell/AppShell.tsx:622`; her sayfada aç/kapa; sekmeler: Sor (ERP/genel sohbet), Taslak, Ayar hazırlığı, Komutlar; durumlar: yükleniyor, kapalı, yetkisiz, araç yok, bütçe bitti, cevaplandı (kaynaklarla), cevaplanamadı |
| Açık kayıt bağlamı | Var — `ai/aiOpenRecordContext.ts` |
| Zamanlı görev UI | Var — `ai/ScheduledTasks.tsx`, `work/WorkMorningSummary.tsx` |
| AI yönetim ekranı | Var — `/ayarlar/yapay-zeka-ag-gecidi` (politika, kullanım, olaylar) |
| **AI Merkezi (AI-01/02/03)** | **Yok** (planlı, AI-20) |
| Komut paleti | Var — `shell/commandPalette/*`, **yalnız gezinme**, yazma yok |
| Global arama | Var — `search/*` (`GET /api/v1/search?q=`), AI'sız |
| **Sesli giriş** | **Yok** (getUserMedia/mikrofon kodu yok) |
| Grafik kütüphanesi | **Yok** (React 19, Vite 8, TanStack Query) |
| Tasarım sistemi | `docs/ui/UI_DESIGN_SYSTEM.md`: "sade, kurumsal, kontrollü"; lacivert sabit menü, tek ana mavi (#0B6FE8), ağır gölge/geniş gradyan **açıkça kaçınılır**; 320–380 px sağ AI/detay paneli; **"Premium Glass & Data Intelligence" adlı bir sistem veya cam (glass) stili repoda yok** |

**Claude Code geliştirme ortamı [KOD]:** `.claude/settings.json` (izinler; hook yok), `.claude/skills/` altında 11 repo
Skill'i (architecture-guard-repin, decision-docs-validation, ef-migration-forward-fix, frontend-screen-states,
k3-command-skeleton, main-merge-resync, openapi-regenerate, permission-capability-registration, recovery-inventory-repin,
review-signatures, test-naming-and-groups). `.mcp.json`, Agent SDK, `@anthropic-ai/*` veya `@modelcontextprotocol/*`
paketi **yok**. `CLAUDE.md` yok; kurallar `AGENTS.md`'de.

## 3. AI plan dokümanları ve gerçek durumları

| Doküman | İçerik | Not |
|---|---|---|
| `docs/delivery/AI_MERKEZI_PLAN_v1.md` | AI-0…AI-10 | Durum tablosu eski (11 Kasım); AI-3/6/8/9/10 kodda var |
| `docs/delivery/AI_TREN_PLANI_v2.md` | AI-11…AI-29 (gateway+eval, bilgi tabanı, okuma araçları, onaycı yardımı, belge taslağı, doğal dil sorgu, kişisel asistan, zamanlı görev, öğrenme, AI Merkezi ekranları, …, uzman ajanlar) | "Bugün" bölümü 22 Kasım'dan; AI-25, AI-27, AI-28/29 kodda yok |
| `docs/delivery/WORK_AI_TAMAMLAMA_PLANI_v1.md` | WP-A1…A6, B1…B5, C1…C10 | C4 hariç hepsinin kodu main'de (Tren-2) |
| `docs/features/ERP-000J_AI_GATEWAY_CONTRACT_v1.md` | Gateway sözleşmesi (736 satır) | Ön bilgi bölümü (`implementation_status: BLOCKED`) koda göre eski |
| `docs/delivery/KAPANIS_PLANI_v1.md` §7 İP-22 | AI-D59…D64 işleri | **BEKLİYOR**; AI-D59…D64 kodda referanssız |
| `docs/delivery/arastirma/work_ai/*` (22 Kasım) | Model/sağlayıcı/KVKK, KOBİ asistanları, kurumsal ERP AI, konuşma kontrolü teknikleri | Bu araştırma onları **tekrar etmez**, Anthropic'e özgü boşluğu doldurur |

## 4. İş modülleri — AI'nın yeniden kullanacağı yüzey

OpenAPI: **959 yol** (~295 GET, ~328 POST). Modül sahipli AI READ araçları `Modules/<Modül>/**/Ai/` altında. [KOD]

| Alan | Kodda olan (okuma) | Kodda **olmayan** (AI özelliği öncesi gereken deterministik servis) |
|---|---|---|
| Finans | Banka/kasa hesapları, ekstre içe aktarma (CSV/MT940/XLSX) + eşleştirme + parmak izi, tahsilat/ödeme, açık kalemler, cari defter/bakiye, kredi limiti/teminat, çek/senet portföyü, banka kredileri, kur, kur farkı hesabı (FNS-D158–D164) | **Nakit akışı tahmini** (13 haftalık plan FNS-D135 canlı sonrası, bayraklı), verilen çek/ciro (FNS-D147/148 kodda bulunamadı) |
| Muhasebe | Dönemler, yevmiye, mizan, hesap planı (salt okunur), fiş taslakları (sistem üretir, muhasebeci onaylar — KLN-D10), mali sınıflandırma | Resmî defter/e-Defter (Mikro'da, YOL-D3), Mikro aktarımı (OPEN-016, ALS-D135 kapalı) |
| Cari | Global taraf + şirket hesabı, kimlik geçmişi, birleştirme | **Müşteri/tedarikçi bakiye mutabakat mektubu** bulunamadı (yalnız şirketler arası mutabakat FNS-D132) |
| Satış | Talep, teklif, sipariş (fiyat, marj açıklaması, risk uyarısı), sözleşme, fatura, iade, sevk; raporlar: açık siparişler, kayıp fırsatlar, fiyat sapması | Müşteri kârlılık raporu (marj formülü SAT_S12 golden var; toplu müşteri kârlılığı raporu yok) |
| Satın alma | Talep, sipariş (kur, kabul, teyit), fatura (mükerrer kontrol, siparişsiz eşleştirme), UBL içe aktarma, hizmet siparişi, ek maliyet | Tedarikçi performans karnesi, HRC fiyat trend raporu |
| Stok | Pozisyon, hareket, etiket (rulo/demet kimliği, iz sürme, geri çağırma), sayım, fire, transfer, eksik uyarıları, depo bazlı hareketli ortalama maliyet | Ölü/yavaş stok ve devir hızı raporu (yalnız `stock-aging` var) |
| Üretim | Plan (girdi uygunluğu, termin önerisi, iş merkezi kuyruğu), emir (kütle dengesi, soy ağacı, maliyet izi TRY/USD), 5 süreç: dilme, soğuk haddeleme, boru-profil, boya, boyuna kesme; fason | Makine duruşu (bakım/CMMS ertelendi), vardiya fire karşılaştırma raporu |
| Lojistik | Yükleme talimatı, irsaliye, kantar farkı, fason teslim | — |
| Raporlama | **Yalnız 5 rapor**: `stock-aging`, `recall`, `party-aging` (0-30/31-60/61-90/90+), `otif`, `intercompany`; CSV/XLSX dışa aktarım, denetçi paketi | Yönetim görünümleri (gelir/tahsilat, nakit riski) **İP-21 planlı, yapılmadı** |
| Work | Tek iş kutusu (12 onay türü), onay kuralları, vekâlet, bildirim (anlık/özet), görev, not, sabah özeti (deterministik), zamanlayıcı (`Work:CollaborationScheduler`, varsayılan kapalı), outbox dağıtıcı (kapalı) | — |
| Belgeler | Belge kasası (kendi sunucu, 10 yıl, Defender taraması), PDF üretimi | e-Fatura/e-Arşiv/e-İrsaliye entegrasyonu (Mikro entegratörü; İP-23 bayraklı) |
| Kimlik/yetki | ~319 izin sabiti, kapsam (şirket/saha/lokasyon/iş merkezi), 16 rol taslağı, SoD (maker≠checker sahip serviste), audit aynı transaction'da (ADR-009), idempotency (ADR-011), CompanyId global filtre (ADR-002) | Grant/rol ataması insan kapısı |

## 5. İstenen özelliklerin mevcutla karşılaştırması (özet)

| İstenen | Mevcut karşılığı | Sonuç |
|---|---|---|
| ERP sidebar / floating assistant | Sağ AI paneli var | **Yeni değil** — yalnız gerçek composer + sağlayıcı aktivasyonu eksik |
| Global command palette | Gezinme paleti var | AI ile doğal dil komutu **eksik** (küçük ekleme) |
| Günlük şirket özeti (Business Pulse) | Work sabah özeti (deterministik) + `work.morning-summary.v1` zamanlı AI görevi | **Kısmen var** — modüller arası KPI içeriği eksik |
| Onay bekleyenler | Work iş kutusu + AI onay kartı (AI-D13) | **Var** |
| Vadesi geçen alacak | `finance.due-open-items` aracı + `party-aging` raporu | **Var** (tutarlar AI-D64 nedeniyle buluta gidemez) |
| Kaynak kayıt gösterimi | `AiGroundingValidator` + kaynak kartları | **Var** |
| Yetki sınırı, audit, prompt injection karantinası | Var | **Var** |
| Zamanlı görev | Var (tek amaç) | Genişletme gerekir |
| Kişisel hafıza | Work AssistantMemory (pilot kapalı) | Kısmen |
| Değerlendirme seti | 150 + 20 madde | Var; AI-D62 150–200 maddelik yeni set ister |
| Nakit akışı tahmini | Yok | **Önce deterministik servis** (FNS-D135, canlı sonrası) |
| Banka mutabakat **önerisi** | Ekstre eşleştirme deterministik var | AI yalnız "eşleşmeyen satır açıklaması/öneri" olarak eklenebilir |
| Cari mutabakat mektubu | Yok | Önce deterministik özellik + karar gerekir |
| Yönetim raporu / sunum | 5 rapor + dışa aktarım | Anthropic xlsx/pptx/docx Skill'leri burada değerli (bkz. 02, 05) |
| Sesli asistan | Yok | Yeni |
| AI Command Center | Yok (AI-20 planlı) | Yeni (mevcut tasarım sistemine uygun) |
| MCP sunucusu | Yok (WP-C8 dış okuma pilotu "MCP değil") | Gerekirse yeni (bkz. 06) |
