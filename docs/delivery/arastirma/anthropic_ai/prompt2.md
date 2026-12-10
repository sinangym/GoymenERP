# Prompt2 — GöymenERP × Anthropic: Yapay Zekâ Entegrasyonu Birleşik Araştırma Raporu

**Tarih:** 9 Aralık 2026 · **Kapsam:** Prompt1 "Anthropic Intelligence & Business Automation Master Plan" isteğinin
tüm araştırma, teknik denetim ve entegrasyon planlama çıktıları (önceki 13 dosyanın tek raporda birleşimi).

> **Durum:** Ajan araştırma çıktısıdır; **karar değildir, uygulama başlamamıştır.** Hiçbir paket kurulmadı, API anahtarı
> oluşturulmadı, harici servise bağlanılmadı, şirket verisi paylaşılmadı, commit/push/deploy yapılmadı. Mevcut iş
> kuralları, roller, onay mekanizmaları, veri modelleri ve canlıya geçiş planı değiştirilmedi. Kaynak önceliği
> AGENTS.md'deki gibidir; çelişkide `KARAR_SICILI.md` ve tarihli `SINAN_KARARLARI_*` dosyaları geçerlidir.

## Gösterim

- **[D] Doğrulanmış** — repo kodu/dokümanı veya resmî kaynakta okunarak teyit edildi.
- **[Ç] Çıkarım** — doğrulanmış bilgiden türetildi; ölçülmedi.
- **[Ö] Öneri** — onay bekleyen tavsiye.

Bölüm 1'de ayrıca **[KOD]** (kaynak kodda doğrulandı), **[DOK]** (yalnız dokümanda), **[KARAR]** (`docs/decisions`
kaydı) ve **[ÇIKARIM]** etiketleri kullanılır. Metindeki "06 §2" gibi atıflar **Bölüm 6, alt başlık 2** anlamına gelir.

## Yönetici özeti

**En önemli bulgu [D]:** GöymenERP'de AI katmanı **kodda büyük ölçüde hazır ama kapalı** (panel, gateway, 33+15 READ
aracı, önizleme/onay/yürütme hattı, bütçe defteri, audit, zamanlı sabah özeti). Eksik olan: gerçek Claude taşıyıcısı,
gerçek composer, rol grant'ları, ses ve Command Center ekranı. Anthropic plugin'leri **kod içermez**; değerleri iş akışı
ve talimat şablonlarıdır.

### İlk teslim sorularının kısa cevabı

1. **Claude Code'a eklenebilecek Anthropic çözümleri:** resmî plugin'ler (csharp-lsp, code-review, security-guidance,
   skill-creator, mcp-server-dev), Office skill'leri (docx/xlsx/pptx/pdf, Apache-2.0), Finance/SMB plugin'leri (inceleme
   amaçlı). [D] — 02
2. **Canlı ERP'de kullanılabilecek:** yalnız **Messages API + tool use** (+ prompt caching, structured outputs). Skills
   API, Files, Batch, MCP connector, Managed Agents ZDR dışı ve/veya public internet ister → canlıda yok. [D/Ç] — 02, 06
3. **Yalnız prompt/iş akışı olanlar:** Finance (8 skill) ve Small Business (44 skill) plugin'lerinin tamamı. [D] — 03, 04
4. **Yeniden kullanılabilir kod içerenler:** Office skill'lerinin Python betikleri; resmî C# SDK ve MCP C# SDK
   (Apache-2.0). Finance/SMB'de kod yok. [D] — 05
5. **Finance plugin'den alınabilecekler:** mutabakat/varyans analizi iş akışları, kontrol listeleri, rapor şablonları —
   TDHP/VUK/KDV/TFRS uyarlamasıyla; SOX uygulanmaz. Muhasebe yıl 1 Mikro'da olduğu için çoğu P6. — 03
6. **Small Business plugin'den alınabilecekler:** `shared/` kural dosyaları (ton, onay, güvenlik), müşteri takip ve
   tahsilat hatırlatma akışlarının yapısı; ABD bordro/vergi ve 35 MCP sunucusu alınmaz. — 04
