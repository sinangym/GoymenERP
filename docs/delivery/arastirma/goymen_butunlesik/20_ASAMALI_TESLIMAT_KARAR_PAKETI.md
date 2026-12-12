# 20 — Aşamalı çalışma teslimatı: karar paketi ve güncel yol haritası (9 Aralık 2026)

> **Araştırma çıktısı — karar değildir.** Bağlayıcı kararlar (`KARAR_SICILI.md`, `SINAN_KARARLARI_*.md`), 1 Ocak 2027
> canlıya geçiş planı (YOL-D87) ve "AI canlıda kapalı" (AI-D62) aynen geçerlidir. Bu belgedeki U-1…U-13, Sinan'ın
> 9 Aralık 2026 tarihli talimatındaki maddelerin araştırma etiketidir; karar siciline işlenmemiştir. Depoda üretim
> kodu, bağımlılık, ayar, izin veya AI etkinleştirmesi değişmedi; gerçek API çağrısı yapılmadı; gerçek şirket verisi
> kullanılmadı. Etiketler: **[D]** dosya/komutla doğrulandı · **[Ç]** çıkarım · **[Ön]** öneri.

Bu belge "Aşamalı çalışma devam onayı" talimatının 10 teslimat kalemini tek yerde toplar. Ayrıntılar ayrı dosyalardadır:

| Kalem | Dosya |
|---|---|
| A4 — skill konsolidasyonu | `21_SKILL_KONSOLIDASYONU.md` |
| A5 — AiKnowledge yeniden kullanım kataloğu | `22_AIKNOWLEDGE_YENIDEN_KULLANIM_KATALOGU.md` |
| A7 — AI Lab güvenlik test planı (özet; satır numaralı ayrıntı depo dışında) | `23_AI_LAB_GUVENLIK_TEST_PLANI_OZET.md` |
| Public repo risk değerlendirmesi | **Depoya girmez** (depo public). Sinan'a ayrı ve özel olarak iletildi |

## 1. Araştırma PR'larının son durumu

| PR | Konu | Son durum |
|---|---|---|
| #1267 | Bütünleşik araştırma, docs 00–13 | Merge edildi (`c224d47`) |
| #1268 | Anthropic AI araştırma seti (`anthropic_ai/`) | Merge edildi (`261d880`); makbuz #1189 yorum 7569617988 |
| #1276 | Premium Glass araştırma paketi (`docs/ui/premium-glass/`) | Merge edildi (`7144c43`); makbuz #1189 yorum 7569595574. Eski dal commit'lerinde geri çekilmiş satıcı önizleme değerleri duruyor; squash main'e taşımadı, dal silme kararı Sinan'da |
| #1280 | docs 14–19b | Merge edildi (`6c20b1c`) |
| #1269 | 7 taslak skill | **Taslak kalır, merge edilmez** (Sinan). Konsolidasyon önerisi: §4 |
| Bu PR | 20–23 + AI güvenlik ayrıntısının sadeleştirilmesi + `14_A1_DEVIR` güncellemesi | İki bağımsız review sonrası |

Araştırma aşaması bu tabloyla kapanır. Kalan küçük P2/P3 düzeltmeleri yeni PR'lar açılmadan §11'deki **tek takip
listesinde** toplandı; bir sonraki doküman dokunuşunda topluca uygulanır.

## 2. Çalışan Lab ve görsel karşılaştırmalar (A2)

Lab yalıtık daldadır (`claude/goymen-design-lab-cicb91`, `prototypes/goymen-design-lab/`, yalnız sentetik veri, ERP
entegrasyonu yok, npm bağımlılığı yok) ve **main'e girmez** (U-4). Sinan için özel artifact olarak yayımlandı;
ekran görüntüleri ve kısa videolar ayrıca iletildi. Kapsam: Spatial Premium Glass yönetici ekranı · Klasik/Spatial ·
açık/koyu/bordo · L0–L4 · Kalite/Dengeli/Ekonomik/RDP · yoğun stok tablosu, filtre, kayıtlı görünüm, CSV · yan yana
karşılaştırma. Smoke testi: 10 ekran × 4 mod × 2 yerleşim, 0 hata [D].

