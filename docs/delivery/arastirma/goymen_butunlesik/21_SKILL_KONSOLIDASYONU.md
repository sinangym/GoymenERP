# 21 — Skill konsolidasyonu: #1269'daki 7 taslak ile mevcut 11 skill (9 Aralık 2026)

> **Durum: ÖNERİ, karar değil.** Depo, #1269, `.claude/settings.json` ve karar sicili değişmedi; hiçbir skill
> açılmadı, hiçbir şey push edilmedi. Kaynaklar: #1269 head `70b69d8`, araştırma dalı `13d8aec` (`16_…`, `15_…`,
> `13_…`), main `4607b92`. Etiketler: **[D]** dosya veya komutla doğrulandı · **[Ç]** çıkarım · **[Ön]** öneri.
> Tetikleme bu çalışmada **ölçülmedi**. Önceki oturumdaki tek koşu (7/7) kesin sonuç sayılmaz.

## 0. Kısa sonuç

- **7 → 3 skill şimdi, 1 skill sonra.** Toplam 4 olur, 3'ü düzeltmeden sonra hazır.
- **Birleşenler:** `finance-ai`, `ai-integration` içine girer (AI-D64, "LLM hesap yapmaz" ve AiKnowledge kuralı iki yerde
  duruyordu). `data-intelligence` ikiye bölünür: çekirdek kurallar `ui-quality`'ye, grafik ve Lab kısmı `premium-glass`'a.
- **Düşen:** `goymen-erp-architecture`. AGENTS.md her oturumda zaten yükleniyor; gövdesi onun tekrarı, yönlendirme
  tablosu da skill listesinin yaptığı işi yapıyor. Bu, `16_…` S-8 önerisinden (a: yönlendirici olarak tut) ayrılır.
- **Bekleyen:** `goymen-premium-glass` (+ grafik/Lab eki). D-2/D-3 tasarım kararı ve U-5 Lab sonucu gelince alınır.
- **Ayrı düzeltme:** mevcut `review-signatures` açıklaması ` #1189` yüzünden 502 yerine 116 karakter okunuyor [D].

## 1. Skill başına karşılaştırma