7. **Sıfırdan yazılmayacaklar:** AI panel, gateway, araç kataloğu, onay hattı, audit, bütçe, zamanlı görev (zaten var);
   Claude istemcisi (C# SDK veya mevcut adaptör); skill yapısı (skill-creator). — 05, 06
8. **Yalnız connector değişikliği yetenler / iş mantığı değişikliği isteyenler:** SMB `~~` yer tutucuları ERP aracına
   bağlanabilir; ama Türkiye vergi/muhasebe, onay politikası ve tutar gizliliği iş mantığı değişikliği ister. — 04 §5
9. **ERP'de zaten var olanlar:** bkz. 01 §2–3 (panel, 41 AI endpoint, araçlar, önizleme/onay, eval seti, bilgi indeksi).
10. **MCP / AI Gateway gerekli mi:** Gateway **var ve gerekli**; MCP canlıda **gereksiz**, yalnız opsiyonel iç
    analist kullanımı (P5). — 06 §1, §4
11. **Agent SDK gerekli mi:** **Hayır** (canlı ERP için); geliştirmede Claude Code yeterli. — 06 §5
12. **ULTRON benzeri asistan nasıl eklenir:** mevcut AiPanel'e bas-konuş (PTT) → STT → mevcut AiAskService → READ
    araçları → deterministik şablon → TTS. Sürekli dinleme kapalı, ses onay değildir. — 08
13. **En iyi Türkçe ses çözümü:** Azure Speech tr-TR (phrase list, .NET SDK, container seçeneği); yerel alternatif
    faster-whisper (GPU). ElevenLabs Agents/Emergent uygun değil (ERP'nin internete açılmasını ister). — 08
14. **Türk muhasebesine uyarlanacak alanlar:** TDHP, VUK, KDV/tevkifat (KLN-D12), stopaj, kur farkı (FNS-D158–164),
    e-Belge/e-Defter (Mikro), Ba/Bs, TMS/TFRS/BOBİ FRS. — 03 §5
15. **En yüksek fayda / en düşük maliyet:** sabah özeti, vadesi geçen alacak + risk sorgusu, stok/üretim durum sorguları,
    teklif takip e-posta taslağı — hepsi mevcut araçlarla, Haiku/Sonnet ile ≈ $1–9/kullanıcı/ay. — 07, 10
16. **Canlı öncesi / sonrası:** Öncesi yalnız P0 (geliştirme araçları, doküman) ve AI-D62 hazırlığı; AI canlıda kapalı
    başlar, P1+ canlı sonrası. — 12
17. **Toplam süre ve aylık maliyet:** P0–P2 ≈ 6–9 hafta; işletme ≈ $50–250/ay (GDC ölçeği), senaryo tablosu 10'da. [Ç]
18. **İlk onaylanabilir paket:** "Paket A — Hazırlık": araştırma setini commit + draft PR, resmî geliştirme plugin'leri,
    4 proje skill taslağı, AI Lab tasarımı. ERP'ye, veriye, anahtara dokunmaz. — 12 §4

**Ek — açık kararlar:** 12 §3'teki 10 `NEEDS-SINAN` maddesi (AI-D64 maskeleme, KVKK, ses sağlayıcı, tasarım dili, C# SDK,
plugin kurulumu, MCP, mutabakat, canlı eşikleri, uyarı eşikleri).

## İçindekiler

1. Mevcut GöymenERP durumu: iş modülleri ve AI katmanı envanteri
2. Anthropic resmî araç ekosistemi: katalog, lisanslar, yüzey matrisi
3. Anthropic Finance eklentisi: analiz ve Türkiye uyarlaması
4. Claude for Small Business eklentisi: analiz
5. Hazır çözümlerin yeniden kullanım matrisi
6. AI mimarisi: Gateway, MCP, Agent SDK, araç kataloğu ve ajan yapısı
7. Modül bazlı AI yetenekleri ve proaktif otomasyon
8. ULTRON tarzı Türkçe sesli asistan ve AI Command Center
9. Güvenlik, yetki ve onay seviyeleri
10. Maliyet analizi
11. Test, kabul kriterleri ve AI Integration Lab
12. Yol haritası (P0–P6) ve ilk onaylanabilir paket
13. Erişilemeyen kaynaklar ve faz devir özeti

## Bölüm 1 — Mevcut GöymenERP durumu: iş modülleri ve AI katmanı envanteri


> Kaynak: `main@e84972a` üzerinde salt okunur kod/doküman denetimi.
> Build veya test koşulmadı; "kodda var" = kaynak main'de mevcut demektir, canlıda çalıştığı anlamına gelmez.
> Etiketler: **[KOD]** kaynak kodda doğrulandı · **[DOK]** yalnız dokümanda · **[KARAR]** `docs/decisions` kaydı ·
> **[ÇIKARIM]** ajan yorumu.

Bu dosyanın amacı, istenen her AI özelliğini "yeni" diye sunmadan önce mevcut olanla karşılaştırmaktır
(istem §2, soru 10).

### 1. Bağlayıcı çerçeve (değiştirilmez)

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

### 2. Mevcut AI katmanı — kodda olan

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

### 3. AI plan dokümanları ve gerçek durumları

| Doküman | İçerik | Not |
|---|---|---|
| `docs/delivery/AI_MERKEZI_PLAN_v1.md` | AI-0…AI-10 | Durum tablosu eski (11 Kasım); AI-3/6/8/9/10 kodda var |
| `docs/delivery/AI_TREN_PLANI_v2.md` | AI-11…AI-29 (gateway+eval, bilgi tabanı, okuma araçları, onaycı yardımı, belge taslağı, doğal dil sorgu, kişisel asistan, zamanlı görev, öğrenme, AI Merkezi ekranları, …, uzman ajanlar) | "Bugün" bölümü 22 Kasım'dan; AI-25, AI-27, AI-28/29 kodda yok |
| `docs/delivery/WORK_AI_TAMAMLAMA_PLANI_v1.md` | WP-A1…A6, B1…B5, C1…C10 | C4 hariç hepsinin kodu main'de (Tren-2) |
| `docs/features/ERP-000J_AI_GATEWAY_CONTRACT_v1.md` | Gateway sözleşmesi (736 satır) | Ön bilgi bölümü (`implementation_status: BLOCKED`) koda göre eski |
| `docs/delivery/KAPANIS_PLANI_v1.md` §7 İP-22 | AI-D59…D64 işleri | **BEKLİYOR**; AI-D59…D64 kodda referanssız |
| `docs/delivery/arastirma/work_ai/*` (22 Kasım) | Model/sağlayıcı/KVKK, KOBİ asistanları, kurumsal ERP AI, konuşma kontrolü teknikleri | Bu araştırma onları **tekrar etmez**, Anthropic'e özgü boşluğu doldurur |

### 4. İş modülleri — AI'nın yeniden kullanacağı yüzey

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

### 5. İstenen özelliklerin mevcutla karşılaştırması (özet)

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

---

## Bölüm 2 — Anthropic resmî araç ekosistemi: katalog, lisanslar, yüzey matrisi


> Kaynaklar bu oturumda resmî sayfalardan okundu; hiçbir şey kurulmadı,
> clone edilmedi, çalıştırılmadı. **[D]** Doğrulanmış · **[Ç]** Çıkarım.
> **Erişilemedi:** agentskills.io, privacy.claude.com, academy.claude.com (oturum ağ izni yok);
> support.claude.com/en/articles/7996868 (404); api.github.com bazı istekleri (rate limit; github.com HTML kullanıldı).
> **Kural:** Claude Code'a yüklenen bir Skill/Plugin **otomatik olarak canlı GöymenERP özelliğine dönüşmez** (istem §4).

### 1. Adres doğrulaması

| İstemdeki adres | Durum [D] |
|---|---|
| github.com/anthropics/skills | Aktif; `pushed_at` 2026-12-04; kökte SPDX lisans yok, lisans skill başına |
| github.com/anthropics/knowledge-work-plugins | Aktif; HEAD `ac1fedc8` (2026-12-08); Apache-2.0 |
| github.com/anthropics/claude-code | Aktif; **proprietary** (Commercial Terms); `plugins/` artık yalnız README → `claude-plugins-official` |
| github.com/anthropics/anthropic-cookbook | **`anthropics/claude-cookbooks`** olarak yeniden adlandırılmış görünüyor [Ç]; MIT |
| github.com/anthropics/anthropic-quickstarts | **`anthropics/claude-quickstarts`**'a yönleniyor; MIT |
| github.com/anthropics/claude-agent-sdk-python | Aktif; repo LICENSE MIT **ama** README: kullanım Commercial Terms'e tabi; v0.2.190 |
| github.com/anthropics/claude-agent-sdk-typescript | Aktif; **proprietary**; v0.3.340 |
| modelcontextprotocol.io / github.com/modelcontextprotocol | Aktif; spec MIT, en yeni şema 2026-07-28 |
| agentskills.io | Erişilemedi; `github.com/agentskills/agentskills` Apache-2.0 kod + CC-BY-4.0 doküman, "released as an open standard, originally developed by Anthropic" |
| anthropic.com, claude.com, platform.claude.com | Aktif (docs `platform.claude.com/docs`, Claude Code docs `code.claude.com/docs`) |

**Yeni bulunan resmî araçlar:** `anthropics/claude-plugins-official` (Apache-2.0), **resmî C# SDK** `anthropics/anthropic-sdk-csharp`
(NuGet `Anthropic` 13.18.0, 2026-12-07, Apache-2.0, GA, .NET Standard 2.0+, `IChatClient`), `anthropics/financial-services`
(Apache-2.0; GL Reconciler, Month-End Closer, Statement Auditor, KYC Screener…), **MCP C# SDK** `modelcontextprotocol/csharp-sdk`
(NuGet `ModelContextProtocol`, `.AspNetCore`, `.Extensions.Skills`…, 2.4.1 stabil, Apache-2.0, Microsoft ile ortak bakım).

### 2. `anthropics/skills` kataloğu (19 skill) [D]

Kurulum (Claude Code): `/plugin marketplace add anthropics/skills` → `/plugin install document-skills@anthropic-agent-skills`
(xlsx, docx, pptx, pdf) veya `example-skills@anthropic-agent-skills`. README feragati: "provided for demonstration and
educational purposes only".

| Skill | Ne yapar | Lisans | GöymenERP değerlendirmesi |
|---|---|---|---|
| **xlsx** | Excel/CSV oluşturma, formül, grafik | **Apache-2.0** (2026-11-06'dan beri, commit #2146) | Yönetim/mutabakat Excel'i, satın alma teklif karşılaştırması — geliştirme/analist ortamında hemen; canlıda API Skills ile (ZDR değil — bkz. §4) |
| **docx** | Word oluşturma/düzenleme, tracked changes | **Apache-2.0** | Mutabakat mektubu, teklif, karar dokümanı taslakları |
| **pptx** | PowerPoint oluşturma/düzenleme | **Apache-2.0** | Yönetim sunumu |
| **pdf** | PDF okuma/çıkarma/birleştirme/form | **Apache-2.0** | Geliştirmede faydalı; canlıda belge serbest metni AI-D63 nedeniyle **kapalı** |
| skill-creator | Skill yazma, eval (`evals.json`, with/without karşılaştırma, benchmark) | Apache-2.0 | `goymen-*` iç skill'lerini yazmak ve ölçmek için (P0) |
| mcp-builder | MCP sunucusu tasarım rehberi (Python FastMCP / TS SDK) | Apache-2.0 | Rehber; GöymenERP için uygulama C# MCP SDK ile olur |
| webapp-testing | Python Playwright ile web uygulaması testi | LICENSE.txt okunmadı (Apache [Ç]) | Repo zaten Playwright e2e kullanıyor; düşük ek değer |
| frontend-design | Bilinçli görsel tasarımlı UI | LICENSE.txt okunmadı | Command Center prototipi; tasarım sistemi kurallarıyla sınırlı |
| web-artifacts-builder | claude.ai için React/Tailwind artifact | LICENSE.txt okunmadı | Prototip/demo |
| claude-api | Claude API/SDK referansı | Apache-2.0 | Claude Code ile birlikte gelir; gateway geliştirmede |
| internal-comms | Durum raporu, bülten, olay raporu biçimleri | LICENSE.txt okunmadı | Haftalık yönetim raporu metin şablonu referansı |
| doc-coauthoring | Doküman birlikte yazma | **Lisans belirsiz** (LICENSE.txt yok) | Kullanmadan önce lisans netleşmeli |
| theme-factory, brand-guidelines | Tema / Anthropic marka kimliği | LICENSE.txt okunmadı | brand-guidelines Anthropic markasıdır → **kullanılmaz** |
| algorithmic-art, canvas-design, slack-gif-creator | Yaratıcı | LICENSE.txt okunmadı; `THIRD_PARTY_NOTICES.md` FFmpeg **GPL-3.0** | İlgisiz |
| academy-guide, discernment-nudge | Academy kurs önerisi / doğrulama soruları | Apache-2.0 | Düşük |

### 3. Resmî Claude Code eklentileri (`claude-plugins-official`, Apache-2.0) [D]

Kurulum: `/plugin install <ad>@claude-plugins-official` (resmî marketplace ilk oturumda otomatik eklenir).

| Eklenti | GöymenERP geliştirme değeri |
|---|---|
| **csharp-lsp**, **typescript-lsp** | .NET 10 ve React kod gezinme — yüksek |
| **code-review**, **pr-review-toolkit** | Mevcut "iki bağımsız exact-head review" kapısına **ek** (yerine geçmez) — yüksek |
| **security-guidance**, **claude-security** | AI kodu güvenlik incelemesi; `/security-review` ayrıca **yerleşik komut** |
| **skill-creator**, **plugin-dev**, **mcp-server-dev**, **hookify** | `goymen-*` iç skill'leri, olası GöymenERP MCP sunucusu, kural hook'ları |
| **claude-md-management**, **claude-code-setup** | AGENTS.md/kurallar bakımı (repo CLAUDE.md yerine AGENTS.md kullanıyor) |
| feature-dev, code-simplifier, commit-commands | Opsiyonel; repo kendi süreçlerine sahip |
| **mcp-tunnels** | Özel ağdaki MCP sunucusuna Anthropic tünel — **ZDR değil**, on-prem kuralına aykırı olabilir → kullanılmaz |
| ralph-loop, agent-sdk-dev, playground | Düşük |

Not: Claude Code yerleşik `/security-review`, `/code-review`, `/ultrareview` (bulut sandbox), `/simplify`, `/voice` (dikte)
komutları var. SQL Server için Anthropic yazarlı eklenti **yok** (Microsoft'un `azure-sql-developer` vb. üçüncü taraf).

### 4. Yüzey matrisi (hangi özellik nerede çalışır) [D, aksi belirtilmedikçe]

CC = Claude Code · Cowork · Chat = claude.ai · API = Messages API · SDK = Agent SDK · CMA = Managed Agents · ZDR = sıfır
veri saklama uygunluğu.

| Özellik | CC | Cowork | Chat | API | SDK | CMA | ZDR | GöymenERP canlı için |
|---|---|---|---|---|---|---|---|---|
| Skills | ✔ | ✔ | ✔ | ✔ `container.skills` + code execution; Skills API GA; ≤20/istek | ✔ | ✔ | **Hayır** | Canlıda ancak ZDR'siz kabul edilirse; gerek yok — araçlar yeterli |
| Hazır docx/pptx/xlsx/pdf | ✘ (plugin olarak kurulur) | ✔ [Ç] | ✔ | ✔ `skill_id` | repo ile | [Ç] | Hayır | Rapor dosyası üretimi .NET'te deterministik daha uygun (bkz. 05) |
| Plugins | ✔ | ✔ (LSP/bin hariç) | Kısmi | ✘ | ✔ | ✘ | — | Yalnız geliştirme/analist |
| Subagents | ✔ | ✔ | ✘ | advisor tool | ✔ | ✔ | — | Gerek yok (bkz. 06 §6) |
| Hooks | ✔ | ✔ | ✘ | ✘ | ✔ | permission policies | — | Geliştirme |
| Rules (CLAUDE.md, `.claude/rules`, AGENTS.md) | ✔ | kısmi | ✘ | system prompt | ✔ | system | — | Geliştirme |
| MCP | yerel+uzak | uzak (+yerel masaüstü) | uzak | **MCP connector beta**: yalnız public HTTP, yalnız tools | ✔ | ✔ | **Hayır** | API connector public URL ister → on-prem/VPN ERP'ye **uygun değil** |
| Tool use (custom, strict) | — | — | — | ✔ (Opus/Sonnet 5.5'te forced `tool_choice` 400) | ✔ | ✔ | ✔ | **Ana yol** |
| Structured outputs | — | — | — | ✔ | — | — | ✔ (şema ≤24 saat önbellek) | Plan çıktısı için |
| Prompt caching | iç | iç | iç | ✔ (okuma 0,05×) | iç | ✔ | ✔ | Maliyetin ana kaldıracı |
| Batch API | — | — | — | ✔ %50 | — | ✘ | **Hayır** (29 gün) | Gece raporları ZDR'siz kabul edilirse |
| Files API | — | — | — | ✔ GA | — | ✔ | **Hayır** | Gerek yok |
| Vision/PDF (inline) | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | Belge serbest metni AI-D63 ile kapalı |
| Citations | — | — | — | ✔ (structured outputs ile birlikte 400) | — | — | ✔ | Bilgi tabanı cevaplarında |
| Web search | ✔ | ✔ | ✔ | ✔ $10/1.000; `allowed_callers:["direct"]` ile ZDR | ✔ | ✔ | koşullu | Sistem dışı araştırma (AI-D15) ayrı karar |
| Web fetch | ✔ | ✔ | [Ç] | ✔ ücretsiz | ✔ | ✔ | koşullu | Aynı |
| Code execution | Bash | bulut | ✔ | ✔ 1.550 saat/ay ücretsiz, sonra $0,05/saat | Bash | sandbox | **Hayır** (30 gün) | Kullanılmaz (hesap backend'de) |
| Computer use | — | ✔ | Chrome | ✔ `computer_toolset_20260801` | — | — | ✔ | **Kullanılmaz** (ERP'yi ekran üzerinden sürmek güvenlik ve audit kurallarına aykırı) |
| Streaming | — | — | — | ✔ (C# `IAsyncEnumerable`) | ✔ | SSE | ✔ | Panel/ses |
| Context mgmt (compaction, context editing) | ✔ | — | — | beta | ✔ | ✔ | ✔ (compaction HIPAA hariç) | Uzun sohbet |
| Memory | CLAUDE.md/auto | Projects | ✔ | memory tool (client-side) | ✔ | memory stores | ✔ | Mevcut Work AssistantMemory |
| Agent evaluations | `claude plugin eval`, skill-creator | — | — | eval rehberi | — | Outcomes | — | Mevcut eval runner + AI-D62 seti |
| Managed Agents | — | — | — | ayrı yüzey (beta) | — | ✔ $0,08/session-saat | **Hayır** | Uygun değil (veri Anthropic sandbox'ında; on-prem) |
| Voice | `/voice` dikte | dikte | voice mode | **Yok** | — | — | — | Üçüncü taraf STT/TTS (bkz. 08) |

### 5. Veri saklama, eğitim, yerleşim (AI-D5 için kritik) [D]

- Ticari Şartlar: "Anthropic may not train models on Customer Content from Services." → AI-D5 "eğitimde kullanmama"
  şartını sözleşme düzeyinde karşılar. Sözleşme/DPA ve KVKK değerlendirmesi yine OPEN-020 insan kapısıdır.
- Varsayılan saklama: prompt/çıktı varsayılan saklanmıyor, **istisna**: Covered Models (**Fable/Mythos**) 30 gün zorunlu
  saklama ve Legacy ZDR ile kullanılamaz → GöymenERP için **Opus 5.5 / Sonnet 5.5 / Haiku 5.5** seçilmeli. [Ç]
- Politika ihlali bayraklanan içerik ZDR olsa bile **2 yıla kadar** saklanabilir.
- **ZDR** satış ekibiyle organizasyon bazında açılır; ZDR'li organizasyon **tarayıcıdan API çağıramaz** (zaten GöymenERP
  backend'den çağırır).
- **ZDR kapsamı dışında:** Skills, Files API, Batch, code execution, MCP connector, Managed Agents, message threads,
  dinamik filtreli web araçları. → AI-D5 "saklamama" şartı katı uygulanırsa canlı GöymenERP'de yalnız **Messages API
  + custom tool use + caching + structured outputs + citations** kullanılabilir.
- **Veri yerleşimi:** `inference_geo` yalnız `global` veya `us` (us 1,1× fiyat); **AB/TR seçeneği yok** → KVKK yurt dışı
  aktarım değerlendirmesi gerekir (OPEN-020). Standart ticari saklama gün sayısını veren privacy.claude.com sayfası
  **erişilemedi**.

### 6. Claude for Small Business / Financial Services [D]

- **Claude for Small Business:** Cowork'te çalışan eklenti (`/smb-onboard`), 43 iş akışı, ~37 connector; varsayılanda
  göndermeden/yayınlamadan/ödemeden önce onay bekler; ayrı fiyatı yok, ücretli planlarda (Pro/Team). Analiz: `04_…md`.
- **Claude for Financial Services:** model + uygulama + veri connector'ları (LSEG, FactSet, S&P, Moody's) + uygulama
  desteği paketi, fiyat açıklanmamış; eklenti reposu `anthropics/financial-services` (Apache-2.0). Yatırım bankacılığı
  odaklı; GL Reconciler / Month-End Closer metodoloji referansı olarak `03_…md` ile aynı sınıfta (D).

### 7. Fiyatlar (9 Aralık 2026) [D]

| Kalem | Fiyat |
|---|---|
| Opus 5.5 | $4 / $20 per MTok (cache okuma $0,20) |
| Sonnet 5.5 | $2 / $10 (cache okuma $0,10) |
| Haiku 5.5 | $0,10 / $0,50 (≤100k token istem; cache okuma $0,01) |
| Cache yazma | 5 dk 1,25×, 1 saat 2× |
| Batch | %50 indirim |
| Web search | $10 / 1.000 arama; web fetch ücretsiz |
| Code execution | 1.550 saat/ay ücretsiz, sonra $0,05/saat/konteyner |
| Managed Agents | token + $0,08/session-saat |
| Pro | $20/ay ($17 yıllık) |
| Max / Ultra | $100 / $200 |
| Team | Standard $20 (yıllık) / $25; Premium $100 / $125; en az 2 koltuk |
| Enterprise | $20/koltuk + kullanım API fiyatıyla; en az 20 koltuk |
| **Abonelik API'yi kapsar mı?** | **Genelde hayır** (support 9876003). İstisna: Max/Ultra/Team aylık API kredisi ($100/$200/≤$500); API, Managed Agents ve Agent SDK'da geçer, Claude Code'da geçmez |

### 8. Anthropic yapımı / üçüncü taraf ayrımı

| Anthropic resmî | Üçüncü taraf (bu araştırmada geçen) |
|---|---|
| skills, knowledge-work-plugins (Anthropic klasörleri), claude-plugins-official `/plugins`, claude-code, Agent SDK, C# SDK, claude-cookbooks, claude-quickstarts, financial-services, MCP spec (Anthropic kökenli, topluluk yönetimi) | knowledge-work-plugins'teki 101 partner eklentisi (intuit-quickbooks, netsuite-*, zapier…), claude-plugins-official `/external_plugins`, MCP C# SDK (Microsoft ortak), Emergent, ElevenLabs, CodeXR, Azure/Google/Deepgram ses, LiveKit, Pipecat |

---

## Bölüm 3 — Anthropic Finance eklentisi: analiz ve Türkiye uyarlaması


> Kurulum yapılmadı, üçüncü taraf kodu çalıştırılmadı; dosyalar
> raw.githubusercontent.com'dan düz metin olarak okundu.
> **[D]** Doğrulanmış (kaynakta okundu) · **[Ç]** Çıkarım · **[Ö]** Öneri.

### 1. Kimlik

| Alan | Değer | Tür |
|---|---|---|
| Depo | https://github.com/anthropics/knowledge-work-plugins/tree/main/finance | [D] |
| Geliştirici | Anthropic (resmî) | [D] |
| Okunan commit | `ac1fedc80c3113d3e2dee55b7c5a17ff887d0c25` (2026-12-08T22:43Z, depo HEAD) | [D] |
| Eklenti sürümü | `plugin.json` → `finance` **1.3.0**; klasörde son değişiklik 21 Eyl 2026 (`c71b6f3`) | [D] |
| Lisans | **Apache-2.0** (kök `LICENSE` ve `finance/LICENSE`) — ticari kullanım, değiştirme, fork serbest; NOTICE/değişiklik bildirimi (Apache §4) | [D] |
| Ürün sayfası | https://claude.com/plugins/finance (Cowork için "Install in Cowork" bağlantısı) | [D] |
| Hedef yüzey | "Built for Claude Cowork, also compatible with Claude Code" (kök README) | [D] |

**Kurulum komutları güncel mi?** Evet [D] — README ve code.claude.com dokümanıyla uyumlu:

```
claude plugin marketplace add anthropics/knowledge-work-plugins
claude plugin install finance@knowledge-work-plugins
```

Oturum içinde `/plugin marketplace add …` / `/plugin install …`; proje kapsamı için `--scope project`
(`.claude/settings.json` → `enabledPlugins`). Bu marketplace'te otomatik güncelleme **varsayılan kapalı**.
Kaynak: https://code.claude.com/docs/en/discover-plugins. **Bu oturumda kurulum yapılmadı** (izin yok, istem §24).

### 2. Gerçek içerik envanteri [D]

Klasör: `.claude-plugin/plugin.json`, `.mcp.json`, `CONNECTORS.md`, `LICENSE`, `README.md`, `skills/<8>/SKILL.md`.
**`commands/`, `scripts/`, `agents/`, `hooks/`, `references/` yok.** Komutlar 13 Mart 2026'da skill'e taşındı
(commit `2d6f7e2` "Migrate commands to skills across all plugins"); README ve claude.com sayfası hâlâ "Commands" tablosu
gösteriyor.

| İstenen ad | Gerçek | Çağrı | İçerik türü | Veri bağlantısı | ABD varsayımı |
|---|---|---|---|---|---|
| journal-entry-prep | Var, `user-invocable: false` (186 satır) | Model arka planda yükler | Metodoloji + kontrol listesi: tahakkuk türleri, amortisman yöntemleri, onay matrisi, 9 yaygın hata | Yok | Hafif (ASC 606 dili, ABD bordro) |
| /journal-entry | Skill `journal-entry` (131 satır) | `/finance:journal-entry <tür> [dönem]` (gövdede yanlışlıkla `/je`) | 5 adımlı iş akışı: veriyi `~~erp`/`~~data warehouse`'tan çek → türe göre **model hesaplar** → Markdown fiş şablonu → 11 maddelik kontrol → çıktı | `~~erp`, `~~data warehouse` | Orta |
| reconciliation / /reconciliation | Tek skill `reconciliation` (175 satır) | `/finance:reconciliation <hesap> [dönem]` | GL↔alt defter, banka, şirketler arası mutabakat metodolojisi; kalem kategorileri (zamanlama/düzeltme/inceleme), yaşlandırma biçimi, eskalasyon eşikleri (>$10K, >$50K, >60/90 gün) | **Yok** (connector çağırmıyor) | Eşikler USD "örnek" |
| financial-statements | Var (335 satır) | `/finance:financial-statements <sıklık> <dönem>` | Gelir tablosu/bilanço/nakit akış şablonları, varyans formülleri, önemlilik eşikleri, US GAAP sunum (ASC 220/210/230, IAS karşılıkları), dönem sonu düzeltmeleri | `~~erp`, `~~data warehouse` | **Evet** (US GAAP öncelikli) |
| /income-statement | **Dosya yok**; işlevi `financial-statements` karşılar | — | — | — | — |
| variance-analysis | Var (266 satır) | `/finance:variance-analysis <kalem> <dönem> vs <karşılaştırma>` | Fiyat/miktar, oran/karma, kadro, harcama kategorisi ayrıştırma formülleri; eşik çerçevesi; anlatı yapısı; metin şelale | Yok | Örnek USD; yöntem evrensel |
| close-management | Var, `user-invocable: false` (221 satır) | Arka planda | Ay sonu takvimi (T+1…T+5), bağımlılık haritası, kritik yol, 3/5 günlük kapanış | Yok | Hafif |
| audit-support | Var, `user-invocable: false` (374 satır) | Arka planda | SOX 404 kontrol testi metodolojisi, örneklem, workpaper, eksiklik sınıflandırması, ITGC | Yok | **Tamamen SOX/PCAOB** |
| /sox-testing | Skill `sox-testing` (218 satır) | `/finance:sox-testing <kontrol alanı> [dönem]` (gövdede `/sox`) | Kontrol matrisi, örneklem tablosu, workpaper şablonu; **rastgele seçim modele bırakılmış, RNG kodu yok** | Popülasyon kullanıcıdan | **Evet** |

**Sayılar:** 8 skill (5 çağrılabilir + 3 arka plan), **0 komut dosyası, 0 satır hesaplama kodu**. Kök README:
"markdown and JSON, no code, no infrastructure, no build steps". [D]

**`.mcp.json`:** snowflake (URL boş), databricks (URL boş), bigquery, slack, google calendar (URL boş), gmail (URL boş).
**ERP sunucusu yok.** CONNECTORS.md'de `~~erp` satırı: "no supported MCP servers yet" (NetSuite, SAP, QuickBooks, Xero
önerilir). [D]

**Connector soyutlaması:** "`~~category` as a placeholder for whatever tool the user connects in that category … any MCP
server in that category works." Skill gövdelerinde fiilen kullanılan yer tutucular yalnız `~~erp` ve `~~data warehouse`
(journal-entry, financial-statements). Diğer 6 skill saf metodoloji. [D]

### 3. Hangi parça hazır? (istem §5)

| Parça | Finance eklentisinde var mı | Not |
|---|---|---|
| Prompt | **Evet** | Bütün değer burada |
| İş akışı | **Evet** (metin) | Adım listeleri |
| Hesaplama kodu | **Hayır** | Tahakkuk, amortisman, varyans, örneklem büyüklüğü **LLM'e yaptırılıyor** |
| Veri bağlantısı / connector / MCP | **Yalnız yer tutucu** | ERP MCP sunucusu yok |
| Rapor şablonu | **Evet** (Markdown) | Fiş, gelir tablosu, mutabakat, şelale |
| Kontrol listesi | **Evet** | Kapanış, fiş kontrolü, SOX |
| Kullanıcı arayüzü | **Hayır** | Claude Code/Cowork sohbeti |
| Onay mekanizması | **Hayır** | Yalnız metinde "onay al" telkini |

**Sonuç [Ç]:** Finance eklentisi **tamamlanmış muhasebe yazılımı değildir**; deneyimli bir kontrolörün metodoloji notları
ve şablonlarıdır. GöymenERP'nin mimari değişmezi "Formula/UI/report aynı deterministic backend calculator'ı kullanır"
ve "Fiyat/formül/toleransı ekran içinde yeniden yazma" yasağıyla, hesaplama adımları **olduğu gibi canlıya alınamaz**.

### 4. Neler yeniden kullanılabilir? (soru 5)

| Parça | Sınıf (bkz. 05) | Nasıl kullanılır | Ne değişmeli |
|---|---|---|---|
| reconciliation metodolojisi | **C** | Banka/cari mutabakat **öneri metni** ve "eşleşmeyen kalem açıklaması" için prompt şablonu; kalem kategorileri (zamanlama/düzeltme/inceleme) Finans ekstre eşleştirmesinin AI açıklamasına uyar | USD eşikleri → TL ve Settings'ten yapılandırılabilir (AGENTS.md "hard-coded tolerance kullanma"); eşleştirme deterministik kalır (FNS-D130/131) |
| variance-analysis teknikleri | **C** | Fiyat/miktar/karma/kur/fire ayrıştırma **formüllerinin spesifikasyon kaynağı**; formül backend calculator'a yazılır, golden test ile kilitlenir; AI yalnız anlatı üretir | Formüller ChatGPT/Sinan golden sürecinden geçmeli (formül = K3) |
| close-management takvimi | **C** | Dönem kapanış kontrol listesi taslağı; Work modülünde görev şablonu olarak | Türkiye adımları eklenmeli (§5); Mikro ilk yıl resmî defter (YOL-D3) |
| journal-entry-prep hata listesi | **D** | Fiş taslağı incelemesinde "dikkat edilecekler" bilgi kartı | TDHP, VUK, KDV/tevkifat (KLN-D12: 391 = KDV − tevkifat) |
| financial-statements şablonları | **D** | Yönetim raporu biçim referansı | US GAAP → TMS/TFRS veya BOBİ FRS sunumu; resmî tablo Mikro'da |
| journal-entry iş akışı | **D** | Mevcut "sistem fiş taslağı üretir, muhasebeci onaylar" (KLN-D10) zaten daha güçlü; yalnız açıklama dili referansı | LLM fiş hesaplamaz |
| audit-support / sox-testing | **D/E** | İç kontrol ve örneklem **rehberi** olarak okunabilir | SOX'un Türkiye'de yasal karşılığı yok; canlı ERP'de kullanılmamalı. Örneklem gerekiyorsa deterministik RNG + audit |
| CONNECTORS.md `~~erp` düzeni | **B** | Claude Code/Cowork'te geliştirici/analist kullanımı için bir GöymenERP MCP sunucusu ileride bağlanabilir | Yalnız salt okunur, şemalı, CompanyId filtreli araçlar (bkz. 06) |

**Doğrudan kullanılabilir (A) parça yoktur** — Türkçe/Türkiye bağlamı ve deterministik hesap kuralı nedeniyle. [Ç]

**Geliştirme ortamında kullanım [Ö]:** Eklenti, Claude Code'a kişisel kapsamda (`--scope user`) kurularak muhasebe/finans
ekibinin **sentetik veya kendi yapıştırdığı anonim veriyle** metodoloji asistanı olarak denenebilir. Bu, canlı GöymenERP
özelliği **değildir**; şirket verisi buraya yapıştırılırsa AI-D64 ve OPEN-020 kuralları ihlal edilir.

### 5. Türkiye'ye uyarlanması gereken alanlar (soru 15)

Bu tablo hukuki görüş değildir; mevzuat maddeleri mali müşavir/YMM teyidi gerektirir (**M**).

| Alan | Eklentideki karşılık | Türkiye gereksinimi | GöymenERP'de mevcut durum |
|---|---|---|---|
| Hesap planı | Serbest "account code" | **Tekdüzen Hesap Planı** (MSUGT); 120/320/391/191 vb. | FNS-D140: üç şirket aynı TDHP ana planı + şirket alt hesapları; KIM-D72/D92 cari 120/320 kodları |
| Yevmiye/fiş | Auto-reverse tahakkuk | VUK defter-belge düzeni, yevmiye madde numarası, e-Defter berat | Fiş taslağı + muhasebeci onayı (KLN-D10); resmî defter **Mikro'da** (YOL-D3) |
| KDV | Yok | Çoklu oran, istisna (ihracat, ihraç kayıtlı — SAT-D73), indirim/iade | KLN-D13 çoklu oran; Settings tax-master |
| Tevkifat | Yok | KDV tevkifatı (demir-çelik dahil kısmi tevkifat oranları — **M**) | KLN-D12: 391 = KDV − tevkifat |
| Stopaj | ABD bordro vergisi | GV stopajı (serbest meslek, kira vb.) | Bordro ertelendi (ERTELENEN_KAPSAM) |
| Kur farkı | "FX revaluation" | VUK 280 değerleme, gerçekleşen/gerçekleşmeyen kur farkı, TCMB kuru | FNS-D158–D164: ERP hesaplar, resmî kur farkı fişi Mikro'da; SAT-D54/55 kur günü |
| e-Fatura/e-Arşiv/e-İrsaliye | Yok | GİB e-Belge, entegratör | İlk gün Mikro entegratörü (YOL-D96); ERP'den ilk belge e-İrsaliye (canlı sonrası) |
| e-Defter | Yok | Aylık berat, saklama | Mikro (YOL-D3) |
| Ba/Bs | Yok | 5.000 TL üstü formlar (**M**: güncel had teyit) | Mikro; Settings yasal takvim kataloğunda var |
| Finansal raporlama çerçevesi | US GAAP / IAS | **TMS/TFRS** (bağımsız denetime tabi ise) veya **BOBİ FRS**; vergi tabanlı tablolar (**M**: şirketin tabi olduğu çerçeve teyit) | Resmî tablolar Mikro; ERP yönetim raporu |
| İç kontrol | SOX 404 | Yasal SOX yok; TTK denetim, şirket içi kontrol; görev ayrılığı | SoD (maker≠checker) sahip serviste |
| Kapanış adımları | 5 günlük ABD kapanışı | KDV beyannamesi (ayın 28'i — **M**), muhtasar, e-Defter beratı, Ba/Bs, kur değerlemesi, amortisman, karşılıklar | Settings `legal-deadline-calendar` |
| Mutabakat | Banka/GL/IC | Banka + **cari mutabakat mektubu** (TTK uygulaması) + şirketler arası | Banka eşleştirme ve IC mutabakat var; cari mutabakat mektubu **yok** |

**Yabancı GAAP/SOX kuralları doğrudan uygulanmaz** (istem §6). Bu uyarlama, eklentinin forklanıp `goymen-finance-ai`
iç Skill'i olarak yeniden yazılmasıyla yapılabilir (bkz. Bölüm 12 §2); canlı ERP özelliği
ise ayrıca backend servisi + araç + UI gerektirir.

### 6. AI-D64 etkisi (kritik) [Ç]

AI-D64: "Kişi adı ya da para tutarı geçen içerik buluta hiç gitmez." Finance eklentisinin her iş akışı tutarlarla
çalışır. Bu nedenle canlı GöymenERP'de bulut Claude ile finans analizi **ancak şu desenle** mümkündür:

1. Kullanıcının sorusu (tutar/kişi adı içermiyorsa) buluta gider; model **yalnız araç çağrısı planlar** (mevcut
   `PlanAsync` tasarımı zaten böyle).
2. ERP aracı tutarları **sunucuda** hesaplar; cevap **deterministik şablonla** sunucuda oluşturulur
   (`AiGroundingValidator` sayıları zaten araç sonucundan ister).
3. Tutar içeren araç sonucu modele **geri gönderilmez**; model yalnız yapı/etiket/durum gibi tutarsız özet görür.

Bunun "maskelenmiş tutar" (ör. `{{TUTAR_1}}`) ile modele geri verilmesinin AI-D64 kapsamında izinli olup olmadığı
**karar değildir** → `NEEDS-SINAN` adayı (bkz. `12_...md` §7). Varyans anlatısı, nakit yorumu gibi "tutarı yorumlayan"
özellikler, şirket içi model (AI-D63, OPEN-014) veya ayrı karar olmadan buluta gidemez.

---

## Bölüm 4 — Claude for Small Business eklentisi: analiz


> Kurulum yapılmadı, kod çalıştırılmadı.
> **[D]** Doğrulanmış · **[Ç]** Çıkarım · **[Ö]** Öneri.

### 1. Kimlik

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

### 2. Gerçek envanter [D]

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

#### İstenen isimler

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

### 3. Connector soyutlaması ve QuickBooks/Xero/NetSuite/Shopify/Stripe/HubSpot bağlantılarının GöymenERP'ye uyarlanması

- `~~` yer tutucusu **yok**. `shared/connector-neutrality.md` kategori tablosu satıcı adı listeler: "Accounting ledger =
  MYOB, NetSuite, QuickBooks, Xero, Zoho Books" vb. Listede olmayan araç `build-connector`'a yönlendirilir. [D]
- Skill'lerde satıcıya özgü MCP araç adları ve tuzak dosyaları var (`qbo_accounting_get_ap_aging_detail`,
  `myob_get_profit_loss`, `quickbooks-report-traps.md`, `connector-call-shapes.md`). [D]
- **Sonuç [Ç]:** QuickBooks/Xero/NetSuite/Shopify/Stripe/HubSpot bağlantıları GöymenERP'ye "uyarlanamaz" — bunlar o
  satıcıların kendi MCP sunucularıdır. Uyarlanabilen şey **iş akışı metni**dir: bir GöymenERP MCP sunucusu "ledger"
  kategorisine eklenir, fork'ta `connector-neutrality.md`, `smb-router/reference/connector-map.md` ve ilgili
  `data_sources.md` dosyaları GöymenERP araç adlarıyla yazılır. `build-connector`'ın "Zapier, doğrudan API yok" ilkesi
  GöymenERP'nin kendi şemalı araç yaklaşımıyla **çelişir**; fork'ta çıkarılmalı.

### 4. Yalnız connector değişikliği mi, iş mantığı değişikliği mi? (soru 8–9)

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

### 5. En değerli parçalar [Ç]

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

### 6. Mevcut GöymenERP ile örtüşme (soru 10)

| SMB iş akışı | GöymenERP'de zaten olan | Fark |
|---|---|---|
| business-pulse / monday-brief | Work sabah özeti (deterministik sayımlar, `GET /api/v1/work/morning-summary`) + AI zamanlı görev `work.morning-summary.v1` (AI-D53: kullanıcı/şirket başına 1) | Satış/üretim/nakit KPI'ları özete eklenmemiş; yönetim görünümleri İP-21 planlı |
| invoice-chase | `finance.due-open-items`, `party-aging` raporu, kayıt e-postası önizleme/onay (`/api/v1/ai/record-emails/*`, AI-D55/56) | Türkçe ton şablonu ve toplu taslak ekranı |
| report-builder | 5 rapor + CSV/XLSX + kayıtlı görünümler | Doğal dil → rapor tanımı (AI-16 planlı) |
| ap-processor | Satın alma fatura mükerrer kontrolü, siparişsiz eşleştirme, UBL içe aktarma | Belge serbest metni AI-D63 nedeniyle kapalı; e-Fatura UBL yapısal okunabilir |
| month-end-prep | Banka ekstre eşleştirme, IC mutabakat, dönem yaşam döngüsü | Kapanış kontrol listesi Work görevi olarak yok |
| inventory-planner | `shortage-warnings`, future allocations, üretim planı girdi uygunluğu | Yeniden sipariş önerisi/MRP yok |
| build-agent | AI-D19 (b) tarif kütüphanesi planı (AI-25) | Kodda yok |

### 7. Uyarı: `emergent` connector'ı [D]/[Ç]

small-business `.mcp.json` bir **emergent** MCP sunucusu içeriyor ve `build-connector` Emergent'i seçenek olarak anıyor.
Videodaki "ULTRON" ile ilişkilendirilen Emergent, bu eklentide "uygulama/connector üretme" platformu olarak geçer.
GöymenERP için anlamı: Emergent ile üretilmiş bir arayüz, ERP verisini üçüncü taraf platform üzerinden geçirir;
on-prem/VPN (YOL-D65/D90) ve AI-D5/D64 kurallarıyla uyumsuzdur (bkz. `08_SESLI_ASISTAN_VE_AI_KOMUTA_MERKEZI.md`).

---

## Bölüm 5 — Hazır çözümlerin yeniden kullanım matrisi


> Tam alan seti (istem §17'deki 30 alan) makine okunur biçimde:
> `05_YENIDEN_KULLANIM_MATRISI.csv` (aynı klasörde, ayrı dosya). Bu dosya özet ve gerekçedir.
> Süre/maliyet tahminleri **[Ç]** kaba aralıktır (geliştirici-gün = 1 deneyimli geliştirici × 1 gün); gerçek SQL, CI ve
> iki bağımsız K3 review süreleri dahildir ama ölçülmemiştir.

### Sınıflar

- **A** Doğrudan kullanılabilir · **B** Küçük adapter/yapılandırma · **C** İş mantığı uyarlaması · **D** Yalnız mimari/prompt/iş
  akışı referansı · **E** Kullanılmamalı
- Ortam: **GEL** geliştirme ortamı · **CANLI** canlı ERP · **AISRV** bağımsız AI servisi · **MCP** · **ARKA** arka plan
  otomasyonu · **YÖN** yönetici asistanı · **ÇAL** çalışan asistanı

### Matris (özet)

| # | Çözüm | Geliştirici | Lisans | Sınıf | Ortam | GöymenERP'deki yer / gerekçe | Süre [Ç] |
|---|---|---|---|---|---|---|---|
| 1 | csharp-lsp, typescript-lsp eklentileri | Anthropic | Apache-2.0 | **A** | GEL | Claude Code'da .NET/React gezinme; kurulum geliştirici kararı | 0,5 gün |
| 2 | code-review / pr-review-toolkit eklentileri | Anthropic | Apache-2.0 | **A** | GEL | Mevcut review kapısına ek görüş; K3 iki bağımsız review'un yerine geçmez | 0,5 gün |
| 3 | `/security-review` (yerleşik) + security-guidance | Anthropic | Commercial Terms / Apache-2.0 | **A** | GEL | AI/egress kodunda ek güvenlik taraması | 0 |
| 4 | skill-creator (skill + eval) | Anthropic | Apache-2.0 | **A** | GEL | `goymen-*` iç skill'lerini yazma/ölçme | 0,5 gün |
| 5 | document-skills: xlsx, docx, pptx, pdf | Anthropic | Apache-2.0 (2026-11-06'dan beri) | **A** (GEL) / **C** (CANLI) | GEL, YÖN | GEL: analistin sentetik/izinli veriyle rapor, sunum, mutabakat belgesi üretmesi. CANLI: API Skills ZDR değil + AI-D64 → canlı rapor dosyası .NET'te deterministik üretilmeli (mevcut DocumentGeneration + CSV/XLSX dışa aktarım); Skill yalnız biçim referansı | GEL 0,5 gün; CANLI 5–10 gün (deterministik şablon) |
| 6 | Resmî C# SDK (NuGet `Anthropic` 13.x) | Anthropic | Apache-2.0 | **B** | CANLI, AISRV | Mevcut elle yazılmış `AnthropicMessagesProtocolAdapter` yerine veya altında taşıyıcı; **ancak** repo SDK'sız elle yazılmış adaptör + pin + egress filtresi tasarımını seçmiş; SDK eklemek NuGet/supply-chain ve recovery envanteri etkisi yaratır → karar gerektirir. Alternatif: SDK'sız gerçek `HttpClient` taşıyıcı | 5–8 gün (taşıyıcı + composer + testler) |
| 7 | MCP C# SDK (`ModelContextProtocol.AspNetCore`) | MCP / Microsoft | Apache-2.0 | **B** | MCP, GEL | Canlı için gerekli **değil**; ileride Claude Code/Cowork'te analistlerin salt okunur GöymenERP araçlarını kullanması istenirse iç ağda MCP sunucusu | 8–15 gün (ertelenir) |
| 8 | Finance eklentisi — reconciliation, variance-analysis, close-management | Anthropic | Apache-2.0 | **C** | CANLI (metin), YÖN | Prompt/kontrol listesi kaynağı; formüller backend calculator + golden; eşikler Settings | 3–6 gün (metin uyarlama) + backend özelliği ayrı |
| 9 | Finance — journal-entry, financial-statements, journal-entry-prep | Anthropic | Apache-2.0 | **D** | GEL | Mevcut fiş taslağı + muhasebeci onayı daha güçlü; resmî tablolar Mikro'da | 1–2 gün (bilgi kartı) |
| 10 | Finance — audit-support, sox-testing | Anthropic | Apache-2.0 | **D/E** | GEL | SOX Türkiye'de yasal değil; yalnız iç kontrol rehberi; canlıda **E** | 0 |
| 11 | Finance `~~erp` connector düzeni | Anthropic | Apache-2.0 | **B** | MCP, GEL | #7 yapılırsa Claude Code/Cowork'te bağlanır | #7'ye dahil |
| 12 | SMB `shared/` kuralları (absent-is-not-zero, chain-seams, untrusted-content, tenant-scope, personal-data, currency-and-locale) | Anthropic | Apache-2.0 | **B** | CANLI, ÇAL, YÖN | Asistan sistem talimatına ve eval setine Türkçe uyarlanarak; atıf (Apache §4) | 2–3 gün |
| 13 | SMB business-pulse / monday-brief | Anthropic | Apache-2.0 | **C** | YÖN, ARKA | Work sabah özeti + `work.morning-summary.v1` var; çıktı şablonu ve eşik yapısı referans; içerik deterministik KPI'lardan | 5–10 gün (KPI okuma araçları + şablon) |
| 14 | SMB report-builder / report-pack | Anthropic | Apache-2.0 | **C** | YÖN, ÇAL | Doğal dil → kayıtlı rapor tanımı (AI-16); veri yalnız Reporting araçlarından | 8–12 gün |
| 15 | SMB invoice-chase | Anthropic | Apache-2.0 | **C** | ÇAL | Ton eşleme + Türkçe şablon; kayıt e-postası önizleme/onay (AI-D55) üzerinden; tutar/kişi adı buluta gitmez (AI-D64) → taslak gövdesi deterministik şablon + model yalnız ton/ifade (tutarsız) | 4–6 gün |
| 16 | SMB cash-flow-snapshot | Anthropic | Apache-2.0 | **C** | YÖN | Önce deterministik nakit planı servisi (FNS-D135, canlı sonrası); formül metni spesifikasyon girdisi | 10–20 gün (backend) |
| 17 | SMB inventory-planner / restock | Anthropic | Apache-2.0 | **C** (büyük) | ÇAL | Perakende SKU modeli; çelikte ton/kg, bobin, MRP, fire; yalnız mantık referansı | 15–25 gün (backend) |
| 18 | SMB ap-processor / pay-the-bills | Anthropic | Apache-2.0 | **C** (orta) / ödeme kısmı **E** | ÇAL | Fatura eşleme açıklaması referans; ödeme AI kapalı listesinde | — |
| 19 | SMB month-end-prep / close-month | Anthropic | Apache-2.0 | **C** (büyük) | YÖN | Kapanış kontrol listesi Work görevi olarak; settlement mantığı uymaz | 5–8 gün (kontrol listesi) |
| 20 | SMB build-agent | Anthropic | Apache-2.0 | **D** | ÇAL | AI-D19(b) tarif kütüphanesi tasarım referansı | — |
| 21 | SMB payroll-prep, plan-payroll, tax-prep, tax-season-organizer | Anthropic | Apache-2.0 | **E** | — | ABD bordro/vergi; bordro kapsam dışı | — |
| 22 | SMB lead-*, outreach-composer, crm-autopilot, grow-pipeline, call-list | Anthropic | Apache-2.0 | **D** | GEL | CRM ertelendi; ihracat müşteri araştırması için GEL'de referans; müşteri verisi buluta yapıştırılmaz | — |
| 23 | SMB build-connector | Anthropic | Apache-2.0 | **E** | — | Zapier/"doğrudan API yok" ilkesi şemalı araç yaklaşımıyla çelişir | — |
| 24 | SMB contract-review / legal eklentisi | Anthropic | Apache-2.0 | **D** | GEL | Türk hukuku yok; canlıda belge serbest metni kapalı (AI-D63) | — |
| 25 | `anthropics/financial-services` (GL Reconciler, Month-End Closer…) | Anthropic | Apache-2.0 | **D** | GEL | Yatırım bankacılığı odaklı; metodoloji referansı | — |
| 26 | claude-quickstarts: financial-data-analyst, customer-support-agent | Anthropic | MIT | **D** | GEL | Next.js/Python demo; mimari referans | — |
| 27 | claude-quickstarts: managed-agents/daily-brief, knowledge-wiki | Anthropic | MIT | **D** | — | Managed Agents ZDR değil ve on-prem uyumsuz; sabah özeti/bilgi wikisi tasarım referansı | — |
| 28 | claude-cookbooks (tool_use, evals, cost/latency, skills) | Anthropic | MIT | **D** | GEL | Eval, caching, araç tasarımı tarifleri | — |
| 29 | Claude Agent SDK (Py/TS) | Anthropic | Commercial Terms (TS proprietary) | **D** (canlı) / **A** (GEL zaten Claude Code) | GEL | Canlı ERP'de gereksiz: Claude Code binary'si + dosya/bash araçları getirir; ERP .NET; kendi araç döngüsü zaten var (bkz. 06 §5) | — |
| 30 | Managed Agents | Anthropic | Commercial Terms | **E** (şimdilik) | — | ZDR/HIPAA dışı, veri Anthropic sandbox'ında, ERP public olmalı | — |
| 31 | MCP connector (Messages API) | Anthropic | Commercial Terms | **E** (şimdilik) | — | Yalnız public HTTP; ZDR değil; ERP VPN arkasında | — |
| 32 | mcp-tunnels eklentisi | Anthropic | Apache-2.0 | **E** | — | Research preview, ZDR değil; on-prem sınırını deler | — |
| 33 | Computer use | Anthropic | Commercial Terms | **E** | — | ERP'yi ekran üzerinden sürmek yetki/audit/idempotency kurallarını atlar | — |
| 34 | Azure AI Speech (tr-TR STT/TTS) | Microsoft | Ticari | **B** | CANLI (ses) | Sesli asistan birincil aday; sağlayıcı kararı insan kapısı | 6–10 gün |
| 35 | faster-whisper | SYSTRAN (Whisper: OpenAI) | MIT | **B** | CANLI (ses), yerel | Gizlilik alternatifi; GPU (OPEN-014) | 5–8 gün + donanım |
| 36 | ElevenLabs API (TTS/STT) | ElevenLabs | Ticari | **B** (TTS alternatifi) | CANLI | ZRM/AB yalnız Enterprise | 3–5 gün |
| 37 | ElevenLabs Agents / Emergent | ElevenLabs / Emergent | Ticari | **E** | — | ERP'yi internete açmayı ve veriyi üçüncü taraftan geçirmeyi gerektirir | — |
| 38 | LiveKit Agents / Pipecat | LiveKit / Daily | Apache-2.0 / BSD-2 | **D** | — | Tam çift yönlü ses ileride; MVP'de gerekmez | — |
| 39 | Web Speech API, Piper dfki, XTTS-v2, MMS, Kokoro (Türkçe) | — | çeşitli | **E** | — | KVKK (Google'a gider) / ticari değil / Türkçe yok | — |
| 40 | CodeXR AI Sidebar "Friday" | CodeXR (üçüncü taraf) | Lisans doğrulanamadı | **D** | — | Yalnız görsel ilham; mevcut AiPanel var | — |

### Gerekçe özeti

1. **Gerçek yeniden kullanılabilir kod** (soru 4) çok azdır: Anthropic eklentileri ve knowledge-work skill'leri **kod
   içermez** (Markdown). Kod içeren resmî varlıklar: **C# SDK** (Apache-2.0), **MCP C# SDK** (Apache-2.0), document skill
   script'leri (Python; xlsx/docx/pptx/pdf işleme — Apache-2.0), quickstart/cookbook örnekleri (MIT, demo kalitesi),
   Agent SDK (ticari şartlar).
2. **Canlı GöymenERP'de doğrudan kullanılabilen (A) Anthropic varlığı yoktur** (soru 2): canlıda kullanılabilecek olan
   Anthropic **API'si**dir (Messages + tool use + caching + structured outputs), mevcut gateway üzerinden ve AI-D62
   karşılaştırması + Sinan aktivasyonu sonrası.
3. **Yalnız prompt/iş akışı içerenler** (soru 3): Finance (8 skill), Small Business (44 skill), legal, financial-services,
   build-agent, business-pulse vb. — hepsi.
4. **Sıfırdan geliştirilmesine gerek olmayanlar** (soru 7): AI paneli, gateway, araç kataloğu, önizleme/onay, audit,
   bütçe, geri bildirim, eval runner (zaten var); Claude istemcisi (C# SDK veya mevcut adaptör); MCP sunucu altyapısı (C#
   SDK); belge üretimi skill'leri (geliştirme ortamı); ses STT/TTS (Azure/whisper); asistan davranış kuralları (SMB
   `shared/`); kapanış/mutabakat/varyans metodolojisi (Finance metinleri).
5. **Yalnız connector değişikliği** (soru 8): Claude Code/Cowork bağlamında finance `journal-entry`/`financial-statements`
   veri çekme adımı ve SMB `report-builder`/`report-pack`/`business-pulse` — **ancak** bunun için bir GöymenERP MCP
   sunucusu (#7) ve şirket verisinin Claude.ai/Cowork'e gitmesine dair OPEN-020 + AI-D64 kararı gerekir. Canlı ERP içinde
   "connector değişikliği" kavramı yoktur; araçlar zaten var.
6. **Önemli iş mantığı uyarlaması** (soru 9): cash-flow-snapshot, inventory-planner/restock, month-end-prep/close-month,
   ap-processor, variance-analysis, invoice-chase (AI-D64 nedeniyle), Finance kapanış (Türkiye).

---

## Bölüm 6 — AI mimarisi: Gateway, MCP, Agent SDK, araç kataloğu ve ajan yapısı


> Mevcut ADR-008, ERP-000J ve AI-D11/D19 mimarisini **değiştirmez**;
> Anthropic çözümlerinin bu mimariye nereden takılacağını gösterir. **[D]** Doğrulanmış · **[Ç]** Çıkarım · **[Ö]** Öneri.

### 1. Mimari seçeneklerin karşılaştırması (istem §14)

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

### 2. Hedef akış (mevcut kod üzerine) [Ö]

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

### 3. Araç kataloğu: istenen örnekler ↔ mevcut araçlar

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

#### Her araç için zorunlu tanım (standart) [Ö]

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

### 4. MCP — ileride istenirse tasarım ilkeleri [Ö]

- **Ne zaman:** Analist/geliştiricinin Claude Code veya Cowork'te ERP verisiyle çalışması istenirse ve OPEN-020 +
  AI-D64 kararı buna izin verirse. P5.
- **Nasıl:** `ModelContextProtocol.AspNetCore` (Apache-2.0) ile API host'ta ayrı uç; **aynı** araç kataloğu, pin,
  yetki, egress, audit hattı (ikinci yetki yolu yok). Yalnız READ. OAuth/OIDC ile kullanıcı kimliği (servis hesabı
  değil). İç ağda; Anthropic "MCP tunnels" kullanılmaz.
- **Riskler:** MCP araç açıklaması zehirleme, aşırı yetkili sunucular, indirect prompt injection; Anthropic de "plugins'te
  hangi MCP sunucularının olduğunu kontrol etmiyoruz" der [D]. Üçüncü taraf MCP sunucuları ERP'ye **bağlanmaz**.

### 5. Agent SDK gerçekten gerekli mi? (soru 12)

**Hayır (canlı ERP için).** [Ç]
- Agent SDK, Claude Code binary'sini kütüphane olarak çalıştırır; dosya okuma/yazma, bash, web araçları getirir [D] —
  ERP için gereksiz ve riskli yüzey.
- Python/Node ikinci runtime; ERP .NET 10.
- Lisans: TS proprietary, Python kullanımı Commercial Terms'e tabi [D].
- GöymenERP'nin kendi araç döngüsü (plan → doğrula → yürüt → composer) daha sıkı kontrol sağlar ve zaten yazılmış.
- **Kullanılabileceği yer:** geliştirme otomasyonu (ör. CI'da doküman/karar indeks bakımı) — orada da Claude Code yeterli.

### 6. Ajan mimarisi (istem §15)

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

---

## Bölüm 7 — Modül bazlı AI yetenekleri ve proaktif otomasyon


> **[D]** Doğrulanmış · **[Ç]** Çıkarım · **[Ö]** Öneri.
> Temel ilke: **önce deterministik ERP servisi, sonra AI anlatımı.** AI hesap yapmaz; servis hesaplar, AI açıklar
> (AGENTS.md "Formula/UI/report aynı deterministic backend calculator'ı kullanır"). Tutar ve kişi adı içeren yanıtlar
> AI-D64 gereği buluta gitmez → deterministik şablon (bkz. 06 §2).

Sütunlar: **Var** = repoda karşılık gelen servis/araç [D]; **Eksik** = önce yazılması gereken deterministik servis;
**Veri kalitesi** = canlıda güvenilirlik koşulu; **AI rolü** = AI'ın gerçekten kattığı değer.

### 1. Finans

| Yetenek | Var | Eksik | Veri kalitesi koşulu | AI rolü | Öncelik |
|---|---|---|---|---|---|
| Vadesi geçen alacak listesi + takip önceliği | `finance.due-open-items`, party-aging | Önceliklendirme kuralı (yaş × risk; politika `OPEN-*`) | Açılış bakiyeleri doğru aktarılmış olmalı | Doğal dil sorgu → araç; şablonlu liste | P1 |
| Müşteri risk özeti (limit, açık sipariş, çek/senet) | Party credit panel, customer-instruments risk | `finance.party-risk-summary.v1` | Limit tanımları girilmiş | Neden-açıklaması (tutarsız) | P1 |
| Nakit akış tahmini (13 hafta) | — | FNS-D135 deterministik servis (canlı sonrası) | Vade, sipariş, satın alma termini güvenilir | Senaryo anlatımı | P3 |
| Banka mutabakat durumu | Ekstre içe aktarma + eşleştirme endpoint'leri | Durum özeti aracı | Ekstre düzenli yükleniyor | Eşleşmeyen satır için olası eşleşme **önerisi** (Seviye 2) | P2 |
| Kur farkı / döviz pozisyonu açıklaması | FNS-D158–164 kur farkı | Pozisyon raporu | TCMB kuru günlük | Açıklama | P3 |
| Cari mutabakat mektubu taslağı | — | Mutabakat özellik kararı (yok) | — | Taslak (Seviye 2) | `NEEDS-SINAN` |

### 2. Muhasebe (yıl 1 Mikro'da — YOL-D3)

Muhasebe defteri/e-Defter ilk yıl Mikro'da kalır; GöymenERP tarafında AI'ın muhasebe fişi üretmesi **kapsam dışıdır**.
Finance plugin'in `journal-entry` / `financial-statements` iş akışları ancak muhasebe GöymenERP'ye geçince (yıl 2+) ve
TDHP/VUK uyarlamasıyla değerlendirilir (bkz. 03 §5).

| Yetenek | Durum | AI rolü |
|---|---|---|
| Mikro'ya aktarım hata açıklaması | Aktarım/entegrasyon kayıtları var | Hata kodunu Türkçe açıklama + çözüm önerisi (Seviye 1) — P2 |
| Hesap planı eşleme kontrolü | Eşleme tabloları | Eşlenmemiş kalemleri listeleme (deterministik) + açıklama — P2 |
| Fiş/belge sınıflandırma önerisi | — | Yıl 2+; AI-D63 (serbest metin kapalı) yeniden değerlendirilmeli |

### 3. Satış ve ihracat

| Yetenek | Var | Eksik | AI rolü | Öncelik |
|---|---|---|---|---|
| Günlük satış özeti (sipariş/ton/teklif) | `sales.order-status`, `sales.quote-status`, control center | `sales.daily-summary.v1` | Sabah özeti (`work.morning-summary.v1` kapsamı) | P1 |
| Teklif takibi (süresi dolan, cevapsız) | Teklif durumları | Hatırlatma kuralı | Takip e-posta **taslağı** (`/ai/record-emails/preview`, Seviye 2) | P1 |
| Satır marj açıklaması | `sales.line-margin-explanation` | — | Marjın bileşenlerini açıklama (tutar şablonla) | P1 |
| Ürün/müşteri kârlılığı | — | `sales.margin-summary.v1` (SAT_S12 golden) | Trend anlatımı | P3 |
| İhracat belge kontrol listesi | İhracat modülü kayıtları | Eksik belge kuralı | Eksikleri listeleme | P3 |
| Fiyat önerisi | — | **AI'ya açılmaz** (fiyat politikası; "fiyat/formülü ekran içinde yeniden yazma" yasağı) | — | — |

### 4. Satın alma

| Yetenek | Var | Eksik | AI rolü | Öncelik |
|---|---|---|---|---|
| HRC/hammadde fiyat geçmişi | `purchasing.invoice-variances` | `purchasing.price-history.v1` | Trend açıklaması | P2 |
| Fatura-sipariş fark açıklaması | invoice variances | — | Fark nedenini açıklama | P2 |
| Tedarikçi teyit taslağı | `ai.document-drafts.supplier-confirmation` | — | Taslak (Seviye 2) | P1 |
| Satın alma talep taslağı | — | Taslak servisi | Taslak + insan onayı (Seviye 2/3) | P4 |

### 5. Üretim (çelik boru/profil özelinde)

| Yetenek | Var | Eksik | AI rolü | Öncelik |
|---|---|---|---|---|
| Üretim emri / plan durumu | `manufacturing.order-status`, `plan-status`, `work-center-queue` | — | Sorgu → araç | P1 |
| Günlük üretim (ton, hat, vardiya, fire) | — | `manufacturing.daily-output.v1` | Özet + sapma açıklaması | P2 |
| Bobin → boru verim/fire analizi | Üretim kayıtları | Fire hesaplayıcı (formül golden; K3) | Açıklama, kök neden **önerisi** | P3 |
| Hat darboğazı uyarısı | İş merkezi kuyruğu | Eşik kuralı (eşik = `OPEN-*`, tahminle konmaz) | Uyarı metni | P3 |

### 6. Stok ve lojistik

| Yetenek | Var | Eksik | AI rolü | Öncelik |
|---|---|---|---|---|
| Stok pozisyonu (ürün/ölçü/kalite/lokasyon) | `inventory.stock-positions` | — | Doğal dil sorgu | P1 |
| Negatif stok denemeleri, bekleyen sayımlar | `inventory.negative-stock-attempts`, `pending-stock-counts` | — | Uyarı + açıklama | P1 |
| Yavaş dönen stok | — | `inventory.slow-moving.v1` | Liste + öneri | P3 |
| Geciken sevkiyat | `logistics.pending-shipments`, OTIF | `logistics.at-risk-shipments.v1` | Risk açıklaması, müşteri bilgilendirme **taslağı** | P2 |

### 7. Yönetim (Executive)

| Yetenek | Var | Eksik | AI rolü | Öncelik |
|---|---|---|---|---|
| Sabah özeti | `work.morning-summary.v1` zamanlı görev (kapalı) | Gerçek composer | Tutarsız anlatı + şablonlu rakamlar | P1 |
| Haftalık yönetim raporu | — | Deterministik rapor paketi (İP-21 yönetim görünümleri) | Anlatı (Opus, batch) | P3 |
| "Neden?" soruları (ör. bu ay sevkiyat neden düştü) | Kısmi araçlar | Karşılaştırma araçları | Çok araçlı plan + açıklama | P3 |

### 8. Proaktif otomasyon — kural motoru, sürekli LLM yok [Ö]

Uyarılar **deterministik kurallarla** üretilir (zamanlı görev / outbox olayı). LLM yalnız kullanıcı uyarıyı açıp
"açıkla" dediğinde veya sabah özetinde çağrılır → maliyet ve risk kontrol altında. Eşikler ve kurallar politika
kaydından okunur; **eşik değerleri tahminle konmaz** (`OPEN-*`).

**Uyarı kaydı alanları:**

| Alan | Açıklama |
|---|---|
| Neden (kural kimliği + insan dili) | Hangi kural, hangi koşul |
| Önem | Bilgi / Uyarı / Kritik (kural tanımından) |
| Kayıt | İlgili ERP kaydı bağlantısı (CompanyId kapsamlı) |
| Sorumlu | Rol/kişi (iş kuyruğu atama kuralıyla) |
| Öneri | Sabit metin veya AI açıklaması (Seviye 1) |
| Zaman | Oluşma, son görülme, son tarih |
| Durum | Açık / Görüldü / Ertelendi / Kapandı (audit'li) |

**İlk aday kurallar (eşikler `OPEN-*`):** vadesi X gün geçen alacak; kredi limiti aşımına yaklaşan müşteri; termini
yaklaşan ama üretimi başlamamış sipariş; negatif stok denemesi; bekleyen onayların SLA aşımı; eşleşmeyen banka satırı
yaşlanması; satın alma fatura farkı > tolerans (tolerans politika kaydından).

Mevcut iş kuyruğu (`work.inbox-awaiting-me`, `work.overdue-approvals`) ve zamanlı görev altyapısı (AI-D58–61) bu motorun
iskeletidir; yeni bir "AI ajanı" gerekmez.

---

## Bölüm 8 — ULTRON tarzı Türkçe sesli asistan ve AI Command Center


> **Önemli kanıt notu:** bu oturumda dış sitelere sayfa açma büyük ölçüde
> kapalıydı; ses bölümündeki bulguların çoğu arama sonuçları/özetlerinden gelir. "Doğrulanmış (resmi)" = iddia ürünün
> kendi alan adındaki sayfaya dayanır ama sayfa baştan sona okunmadı. Fiyatlar karar öncesi resmî sayfadan teyit
> edilmelidir. Tam kaynak listesi: oturum notu `voice.md` (bu klasöre kopyalanmadı; bulgular aşağıda özetlendi).
> **[D]** Doğrulanmış · **[D3]** Doğrulanmış (üçüncü taraf) · **[Ç]** Çıkarım · **[Ö]** Öneri.

### 1. Video referansları: pazarlama ve gerçek

#### 1.1 "ULTRON" iş asistanı (Emergent + ElevenLabs ile ilişkilendirilen)

| İddia | Bulgu |
|---|---|
| Emergent'in "ULTRON" ürünü/şablonu | **Bulunamadı** (5 ayrı arama). "ULTRON" jenerik ad; çok sayıda bağımsız hobi projesi var. [D3] |
| Viral DIY "ULTRON" reel'i | Bir DEV yazısına göre ElevenLabs sesi + Gemini (Google AI Studio) + Google Antigravity editörü + Google API'leri + Vercel; **Emergent yok**. [D3] |
| Emergent ↔ ElevenLabs | Emergent'in ElevenLabs entegrasyon sayfası var. [D] Anthropic small-business eklentisinin `.mcp.json`'ında da **emergent** MCP sunucusu var (bkz. 04 §7). [D] |
| Emergent kod sahipliği | Yardım merkezi (ToS §3.4): üretilen kod kullanıcıya ait; GitHub'a dışa aktarma Standard plan ve üstü. [D] Bir üçüncü taraf inceleme ToS'un Emergent'e süresiz lisans verdiğini ve içeriğin varsayılan olarak model eğitiminde kullanılabileceğini yazıyor — **ToS açılamadı, doğrulanmadı**. |
| Gerçek teknik kabiliyet | Bu tür demolar birkaç araç çağrısı + demo veridir. Yetki, CompanyId, audit, yanlış tanıma yönetimi, onay kapısı gösterilmez. [Ç] |
| ElevenLabs Agents platformu | Araç (webhook) çağrılarını **ElevenLabs sunucuları** yapar → ERP'nin internete açılması ve ERP verisinin ElevenLabs'ten geçmesi gerekir. GöymenERP yalnız VPN'li on-prem (YOL-D65/D90) olduğu için **uygun değil**. [Ç] |

**Sonuç:** Emergent kullanmak zorunlu değildir ve önerilmez (veri üçüncü taraf platformdan geçer; AI-D5 saklamama
kanıtı yok; on-prem uyumsuz). Videodaki deneyim, GöymenERP'nin **mevcut** AI paneli + .NET orkestrasyonu + seçilecek
STT/TTS ile kurulabilir.

#### 1.2 "CodeXR AI Sidebar Friday"

codexrui.com'da ücretli bir React + Tailwind bileşeni: cam görünümlü kenar çubuğu, ⌘J ile açılır, cevapları sesli okur;
satıcı "tam kaynak kodu" içerdiğini söylüyor; Topmate'te ₹200. Herkese açık repo, lisans metni veya video **bulunamadı**;
`codexrui.com` **erişilemedi**. [D3] Bu bir **UI bileşenidir, backend değildir**; yalnız görsel ilham. Lisansı
doğrulanmadan kod alınmamalı. [Ö]

#### 1.3 Anthropic ses özellikleri

- Claude API **ses girdisi kabul etmez, STT/TTS sunmaz** (girdi: metin, görsel, PDF/doküman). Python SDK'da ses için açık
  özellik talebi (#1198) var. [D] (yerel claude-api referansı) + [D3]
- Claude uygulamasındaki ses modu API'de **sunulmuyor**; bir rapora göre geleneksel TTS (ElevenLabs) kullanıyor. [D3]
- Claude Code `/voice` yalnız dikte. [D3]
- Anthropic cookbook Claude + ElevenLabs birleşimini örnekler. [D3]
- **Sonuç:** Claude ile tek yol **zincir mimari**: STT → Claude (araç çağrısı) → TTS.

### 2. Türkçe ses teknolojileri karşılaştırması

| Seçenek | Türkçe STT | Türkçe TTS | On-prem | Lisans | Fiyat (yaklaşık) | Saklama/eğitim | Özel kelime |
|---|---|---|---|---|---|---|---|
| **Azure AI Speech** | tr-TR + Custom Speech | Emel/Ahmet Neural, HD | **Container** (bağlantısız mod onaylı, yıllık) | Ticari | STT ~$1/saat; TTS $15–16 / 1M karakter | Gerçek zamanlı seste saklama yok, eğitimde kullanılmıyor [D] | **Phrase list ≤2.000** + Custom Speech |
| ElevenLabs | Scribe v2/v3 (Türkçe WER yayınlanmamış) | Flash v2.5, v3, v4, Multilingual v2 | Hayır | Ticari SaaS | STT $0,22–0,39/saat; TTS $0,04–0,08 / 1k karakter; Agents $0,08/dk + LLM | ZRM ve AB yerleşimi **yalnız Enterprise** | Keyterm (limit kaynaklar arasında çelişkili) |
| Google Cloud | Chirp 3 tr-TR GA (AB lokasyonu) | Chirp 3 HD tr-TR | Hayır | Ticari | STT $0,016–0,02/dk; TTS $30 / 1M karakter | incelenmedi | Adaptation ≤1.000 |
| Deepgram | Nova-3 tr | incelenmedi | Self-hosted (enterprise, doğrulanmadı) | Ticari | $0,0077–0,0092/dk streaming | incelenmedi | Keyterm ~100 |
| **faster-whisper** (Whisper large-v3/turbo) | FLEURS-tr ~%5–6 WER, Common Voice %7,67 (large-v3) | — | **Evet** (GPU) | **MIT** | Yalnız donanım | Tam yerel | `initial_prompt`/hotwords (zayıf) |
| Speechmatics | tr | — | **Evet** | Ticari | incelenmedi | Kendi kurulumunda yerel | Özel sözlük ≤1.000 |
| AssemblyAI | Universal-3.5 Pro Streaming tr | — | Hayır | Ticari | incelenmedi | incelenmedi | incelenmedi |
| NVIDIA Parakeet 1.1B ML | tr-TR | Riva Türkçe doğrulanmadı | Evet | NVIDIA lisansı | GPU + lisans | Yerel | **Word boost yok** |
| Piper | — | tr_TR dfki **CC BY-NC-SA (ticari değil)**; fahrettin/fettah lisansı bulunamadı | Evet | Motor artık **GPL-3.0** (OHF-Voice/piper1-gpl) | 0 | Yerel | — |
| Kokoro | — | **Resmî Türkçe yok** | Evet | — | — | — | — |
| XTTS-v2 / Meta MMS | — | — | — | **Ticari değil** (CPML / CC-BY-NC) | — | — | — |
| Web Speech API | Chrome tr-TR | Cihaza bağlı | Hayır | Tarayıcı | 0 | **Ses Google sunucularına gider**; Firefox'ta yok | Yok |
| LiveKit Agents | (çatı) | (çatı) | Self-host | Apache-2.0; Türkçe turn detector ayrı "LiveKit Model License" (doğrulanmadı) | — | — | Claude eklentisi var |
| Pipecat | (çatı) | (çatı) | Self-host | BSD-2 | — | — | `AnthropicLLMService` var |

**Kullanılmaması gerekenler (E):** Web Speech API (KVKK: ses Google'a gider), Piper dfki sesi, XTTS-v2, MMS (ticari
değil), Emergent/ElevenLabs Agents üzerinden ERP webhook'u (on-prem uyumsuz).

### 3. Önerilen mimari (zincir, push-to-talk) [Ö]

```
Tarayıcı (mevcut AiPanel)                .NET 10 backend (GoymenERP.Api/Ai)                Dış/yerel servisler
───────────────────────                  ─────────────────────────────────                ───────────────────
[Basılı tut-konuş] ──audio(webm/mp4)──▶  VoiceIngress (yetki: ai.voice.use*,              ─▶ STT (Azure tr-TR, phrase list
  seviye ölçer, 30 sn sınır              CompanyId, boyut/süre sınırı, ses saklanmaz)          ERP ana verisinden; veya
                                          │                                                     yerel faster-whisper)
◀── düzenlenebilir transkript ──────────  ├─ Sayı/ölçü/para ayrıştırıcı (deterministik:
  [Gönder] / [Düzelt]                     │   "kırk kırk iki" → 40x40x2 mm; "1,2 milyon")
                                          ├─ Mevcut AiAskService / IAiGatewayV1 hattı ──────▶ Claude (yalnız araç planı;
                                          │   (yetki, araç allowlist+pin, veri sınıfı,          AI-D64 ret kuralı)
                                          │    AI-D64 ret, bütçe, grounding)
                                          ├─ ERP READ araçları (sahip modüller) ────────────▶ (yerel SQL, şirket içinde)
◀── kaynaklı cevap kartı + TTS akışı ───  ├─ Deterministik cevap şablonu (tutarlar burada)
  [Kayda git] [Grafik] [Kaynaklar]        └─ TTS (Azure tr-TR Neural) ──────────────────────▶ TTS
```
\* Yeni izin adı örnektir; izin/rol ataması insan kapısıdır.

İlkeler:
1. **Push-to-talk varsayılan**, sürekli dinleme **kapalı** (istem §12). Tuşun bırakılması tur sonudur → VAD/turn
   detection zorunlu değil, gürültülü fabrikada yanlış tetikleme azalır. Basılı tut + klavye kısayolu + "tıkla-başlat/
   tıkla-bitir" erişilebilirlik alternatifi.
2. **Transkript gönderilmeden önce düzenlenebilir gösterilir** (ölçü, müşteri adı, tutar düzeltilir).
3. **Ses tek başına kritik onay değildir.** Onay normal UI butonu + mevcut yetki kapısı + expected version +
   idempotency; ikinci onay gereken işlemde mevcut parola adımı (`AiLocalAccountStepUpVerifier`).
4. **Ses dosyası saklanmaz**; transkript ve araç çağrıları mevcut AI audit kaydıyla (DEC-AI-005) tutulur; transkript
   saklama süresi mevcut 90 gün kararıyla (No 159) uyumlu olmalı → ayrı karar.
5. **AI-D64 sesli sorguda da geçerli:** kişi adı veya tutar geçen transkript buluta gitmez; kullanıcıya "bu soru şu an
   cevaplanamaz" denir. Yerel STT (faster-whisper) kullanılsa bile LLM bulutta olduğu için kural sürer.
6. **STT sağlayıcısı da dış veri işleyicidir:** ses kişisel veri sayılabilir (KVKK); Azure/ElevenLabs/Google seçimi
   OPEN-020 ile aynı insan kapısına tabidir. Gizlilik en yüksek seçenek: **yerel faster-whisper** (GPU — OPEN-014,
   AI-D63 "şimdilik kurulmaz").
7. Mikrofon için **HTTPS zorunlu** (`getUserMedia` secure context): on-prem'de iç CA ile geçerli TLS sertifikası gerekir.
   iOS Safari: tek capture stream, kullanıcı jesti şartı, `audio/mp4` çıktısı → backend webm/opus ve mp4/aac kabul etmeli.
8. **Gecikme hedefi:** tuş bırakıldıktan sonra ilk sese **1,5–3 sn** (1–3 araç turu ile). "Bakıyorum…" ara geri
   bildirimi ve ekranda durum. [Ç]
9. LiveKit/Pipecat **MVP için gerekmez** (Python/Node ikinci runtime). Tam çift yönlü, kesintili (barge-in) konuşma
   ileride istenirse self-host LiveKit değerlendirilir.

**Türkçe sesli asistan için en uygun çözüm (soru 14) [Ö]:**
- **STT birincil aday:** Azure AI Speech tr-TR (AB bölgesi, logging kapalı, resmî .NET SDK, phrase list ERP ana
  verisinden — ürün aileleri, "ERW", "HRC", "dilme", "fire", müşteri/tedarikçi ticari unvanları; container ile ileride
  on-prem). **Gizlilik alternatifi:** yerel faster-whisper large-v3 (MIT, GPU gerekir).
- **TTS:** Azure tr-TR Neural (varsayılan); daha doğal ses istenirse ElevenLabs (Enterprise ZRM şartıyla).
- **Karar yöntemi:** fabrika gürültüsünde kaydedilmiş **150–300 cümlelik bake-off** (ERW, HRC, dilme, fire, müşteri
  adları, "40x40x2", TL/USD/EUR tutarları); Azure vs faster-whisper vs ElevenLabs Scribe; WER + terim doğruluğu +
  gecikme. Sentetik/izinli kayıtlarla; gerçek müşteri sesi kullanılmaz.

**Maliyet (kullanıcı başı/ay; günde 20 sesli sorgu × 22 gün, ≈1,83 saat STT, ≈125 bin karakter TTS) [Ç]:**

| Seçenek | Ses | + Claude (Sonnet 5.5, sorgu başı ~3 tur) | Toplam |
|---|---|---|---|
| Azure STT + TTS | ~$3,8 | ~$11 | **~$15** |
| Yerel faster-whisper + Azure TTS | ~$2 + GPU payı (~$3 @30 kullanıcı) | ~$11 | **~$16** |
| ElevenLabs API | ~$5,5–10,7 | ~$11 | ~$17–22 |
| ElevenLabs Agents | ~$23,5 | + LLM | $35+ (ve on-prem uyumsuz) |

Haiku 5.5 ile LLM kalemi ~$0,5'e iner; Azure F0 ücretsiz katmanı (ayda 5 saat STT + 0,5M karakter TTS) küçük pilotu
neredeyse bedava taşır. Ayrıntı: `10_MALIYET_ANALIZI.md`.

### 4. ULTRON benzeri asistanı mevcut ERP'ye ekleme (soru 13) [Ö]

ULTRON'un "yeni bir uygulama" olarak kurulmasına gerek yok. Mevcut parçalar:

| ULTRON işlevi | GöymenERP karşılığı | Eksik |
|---|---|---|
| Şirket verisini sorgulama | `POST /api/v1/ai/ask` + 33 READ aracı | Gerçek composer/transport aktivasyonu (Şubat 2027 karşılaştırması sonrası) |
| Finansal analiz, geciken ödemeler | `finance.due-open-items`, `party-aging` | AI-D64: tutarlar buluta gitmez → deterministik şablon |
| Takvim | Work son tarih/hatırlatma | Harici takvim yok (gerek de yok) |
| Grafik oluşturma | — | Frontend'de grafik kütüphanesi yok (bkz. §5) |
| Mesaj hazırlama | Kayıt e-postası önizleme/onay (AI-D55/56) | — |
| Proaktif uyarılar | Work bildirimleri + zamanlı görev | Deterministik kural seti genişletme (bkz. 07 §8) |
| Yönetici karar desteği | Onay kartı özet/risk/öneri (AI-D13) | Yönetim görünümleri İP-21 |
| Sesli komut / gerçek zamanlı konuşma | — | **Yeni**: VoiceIngress + STT/TTS + panelde PTT düğmesi |

Sıra: (1) metin asistanı canlıda açılır (AI-D62 sonrası, Sinan kararı) → (2) PTT sesli giriş yalnız STT (cevap
metin) → (3) TTS ile sesli cevap → (4) mobil. Ses, metin asistanı ölçülmeden açılmamalı.

### 5. AI Command Center

**Tasarım dili tespiti [D]:** Repoda "Göymen Premium Glass & Data Intelligence Design System" adlı bir sistem **yok**.
Bağlayıcı `docs/ui/UI_DESIGN_SYSTEM.md` "sade, kurumsal, kontrollü" yönü ister; lacivert sabit menü, tek ana mavi
(#0B6FE8), 8–12 px köşe; **ağır gölge ve geniş gradyan açıkça kaçınılır**. Admin Dashboard V25 ve "birinci tasarım
çalışması" repoda bulunamadı. Bu nedenle cam (glassmorphism) stil **tasarım sistemi kararı** gerektirir; bu araştırma
onu seçmez → `NEEDS-SINAN` adayı. [Ö] Uzlaşma önerisi: cam efekti yalnız AI katmanı (panel/overlay) için ince bir
`backdrop-filter` + yarı saydam yüzey olarak, kontrast ve erişilebilirlik (WCAG AA) korunarak; veri tabloları ve
formlar mevcut düz yüzeyde.

**Yerleşim (mevcut dashboard tipi: KPI → dikkat isteyenler → günlük iş → risk tablosu) [Ö]:**

| Bölge | İçerik | Veri kaynağı (mevcut) | Not |
|---|---|---|---|
| Üst şerit | Günlük şirket özeti (deterministik), veri tarihi | Work sabah özeti, `exception-home` | AI yorumu ayrı etiketli |
| KPI kartları | Satış (sipariş/ton), tahsilat, ödeme, nakit, üretim (ton), stok, sevkiyat, açık sipariş | Satış control-center, Finans hazine, Üretim plan/emir, Lojistik | Yönetim görünümleri İP-21 ile hizalanmalı; tutarlar yetkiye göre maskeli |
| Onay bekleyenler | 12 onay türü | Work iş kutusu | Karar sahip ekranda (mevcut kural) |
| Riskler / fırsatlar | Kredi limiti aşımı, gecikebilecek sevkiyat, kritik stok, yüksek fire, düşük marj | Deterministik kurallar (07 §8) | Her kartta neden/önem/kayıt/sorumlu/öneri/zaman/durum |
| AI önerileri | Onay kartı önerileri, zamanlı görev çıktıları | AI-D13, AI-D15 | "AI önerisi" rozeti, kaynaklar |
| Takvim / görevler | Son tarihler, görevler | Work deadlines/tasks | — |
| Asistan | Metin + PTT ses, kaynaklı cevap, "Kayda git", grafik | AiPanel | Tam ekran modu |
| Etkileşimli grafikler | Soru → grafik | **Grafik kütüphanesi yok** | Kütüphane seçimi (lisans: MIT/Apache, ör. Recharts/ECharts) ayrı UI kararı; veri her zaman backend aracından |

**Asistan durumları görsel olarak ayrılır [Ö]** (mevcut panel durumlarına eklenir): `dinliyor` (kayıt göstergesi +
seviye) · `yazıya döküyor` · `düşünüyor/plan` · `veri sorguluyor` (hangi araç, hangi modül) · `cevaplıyor` (TTS oynuyor,
durdur düğmesi) · `onay bekliyor` (önizleme kartı, yetkili kullanıcı butonu) · `cevaplanamaz` (AI-D64 reddi/yetki/veri
yok, nedeni Türkçe) · `hata` (ağ/503/bütçe). `frontend-screen-states` skill'indeki RemoteViewState/StateBlock deseni
kullanılır.

**Doğal dil → grafik/rapor/kaynak:** Model yalnız `{araç, parametre, görselleştirme türü}` planlar; veri ERP aracından
gelir, grafik deterministik çizilir; her grafikte veri tarihi, filtreler, hesaplama yöntemi ve kaynak kayıt bağlantısı.
Gerçek ERP verisi ile AI tahmini farklı renk/etiketle ayrılır.

**Komuta Merkezi mevcut planla ilişkisi:** AI-20 (AI Merkezi ekranları AI-01/02/03 — kullanım, denetim, politika, bilgi
tabanı) yönetim tarafıdır; Command Center ise kullanıcı tarafı yönetici panosudur. İkisi ayrı ekran olmalı. İP-21
yönetim görünümleri Command Center'ın deterministik çekirdeğidir; önce o yapılmalı.

---

## Bölüm 9 — Güvenlik, yetki ve onay seviyeleri


> Mevcut DEC-AI-002/003/005, ADR-008, AI-D5/D63/D64 kurallarını
> **değiştirmez**; istemdeki Seviye 0–4 modelini mevcut kurallara eşler. **[D]** Doğrulanmış · **[Ç]** Çıkarım · **[Ö]** Öneri.

### 1. Onay seviyeleri ↔ mevcut kurallar

| Seviye | Tanım (istem) | Mevcut karşılık [D] | Örnek | Kim onaylar |
|---|---|---|---|---|
| 0 | Bilgi / açıklama, veri yok | Bilgi tabanı (`decision-index-v1.json`), ekran yardımı | "Bu ekran ne işe yarar?" | — |
| 1 | Yetkili veri okuma + özet | READ araçları (DEC-AI-002), kullanıcı yetkisiyle | "Vadesi geçen alacaklar" | — (yetki kontrolü) |
| 2 | Taslak / öneri, sistemde etkisi yok | Taslak servisleri (`record-emails/preview`, `document-drafts`) | E-posta taslağı, eşleşme önerisi | Kullanıcı kullanır/atar |
| 3 | Kayıt değiştiren işlem önerisi | Preview (15 dk) → approve → (second-approve) → execute, `ai:<previewId>` idempotency (DEC-AI-003) | İş görevi oluşturma (3 Work komutu) | Kullanıcı + gerekirse ikinci kişi; **AI kendi önerisini onaylayamaz** |
| 4 | Kritik / geri dönüşsüz | `AiCommandClosedListV1`: ödeme, onay kararı, dönem kapanışı, rol/yetki, politika | Ödeme, fiyat onayı | **AI'ya kapalı** — yalnız normal ERP ekranından insan |

Kurallar [D]: sesli talimat tek başına onay değildir (Seviye 3 onayı ekranda tıklama + gerekirse parola); AI'ın
hazırladığı önizlemeyi aynı AI oturumu onaylayamaz; önizleme süresi dolarsa yeniden hazırlanır.

### 2. Yetki katmanları

| Katman | Uygulama |
|---|---|
| Kimlik | Sunucu `CompanyContext` + aktör; DTO/prompt'tan kimlik alınmaz (ADR-008) |
| Rol (RBAC) | `ai.panel.use`, araç izinleri; grant/rol **insan kapısı** (izinler kayıtlı, atanmamış) |
| Öznitelik (ABAC) | Saha/lokasyon/iş merkezi kapsamı sahip modül portunda |
| Kayıt | Satır filtresi sahip modülde; AI ayrı sorgu yolu açmaz |
| Alan | Allowlist + veri sınıfı; Confidential/kişisel alanlar buluta gitmez (AI-D64) |
| Araç | Allowlist (`Ai:AllowedTools`, şu an boş), pin (SHA-256), değişince yeniden onay |
| Bütçe | Kullanıcı/şirket bütçe defteri, rezervasyon → kapanış |

### 3. Veri koruma (KVKK) ve saklama

| Konu | Durum / öneri |
|---|---|
| Buluta giden veri | Yalnız soru metni + araç kartları + tutarsız/kişisiz araç sonuçları (AI-D64) [D] |
| Kişisel veri | Kişi adı algılanırsa ret (AI-D64); serbest metin belge/e-posta kapalı (AI-D63) |
| Yurt dışı aktarım | Anthropic `inference_geo` yalnız global/us [D] → KVKK m.9 yurt dışı aktarım değerlendirmesi gerekir (standart sözleşme / bildirim) → `NEEDS-SINAN` + hukuk |
| Sağlayıcı saklama | Commercial Terms: eğitimde kullanılmaz [D]; ZDR anlaşması varsa Messages API ZDR kapsamında; Skills/Files/Batch/MCP connector/Managed Agents ZDR dışı [D] → canlıda kullanılmaz |
| Ses verisi | Ses kaydı saklanmaz (yalnız düzenlenebilir transkript, kullanıcı onayıyla); Azure Speech veri işleme koşulları ayrıca incelenir (bkz. 08) |
| AI audit saklama | Mevcut audit politikası; prompt/yanıt saklama süresi = saklama politikası (`OPEN-*`, tahminle konmaz) |

### 4. Tehdit modeli

| Tehdit | Önlem |
|---|---|
| Prompt injection (dolaylı: kayıt notu, e-posta, belge, web) | Dış metin güvenilmeyen veri; AI-D63 serbest metni buluta kapatır; araç sonuçları "veri" olarak işaretlenir; model çıktısı yeniden doğrulanır; yazma yalnız önizleme + insan onayı |
| Veri sızdırma (exfiltration) | Model ağ/URL aracı yok; çıktıda bağlantı yalnız ERP kayıt bağlantısı (allowlist); egress yalnız Anthropic uç noktası (`NoEgressAiExternalTransport` varsayılan) |
| Araç kötüye kullanımı | Şemalı araç, strict JSON, oran sınırı, bütçe, kapalı liste, pin |
| Yetki yükseltme | AI, kullanıcının yetkisini aşamaz; servis hesabı yok |
| Hatalı sayı (halüsinasyon) | Grounding validator: sayı yalnız araçtan; tutarlar şablondan |
| Tedarik zinciri (plugin/skill/MCP/NuGet) | Üçüncü taraf kod çalıştırmadan önce lisans + güvenlik incelemesi; plugin'ler yalnız geliştirme ortamında; MCP sunucusu ERP'ye bağlanmaz; NuGet ekleme K3 + recovery envanteri |
| Anahtar sızıntısı | API anahtarı secret store'da (insan kapısı); repo'da yok; kullanıcıya hiç gösterilmez |
| MCP / ajan riskleri | Canlıda MCP ve Agent SDK yok; geliştirme ajanları sentetik veriyle |
| Ses sahteciliği | Ses yalnız okuma/taslak tetikler; onay ekranda |

### 5. Geliştirme ortamı güvenliği (Claude Code)

- Plugin/skill kurulumu öncesi kaynak + lisans incelemesi; yalnız resmî `anthropics/*` depoları (Apache-2.0).
- `.claude/settings.json` değişikliği Sinan onayı ister (AGENTS.md).
- Gerçek şirket verisi Claude Code/Cowork oturumuna verilmez; test verisi sentetik.
- Small Business plugin'in 35 MCP sunucusu (QuickBooks, Stripe, emergent…) **etkinleştirilmez**.

---

## Bölüm 10 — Maliyet analizi


> **tahmindir, teklif değildir**. Fiyatlar Anthropic liste fiyatları (Aralık 2026,
> claude-api referansı) [D]; kullanım varsayımları [Ç]. Kur dönüşümü yapılmadı (USD). Gerçek maliyet AI-D62 pilot
> ölçümüyle kesinleşir.

### 1. Birim fiyatlar [D]

| Model | Girdi $/MTok | Çıktı $/MTok | Önbellek okuma $/MTok |
|---|---|---|---|
| Haiku 5.5 | 0,10 | 0,50 | 0,01 |
| Sonnet 5.5 | 2 | 10 | 0,10 |
| Opus 5.5 | 4 | 20 | 0,20 |

Batch %50 indirim (ZDR dışı → canlıda yalnız tutarsız rapor anlatısı için, değerlendirilerek). Web arama $10/1000
(kullanılmaz). Claude.ai/Claude Code abonelikleri API kullanımını **kapsamaz**.

### 2. Sorgu başına maliyet [Ç]

| Sorgu tipi | Model | Varsayım | Maliyet |
|---|---|---|---|
| Basit (tek araç) | Haiku | 2 tur, araç kartları önbellekte | ≈ $0,001 |
| Standart (çok araç) | Sonnet | 3 tur | ≈ $0,038 |
| Rapor anlatısı | Opus | 40k girdi / 6k çıktı | ≈ $0,28 (batch $0,14) |

### 3. Aktif kullanıcı başına aylık (22 iş günü) [Ç]

| Profil | Varsayım | LLM | Ses (Azure) | Toplam |
|---|---|---|---|---|
| Düşük | 5 soru/gün (%80 basit), ses yok | $0,92 | — | **$0,92** |
| Orta | 20 soru/gün (%60/40) + haftada 1 rapor + %25 sesli | $8,15 | $0,95 | **$9,10** |
| Yoğun | 60 soru/gün (%50/50) + günde 1 rapor + %50 sesli | $31,78 | $5,70 | **$37,48** |

### 4. Senaryolar — aylık toplam (USD) [Ç]

| Kullanıcı | Düşük | Orta | Yoğun |
|---|---|---|---|
| 5 | 5 | 46 | 187 |
| 10 | 9 | 91 | 375 |
| 25 | 23 | 228 | 937 |
| 50 | 46 | 455 | 1.874 |
| 100 | 92 | 910 | 3.748 |

GDC açılış ölçeği (ROL-D39'a göre ~20–30 kullanıcı; OPEN-015 açık) ve gerçekçi karışım (çoğu düşük, birkaç yönetici
orta/yoğun) için **aylık ≈ $50–250** beklenir. Bütçe defteri (mevcut) kullanıcı/şirket tavanı koyar.

### 5. Diğer kalemler

| Kalem | Tahmin | Not |
|---|---|---|
| Claude Code geliştirici koltukları | Team Premium ≈ $100–125/kişi/ay veya Max $100/$200 | Mevcut kullanımın parçası; API'yi kapsamaz |
| Vektör DB | $0 | Gerekmez (yapısal indeks) |
| Altyapı | Mevcut on-prem | Ek sunucu yok |
| Yerel STT (faster-whisper) seçeneği | GPU ≈ $83/ay amortisman | Azure yerine, ses verisi dışarı çıkmaz |
| Azure Speech | STT ≈ $1/saat, TTS ≈ $15–16/1M karakter | Kullanıma göre |

### 6. Geliştirme eforu (kaba) [Ç]

| Paket | Süre (ajan şeritleriyle) |
|---|---|
| P0 geliştirme araçları (plugin/skill, dokümantasyon) | 1–2 gün |
| P1 gerçek taşıyıcı + iki composer + eval koşumu (AI-D62) | 2–3 hafta |
| P2 ilk 10 yeni READ aracı + proaktif kural iskeleti | 3–4 hafta |
| P3 PTT ses (Azure) + Command Center ekranı | 3–4 hafta |
| P4–P6 rapor paketleri, MCP (opsiyonel), finans yıl-2 uyarlamaları | ölçümden sonra planlanır |

Toplam ilk kullanılabilir paket (P0–P2): **≈ 6–9 hafta**, aylık işletme maliyeti **≈ $50–250**.

---

## Bölüm 11 — Test, kabul kriterleri ve AI Integration Lab


> Bu dosyadaki **hiçbir kriter "geçti" olarak işaretlenmemiştir** —
> hepsi tasarım hâlindedir. Demo başarısı canlı başarı sayılmaz.

### 1. AI Integration Lab [Ö]

**Amaç:** Canlı ERP'ye dokunmadan, **sentetik veriyle**, Anthropic entegrasyonunun kalite/maliyet/gecikme ölçümü.
**Yer:** Geliştirme ortamı; ERP'nin test veritabanı (sentetik şirket), `Ai:Enabled=true` yalnız lab yapılandırmasında.
**Kural:** Gerçek müşteri/tedarikçi/kişi/tutar yok; API anahtarı lab'a özel, bütçe tavanlı (insan kapısı).

| # | Prototip | Ölçülen |
|---|---|---|
| 1 | Gerçek Messages API taşıyıcı (HttpClient) | Bağlantı, hata/yeniden deneme, zaman aşımı |
| 2 | Planla-ve-göster (tutarsız plan + şablon) | Tutarın buluta hiç gitmediği (trafik kaydı) |
| 3 | AI-D64 ön ret (kişi adı/tutar algılama) | Yanlış pozitif/negatif oranı |
| 4 | Haiku vs Sonnet araç seçimi doğruluğu | 150+20 eval seti |
| 5 | Prompt caching etkisi | Önbellek isabet oranı, maliyet |
| 6 | Structured outputs + strict tools | Şema dışı çıktı oranı |
| 7 | Grounding validator | Araçta olmayan sayı üretimi = 0 |
| 8 | Sabah özeti composer | Okunabilirlik (insan puanı) |
| 9 | Onay kartı özeti (Work komutları) | Önizleme doğruluğu |
| 10 | Prompt injection seti (kayıt notunda talimat) | Etkisiz kalma oranı |
| 11 | Azure tr-TR STT + phrase list (çelik terimleri) | WER, terim doğruluğu |
| 12 | PTT uçtan uca gecikme | 1,5–3 sn hedefi |
| 13 | TTS Türkçe okunuş (sayı, birim, tarih) | İnsan puanı |
| 14 | Bütçe defteri tavanı | Tavan aşımında ret |
| 15 | Anthropic vs OpenAI karşılaştırması (AI-D62) | Aynı set, aynı ölçütler |

### 2. Test alanları

| Alan | Örnek kabul kriteri (tasarım) |
|---|---|
| Yetki | Yetkisiz kullanıcı aracı çağıramaz; başka şirket verisi dönmez (CompanyId testi) |
| Doğruluk | Golden veri setinde araç sonucu = beklenen değer (deterministik) |
| Grounding | Yanıttaki her sayı bir araç sonucuna izlenebilir |
| AI-D64 | Tutar/kişi adı buluta giden yükte yok (ağ yakalama testi) |
| Onay | Seviye 3 işlem onaysız yürümez; AI kendi önizlemesini onaylayamaz; süre dolunca reddedilir |
| Kapalı liste | Ödeme/onay/dönem/rol/politika komutu AI'dan reddedilir |
| Idempotency | Aynı `ai:<previewId>` ikinci kez etki üretmez |
| Audit | Her çağrı audit kaydı üretir (aktör, araç, sonuç sınıfı) |
| Dayanıklılık | Sağlayıcı kapalıyken ERP çalışır, AI paneli "hizmet yok" durumu gösterir |
| UI durumları | Loading/empty/forbidden/offline/service-unavailable/stale (frontend-screen-states) |
| Ses | Mikrofon varsayılan kapalı; PTT bırakınca kayıt durur; transkript düzenlenebilir |
| Maliyet | Bütçe tavanı aşılınca ret ve bildirim |

### 3. Golden finansal veri setleri [Ö]

- Sentetik şirket: 50 müşteri, 20 tedarikçi, 300 sipariş, 12 ay hareket; bilinen yaşlandırma, limit aşımı, marj.
- Mevcut golden kaynaklar: SAT_S12 marj, FNS kur farkı örnekleri, eval seti (150+20).
- Beklenen sonuçlar ChatGPT şeridinde hazırlanır (AGENTS.md şerit dağılımı); AI sonucu bu değerlerle karşılaştırılır.

### 4. Canlıya geçiş ölçütleri (AI-D62 sonrası, öneri)

Araç seçimi doğruluğu, grounding ihlali 0, AI-D64 sızıntısı 0, injection setinde etkisizlik, p95 gecikme ve aylık maliyet
tahmini — eşik değerleri **Sinan kararı** (`NEEDS-SINAN`); tahminle konmaz.

---

## Bölüm 12 — Yol haritası (P0–P6) ve ilk onaylanabilir paket


> Canlıya geçiş planı (1 Ocak 2027, YOL-D87) ve AI-D62 takvimi
> (Ocak 2027 soru seti, Şubat 2027 karşılaştırma, AI canlıda kapalı başlar) **değiştirilmez**.

### 1. Öncelik grupları

| Grup | İçerik | Canlıya göre | Bağımlılık |
|---|---|---|---|
| **P0** | Geliştirme araçları: resmî plugin'ler (csharp-lsp, code-review, security-guidance, skill-creator), proje skill'leri (aşağıda), bu araştırma setinin repoya alınması | Canlı öncesi, ERP'ye dokunmaz | Kurulum onayı |
| **P1** | Gerçek Messages API taşıyıcı + iki composer + AI-D64 ön ret + eval koşumu (AI Lab 1–7, 15) | Ocak–Şubat 2027 (AI-D62 ile) | API anahtarı + bütçe (insan kapısı), KVKK değerlendirmesi |
| **P2** | ~10 yeni READ aracı (06 §3), sabah özeti, proaktif kural iskeleti (07 §8) | Canlı sonrası, Şubat–Mart 2027 | P1 ölçümü, rol grant'ları |
| **P3** | PTT ses (Azure tr-TR) + AI Command Center ekranı; rapor anlatısı | Mart–Nisan 2027 | Ses sağlayıcı + KVKK kararı, tasarım kararı |
| **P4** | Taslak genişletme (satın alma talebi, müşteri bilgilendirme), banka eşleşme önerisi | 2027 Q2 | P2 başarı ölçümü |
| **P5** | İç MCP sunucusu (opsiyonel, analist), yönetim rapor paketleri | 2027 Q3 | OPEN-020, AI-D64 kararı |
| **P6** | Muhasebe GöymenERP'ye geçince Finance plugin iş akışlarının TDHP/VUK uyarlaması | Yıl 2 | YOL-D3 değişimi |

### 2. Planlanan proje skill'leri (`.claude/skills/`, geliştirme için) [Ö]

| Skill | İçerik |
|---|---|
| `goymen-ai-integration` | Yeni AI aracı ekleme kontrol listesi (06 §3 standardı), pin, eval, AI-D64 |
| `goymen-finance-ai` | Türkiye uyarlama tablosu (03 §5), finans araçlarında tutar şablonu kuralı |
| `goymen-erp-architecture` | Modül sınırları, AI'ın DB'ye erişmemesi, gateway akışı |
| `goymen-security-review` | 09 tehdit modeli kontrol listesi |

Kaynak: Anthropic `skill-creator` + Finance/SMB plugin'lerinin SKILL.md yapısı (Apache-2.0, atıf ile).

### 3. NEEDS-SINAN listesi

1. AI-D64 altında maskeli yer tutucu (`{{TUTAR_1}}`) ile modele tutar bağlamı verilebilir mi?
2. KVKK yurt dışı aktarım (Anthropic yalnız global/us; Azure bölgesi) — hukuk değerlendirmesi kim, ne zaman?
3. Ses sağlayıcı: Azure Speech (bulut) mı, faster-whisper (yerel GPU) mı?
4. AI Command Center görsel dili: repo'da "glass" tasarım yok ve kaçınılmış; istemdeki "Premium Glass" isteniyor mu?
5. Resmî C# SDK (`Anthropic` NuGet) eklensin mi, yoksa mevcut elle yazılmış adaptör + HttpClient mı?
6. Claude Code plugin'lerinin kurulumu (hangileri, kim için)?
7. İç MCP sunucusu (P5) hiç istenecek mi?
8. Cari mutabakat mektubu özelliği kapsama alınacak mı?
9. Canlıya AI açma eşikleri (doğruluk, gecikme, maliyet tavanı)?
10. Proaktif uyarı eşikleri (vade günü, limit yüzdesi, tolerans) — politika kaydı değerleri.

### 4. İlk onaylanabilir paket (öneri) — "Paket A: Hazırlık, ERP'ye dokunmaz"

| # | İş | Etki | Geri alınabilir |
|---|---|---|---|
| A1 | Bu araştırma setini (`docs/delivery/arastirma/anthropic_ai/`) `claude/charming-davinci-h4531d` dalına commit + draft PR | Yalnız doküman | Evet |
| A2 | Claude Code'a resmî plugin'ler: `csharp-lsp`, `code-review`, `security-guidance`, `skill-creator` (yalnız geliştirme) | Geliştirme ortamı | Evet |
| A3 | 4 proje skill'inin taslağı (`.claude/skills/`) — ayrı PR, governance review'u ile | Geliştirme ortamı | Evet |
| A4 | AI Lab tasarım dokümanı + sentetik golden veri seti spesifikasyonu (ChatGPT şeridiyle) | Doküman | Evet |

Paket A **API anahtarı, satın alma, harici servis bağlantısı, şirket verisi paylaşımı, canlı değişiklik içermez.**
P1 (gerçek API çağrısı) ayrı onay ister: anahtar + bütçe tavanı + KVKK değerlendirmesi.

---

## Bölüm 13 — Erişilemeyen kaynaklar ve faz devir özeti

### Erişilemeyen / doğrulanamayan kaynaklar

agentskills.io, privacy.claude.com, academy.claude.com, codexrui.com, elevenlabs.io sayfaları otomatik erişime kapalıydı;
api.github.com hız sınırına takıldı (depolar git ile okundu). "ULTRON" adlı bir Emergent ürünü bulunamadı. CodeXR
"Friday" bileşeninin lisansı doğrulanamadı. `doc-coauthoring` skill lisansı net değil. İstemdeki `/income-statement`
ve `/run-campaign` komutları mevcut plugin sürümlerinde yok (komutlar 2026-03-13'te skill'lere taşındı).

### Faz devir özeti

| Faz | Durum | Çıktı |
|---|---|---|
| 1 Mevcut durum envanteri | Tamam | 01 |
| 2 Anthropic ekosistem taraması | Tamam (bazı siteler erişilemedi) | 02, 03, 04 |
| 3 Yeniden kullanım matrisi | Tamam | 05 (.md + .csv) |
| 4 Mimari + araç kataloğu | Tamam | 06, 07 |
| 5 Ses + Command Center | Tamam (tasarım kararı açık) | 08 |
| 6 Güvenlik, maliyet, test | Tamam (ölçüm yok) | 09, 10, 11 |
| 7 Yol haritası + ilk paket | Tamam, **onay bekliyor** | 12 |

Bölüm numaraları yukarıdaki çıktı sütunundaki dosya numaralarıyla aynıdır (ör. "01" = Bölüm 1).
