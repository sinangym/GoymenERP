# 00 — Göymen bütünleşik denetim: dizin ve devir özeti

> **Tarih:** 9 Aralık 2026 · **Oturum dalı:** `claude/goymen-anthropic-ai-research-cicb91` · **PR:** #1267 (squash merge `c224d47`, 9 Aralık 2026; araştırma belgesi, bağlayıcı değil); devam: A1 takip PR'ı
> **Kaynak talimat:** "Premium Glass, Data Intelligence ve Anthropic AI bütünleşik denetim ve hazırlık talimatı" (kullanıcı, 9 Aralık 2026)
> **Durum:** araştırma + prototip + öneri. Karar değildir. ERP kodu, bağımlılıkları ve 1 Ocak 2027 planı değişmedi.

## Etiketler

**[D]** doğrulandı (dosya:satır, açılmış resmî kaynak) · **[Ö]** ölçüldü (bu oturumda koşulan ölçüm) · **[Ç]** çıkarım ·
**[Ön]** öneri. Kanıt dosyalarında ayrıca [V]/[V-opened]/[V-search]/[I] kullanılır.

## Dizin

| Dosya | İçerik |
|---|---|
| `01_BUTUNLESIK_YOL_HARITASI.md` | Mükerrerlerin birleştirilmesi, mevcut planlarla (UX, DS-01–11, AI Tren, Work AI, İP-21/22) karşılaştırma, fazlar |
| `02_GUVENLIK_VE_MIMARI_DUZELTILMIS.md` | Dışarı çıkış envanteri, AI-D64 boşlukları ve tek-kural önerisi, plan-ve-göster test matrisi, ağ seçenekleri, adaptör vs C# SDK |
| `03_SES_DUZELTME.md` | Üç Azure çelişkisi, yerel STT/TTS seçenekleri, donanım, sentetik pilot |
| `04_AIKNOWLEDGE_ENTEGRASYON_MATRISI.md` | 12 Anthropic kaynağının kaynak/sürüm/lisans/TR/çelik/veri/ERP karşılığı; tek hat |
| `05_YONETIM_FINANSI_VE_MEVZUAT.md` | Özellik bazında kapsam karşılaştırması; mevzuat doğrulaması ve MM/YMM bayrakları |
| `06_ORTAK_KPI_SERVISI_VE_CODEX_PAKETLERI.md` | Tek deterministik KPI servisi sözleşmesi, katalog, Codex paketleri DI-01…05, AI-1…3 |
| `07_AI_ENTEGRASYON_LAB_VE_GOLDEN_SET.md` | Eval set çakışma analizi, ≈30 ek madde, Anthropic vs OpenAI yöntemi |
| `08_EFOR_YENIDEN_HESAP.md` | Planlı / gerçek ek / mükerrer / zorunlu-isteğe bağlı ayrımı |
| `09_GELISTIRICI_ARACLARI_VE_SKILLS.md` | CLAUDE.md cevabı, araç doğrulaması, 7 skill çakışma analizi |
| `10_PREMIUM_GLASS_LAB_BULGULARI_VE_CODEXR.md` | Kontrast ve FPS ölçümleri, kural önerileri, CodeXR lisans soruları |
| `11_KALAN_KARARLAR.md` | 20 karar sorusu |
| `12_NIHAI_ARASTIRMA_VE_KARAR_RAPORU.md` | **Nihai bütünleşik rapor** (#1268 + #1276 GitHub denetimi, teknik doğrulama, çelişkiler, uyumluluk, mükerrerlik, nihai araç listesi, Lab kapsamları, D-1…D-20 kararları). 01 §4 yol haritasının ve 11 karar listesinin güncel hali |
| `13_KARAR_ESLESTIRMESI_VE_ASAMA_PLANI.md` | **A0 devir özeti** (9 Aralık 2026 kararları): dört PR'ın durumu, U-1…U-13 ↔ D/K/sicil eşleştirmesi (sicile işlenmedi), Lab çakışma/kaynak değerlendirmesi, A1–A9 aşama sırası, kalan D-10…D-20 seçenekleri |
| `14_A1_DEVIR.md` | **A1–A7 devir özeti**: PR merge'leri ve makbuzlar, Lab A2, yapılan düzeltmeler, açık işler |
| `15_ARAC_DEGERLENDIRMESI.md` | U-8 araç değerlendirmesi: frontend-design kaynak/lisans/pin, LSP'ler, security-guidance, PR Review Toolkit, webapp-testing (A3; kurulum yok) |
| `16_SKILL_DEGERLENDIRMESI.md` | U-9: #1269'daki 7 skill'in tek tek değerlendirmesi, tasarıma bağlı/bağımsız ayrımı, 4+1 PR'lık onay paketi, test planı (A4) |
| `17_AIKNOWLEDGE_UZMANLIK_KATALOGU.md` | U-10 uzmanlık kataloğu: 26 madde × 8 alan; paralel bilgi tabanı yok, canlı veri değişmedi (A5) |
| `18_ORTAK_DATA_INTELLIGENCE_PLANI.md` | U-11 ortak Data Intelligence servisi planı; Codex paketleri DI-00…DI-08 (uygulama yok) (A6) |
| `19_AI_LAB_VE_GOLDEN_SET_SPEC.md` | U-12 AI Integration Lab ve sentetik golden set spesifikasyonu; tek ana set + koşu profili (A7) |
| `19b_SES_DIS_ERISIM_PLANLA_GOSTER_ARASTIRMA.md` | Yerel STT/TTS, kontrollü dış API erişimi, planla-ve-göster araştırma notu; D-21…D-26 önerileri (A7) |
| `20_ASAMALI_TESLIMAT_KARAR_PAKETI.md` | **Aşamalı teslimat karar paketi**: PR son durumu, Lab A2b, araç onay paketi, Codex paket sırası, Codex bot uyarısı, kalan kararlar, yol haritası, tek P2/P3 takip listesi |
| `21_SKILL_KONSOLIDASYONU.md` | A4: 7 taslak skill → 3 + 1 öneri, kartlar, test yöntemi |
| `22_AIKNOWLEDGE_YENIDEN_KULLANIM_KATALOGU.md` | A5: 26 uzmanlık maddesi beş sınıfta, ERP karşılığı, mevcut release-knowledge hattı, ilk dalga |
| `23_AI_LAB_GUVENLIK_TEST_PLANI_OZET.md` | A7: planlayıcı/composer ayrı test planı özeti, AI-T1…AI-T10 (satır numaralı ayrıntı depo dışında) |
| `24_DI00_FORMULAID_KATALOGU_VE_GOLDEN_TASLAGI.md` | DI-00: EK-26 FormulaId kataloğu, seçim noktaları (D-17) ve sentetik golden örnekler; yalnız doküman, aktivasyon yok |
| `25_K6_K8_FORMULAID_VE_GOLDEN_TASLAGI.md` | K-6 brüt marj (satır marjı hesaplayıcısının toplamı) ve K-8 DSO/DIO/DPO + yönetim gelir tablosu: FormulaId taslağı, seçim noktaları ve sentetik golden örnekler; yalnız doküman, aktivasyon yok |
| `kanit/` | Altı salt-okur araştırma ajanının ham çıktısı |

## İlk teslimat listesi (talimattaki 11 madde)

| # | Madde | Durum |
|---|---|---|
| 1 | Araştırma PR'ları | #1267 merge edildi (`c224d47`). #1268 ve #1276: U-1 kapıları (`14` §1). #1269 taslak kalır (U-9) |
| 2 | Bütünleşik yol haritası | `01` |
| 3 | Düzeltilmiş güvenlik/mimari | `02`, `03` |
| 4 | AiKnowledge matrisi | `04` |
| 5 | Skills paketi | 7 skill: draft PR #1269 (`claude/goymen-skills-governance-cicb91`, `70b69d8`). Yüklenme [ölçüldü]: 7/7 ve mevcut 11/11 init listesinde. Tetiklenme [ölçüldü]: 7/7 doğru skill, 2/2 negatif kontrol doğru (tek koşum). İki bağımsız review bekleniyor; merge yok |
| 6 | Çalışan Lab prototipleri | `claude/goymen-design-lab-cicb91` dalında `prototypes/goymen-design-lab/` (9 Aralık 2026'da #1267'den taşındı; PR'sız, CI tetiklemez) + yayınlanmış özel artifact; ilk öncelikli üç ekran + AI paneli + deney; 5 ekran Faz L2 |
| 7 | Tema ve cam karşılaştırması | Lab "Tema ve cam karşılaştırma" ekranı + `10` ölçümleri |
| 8 | AI Integration Lab dokümanı | `07` |
| 9 | Codex paketleri | `06` §4 |
| 10 | Yeniden hesaplanan süreler | `08` |
| 11 | Kalan kararlar | `11` |

## Devir notu (oturum koparsa)

- Lab (önce `git switch claude/goymen-design-lab-cicb91`): `python3 -m http.server 8765` (depo kökü) → `/prototypes/goymen-design-lab/index.html`; ölçüm: `node prototypes/goymen-design-lab/tools/measure.js <klasör> --shots`; paket: `tools/build-artifact.sh <boş klasör>`.
- Sıradaki iş: Lab L2 (finans, üretim, sipariş, Command Center, mobil); skill paketi PR #1269 için iki bağımsız review; kullanıcı kararları (11).
- Değişmez sınırlar: main'e merge yok; gerçek API/anahtar/şirket verisi yok; AI-D64 değişmez; maske için genel izin yok; CodeXR satın alma yok; ERP bağımlılığı ve kodu değişmez; `OPEN-*` kapatılmaz.
- Ağ sınırı: resmî mevzuat siteleri ve huggingface.co bu oturumdan açılamadı; ilgili satırlar "arama özeti" olarak işaretli.
