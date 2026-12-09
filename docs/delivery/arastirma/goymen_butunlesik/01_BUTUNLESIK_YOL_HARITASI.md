# 01 — Bütünleşik yol haritası (Premium Glass + Data Intelligence + Anthropic AI)

> **Durum: ÖNERİ.** Karar sicili (`docs/decisions/KARAR_SICILI.md`) ve tarihli `SINAN_KARARLARI_*`
> dosyaları bağlayıcıdır; bu doküman onları değiştirmez. 1 Ocak 2027 canlı planı (YOL-D87) ve
> "AI canlıda kapalı başlar" (AI-D62) aynen korunur.
>
> Etiketler: **[D]** doğrulandı (dosya/satır veya resmî kaynak açıldı) · **[Ö]** ölçüldü
> · **[Ç]** çıkarım · **[Ön]** öneri. Kanıt: `kanit/plans_inventory.md` (origin/main `e84972a`, 9 Aralık 2026).

## 1. Tek cümlelik sonuç

İki rapordaki önerilerin büyük kısmı **zaten planlı veya kodda kapalı duruyor** [D]. Gerçek ekler
dar: (a) görsel yön kararı + ölçülmüş cam kuralları, (b) ortak deterministik KPI servisi
(EK-26'nın uygulanması), (c) AI-D64 kontrolünün tek kurala bağlanması ve test seti, (d) yönetim
finansı ekranlarının kapsam kararı, (e) yerel ses mimarisi. Geri kalan her şey mevcut bir
plana bağlanır ve ikinci kez planlanmaz.

## 2. Mükerrer öneriler → tek sahip

| Öneri (prompt1 / prompt2) | Mevcut sahip (tek kaynak) | Durum [D] | Bu çalışmanın katkısı |
|---|---|---|---|
| Data Intelligence / KPI servisleri (iki raporda da) | **EK-26 KPI v1** (`SINAN_KARARLARI_2026-10-21.md:216`, SPEC, aktivasyon yok) + İP-21 yönetim görünümleri (YOL-D71) | Kodda KPI/FormulaId servisi yok | `06_ORTAK_KPI_SERVISI...` — tek servis tasarımı + Codex paketleri |
| Yönetici dashboard'u | Master D-01/D-03 (`MASTER_RAPOR_V3.md:1252-1262`), KLN-D127 ana sayfa iş kartları (KPI değildir) | Planlı, PR yok | Lab ekran 1 (görsel yön); sayılar KPI servisine bağlanır |
| AI Sidebar (prompt1) + AI Command Center (prompt2) | AI-5 panel (kodda), Ctrl+K paleti (YOL-D4 d), **AI-01 AI Merkezi** (master `:1456`; kodda yok) | Panel var, merkez yok | Tek ekran: AI-01 = Command Center. Lab ekran 6/7 görsel yön |
| Mobil (iki raporda da) | DEC-TEC-010 cihazlar, UI_DESIGN_SYSTEM §9; **mobil yönetim ekranı için karar/İP/kod yok** | Boşluk | Gerçek ek; Lab ekran 8 + karar sorusu (11 numaralı dosya) |
| Skills (prompt1: 4, prompt2: 3) | `.claude/skills/` 11 mevcut skill | Var | 7 → çakışmasız birleşik paket, ayrı governance PR (`09_...`) |
| Güvenlik değerlendirmesi (iki raporda da) | ADR-008, ERP-000J gateway, AI-D24/32/64 | Kod kapalı | `02_GUVENLIK...` — tek düzeltilmiş değerlendirme |
| Test altyapısı / AI Lab (iki raporda da) | `contracts/ai/eval/eval-set-v1.json` (150+20), `AiEvalRunner` | Var, eksikli | `07_AI_ENTEGRASYON_LAB...` — mevcut sete ekleme, ikinci set yok |
| AI Knowledge (iki raporda da) | AI-12 / WP-A4 karar indeksi + `AiKnowledge` modülü (kodda) | Var | `04_AIKNOWLEDGE...` — Anthropic uzmanlığı bu indekse girer; ikinci bilgi tabanı yok |
| Yönetim raporları (iki raporda da) | Reporting WP14 (5 rapor), FNS-D133, FNS-D161, FNS-D137, İP-21 | Kısmen | `05_YONETIM_FINANSI...` — özellik bazında kapsam tablosu |
| Premium Glass tasarım sistemi | DS-01…DS-11, UX-03/05 (token, kontrol, iskelet, StatusChip, DataTable, yoğunluk) | Planlı | DS'nin **görsel temasıdır**, ayrı DS değil. `UI_DESIGN_SYSTEM.md:8,31` ile çelişir → yeni UI kararı gerekir |

## 3. Mevcut planlarla karşılaştırma (çakışma yok kuralı)

| Mevcut plan | İlgili öneri | Karar [Ön] |
|---|---|---|
| UX raporu UX-01…UX-10 (`UX_MENU_FRONTEND_INCELEME_2026-12-08.md`); UX-01/02/03/04 bitti veya trende | Kabuk, menü, yoğunluk | Premium Glass bunların üstüne **tema katmanı** olarak gelir; menü/IA işi tekrar açılmaz |
| DS-01/02/03, DS-05…11 (planlı, PR yok) | Token, bileşen | Lab'daki eksen adları (`--srf`, cam seviyesi, yoğunluk) DS-01 token işine **girdi** olur; ayrı token seti açılmaz |
| AI Tren v2 / Work AI tamamlama (AI-11…AI-24, WP-A1…C10) | Gateway, araçlar, panel, sabah özeti | Büyük kısmı main'de kapalı [D]. Yeni AI altyapısı **kurulmaz**; yalnız eksik parçalar (02 §4) |
| İP-21 (Raporlar menüsü, 4 uyarı ailesi YOL-D70, yönetim görünümleri YOL-D71) | Data Intelligence | KPI servisi İP-21'in yönetim görünümlerini besler; İP-21 kapsamı genişletilmez, yalnız "aynı sayı tek servis" kuralı eklenir |
| İP-22 (AI-D59…D61, eval, taslak) | AI Lab, eval | AI-D64 test maddeleri İP-22'nin "prompt-injection eval maddesi" ile aynı sete girer |
| FNS-D135 13 haftalık nakit planı (canlı sonrası, flag; OPEN-011 açık) | Cash Flow Snapshot | Anthropic band formülü FNS-D135'e **girdi**; OPEN-011 kapatılmaz |

## 4. Fazlar (öneri; takvim taahhüdü değildir)

| Faz | İçerik | Şerit | Ön koşul | Canlıya etkisi |
|---|---|---|---|---|
| **F0 — şimdi (Aralık 2026)** | Araştırma PR'ları (#1268, prompt1 PR'ı), bu doküman seti, Lab L1 (bitti), skill paketi taslağı | Claude | Yok | Yok |
| **F1 — Ocak 2027** | Lab L2: kalan 5 ekran; grafik kütüphanesi ölçümü (ECharts vs mevcut SVG); gerçek cihaz/RDP FPS ölçümü; **UI tema kararı sorusu** | Claude | Kullanıcı Lab değerlendirmesi | Yok |
| **F1 — Ocak 2027 (paralel)** | AI-D62 soru seti: mevcut 150 maddeye AI-D64 ret maddeleri + araç seçimi puanı (07) | ChatGPT spec + Claude/Codex | AI-D62 takvimi | Yok (AI kapalı) |
| **F2 — Şubat 2027** | Anthropic vs OpenAI karşılaştırması (AI-D62) yalnız test ağında; AI-D64 tek-kural düzeltmesi (Codex paketi AI-1) | Codex + Claude | Sağlayıcı sözleşmesi, ağ seçeneği kararı (02 §5) | Yok |
| **F2 — Şubat–Mart 2027** | KPI servisi paket DI-01…DI-04 (06) ve İP-21 yönetim görünümleri | Codex backend, Claude frontend | EK-26 FormulaId onayı, KPI aktivasyon kararı | Flag arkasında |
| **F3 — sonra** | Tema kararı onaylanırsa DS-01 token işine Premium Glass teması; mobil yönetim ekranı (karar sonrası); yerel ses pilotu (03) | Claude | Ayrı kararlar | Flag arkasında |

## 5. Ne yapılmayacak (bu çalışmanın sınırı)

- Üretim koduna Premium Glass dönüşümü, ERP bağımlılık değişikliği, CodeXR satın alma. [D: kullanıcı talimatı]
- İkinci AI bilgi tabanı, paralel AI altyapısı, canlı eklenti yükleme, üçüncü taraf MCP. [D]
- Gerçek API çağrısı, anahtar, şirket verisi aktarımı; AI-D64 kontrolünün dış modele yaptırılması. [D]
- `OPEN-*` kapatma, rol/formül/eşik seçme. [D: AGENTS.md]