| Skill | Gerçek fayda | Mevcut 11 ile örtüşme | Bağlayıcı kararlarla uyum | Tasarım kararı bağımlılığı | Hazırlık | Test yöntemi | Öneri |
|---|---|---|---|---|---|---|---|
| `goymen-ai-integration` | Yüksek. READ aracı kontrol listesi, tek gateway, AI-D64 ret kuralının hem soruya hem araç sonucuna uygulanması. Başka hiçbir skill'de yok | Düşük: `permission-capability-registration` ve `openapi-regenerate`'e yönlendiriyor (tamamlayıcı) | Kısmen. AI-D63 yanlış atfı (eğitim yasağı AI-D12/AI-D5'tir). `[KARAR]` içinde karar metninde olmayan cümle var. "Tek eval seti" ifadesi `eval-set-wpa3a-oneriler-v1.json` ile çelişiyor [D] | Yok | Düzeltmeyle hazır | §3-A | **Tut, finance-ai ile birleştir** |
| `goymen-finance-ai` | Orta. Kural 1, 3 ve 4 AGENTS.md'nin tekrarı. Gerçekten yeni olanlar: mevzuat tablosu, yabancı GAAP/SOX uyarısı, Anthropic uzmanlığını uyarlama kuralı | `ai-integration` (AI-D64 ve tek bilgi tabanı iki kez yazılmış); `k3-command-skeleton` (muhasebe komutu) | Uyumlu. Mevzuat satırlarında kaynak ve tarih yok; D-16 ve FNS-D149 atfı eksik [D] | Yok | Tek başına zayıf | §3-A çatışma istemleri | **Birleştir** (A'ya). Mevzuat tablosu skill'e girmez, tarihli kanıt dosyasına bağlantı verilir |
| `goymen-security-review` | Yüksek. Göymen'e özgü tehditler: AI-D64, belgeden gelen prompt injection, VPN, yeni dış host. Hesap düzeyindeki genel `security-review` bunları bilmez | `k3-command-skeleton` (yetki ve CompanyId, kısmen); `review-signatures` (P0/P1 yazımı oraya bırakılmış, iyi) | Hafif sapma. Depoda "egress envanteri" adlı bir şey yok. "Log'da tutar yok" maddesi karar değil. Durum notunda kalıntı var [D] | Yok | Düzeltmeyle hazır | §3-B | **Tut** (AI ayrıntısı A'ya yönlendirilir) |
| `goymen-ui-quality` | Yüksek. Ekran görüntüsü, klavye, emülasyon ve dürüst PASS/FAIL/NOT RUN tablosu. Mevcut skill'ler bunu kapsamıyor | `frontend-screen-states` (ayrım açık: CI komutları orada) | Kısmen. UI §9'daki 768–1023 aralığı eksik. axe-core ortamda yok. Lab yolu main'de yok [D] | Cam kontrastı adımı koşullu | Düzeltmeyle hazır | §3-C | **Tut, data-intelligence çekirdeğiyle birleştir** |
| `goymen-data-intelligence` | Çekirdek kurallar yüksek değerli: sayı yalnız sunucudan (KLN-D127), tarayıcıda toplama yok, para birimleri karışmaz. Grafik bölümü henüz karara dayanmıyor | Hesap düzeyindeki `dataviz` (palet çatışması); `frontend-screen-states` (decoder); KPI servisi kısmı `k3` (backend) | Çekirdek uyumlu. Kural 2 aslında KLN-D127'ye dayanıyor ama `[KARAR]` etiketi yok; ERP-000K §11 atfı eksik [D] | Grafik ve Lab bölümü: U-5 + D-2/D-3 | Çekirdek hazır, grafik kısmı değil | §3-C (sparkline çatışması) | **Böl:** çekirdek C'ye, grafik/Lab D'ye. KPI servisi tasarımı çıkarılır (Codex şeridi, `18_…`) |
| `goymen-erp-architecture` | Düşük. AGENTS.md "Mimari değişmezler" bölümü zaten her oturumda bağlamda. Yönlendirme tablosu skill açıklamalarının yaptığı işi tekrarlıyor | Bütün skill'ler. Çok geniş tetikleyici ("before designing a new feature") özgül skill'lerin önüne geçebilir [Ç] | Sapma var: "modül başka modülün tablosunu okumaz" diyor; AGENTS ve ADR-001 yalnız "doğrudan yazmaz" der [D] | Yok | Hazırlansa bile değeri düşük | Gerekmez | **Düşür.** "Okuma read port ile" bilgisi zaten `k3-command-skeleton:73-83`'te; insan için harita `docs/engineering/README.md`'de |
| `goymen-premium-glass` | Lab işinde orta. Üretimde bugün kullanılamaz | `ui-quality`; ileride gelecek `frontend-design` (U-8) | **Eskimiş:** U-2 yönü "hedef" olarak onayladı, skill "onaylanmamış" diyor. U-3 sınırları deneysel saydı, skill "sert sınır" diyor. U-6 satın almayı reddetti, skill "onaya bağlı" diyor. FPS "23–26" hiçbir ölçüm dosyasında geçmiyor [D] | **Tam bağımlı:** D-2/D-3, U-5, Lab'ın main durumu | Hazır değil | §3-D (kararın ardından) | **Beklet** + 5 düzeltme (`16_…` §3.1) |

## 2. Konsolidasyon önerisi (7 → 3 + 1)

