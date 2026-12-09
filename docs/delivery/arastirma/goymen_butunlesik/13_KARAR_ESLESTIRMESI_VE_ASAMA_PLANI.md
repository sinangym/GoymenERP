# 13 — Karar eşleştirmesi, PR durumu ve aşama planı (A0 devir özeti)

> **Durum: eşleştirme ve plan. Karar siciline işlenmedi.** Sinan'ın 9 Aralık 2026 mesajındaki başlıklar burada
> **U-1…U-13** olarak anılır. Bunlar, bütünleşik rapordaki (12) D-1…D-20 ve karar sicilindeki numaralarla
> çakışmasın diye ayrı tutulur. Kullanıcı talimatı (U-13): "Bu mesajdaki ek başlıkları mevcut karar sicilindeki
> numaraların yerine geçecek yeni bağlayıcı kararlar olarak kaydetme; önce eşleştirme yap."
>
> **Etiketler:**
> - **[D]** doğrulandı
> - **[Ö]** ölçüldü
> - **[Ç]** çıkarım
> - **[Ön]** öneri
>
> **Koordinasyon:** bu çalışmanın ana koordinasyonu "Birleşik prompt" oturumundan yürür
> (U-giriş, 9 Aralık 2026).

## 1. Dört PR'ın güncel durumu (9 Aralık 2026 ~20:50 UTC) [D]

| PR | Head | Kapsam | CI | Review | Çakışma | U-1 kapsamında mı? |
|---|---|---|---|---|---|---|
| #1267 bütünleşik | `c3d461b` | 32 dosya: `docs/delivery` (19) + **`prototypes/goymen-design-lab` (13)** | 1 başarılı, 7 kuyrukta/koşuyor; başarısız yok | 0 | Yok | **Evet.** Lab dosyaları 9 Aralık'ta `claude/goymen-design-lab-cicb91` dalına taşındı (`1ceaf89`); #1267 artık yalnız `docs/delivery` |
| #1268 Prompt2 | `0132e8c` | 15 dosya, `docs/delivery/arastirma/anthropic_ai/` (14 md + 1 csv) | 7 başarılı, 22 kuyrukta/koşuyor; başarısız yok. CSV tam CI'ı tetikliyor | 0 | Yok | Evet |
| #1276 Prompt1 | `54f537b` | 21 dosya, `docs/ui/premium-glass/` | 1 başarılı, 6 kuyrukta/koşuyor; başarısız yok | 0 | Yok | Evet |
| #1269 skill'ler | `70b69d8` | 7 dosya, `.claude/skills/goymen-*` | 5 başarılı, 24 kuyrukta/koşuyor; başarısız yok | 0 | Yok | **Hayır** (U-1 dışarıda bırakıyor; U-9) |

Main `e84972a`, dört PR'ın tabanıyla aynı [D].

## 2. Karar eşleştirmesi