**Ölçüm sınırı:** bütün FPS değerleri GPU'suz headless Chromium'da tek koşudur; **gerçek donanım sonucu değildir**,
yalnız modlar arası göreli karşılaştırmadır (headless 60'ta tavan yapar).

| Kaydırma testi (headless, tek koşu) | Kalite L2/L3 | Dengeli | Ekonomik | RDP |
|---|---|---|---|---|
| Stok 10k satır, klasik, opak tablo | 42 / 41 | 60 | 60 | 60 |
| Stok 10k satır, spatial | 17 / 16 | 60 | 60 | 60 |
| Yönetici, spatial | 15 / 15 | 61 | 61 | 60 |

**Görsel fark (Kalite'ye göre SSIM, 3 tema ortalaması) [D, deterministik yöntem]:** Ekonomik 0,971–0,995,
Dengeli 0,978–0,996; en kötü tekil durum Ekonomik/klasik/L3/koyu 0,967. Farkın %52–72'si yüzeyler arasındaki zemin:
Kalite zemini keskin bırakıp kartı buzlar, Ekonomik her şeyi bir kez bulanıklaştırır. İkinci fark yüzen yüzeylerin
(dock, menü) altından geçen içeriktir.

**Aynı görünüm daha düşük maliyetle — "Dengeli" mod [Ön]:** cam seviyesine eşlenmiş statik ön-bulanıklık + canlı
blur yalnız yüzen yüzeylerde (dock, çekmece, komut paleti, kolon menüsü). 60 durumun 60'ında Ekonomik'ten daha çok
Kalite'ye benziyor; headless testte Ekonomik ile aynı hızda. Öneri: gerçek donanımda önce Dengeli, yedek Ekonomik,
ince istemci için RDP. Denenip geri alınanlar: grain dokusu ve üst kenar parlaması (benzerliği düşürdü).

**Kontrast:** bordo spatial L3/L4 iç yüzey düzeltildi (üçüncül metin 3,70 → 4,65:1). Hâlâ 4,5:1 altında: bordo
klasik kart L2/L3 ve açık tema L3 kart; düzeltme bütün bordo ekranları etkilediği için Sinan kararı. RDP modu JS
animasyonlarını durdurmuyor (`motion=off` ile birlikte kullanılmalı).

**Gerçek donanım protokolü** (Lab devir notunda): dizüstü, masaüstü, RDP ince istemci; Chrome/Edge; GPU açık/kapalı;
DevTools FPS ölçer; 3 koşu, medyan.

## 3. Anthropic araçları (A3)

Kaynak: `15_ARAC_DEGERLENDIRMESI.md` (resmî depolar `anthropics/skills` `c82f95bc`, `anthropics/claude-plugins-official`
`4f1a475e`). Bu oturumdaki durum [D]: `code-review`, `security-review`, `skill-creator`, `xlsx`, `pdf`, `docx`, `pptx`
yüklü ve çağrılabilir; `frontend-design`, `csharp-lsp`, `typescript-lsp`, `security-guidance` yüklü değil.

| Sınıf | Araç | Durum / gerekçe |
|---|---|---|
| **Ortamda zaten var** | `code-review` | Yerleşik; iki bağımsız review'un yerini tutmaz, ek kontrol olarak kullanılır |
| | `skill-creator` | Yerleşik; A4 skill tetikleme testlerinde kullanılabilir |
| | `xlsx`, `pdf`, `docx`, `pptx` | Yerleşik belge skill'leri; yeniden kurulmaz |
| | `security-review` (genel) | Yerleşik; Göymen'e özgü tehditleri bilmez → `goymen-security-review` (A4) tamamlar |
| **Doğrudan kullanılabilir resmî araç** | `frontend-design` | SKILL.md + LICENSE.txt (Apache-2.0), kod yok. Değiştirilmeden `.claude/skills/frontend-design/` altına alınabilir. Göymen tasarım sistemiyle 5 noktada çatışır (palet, yazı ailesi, "estetik risk", satır içi metin, hero); bu yüzden öncelik kuralıyla birlikte gelmelidir |
| **Kurulum gerektiren** | `csharp-lsp`, `typescript-lsp` | Bulut oturumunda Claude Code dil sunucularını başlatmıyor [D doküman]. Yalnız yerel terminalde kullanıcı kapsamında, sürüm sabit (`csharp-ls` 0.28.0, `typescript-language-server` 6.1.0). Depo değişmez |
| **Güvenlik nedeniyle bekletilen** | `security-guidance` | Hook'lar her turda diff'i model API'sine gönderir, ilk oturumda sürümü sabitlenmemiş bir PyPI paketi kurar. Talimat gereği hook, dış veri aktarımı ve bağımlılık değerlendirmesi tamamlanmadan kurulmaz |
| **Faydası düşük** | PR Review Toolkit | İki bağımsız review kuralını karşılamaz; `/code-review` zaten var |
| | `webapp-testing` | Python bağımlılığı getirir; deseni Node Playwright ile `goymen-ui-quality` içine alınır, eklenti kurulmaz |

### 3.1 Kuruluma hazır onay paketi (ayrı onay ister)

| # | Paket | Değişen dosyalar | Kapı | Onay |
|---|---|---|---|---|
| T-1 | `frontend-design` vendor + öncelik kuralı | `.claude/skills/frontend-design/{SKILL.md,LICENSE.txt,README.md}` (upstream bayt bayt, SHA-256 `d9197063…`/`0d542e0c…`) + `.claude/rules/ui-design-precedence.md` (≤8 satır: "UI_DESIGN_SYSTEM.md + tokens.css her zaman kazanır") | Governance PR, iki bağımsız `DOCS-REVIEW`, `git diff --check` | Sinan: kural dosyası (Seçenek A, önerilen) mi, AGENTS.md'ye tek satır mı. `.claude/settings.json` değişmez |
| T-2 | LSP yerel kurulum rehberi | Depo değişmez; `15_…` §2.6 adımları | — | Sinan'ın "yerelde kullanacak mıyım" kararı |
| T-3 | Bulut ortamına .NET SDK | Ortam setup script'i | Ortam değişikliği = insan kapısı | Ayrı onay penceresi; bu teslimatta yapılmadı |

`security-guidance` ve PR Review Toolkit bu pakette **yoktur**.

## 4. Etkinleştirmeye hazır Göymen Skills (A4)

Ayrıntı: `21_SKILL_KONSOLIDASYONU.md`. Özet [Ön]:

- **7 → 3 + 1.** `goymen-ai-integration` (+ `finance-ai`), `goymen-security-review`, `goymen-ui-quality`
  (+ `data-intelligence` çekirdek kuralları) düzeltmelerle hazır. `goymen-premium-glass` D-2/D-3 tasarım kararı ve
  U-5 Lab sonucunu bekler.
- **Düşen:** `goymen-erp-architecture` (AGENTS.md her oturumda yüklü; tekrar ve aşırı geniş tetikleyici).
- Mevcut 11 skill korunur. Ayrı küçük düzeltme: `review-signatures` açıklaması YAML'da ` #1189` yüzünden kesiliyor
  (116 / 502 karakter) [D].
- Test yöntemi: her skill için ≥5 pozitif + negatif tetikleme, mevcut 11 için gerileme kontrolü; tek koşu kesin
  sonuç sayılmaz.
- #1269 taslak kalır ve merge edilmez; hazır skill'ler ayrı governance PR'larıyla (P0 `review-signatures`,
  P1 AI + güvenlik, P2 UI kalite) gelir; her biri iki bağımsız review ister.

## 5. AiKnowledge yeniden kullanım kataloğu (A5)

Ayrıntı: `22_AIKNOWLEDGE_YENIDEN_KULLANIM_KATALOGU.md`. Özet [Ön]:

- `17_…`'deki 26 madde beş sınıfa ayrıldı: iş akışı (6), metodoloji (8), kontrol listesi (5), formül tarifi (5),
  rapor şablonu (3). Toplam 27 satırdır, çünkü UZ-D1 formül (UZ-D1-f) ve anlatı (UZ-D1-a) olarak iki satıra bölündü. Her maddenin ERP karşılığı dosya yoluyla doğrulandı; ERP'nin zaten yaptığı iş yeniden
  geliştirilmez (marj açıklaması, kısa stok uyarısı).
- Formül tarifleri AiKnowledge'a değil, **Codex hesaplayıcı spesifikasyonuna** (FormulaId + golden) gider; LLM
  hesap yapmaz.
- Yönetim finansı ile resmî muhasebe ayrı tabloda; resmî muhasebe 1. yıl Mikro'da kalır (DEC-INT-001).
- Giriş yolu mevcut hat: `generate_ai_release_knowledge.py` → `contracts/ai/release-knowledge-v1.json` → tek grup
  onayı (AI-D46) → `release-knowledge.lookup.v1`. Paralel bilgi tabanı yok; canlı AiKnowledge verisi değişmedi.
- **Yeni bulgu [D]:** üretici bugün yalnız `kimlik/baslik/durum/yetki/kanit` alanlarını kabul ediyor
  (`generate_ai_release_knowledge.py:51`, `:114-115`), şema `additionalProperties: false`. `tur: uzmanlik` için önce
  Codex'in üretici + şema + test değişikliği gerekir (migration yok).
- İlk dalga 12 madde; paket değişikliği canlı + nöbet (31 Aralık – 15 Ocak) sonrasına önerilir.

## 6. Codex backend iş paketleri (A6) — uygulanmadı

İlke: dashboard, rapor ve AI **aynı** deterministik backend hesaplama servisini kullanır (AGENTS.md). Bugün KPI
hesaplayıcı yok (`IKpi*` araması boş) [D]; aynı "toplam" sorusu sayfalı rapor, sayfalı AI aracı ve ön yüz toplamı
olmak üzere üç yoldan cevaplanabiliyor [Ç]. Ayrıntı: `18_…` §5 ve `23_…`.

### 6.1 Bağımlılık sırası

| Sıra | Paket | K | Bağımlılık |
|---|---|---|---|
| 0 | **DI-00** FormulaId listesi + golden (ChatGPT şeridi), D-17 onayı | — | — |
| 1 | **AI-T1** dış çağrı yükü test yardımcısı + bugün yeşil testler | K2 | — |
| 2 | **AI-T2** birleşik AI-D64 algılayıcısı (BuildingBlocks) | K3 | AI-T1 |
| 3 | **AI-T3** planlayıcı bağlantısı + ayrı ret kodları · **AI-T4** composer sınıf yükseltmesi · **AI-T5** transport son kapısı | K3 | AI-T2 |
| 4 | **DI-01** `IKpiCalculatorV1` çekirdeği | K3 | DI-00 |
| 5 | **DI-02** sahip modül toplama portları | K3 | DI-01 |
| 6 | **DI-03** KPI uçları + OpenAPI | K2 | DI-01/02 |
| 7 | **AI-T6** planlayıcıyı gateway/bütçeye bağlama · **AI-T7** dış çağrı denetim kaydı · **AI-T9** eval şeması + koşu profili | K3/K3/K2 | AI-T3 |
| 8 | **DI-04** `kpi.read.v1` AI aracı (aynı servis) | K3 | DI-03 + AI-T3/T4 |
| 9 | **DI-05** zamanlanmış özet · **DI-06** proaktif uyarı girdisi (eşik OPEN) | K2 | DI-03 |
| 10 | **DI-07** tarihli KPI · **DI-08** yönetim KPI'ları (D-15 sonrası) | K3 | DI-02 / D-15 |
| ∥ | **AI-T8** hız sınırı mekanizması (eşik insan kapısı) · **AI-T10** kaynak enjeksiyon taraması | K3/K2 | AI-T1 |

`18_…`'deki **AI-1** (AI-D64 tek kural) bu tabloda AI-T2…AI-T5'e bölündü. Hiçbir paket AI'yı etkinleştirmez,
anahtar veya ağ izni eklemez. AI-D62 karşılaştırmasından (Şubat 2027) önce AI-T1…T5 ve AI-T9 bitmiş olmalıdır [Ön].

### 6.2 Tekrar kontrolü

| Konu | Çakışan yer | Sonuç |
|---|---|---|
| KPI v1 listesi | EK-26 (D-01, D-03, D-04, PR-01, F-01, M-01) | DI-01/02 EK-26'yı uygular, yeni KPI eklemez |
| Dışa aktarım, kayıtlı görünüm, uyarı aileleri | İP-21 (YOL-D69–D71) | Dışa aktarım ve kayıtlı görünüm zaten var; DI-05/06 yalnız KPI girdisi ekler |
| M-01 bekleyen kayıt | `accounting.posting-queues.v1` aracı mevcut | Yeni araç değil, KPI'ya bağlanır |
| Marj açıklaması | Araç ve ekran var, `tool-catalog-v1.json`'daki 33 araç arasında yok [D] | Katalog kaydı ayrı küçük iş; yeniden geliştirilmez |
| Yeni izin adı (`reporting.kpis.read` gibi) | `permission-capability-registration` | Ad kaydedilir; grant insan kapısı |

### 6.3 Codex bot uyarısı ("To use Codex here, create an environment for this repo")

**Neden [Ç, resmî dokümana dayalı]:** Bu metin OpenAI'nin ChatGPT Codex GitHub uygulamasından gelir. Uygulama depoya
erişebiliyor, ama chatgpt.com/codex tarafında bu depo için bir Codex bulut ortamı (environment) ya da kod inceleme
ayarı yok; bu yüzden PR'da `@codex` çağrısı veya otomatik inceleme çalışamıyor.

**Çözüm (insan işlemi; bu oturumda yapılmadı):** (a) Codex kullanılacaksa chatgpt.com/codex ayarlarında bu depo için
ortam oluşturmak ve gerekiyorsa "code review"u açmak; (b) kullanılmayacaksa GitHub'da uygulamanın bu depo erişimini
kaldırmak. Her iki yol da depo/organizasyon ayarıdır ve Sinan'ın kararıdır. Not: ortam oluşturmak kodun OpenAI'nin
bulut konteynerine kopyalanması demektir; depo zaten public olduğu için ek gizlilik riski düşüktür, ama ortama secret
konmamalıdır. Kaynaklar: developers.openai.com/codex/integrations/github, help.openai.com "Review pull requests with
Codex".

## 7. AI Lab güvenlik ve test planı (A7)

Ayrıntı: `23_AI_LAB_GUVENLIK_TEST_PLANI_OZET.md`. AI Gateway, AiKnowledge, planlayıcı, composer, araç kataloğu ve
eval olduğu gibi kaldı; AI-D62/63/64 değişmedi. Depo public olduğu için (#1189 yorum 7569560891) boşlukların dosya/satır
numaralı ayrıntısı depoda yok; Sinan'a ve geliştirme şeridine ayrıca verildi. Aynı nedenle daha önce merge edilmiş
`02_…`, `19_…`, `19b_…` ve `kanit/ai_code_audit.md` bu PR'da özet düzeyine indirildi.

- Planlayıcı ve composer dış çağrı yolları **ayrı test sınıflarında** sınanır (P1–P15, C1–C12, E1–E7); ortak
  yardımcı dışarı giden her baytı tarar. Gerçek API çağrısı yoktur.
- AI-D64'ün bütün yollarda aynı güçte uygulanması için kapatılacak boşluklar var; düzeltmeler AI-T1…AI-T10 Codex
  paketleriyle ayrı kod işi olarak izlenir. AI canlıda kapalı olduğu için **bugün üretim riski değildir**.
- **Tutarlılık kontrolü:** DSO sınıfı 17 ve 18'de Confidential (tutarlı). Eval toplamı 170 + 35 + 31 = 236 ≤ 250
  (şema sınırı), koşu profili 150–200. Eski kalan metinler §11'de.

## 8. Public repo risk değerlendirmesi

Ayrıntılı değerlendirme (bulgu yolları, satır numaraları, seçenekler ve maliyet tahmini) depo public olduğu için
**bu depoya konmadı**; Sinan'a özel olarak iletildi. Burada yalnız kamuya zarar vermeyen özet vardır [D/Ç]:

- Bütün git geçmişi tarandı; gerçek API anahtarı, token, özel anahtar veya gerçek bağlantı dizesi bulunmadı. Test ve
  prototip sabitleri dışında kişisel veri yok.
- Risk ağırlıklı olarak **depo ayarları** ve **iç/ticari bilgi görünürlüğü** tarafında. Alanlar: iç karar dokümanları,
  ticari varsayımlar, UI varlık sınıflandırması, ajanların public yorumları yetki kaydı sayma riski.
- Önerilen yol: **public kal + sertleştir** (private'a geçiş CI bütçe kararı ister; bölünmüş yapı pahalı). Her ayar,
  görünürlük veya geçmiş değişikliği Sinan onayı ister; bu çalışmada hiçbiri yapılmadı.

## 9. Önerilen kalan kararlar

| # | Karar | Öneri | Bağlı iş |
|---|---|---|---|
| K-1 | T-1: `frontend-design` + öncelik kuralı (Seçenek A kural dosyası / AGENTS satırı) | Seçenek A | §3.1 |
| K-2 | A4 skill PR'ları: P0 `review-signatures` düzeltmesi, P1 AI + güvenlik, P2 UI kalite | P0 ve P1 şimdi, P2 Lab sonrası | §4 |
| K-3 | D-18: uzmanlık notları mevcut release-knowledge paketine (`tur: uzmanlik`) | Evet; Codex üretici/şema değişikliğiyle, 15 Ocak sonrası | §5 |
| K-4 | Tutardan türeyen oranlar (DSO, marj %) AI-D64 kapsamında mı | Kapsamda kalsın (Confidential, yalnız yerel) | §5, DI-08 |
| K-5 | D-17: EK-26 FormulaId'leri + DI-00 | DI-00 ChatGPT şeridiyle, flag arkasında | §6 |
| K-6 | D-15: ciro/tahsilat, nakit riski, DSO/DIO/DPO tanımları | Canlı sonrası, madde madde | DI-08 |
| K-7 | AI-T* paketlerinin Codex kuyruğuna alınması | Ocak ikinci yarısı, AI-D62 öncesi | §6–7 |
| K-8 | 19 §4'teki iki negatif kontrol (beklenti mi algılayıcı mı değişsin) | Beklentiyi değiştir; algılayıcıyı gevşetmek güvenlik kararıdır | §7 |
| K-9 | Hız sınırı eşiği ve planlayıcı bütçe tavanı | `OPEN-*`; mekanizma eşiksiz gelir | AI-T6/T8 |
| K-10 | D-14 (ses/dış erişim) önerisinin tekleştirilmesi: 13 (a) ile 19b (c) farklı | Tek öneri: canlı sonrası, yalnız VPN; karar Sinan | 19b |
| K-11 | Codex bot: ortam oluştur ya da uygulamayı depodan kaldır | Kullanılmıyorsa kaldır | §6.3 |
| K-12 | Public repo: §8 önerileri | §8 | §8 |
| K-13 | Lab dalının main'e girip girmeyeceği | Girmesin; yalnız özel artifact + ekran görüntüsü | §2 |
| K-14 | #1269 kapatılsın mı | Kapat; hazır skill'ler ayrı PR'larla | §4 |

## 10. Güncel bütünleşik yol haritası

| Dönem | Ön yüz (Claude) | Backend (Codex) | Spec (ChatGPT) | Not |
|---|---|---|---|---|
| **9–31 Aralık** | Canlıya katkı sağlayan planlı işler; Lab yalnız yalıtık değerlendirme | Canlı hazırlık işleri | — | Premium Glass, AI ve yeni paketler canlı yolunu etkilemez |
| **1 Ocak 2027** | Canlıya geçiş (YOL-D87), AI kapalı (AI-D62) | | | Değişmez |
| **1–15 Ocak** | Destek nöbeti | Destek nöbeti | — | Yeni paket yok |
| **15–31 Ocak** | A4 skill PR'ları (P0/P1), T-1 | AI-T1 → AI-T2 → AI-T3/T4/T5 | DI-00 FormulaId + golden; AiKnowledge ilk dalga notları | Paketler tren dalında (GOV-D8/D9) |
| **Şubat** | Kod bölme, tema altyapısı; Lab sonucu ile D-2/D-3 + U-5 | DI-01 → DI-02 → DI-03; AI-T6/T7/T9 | Eval maddeleri (≤250) | AI-D62 karşılaştırması: önce AI-T1…T5 + T9 |
| **Mart–Nisan** | Enterprise Glass kabuk (karar sonrası), KPI kartları (FE-DI-*) | DI-04…DI-07; AI-T8/T10 | D-15 tanımları | React 19.3 bu dönemde ayrı iş (U-7) |
| **Nisan sonrası** | Premium Glass ekran yayılımı | DI-08 (D-15 sonrası) | | Her adım ayrı onay |

## 11. Tek takip listesi (P2/P3, bloklamayan)

Araştırma PR review'larından kalan bütün bloklamayan bulgular burada toplanır; her biri için yeni PR açılmaz.

| # | Kaynak | Yer | Bulgu | Önerilen düzeltme |
|---|---|---|---|---|
| F-01 | #1268 review | `prompt2` / 02 | KVKK anlatımı AI-D64 ile birlikte okunmalı | AI-D64'e açık atıf |
| F-02 | #1268 review | 19b D-21 | Bulut STT (Azure) seçeneği AI-D64 ile birlikte değerlendirilmeli | "AI-D64 nedeniyle şirket verisiyle kullanılamaz" notu |
| F-03 | #1268 review | `prompt2` | GET/POST uç sayıları 476/536 eskidi (bugün 482/540) | Tarih damgalı sayı |
| F-04 | #1268 review | `prompt2` | ROL-D39 yanlış atıf | Doğru karar kimliği |
| F-05 | #1268 review | `prompt2.md` | Ana dokümanlarla tekrar | Başa "birleştirilmiş kopya" notu |
| F-06 | #1280 review | `17:573` | "≈30 eval maddesi" 250 sınırını aşar (236 + 30) | "≤14 madde" |
| F-07 | #1280 review | `17:523`, `17:527` | "14 madde" ama liste 13; `[KİŞİ]` yer tutucusu | Sayı düzeltmesi; yer tutucu yerine sınıf adı |
| F-08 | #1280 review | `17:302` | DSO "Not: İç"; veri sınıfı Gizli | "Veri: Gizli" eki |
| F-09 | #1280 review | `18:91` | No 128 atfı; doğru dayanak AI-D64/AI-D63 | Atıf düzeltmesi |
| F-10 | #1280 review | 17 | #1268 dosyalarına (03/04) çıplak atıflar | Tam yol |
| F-11 | #1280 review | `15:452` | "17 yapılandırma" (gerçek 16) | 16 |
| F-12 | #1280 review | 14 §3 | 06/12 düzenlemeleri listede yok | Ekle |
| F-13 | #1280 review | 19b D-22 | AI-D63 cümlesi karar metninden geniş | Karar metnine indir |
| F-14 | #1280 review | 13 / 12 / 19b | D-14 önerisi farklı ((a) ile (c)) | §9 K-10 ile tekleştir |
| F-15 | #1280 review, A7 | `13:99`, `19:29-30`, `19b:297` | "≤200" ile "≤250", "≈235" ile 236; set ve profil karışık | Şema ≤250, profil 150–200, toplam 236 |
| F-16 | #1280 review, A7 | `19b:112`, `19:48` | Gerçekçi sentetik ad; `Kerem` depodaki ad listesinde | "SENTETIK-" önekli uydurma ad |
| F-17 | A7 | 19 §4 | İki negatif kontrol (`S-26-…`, cadde adı) bugünkü algılayıcıda ret alır | §9 K-8 kararı |
| F-18 | A7 | 19b §3.2 | Planlayıcıya veri sınıfı/açıklama gittiği ifadesi yanlış | Yalnız soru + araç kimliği/sürümü/alanları |
| F-19 | #1276 review | `research/anthropic-tooling.md` | "the brief wins" ifadesi; AGENTS satır sayısı "1–2 satır" (`:447`); §9 sütun adı "Decision" | "UI_DESIGN_SYSTEM.md + tokens.css kazanır"; "Öneri" |
| F-20 | #1276 review | data-intelligence taslağı | "Hard rules" başlığı bağlayıcı gibi okunuyor | "Önerilen kurallar (taslak)" |
| F-21 | #1276 review | README / 01 | "28 bileşen" ama tablo 27 satır; goy-ds toplamı | Sayıları eşitle |
| F-22 | #1276 review | 05 | UI_DESIGN_SYSTEM §1–2 ile çatışma açıkça yazılmalı | Bir paragraf |
| F-23 | #1276 review | `prompt1.md` başlık satırları | Birleştirilmiş kopya başlığı eski | Güncelle |
| F-24 | Bu oturum | `docs/ui/README.md:11,82` (main) | Depoyu "PRIVATE" olarak anlatıyor; depo public | Ayrı UI dokümanı düzeltmesi (araştırma dışı; Claude şeridi) |
| F-25 | #1276 review | dal geçmişi | Eski commit'lerde CodeXR önizleme ölçümleri duruyor; squash merge main'e taşımaz | Merge sonrası dalın silinmesi (Sinan kararı) |
| F-26 | A5 | `17_…` | "GRNI kodu hiç yok" ifadesi eksik: satış tarafında faturalanmamış irsaliye var (`SalesControlCenterService.cs`); eksik olan alış tarafı GRNI raporu | İfadeyi daralt |