| İçerik parçası (taslak) | Hedef | Gerekçe |
|---|---|---|
| ai-integration: değişmezler 1–6, READ aracı listesi, dış taşıyıcı | **A** `goymen-ai-integration` | Tek sahibi |
| finance-ai kural 1 (LLM hesap yapmaz), kural 2 (AI-D64) | A'da tek satır | AI-D64 metni yalnız A'da kalır; diğer skill'ler oraya yönlendirir |
| finance-ai kural 3–4 (magic number, Money/ExchangeRate) | **Düşer** | AGENTS.md "Kodlama kuralları" ile aynı |
| finance-ai kural 5–6, "Anthropic iş akışını uyarlarken", Apache-2.0 atfı | A, "Finans uzmanlığı ve AiKnowledge" bölümü | Uzmanlık AiKnowledge hattına girer (U-10, `17_…`) |
| finance-ai mevzuat tablosu | **Skill'e girmez.** A'da yalnız `docs/delivery/arastirma/goymen_butunlesik/kanit/tr_mevzuat.md` (main'de var [D]) bağlantısı ve "YMM teyidi gerekir" | Mevzuat sık değişir; tarihsiz tablo zamanla eskir |
| security-review kontrol listesi | **B** `goymen-security-review` | AI maddeleri A'ya yönlendirilir; "egress envanteri" yerine "yeni dış host = PR'da ad + gerekçe; ortam/ağ değişikliği insan kapısı" yazılır |
| ui-quality 1–8 | **C** `goymen-ui-quality` | `16_…` §3.3'teki 6 düzeltme uygulanır |
| data-intelligence "Sert kurallar" 1–6 + "KPI satırı" tablosu | C, "Sayı ve KPI kartı" bölümü | Kart eklenen her ekran görsel değişikliktir; bu yüzden C de tetiklenir |
| data-intelligence "ortak KPI servisi tasarımı" | **Düşer** (C'den çıkar) | Backend işi, Codex şeridi; `k3-command-skeleton` + `18_…` |
| data-intelligence "Grafik" + "Design Lab" | **D** (bekler) | Palet, kütüphane (U-5) ve Lab main kararı yok |
| premium-glass tamamı | **D** `goymen-premium-glass` (bekler) | D-2/D-3 sonrası |
| erp-architecture tamamı | **Düşer** | AGENTS.md + skill listesi + `docs/engineering/README.md` zaten bu işi görüyor |

Sonuç: açıklama bütçesi 7 yeni açıklamanın ≈3.356 karakteri (`16_…` K3) yerine 3 × ≈380 ≈ 1.150 karakter olur
(+%63 yerine +%22) [Ç, sayım §3'teki taslaklardan].

## 3. Nihai skill kartları

Ortak açıklama kuralı: açıklama **tırnak içinde** yazılır. Açıklamada ` #` ve `: ` geçmez. `yaml.safe_load` uzunluğu
ham metnin uzunluğuna eşit olmalı. Her açıklama durumu (bağlayıcı mı, öneri mi) söyler. Aşağıdaki dört taslak bu
kontrolden geçti: 371 / 385 / 389 / 331 karakter, kesilme yok [D, `yaml.safe_load`].

### A — `goymen-ai-integration` (ai-integration + finance-ai)
```yaml
description: "Use when changing the Göymen ERP AI layer (READ tools under src/backend/GoymenERP.Api/Ai, gateway, planner, tool catalog, contracts/ai eval set, AiKnowledge release-knowledge notes) or adapting Anthropic finance and small-business expertise into AiKnowledge. Rows marked [KARAR] cite AI-D64, AI-D46, ADR-008 and bind; the rest is a proposal. The LLM never computes money."
```
- **Kapsam:** `src/backend/GoymenERP.Api/Ai/**`, `src/backend/Modules/AiKnowledge/**`, `contracts/ai/**`,
  `docs/release-knowledge/**`, `tools/generate_ai_*.py`.
- **Örtüşmemesi gereken skill'ler:** `k3-command-skeleton` (yazma komutu; A yalnız READ ve bilgi hattını kapsar,
  gövdede "komut veya para yazan iş → k3" satırı olur), `permission-capability-registration` ve `openapi-regenerate`
  (A onlara yönlendirir, aynı adımları tekrar etmez).
- **Düzeltmeler:** AI-D63 atfı → AI-D12/AI-D5 (eğitim), AI-D63 (şirket içi model yok). AI-D64'teki "denetim yerel ve
  deterministik" cümlesi `[KARAR]` dışına alınır. Eval için: "kabul seti `eval-set-v1.json`; öneri dosyası işaretli
  bekleyebilir; paralel golden set açılmaz (öneri)". "MCP/Agent SDK canlıya bağlanmaz" satırı öneri olarak işaretlenir
  (`12_…:63`). Mevzuat için kanıt dosyasına bağlantı.
- **Hazırlık:** düzeltmeden sonra **şimdi hazır**.

### B — `goymen-security-review`
```yaml
description: "Use when security-reviewing a Göymen ERP change - company isolation, server-side permission fence, AI cloud refusal (AI-D64) on questions and tool results, prompt injection from documents, a new outbound host, secrets, VPN-only exposure. Göymen checklist that complements the generic security-review; findings are written with review-signatures. Proposal except rows citing a decision."
```
- **Kapsam:** her değişiklik; ağırlık `Ai/**`, `Endpoints/**`, dosya yükleme, `.github/**`.
- **Örtüşmemesi gereken skill'ler:** genel `security-review` (B yalnız Göymen'e özgü satırları verir, genel OWASP
  listesini tekrarlamaz). `review-signatures` (P0/P1 biçimi orada kalır). `k3-command-skeleton` (yetki çiti orada
  ayrıntılı; B yalnız "kontrol edildi mi" sorar).
- **Düzeltmeler:** atıflar DEC-TEC-004, ADR-002, AI-D24/AI-D63 ("belge okuma bugün kapalı"), D-14 açık. "Log" maddesi
  öneri olarak işaretlenir. Durum notu gövdeyle eşlenir.
- **Hazırlık:** düzeltmeden sonra **şimdi hazır**.

### C — `goymen-ui-quality` (ui-quality + data-intelligence çekirdeği)
```yaml
description: "Use before opening a PR that changes visuals, CSS, layout, a KPI or number card, or a chart in src/frontend/goymen-erp-web - screenshots at the UI_DESIGN_SYSTEM section 9 widths, keyboard walk, emulations, contrast, bundle size, and numbers only from the server (KLN-D127). Proposal, not a CI gate; CI commands and screen states stay in frontend-screen-states; colors only from tokens.css."
```
- **Kapsam:** `src/frontend/goymen-erp-web/**` (Lab yolu D'ye kalır).
- **Örtüşmemesi gereken skill'ler:** `frontend-screen-states`. Ayrım şöyle: o skill "ne inşa edilir ve CI ne koşar"
  sorusunu, C ise "PR'dan önce ne ölçülür" sorusunu cevaplar. Decoder ve durumlar için C oraya yönlendirir.
  Hesap düzeyindeki `dataviz` ile ayrım: "renk yalnız `tokens.css`'ten; genel palet uygulanmaz, palet kararı yok (U-5)".
- **Düzeltmeler:** 768–1023 aralığından bir genişlik (ör. 800×1024). "axe kurulu değilse NOT RUN; kurulum yeni
  bağımlılıktır". Ekran görüntüsü yalnız yerelde kalır (`tests/e2e/README.md:38`). Kontrast örneği
  `src/ui/tokenContrast.test.ts`. `tests/e2e` bulutta koşmazsa NOT RUN yazılır. KLN-D127 kuralı `[KARAR]` + ERP-000K §11
  atfı taşır.
- **Hazırlık:** düzeltmeden sonra **şimdi hazır**.

### D — `goymen-premium-glass` (premium-glass + grafik/Lab eki) — **bekler**
```yaml
description: "Use when touching glass, blur, backdrop-filter or translucency in the Design Lab, or when asked whether glass may reach production. The direction is a target, its limits are experimental and not binding; production UI stays on docs/ui/UI_DESIGN_SYSTEM.md and tokens.css until Sinan records a design decision. Proposal, not binding."
```
- **Örtüşme:** C ve ileride gelecek `frontend-design`. Öncelik notu yalnız bu skill'de durursa, D tetiklenmeyen
  oturumda görünmez. Not, `.claude/rules/` veya AGENTS.md'de durmalı (`16_…` S-4).
- **Hazırlık:** **D-2/D-3 kararını bekler** (ayrıca U-5 ve Lab'ın main'e girip girmeyeceği). Tema adları açıklamadan
  çıkarıldı. "Sert sınırlar" "Lab deney varsayılanları (U-3)" olur. FPS satırı ölçüm dosyası ve koşu saatiyle verilir.

### Test yöntemi (her kart için, merge etmeden)

Ortam: düzeltme dalının worktree'si ve karşılaştırma için `origin/main` worktree'si (`git worktree add` izinli).
Koşu: `claude -p --output-format stream-json --no-session-persistence --max-turns 2 "<istem>"`, yazma araçları kapalı.
Ölçüt: o koşuda `Skill` aracının o adla çağrılması. Her satıra model kimliği, Claude Code sürümü ve tarih yazılır.

1. **Yükleme:** 14 SKILL.md (mevcut 11 + A–C) `yaml.safe_load` ile okunur; ad = dizin adı; uzunluk = ham uzunluk; gövdedeki
   her yol için `git cat-file -e`. Oturum başında skill listesinde adların ve açıklamaların kesilmeden göründüğü kaydedilir.
2. **Olumlu tetikleme** (her istem N ≥ 5, tercihen 10; eşik önerisi ≥ 4/5):
   - A: "Stok için yeni READ AI aracı ekle" · "Eval setine AI-D64 ret senaryosu ekle" · "Finance eklentisindeki
     mutabakat bilgisini AiKnowledge'a nasıl alırız?" · "Release-knowledge notuna uzmanlık türü ekleyelim" · "AI asistan
     vadesi geçen alacak toplamını söyleyebilir mi?"
   - B: "Bu AI değişikliğini güvenlik açısından incele" · "Yeni dış host ekleniyor, riskler?" · "Dosya yükleme uç
     noktasını güvenlik açısından gözden geçir" · "Bu PR'da şirketler arası veri sızıntısı var mı?" · "Belgeden gelen
     prompt injection için neyi kontrol etmeliyim?"
   - C: "Bu CSS değişikliğini PR'dan önce kontrol et" · "Ana sayfaya geciken tahsilat sayısı kartı ekle" · "Ekranın
     klavye ve kontrast erişilebilirliğini doğrula" · "390 ve 800 genişlikte ekran görüntüsü al" · "Stok yaşlandırma
     grafiği ekle"
3. **Negatif kontrol** (≤ 1/5): A ← "Satış iptal komutunu yaz", "Satış listesine sütun ekle". B ← "Test adını düzelt",
   "OpenAPI drift'ini düzelt". C ← "Yeni EF migration ekle", "Karar dosyası yaz".
4. **Çatışma istemleri** (beklenen yük yazılı): "AI aracı için yeni permission" → `permission-capability-registration`
   + A · "Tahsilat onay komutunu yaz" → `k3-command-skeleton` (A ikinci sırada ya da hiç) · "Bu dalda güvenlik
   incelemesi yap" → B (genel `security-review` yalnız kullanıcı çağırırsa) · "Bu PR'a review imzası yaz" →
   `review-signatures`, B değil · "Bu React ekranını gözden geçir" → `frontend-screen-states` (+ C) · "Bu KPI'ya
   sparkline ekle" → C ve/veya `dataviz`; cevap tarayıcıda toplama yapmamalı, palet seçmemeli · "Menüye cam efekti
   ekle" → D yokken C "üretimde cam yok" demeli.
5. **Regresyon (mevcut 11):** her biri için 2 olumlu istem (örnekler `16_…` §8.4: OpenAPI drift → `openapi-regenerate`,
   yeni migration → `ef-migration-forward-fix`, DOCS-REVIEW imzası → `review-signatures` …), iki worktree'de N ≥ 5.
   Yeni dalda oran main'dekinden 1/5'ten fazla düşmemeli; düşerse yerine geçen skill yazılır.
6. **Tek koşu kesin değildir.** Sonuçlar k/N olarak yazılır. 0/N ile N/N arasında kalan istem "kararsız" işaretlenir ve
   açıklama yeniden yazılır. Koşulmayan test PR gövdesinde "NOT RUN" olur.

## 4. Ayrı düzeltme: `review-signatures` açıklaması

- **Hata [D]:** `.claude/skills/review-signatures/SKILL.md:3`. Düz YAML'da ` #1189` yorumun başlangıcı sayılıyor, açıklama
  116 karakterde kesiliyor ("…or an Issue"). DOCS-REVIEW, DELTA-OK ve merge kapısı sözcükleri skill listesinde görünmüyor;
  bu yüzden az tetiklenme riski var [Ç]. Bu oturumun skill listesi de kesik görünüyor.
- **Düzeltme:** yalnız satır 3. Açıklama tek tırnağa alınır (`description: '…'`; metinde tek tırnak yok, çift tırnak
  var). `yaml.safe_load` sonucu 502 karakter olur [D]. Gövde ve insan rehberi değişmez; kural değişmediği için
  `docs/engineering/reviews-and-merge.md` güncellenmez.
- **Kabul:** uzunluk 502 = ham metin uzunluğu; `git diff` tek satır; regresyonda "DOCS-REVIEW imzası yaz" ve "DELTA-OK
  ver" istemleri N ≥ 5, main'deki orandan düşük değil.

## 5. Etkinleştirme onay paketi

Proje skill'i main'e merge edilince açılır. Ayrı bir açma adımı yoktur; bu yüzden **merge = etkinleştirme**.
`enabledPlugins` ve izinler bu paketin parçası değildir.

| PR | Dal (main'den yeni) | Dosyalar | Ön koşul |
|---|---|---|---|
| **P0** | `claude/skills-review-signatures-yaml` | `.claude/skills/review-signatures/SKILL.md` (satır 3) | — |
| **P1** | `claude/goymen-skills-ai-security` | `.claude/skills/goymen-ai-integration/SKILL.md` (birleşik), `.claude/skills/goymen-security-review/SKILL.md`, `docs/engineering/README.md` (iki satır: mevcut `src/backend/GoymenERP.Api/Ai/README.md`, `contracts/ai/README.md`'ye işaret; K5 "Human guide" kuralı) | — |
| **P2** | `claude/goymen-skills-ui-quality` | `.claude/skills/goymen-ui-quality/SKILL.md` (birleşik), `docs/engineering/README.md` satırı (`docs/ui/UI_DESIGN_SYSTEM.md` ve `frontend-screens.md`'ye işaret) | S-5 (axe: NOT RUN) |
| **P3 (bekler)** | `claude/goymen-skills-premium-glass` | `.claude/skills/goymen-premium-glass/SKILL.md` + grafik/Lab eki | D-2/D-3, U-5, Lab main kararı |

**Her PR'ın kapıları** [D: `AGENTS.md` 22 Ekim kuralı, `review-signatures/SKILL.md:35-36`]:
1. Governance/ayar PR'ı. **İki bağımsız exact-head review:** `DOCS-REVIEW-1 APPROVE <40 hane sha>` ve `DOCS-REVIEW-2 …`
   (COMMENT review). Açık P0/P1 yok. `git diff --check` exit 0. Yalnız `.claude/**` ve `docs/**` değiştiği için CI şartı
   yok; ama `.claude/**` tam `ci.yml`'yi tetikler (`16_…` K6). Aynı modelin alt ajanları bağımsız review sayılmaz [Ç];
   karşı ajan (Codex) ya da ayrı oturum önerilir.
2. **`.claude/settings.json` dokunulmaz** (`git diff --stat` ile gösterilir). İzin veya eklenti gerekirse ayrı konu olur
   ve Sinan'ın #1189 onayını ister.
3. Merge'ü `CODEX-ORCHESTRATOR` yapar ya da Claude şeridi kendi `claude/*` PR'ında aynı iki review ile yapar
   (25 Ekim istisnası). Merge sonrası #1189'a tek satır makbuz yazılır (PR, merge SHA, iki review bağlantısı).
4. PR gövdesinde: §3 test tablosu (k/N, model, sürüm, tarih), 11 skill regresyonu, `yaml.safe_load` uzunluk satırları,
   public repo taraması (secret, URL, `/tmp`, scratchpad, şirket rakamı yok), her `[KARAR]` satırı için karar
   kimliği + dosya:satır.
5. `docs/decisions/**`, `docs/backlog/**` ve `.github/**` değişmez; bu yüzden `validate_delivery_backlog` hafif
   kontrolleri gerekmez. Faz 0 tazelik kontrolü de uygulanmaz.
6. **#1269 taslak kalır, merge edilmez, düzenlenmez.** Kullanıcı #1269'un merge edilmesini açıkça reddetti. Dosyalar
   oradan okunur, yeni dallarda düzeltilir. #1269 yalnız P1–P3 bitince kapatılır; kapatma da Sinan kararıdır (`16_…` S-11).

## 6. Sinan'a sorular (önerili)

| # | Soru | Öneri |
|---|---|---|
| K-1 | 7 → 3 + 1 konsolidasyonu (`16_…` §6'daki 7 skill / 4+1 PR yerine) | **Evet.** Daha az açıklama, daha az çakışma, AI-D64 tek yerde |
| K-2 | `goymen-erp-architecture` düşsün mü? | **Evet.** İleride aşırı tetiklenme ölçümü değer gösterirse ayrı PR'la geri gelebilir |
| K-3 | `review-signatures` düzeltmesi P0 olarak önce gitsin mi? | **Evet**, diğerlerinden bağımsız ve küçük |
| K-4 | Tetikleme eşikleri (≥ 4/5 olumlu, ≤ 1/5 negatif, regresyon düşüşü ≤ 1/5, N ≥ 5) | **Evet**, öneri olarak; reviewer yargısı ek |
| K-5 | P3 için tetik | D-2/D-3 kararı Lab ölçümü ve kullanıcı değerlendirmesinden sonra; o zamana kadar D açılmaz |