| U | Başlık | Sinan'ın cevabı | Rapor 12 | Eski K | Sicil / mevcut karar bağı | Etkisi ve sınırı |
|---|---|---|---|---|---|---|
| U-1 | Araştırma belgeleri | Onay (şartlı) | D-1 | K-19 | AGENTS.md doküman PR kuralı (iki bağımsız exact-head review; doc-only'de CI şartı yok); `review-signatures` (DOCS-REVIEW-1/2) | #1267, #1268, #1276 şartlar sağlanınca main'e alınır. Belgelerdeki öneriler bağlayıcı **değildir**. #1269 dışarıda |
| U-2 | Premium Glass yönü | Onay | D-2 | K-1 | `docs/ui/UI_DESIGN_SYSTEM.md` §1–2 ile çelişki sürüyor; DS-01…11 | **Hedef** onaylandı (V25, Premium Glass, Glassmorphism, Spatial Glass, Data Intelligence). Standart **değil**: prototip, kullanıcı değerlendirmesi, erişilebilirlik ve performans ölçümüyle kesinleşir. `UI_DESIGN_SYSTEM.md` değiştirilmez |
| U-3 | Cam kuralları | Değiştirerek onay | D-3 | K-2 | — | Opaklık, blur, katman, kontrast, animasyon ve performans sınırları **deneysel standart**; bağlayıcı kurala dönüştürülmez. Lab'da alternatifler karşılaştırılır. KPI/grafik kartı, yönetim ekranı ve AI panelinde yarı saydam yüzey değerlendirilir. Yoğun tablo, form ve fabrika terminalinde okunabilirlik ve işlem performansı önce gelir |
| U-4 | Design Lab | Değiştirerek onay | D-4 | K-4 (mobil) | YOL-D87 takvimi; CIH-D5 (CI yol filtresi) | 16 Ocak beklenmez; **çakışma ve kaynak değerlendirmesi şartı** (§3). Yalnız sentetik veri; ERP entegrasyonu, üretim kodu ve deployment yok. 8 ekran (§5); ilk teslimat yönetici + yoğun stok + tema karşılaştırması |
| U-5 | Grafik kütüphanesi | Onay | D-5 | K-3 | — | ECharts ve visx yalnız Lab'da, lisans ve güvenlik kontrolünden sonra. ERP paketine eklenmez. Seçim sonuçlar görüldükten sonra |
| U-6 | CodeXR | Onay | D-6 | K-18 (kapandı) | — | Satın alma yok, ücretli kod kopyalanmaz. V25 ve referanslardan genel prensiple özgün Göymen bileşenleri |
| U-7 | React | Onay | D-7 | — | — | ERP'de yükseltme canlı sonrası; Premium Glass'ın ön koşulu **değil**. Önce React 19.2.8 + standart CSS |
| U-8 | Anthropic geliştirme araçları | Değiştirerek onay | D-8 | K-16, K-17 | AGENTS.md: `.claude/**` iki review; `.claude/settings.json` = Sinan #1189 | frontend-design: kaynak, lisans, sürüm ve uyum doğrulanıp **ayrı governance PR**. Mevcut araçlar yeniden kurulmaz. LSP'ler için ayrıntılı değerlendirme ve somut öneri. security-guidance: değerlendirme bitmeden kurulum yok. PR Review Toolkit ↔ iki review karşılaştırması. webapp-testing → Node Playwright |
| U-9 | Göymen skill'leri | Değiştirerek onay | D-9 | — | 11 mevcut skill, AGENTS.md, ADR'ler, karar sicili | #1269 taslak kalır. Her skill bağımsız değerlendirilir; tasarıma bağımlı olanlarla bağımsızlar ayrılır; hazır olanlar ayrı onay paketine; yüklenme/tetiklenme/kalite test planı |
| U-10 | Anthropic uzmanlığının yeniden kullanımı | Yönlendirme | D-18 | K-13 | AI-D46 (grup onaylı karar indeksi), AiKnowledge modülü; "ikinci bilgi tabanı yok" | Finance, Small Business ve **Financial Services** için AiKnowledge'a kazandırılabilecek bilgiler **ayrı katalogda**, 8 alanla. Paralel bilgi tabanı yok; canlı AiKnowledge verisi değişmez |
| U-11 | Ortak Data Intelligence | Yönlendirme | D-17 (+ 06) | K-10 | EK-26 (`SINAN_KARARLARI_2026-10-21.md:216`, aktivasyon yok), İP-21 (`KAPANIS_PLANI_v1.md:56`), KLN-D127, `contracts/ai/tool-catalog-v1.json` | Dashboard, rapor ve AI aynı deterministik servisten beslenir. Servis planı ve Codex iş paketleri; **uygulama yok** |
| U-12 | AI Integration Lab | Yönlendirme | D-10 (+ D-11, D-12, D-14) | K-11, K-12, K-14, K-15 | AI-D62, AI-D63, AI-D64; `contracts/ai/eval/eval-set-v1.json` | Tasarım + sentetik golden set spesifikasyonu; mevcut eval setleri korunur. Gerçek API, anahtar, şirket verisi ve canlı aktivasyon yok. Yerel STT/TTS, kontrollü dış API erişimi ve planla-ve-göster araştırması sürer |
| U-13 | Açık kararlar | Yönlendirme | D-10…D-20 | — | — | Orijinal kapsam korunur; seçenek ve sonuçlarıyla sunulur (§6). U başlıkları sicile işlenmez |

**Numara çakışması uyarısı:** U-10 (uzmanlık kataloğu) ile rapor D-10 (AI Lab) farklı konulardır. Bundan sonra
belgelerde kullanıcı yönlendirmeleri **U-n**, rapor kararları **D-n** olarak yazılır.

## 3. U-4 için çakışma ve kaynak değerlendirmesi [D/Ç]

| Risk | Bulgu | Sonuç |
|---|---|---|
| CI kuyruğu | `ci.yml`, `cari-c02-link-acceptance.yml`, `c01-real-browser-e2e.yml` ve `ui-catalog-validation.yml` yalnız `pull_request` ile main'e `push` olayında çalışıyor [D]. Bugün başka şeritler (`claude/fx-d-cross-currency`, `claude/ux-menu-20261208`) aktif; kuyrukta 12, koşan 6 çalışma vardı [D] | **Lab dalı için PR açılmaz → sıfır CI çalışması.** Lab, özel (private) artifact sayfasıyla gösterilir. PR yalnız sen istersen açılır |
| ERP kodu ve bağımlılıklar | Lab yalnız `prototypes/goymen-design-lab/`. ERP `package.json`'una ve `src/**`'a dokunulmaz | Çakışma yok |
| Lab bağımlılıkları (U-5) | ECharts/visx Lab'a özel `package.json` ile kurulur. `node_modules` ve derleme çıktısı depoya girmez. Lisans kontrolü (`npm view`) ve `npm audit` kayıt altına alınır | Üçüncü taraf kodu depoya eklenmez (public repo kuralı) |
| Canlıya geçiş hazırlığı | Prova 19–20 ve 26–27 Aralık, UAT 21–30 Aralık, geçiş 31 Aralık – 3 Ocak, nöbet 4–15 Ocak (S60–S66) [D]. Bu oturum o işlerin dosyalarına ve dallarına dokunmuyor | Çakışma yok [Ç]. Kaynak kullanımı yalnız bu oturumun ajan süresi |
| Diğer şeritler | Codex/ChatGPT şeritleri ve diğer Claude oturumları Lab dalını görmez; ortak dosya yok | Çakışma yok |
| Public repo | Dal push edilince herkese açık olur | Yalnız sentetik veri; CodeXR kodu yok; anahtar ve gizli bilgi yok |

**Sonuç [Ön]:** Lab, PR'sız bağımsız bir dalda (`claude/goymen-design-lab-cicb91`) şimdi başlatılabilir. Mevcut
Lab L1 dosyaları #1267'den bu dala taşınır; böylece #1267 yalnız araştırma belgesi içerir (U-1 şartı).

## 4. Aşamalar ve bağımlılık sırası

| Aşama | İş | Bağımlılık | Paralel mi? | Çıktı / devir özeti |
|---|---|---|---|---|
| **A0** | PR durumu, karar eşleştirmesi, plan | — | — | Bu belge |
| **A1** | Araştırma PR'ları: Lab'ı #1267'den ayır; üç PR'da iki bağımsız DOCS-REVIEW; CI'ın bitmesi; yalnız-belge doğrulaması; merge; #1189 makbuzu | A0 | A2–A5 ile paralel | Merge makbuzları; `14_A1_DEVIR.md` |
| **A2** | Design Lab dalı + ilk teslimat: V25 yönünde yönetici ekranı (yeniden), yoğun stok + etiket, tema karşılaştırması; ortak bileşen katmanı; kanıt + ölçüm | A0 (§3) | Evet | Lab dalı; artifact; `LAB_DEVIR_A2.md` |
| **A3** | Araçlar (U-8): frontend-design doğrulama + governance PR; LSP ayrıntılı değerlendirme; security-guidance değerlendirmesi; PR Review Toolkit karşılaştırması; webapp-testing → Node Playwright | A0 | Evet | `15_ARAC_DEGERLENDIRMESI.md` + governance PR |
| **A4** | Skill'ler (U-9): 7 skill tek tek ↔ 11 skill, AGENTS.md, ADR'ler, sicil; bağımlı/bağımsız ayrımı; hazır olanlar için onay paketi; test planı | A3 (frontend-design ile ilişki) | Kısmen | `16_SKILL_DEGERLENDIRMESI.md` |
| **A5** | Uzmanlık kataloğu (U-10): Finance, SMB, Financial Services → AiKnowledge | A0 | Evet | `17_AIKNOWLEDGE_UZMANLIK_KATALOGU.md` |
| **A6** | Ortak Data Intelligence servis planı + Codex paketleri (U-11) | A5 (uzmanlık kaynaklı KPI'lar) | Kısmen | `18_ORTAK_DATA_INTELLIGENCE_PLANI.md` |
| **A7** | AI Integration Lab tasarımı + sentetik golden set spesifikasyonu; STT/TTS, kontrollü dış erişim, planla-ve-göster araştırması (U-12) | A5, A6 | Kısmen | `19_AI_LAB_VE_GOLDEN_SET_SPEC.md` |
| **A8** | Lab L2b: finans, üretim, sipariş, AI Sidebar, AI Command Center, mobil; ECharts ↔ visx ölçümü | A2; A6 (gerçekçi sentetik KPI) | — | Lab devir özetleri |
| **A9** | Kalan kararların güncel hali | A5–A7 | — | §6'nın güncellemesi |

Her aşama sonunda kalıcı devir özeti yazılır. Lab aşamaları Lab dalına, belge aşamaları araştırma dalına gider.
#1267 merge edildikten sonra araştırma dalı main'den yeniden başlatılır.

## 5. U-4 ekran listesinin eşlemesi

| U-4 sırası | Ekran | Lab L1 durumu | Mevcut ERP karşılığı | Not |
|---|---|---|---|---|
| 1 | V25 yönünde Spatial Premium Glass yönetici ekranı | Var, ama V25 yönünde değil (kart ızgarası) | Master D-01/D-03; KLN-D127 iş kartları | Yeniden tasarlanacak: bulanık sahne üzerinde tek "pencere", yüzen ray, alt dock, büyük yarıçap, çift iç vurgu. Kod kopyası yok, genel prensip (U-6) |
| 2 | Finans ve nakit akışı Intelligence | Yer tutucu | FNS-D135 (canlı sonrası), Finance modülü | Sentetik; hesap backend'in işi notu |
| 3 | Üretim Intelligence | Yer tutucu | Manufacturing modülü; ISA-101 ilkesi | Gri taban, renk yalnız istisna |
| 4 | Stok ve etiket | Var (10.000 satır + etiket çekmecesi) | Inventory, ADR-INV-001 | İyileştirme |
| 5 | Sipariş ve yoğun veri girişi | Yer tutucu | Sales sipariş | Form yoğunluğu, klavye |
| 6 | AI Sidebar (Friday tarzı) | Betikli panel var | AI-5 paneli (kodda) | Mikrofon açılmaz; AI-D64 demo kontrolü yerel |
| 7 | AI Command Center (ULTRON tarzı) | Yok | AI-01 AI Merkezi (master; kodda yok) | Betikli; ses yok |
| 8 | Mobil yönetim | Yok | Karar/İP yok (D-19) | Yalnız prototip |
| — | Tema karşılaştırması | Var | — | İlk teslimat önceliği; araç ekranı olarak kalır |

## 6. Kalan kararlar (U-13): seçenekler ve sonuçları

| D | Konu | Seçenekler | Sonuçlar | Öneri [Ön] |
|---|---|---|---|---|
| D-10 | AI Lab kapsamı | U-12 ile tasarım onaylandı; açık kalan, eval setine ≈30 madde eklenip eklenmeyeceği | (a) Ekle: tek set ≤200 madde, AI-D64 ve injection kapsanır. (b) Ekleme: AI-D62'de ret davranışı ölçülemez | (a). Spesifikasyon A7'de |
| D-11 | AI-D62 ağ seçeneği | A: ERP sunucusundan doğrudan çıkış. B: ayrı AI erişim servisi. C: yalıtılmış test ağı | A: en basit, ama ERP'ye dış bağlantı açar (en riskli). B: canlı için kontrollü, ek sunucu ister. C: karşılaştırma için güvenli, canlıda kullanılmaz | Karşılaştırmada C, canlıda B. ERP hiçbir seçenekte dışarıdan erişilebilir olmaz |
| D-12 | C# SDK mı, adaptör mü? | (a) Resmî SDK `Anthropic` 13.19.0. (b) Mevcut adaptörü tamamla | (a) akış/usage/tool_use hazır; yeni NuGet ve bakım yükü. (b) bağımlılık yok; eksikler elle yazılır | AI-D62 sırasında ikisi aynı eval'le; karar ölçümle |
| D-13 | Maskeli yer tutucu ile tutar | (a) Kapalı. (b) Değerlendirme setinde test | (a) tutar soruları cevaplanmaz (AI-D64). (b) yalnız ölçüm, canlı yok | (a) — senin talimatın; değişiklik ancak açık kararla |
| D-14 | Yerel STT/TTS ve AI-D63 yorumu; donanım | (a) Konuşma motoru LLM değildir, yerelde serbest. (b) AI-D63 kapsamında say | (a) yerel ses mümkün; donanım/lisans ayrı. (b) ses yolu kapanır | (a); önce CPU pilotu, sentetik ses |
| D-15 | Yönetim finansı: 13 haftalık nakit, müşteri/ürün brüt marjı, cari mutabakat, DSO/DIO/DPO | (a) Defter dışı olanları F2b'de flag arkasında aç. (b) Yıl 2'ye bırak | (a) erken fayda; FNS-D135 ve DEC-PRDCT-009 daraltma kararı gerekir; OPEN-011 açık kalır. (b) karar gerekmez, fayda gecikir | (a), maddelerin her biri ayrı |
| D-16 | `BaBsForms` | (a) YMM teyidi sonra pasifleştir. (b) Olduğu gibi bırak | (a) yanlış yasal hatırlatma kalkar (Codex işi, silme değil). (b) kullanıcıya kaldırılmış bir yükümlülük gösterilebilir | (a) |
| D-17 | EK-26 FormulaId ve KPI aktivasyonu | (a) DI-01…DI-05 FormulaId onayı, flag'li aktivasyon. (b) Bekle | (a) ortak servis başlayabilir (U-11). (b) dashboard sayıları beklemede | (a); A6 paketleriyle |
| D-18 | AiKnowledge "uzmanlık" türü | (a) Aynı release-knowledge hattında yeni tür. (b) Kardeş paket, aynı üretici/onay | İkisi de tek bilgi tabanı. (a) şema değişikliği; (b) ayrı dosya, aynı onay | Karar A5 kataloğundan sonra |
| D-19 | Mobil yönetim ekranı | (a) Lab'dan sonra üretim kapsamına al. (b) Yalnız prototip | (a) yeni İP gerekir. (b) karar ertelenir | Lab ekran 8 ölçümünden sonra |
| D-20 | Resmî mevzuat sitelerine ağ izni | (a) İzin ver. (b) YMM teyidi | (a) ortam değişikliği (insan kapısı). (b) ek iş yok | (b) |

## 7. Bu aşamanın devir özeti (A0)

- **Bitti:**
  - dört PR'ın durumu kontrol edildi
  - U-1…U-13 eşleştirildi
  - Lab kaynak değerlendirmesi yapıldı
  - aşamalar sıralandı
  - kalan kararlar seçenekleriyle yazıldı
- **Sıradaki:** A1 (Lab'ı #1267'den ayırma, review'lar) ve A2 (Lab dalı) paralel başlar. Ardından A3 ve A5.
- **Değişmeyenler:** sicil, `UI_DESIGN_SYSTEM.md`, ERP kodu, bağımlılıklar, ayarlar. #1269 taslak.
