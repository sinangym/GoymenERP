# 16 — #1269'daki 7 Göymen skill'inin tek tek değerlendirmesi, onay paketi ve test planı (A4, U-9)

> **Durum: değerlendirme + ÖNERİ. Karar değildir, karar siciline işlenmedi.** Depo değiştirilmedi, push yapılmadı,
> GitHub'a yazılmadı, skill/eklenti açılmadı, ayar değişmedi. #1269 taslak kalır (U-9, `13_…:40`).
>
> **Etiketler:** **[D]** doğrulandı (dosya/komut çıktısı) · **[Ç]** çıkarım · **[Ön]** öneri · **[Ö]** ölçüldü.
> Bu çalışmada hiçbir skill'in tetiklenmesi **ölçülmedi** (önceki oturumdaki tek koşumluk ölçüm: yükleme 7/7 ve 11/11,
> tetikleme 7/7 + 2/2 negatif kontrol, `00` madde 5; tek koşu kesin değildir); tetikleme ve kalite hakkındaki her yargı [Ç]'dir ve
> §8'deki test planıyla ölçülmeden kesin sayılmaz.
>
> **Kaynak sürümleri [D]:** #1269 head `70b69d8` (taslak, açık; taban `e84972a`), main `c224d47` (#1267 merge
> edilmiş). Lab dalı `claude/goymen-design-lab-cicb91` `666e1d6` (PR yok). #1268 ve #1276 taslak, merge edilmemiş
> (`gh api …/pulls/<n>`).

## 1. Kapsam ve yöntem

- 7 SKILL.md `git show FETCH_HEAD:<yol>` ile okundu; mevcut 11 skill main'de `.claude/skills/` altında [D]:
  architecture-guard-repin, decision-docs-validation, ef-migration-forward-fix, frontend-screen-states,
  k3-command-skeleton, main-merge-resync, openapi-regenerate, permission-capability-registration,
  recovery-inventory-repin, review-signatures, test-naming-and-groups. `.claude/rules/` yok [D].
- Karşılaştırma kaynakları: `AGENTS.md`, `docs/decisions/KARAR_SICILI.md` + tarihli `SINAN_KARARLARI_*`,
  `docs/adr/*` (14 ADR), `docs/ui/UI_DESIGN_SYSTEM.md`, `tokens.css`, `09_…`, `12_…`, `13_…`, `15_…`, `18_…`.
- Her skill'in frontmatter'ı `yaml.safe_load` ile ayrıştırıldı; her backtick'li yol `git cat-file -e` ile main'de
  arandı; kod kimlikleri `git grep` ile arandı [D].

## 2. Kesişen bulgular (7 skill'in hepsini ilgilendirir)

| # | Bulgu | Kanıt | Etiket |
|---|---|---|---|
| K1 | 7 frontmatter'ın hepsi geçerli YAML; `name` = dizin adı; açıklamalar 423–533 karakter (≤ 1024). Ad çakışması yok (mevcut 11 + hesap düzeyi `security-review`, `dataviz`, `anthropic-skills:*`) | `yaml.safe_load`, `ls .claude/skills` | [D] |
| K2 | **Mevcut skill hatası (#1269 dışı):** `review-signatures` açıklaması YAML'da ` #1189` noktasında yorum sayılıp **116 karakterde kesiliyor** ("…or an Issue"). DOCS-REVIEW, DELTA-OK, merge kapısı anahtar kelimeleri skill listesinde görünmüyor → az tetiklenme riski. 7 yeni açıklamada ` #` yok | `.claude/skills/review-signatures/SKILL.md:3`; `yaml.safe_load` → 116; bu oturumun skill listesi de kesik | [D] hata, [Ç] etki |
| K3 | Açıklama metni her oturumda yüklenir; gövde yalnız skill tetiklenince. Bugün 11 açıklama ≈ 5.286 karakter; 7 yeni ≈ 3.356 karakter (**+%63**). Liste bütçesi aşımı ölçülmedi | karakter sayımı | [D] sayı, [Ç] etki |
| K4 | Öncelik notu yalnız gövdede duran skill'de, skill tetiklenmezse görülmez. "Öneri/karar değil" durumu yalnız `premium-glass`, `data-intelligence`, `erp-architecture` açıklamalarında var; `ai-integration`, `finance-ai`, `security-review`, `ui-quality` açıklamalarında yok. README hiç yüklenmez; kalıcı öncelik `.claude/rules/` veya AGENTS.md'de durmalı | `15_…:113-125`; 7 açıklama | [D]/[Ç] |
| K5 | **Depo kuralı:** "her rehber ilgili skill'e, her skill de bu rehbere bağlantı verir". Mevcut 11 skill'in hepsinde satır 8'de "Human guide" bağlantısı var; 7 yenide yok, `docs/engineering/README.md` tablosunda satırları yok | `docs/CONTRIBUTING.md:67-68`; `docs/engineering/README.md:6-16`; `grep -L "Human guide"` | [D] |
| K6 | `.claude/**` değişikliği tam `ci.yml`'yi tetikler (yalnız `docs/delivery|handoffs|operations/**/*.md` hariç). Merge için CI şartı yok, ama her skill PR'ı kuyruğa ≈ 24+ iş ekler (#1269'da 5 başarılı + 24 kuyrukta görüldü) | `.github/workflows/ci.yml:9-16`; `AGENTS.md:34-35`; `13_…:24` | [D] |
| K7 | Herkese açık depo güvenliği: 7 dosyada secret, anahtar, URL, e-posta, scratchpad/`/tmp` yolu, oturum bağlantısı, şirket rakamı (ciro vb.) yok; lisanslı üçüncü taraf kod yok. "CodeXR" yalnız ad olarak geçiyor | `grep -i -E "https?://|/tmp|scratchpad|session_|token|secret|milyar|ciro"` | [D] |
| K8 | Etiket dili: skill'ler `[KARAR]` / "ÖNERİ — karar değildir" kullanıyor. Bu iyi; ama bazı `[KARAR]` satırları karar metninde olmayan cümle taşıyor (aşağıda) | §3 | [D] |
| K9 | Şerit: AGENTS.md'ye göre backend Codex'tedir; Codex `.claude/skills`'i okumaz [Ç]. `ai-integration`, `finance-ai`, `erp-architecture`, `security-review` Claude oturumlarında review/tasarım yardımcısıdır. Emsal var (`k3-command-skeleton` backend skill'i) | `AGENTS.md` "Şeritler (v3 §6)" | [D]/[Ç] |

## 3. Skill skill değerlendirme

### 3.1 `goymen-premium-glass` — 65 satır, 4.421 bayt

**Amaç:** cam/blur/tema/hareket işinde bugün neyin bağlayıcı olduğunu (UI_DESIGN_SYSTEM + tokens) ve Lab
ölçümlerini göstermek; üretim ekranını onaya kadar değiştirmemek.

**Açıklama kalitesi:** Tetikleyiciler doğru ve dar (glass, blur, backdrop-filter, tema, elevation, motion, Design
Lab). "PROPOSAL, not a decision" açıklamada var (iyi, K4). Risk: "theme (light/dark/burgundy)" ifadesi kararsız
temaları adlandırıyor; üretimde **koyu ve bordo tema yok** (`git grep -i "bordo|burgundy|dark"` docs/ui,
docs/decisions, tokens.css → boş) [D]. "motion" geniş: her animasyon işinde yüklenir [Ç].

| Karşı kaynak | İlişki | Kanıt | Etiket |
|---|---|---|---|
| U-2 (yön) | Skill "Premium Glass tasarım dili onaylanmamıştır" diyor; U-2 yönü **hedef olarak onayladı, standart değil**. Metin eskimiş | skill:8; `13_…:33` | [D] çelişki |
| U-3 (cam kuralları) | §3 "Sert sınırlar (Lab'da da geçerli)": en çok 3 blur katmanı, backdrop-filter animasyonu yok, L4 kısıtları. U-3: bu sınırlar **deneysel standart, bağlayıcı kurala dönüştürülmez; Lab'da alternatifler karşılaştırılır** | skill:48-58; `13_…:34` | [D] çelişki |
| U-6 (CodeXR) | Skill "satın alma ve iletişim Sinan onayına bağlıdır" diyor; U-6 kararı: **satın alma yok** | skill:58; `13_…:37` | [D] eskimiş |
| UI_DESIGN_SYSTEM §1–2 | Skill çelişkiyi doğru yazıyor: üretimde mevcut sistem geçerli | skill:16-17; `UI_DESIGN_SYSTEM.md:9,31` | [D] uyumlu |
| AGENTS "magic number" + tokens | Kural 1 (yalnız token) uyumlu | skill:50; `AGENTS.md:210` | [D] |
| UI §9 erişilebilirlik | Kural 2, 5, 6 uyumlu ve daha ayrıntılı | `UI_DESIGN_SYSTEM.md:112` | [D] |
| DEC-TEC-011 / U-5 | Kural 7 (yeni bağımlılık ayrı onay) uyumlu | `KARAR_SICILI.md:150`; `13_…:36` | [D] |
| Lab ölçümleri | Opaklık eşikleri (%73/%59/%86) JSON ile **aynı**. FPS sayıları **uyuşmuyor**: skill "opak tablo L3 ≈ 43, cam tablo L2/L3 ≈ 23–26"; 18:47 koşusu opak L3 = 43, cam = 20/20; 21:03 (a2) koşusu opak L3 = 36, cam = 20/19, spatial opak L2/L3 = 16/15. "23–26" hiçbir dosyada yok | Lab `666e1d6`: `measurements/2026-12-09-headless-chromium.json`, `…-a2-headless-chromium.json` | [D] |
| Yollar | `prototypes/goymen-design-lab/**` (ölçüm, `tools/measure.js`) **main'de yok**, yalnız PR'sız Lab dalında; `src/ui/themes/` yok | `git cat-file -e` | [D] |
| `frontend-screen-states` | Durumlar için oraya yönlendiriyor; çakışma yok | skill:18-19 | [D] |
| frontend-design (U-8, gelecek) | İkisi de UI tasarım istemiyle tetiklenebilir; öncelik notu yalnız bu skill'de olursa, bu skill tetiklenmeyen oturumda görünmez | `15_…:113-125` | [Ç] |

**Karar olmayanı bağlayıcı gösteriyor mu?** Evet: §3 başlığı ve "zorunlu" sözcükleri (U-3'e aykırı); tema adları;
"RDP için opak mod zorunlu seçenek" (öneri bölümünde, ama "zorunlu" sözcüğüyle).
**Public repo:** sorun yok (K7). **Bağımlılık sınıfı:** **tasarım kararına bağlı** (U-2/U-3'ün standartlaşması, D-9).
**Öneri: tasarım kararına kadar beklet** (`12_…:280` D-9 ile aynı). Beklerken yapılacak düzeltmeler:
1. Durum notunu U-2/U-3'e göre yaz: "yön hedef olarak onaylı (U-2); sınırlar deneysel (U-3); üretim değişmez".
2. §3'ü "Lab deney varsayılanları (deneysel, U-3)" yap; "Sert/zorunlu" sözcüklerini kaldır; L0 geri dönüşü ve
   erişilebilirlik maddelerini (bağlayıcı olan UI §9'a dayananlar) ayrı "bugün bağlayıcı" listesine al.
3. FPS satırını ölçüm dosyasına bağla (dosya adı + koşu zamanı), ya da sayıyı kaldırıp "en son ölçüm dosyasına bak"
   de; "tek headless koşusu karar kanıtı değildir" cümlesini ekle.
4. U-6'ya göre CodeXR satırını "satın alma yok (U-6)" yap; tema adlarını açıklamadan çıkar.
5. Lab yollarını yalnız Lab main'e girerse ver; aksi halde "Lab dalı" diye adlandır.

### 3.2 `goymen-data-intelligence` — 46 satır, 2.991 bayt

**Amaç:** KPI/kart/grafik/dashboard işinde "sayı yalnız sunucudan", tarayıcıda toplama yok, para birimi
karıştırma yok, grafik erişilebilirliği, Lab'da sentetik veri.

**Açıklama kalitesi:** İyi ve somut; öneri durumu açıklamada var. Örtüşme riski: hesap düzeyi **`dataviz`**
skill'i de "chart, dashboard, KPI, sparkline, stat tile" ile tetiklenir ve kendi marka-nötr paletini önerir [D bu
oturumun skill listesi]. İki skill aynı istemde yüklenirse palet çatışır; Göymen'de grafik paleti kararı yok [Ç].
"designing the shared deterministic KPI service" backend (Codex) işidir; `k3-command-skeleton` ile birlikte
tetiklenebilir [Ç].

| Karşı kaynak | İlişki | Kanıt | Etiket |
|---|---|---|---|
| KLN-D127 + ERP-000K §11 + DEC-GOV-007 | Kural 1 `[KARAR]` doğru; EK2 metni mock KPI yasağını DEC-GOV-007 + ERP-000K §11'e dayandırıyor. Sicildeki DEC-GOV-007 satırı bu yasağı açıkça yazmıyor → ERP-000K §11 atfı eklenmeli | skill:13-14; `SINAN_KARARLARI_2026-12-08_ACILIS_HAZIRLIK_EK2.md:143`; `KARAR_SICILI.md:56` | [D] |
| AGENTS formül değişmezi | Kural 3 `[KARAR]` doğru | `AGENTS.md:195,231` | [D] |
| KLN-D127 "istemci tahmini olmaz" | Kural 2 (tarayıcıda toplama yok) etiketsiz; aslında karara dayanıyor → `[KARAR]` + atıf | EK2:143 | [D] |
| EK-26 / D-17 | `FormulaId` satırı "öneri" diye işaretli; uyumlu (aktivasyon yok) | `SINAN_KARARLARI_2026-10-21.md:216`; `18_…:8` | [D] |
| `frontend-screen-states` | Decoder/durumlar için yönlendiriyor; çakışma yok | skill:20 | [D] |
| ADR-013 | Grafik kütüphanesi ADR-013'ün kapsamı dışında, "ayrı ADR" ister; skill "Lab ölçümünden sonra ve onayla" diyor (uyumlu, ADR atfı eksik) | `ADR-013-frontend-stack.md:27`; U-5 `13_…:36` | [D] |
| Grafik/Lab bölümü | Grafik türü kuralları, "renk körü güvenli palet", tembel yükleme ve Lab kuralları U-5 Lab sonucu ve tasarım kararına bağlı | skill:35-46 | [Ç] |

**Bağlayıcı gösterim:** Grafik bölümü öneri başlığı altında ama emir kipinde ("Her grafikte … palet"); palet kararı
yok. **Public repo:** sorun yok. **Bağımlılık sınıfı:** **karma** — "Sert kurallar" + "KPI satırı" bağımsız;
"Grafik" + "Design Lab" bölümleri tasarım/Lab kararına bağlı.
**Öneri: düzeltmeyle onay (yalnız bağımsız kısım).**
1. Kural 2'yi `[KARAR]` (KLN-D127) yap; kural 1'e ERP-000K §11 atfı ekle.
2. "Grafik" bölümünü dört satıra indir: erişilebilirlik tabanı (UI §9: renk tek başına anlam taşımaz, klavye,
   tablo alternatifi) + "kütüphane ve palet kararı yok; ayrı ADR (ADR-013:27) ve U-5 Lab sonucu". Grafik türü
   önerileri ve "Design Lab" bölümü `premium-glass` ile birlikte bekletilen pakete taşınsın.
3. Açıklamaya "Göymen deposunda grafik rengi `tokens.css`'ten; genel palet önerileri uygulanmaz" ekle (dataviz
   çatışması için) — tokens'ta grafik tokenı yok, bu yüzden S-10'a bağlı.

### 3.3 `goymen-ui-quality` — 25 satır, 2.371 bayt

**Amaç:** görsel/CSS değişikliğinden sonra yerel öz-kontrol: ekran görüntüsü, axe, klavye, emülasyonlar, cam
kontrastı, FPS, paket boyutu, dürüst PASS/FAIL/NOT RUN tablosu.

**Açıklama kalitesi:** Tetikleyici doğru ("after any visual/CSS/layout change … before opening its PR"). Örtüşme:
`frontend-screen-states` aynı ekranda tetiklenir; ayrım açık (gövde: "CI komutları için frontend-screen-states
bağlayıcı") [D skill:8-9]. Açıklama "evidence table in the PR" diyerek şart gibi okunuyor; gövde "ek şart koymaz"
diyor → açıklamaya "öneri, CI kapısı değil" eklenmeli (K4).

| Karşı kaynak | İlişki | Kanıt | Etiket |
|---|---|---|---|
| UI §9 kırılımları | Skill 1440/1024/390 diyor; UI §9 dört aralık tanımlar (1440+, 1024–1439, **768–1023**, <768). 768–1023 aralığı eksik | skill:15; `UI_DESIGN_SYSTEM.md:106-111` | [D] |
| axe-core | **Ortamda yok:** frontend ve `tests/e2e` lock dosyalarında, global `/opt/node-tools` altında axe yok. Adım 4 bugün kurulum (yeni bağımlılık) ister → ya "NOT RUN" ya ayrı onay | `grep axe-core package-lock.json`; `ls /opt/node-tools/node_modules` | [D] |
| Playwright | Global `playwright` var; `playwright install` yasağı doğru. `tests/e2e` 1.62.1 + Node ≥ 24 ister, konteyner Node 22 / tarayıcı 1243 → "tests/e2e düzeneğini kullan" bulutta çalışmayabilir | `15_…:451-464` | [D] (15'ten) |
| Ekran görüntüsü gizliliği | Skill "repoya yalnız istenirse"; depo kuralı: CI'da trace/screenshot/video kapalı; 15'in kural taslağı "depoya veya CI artifact'ına konmaz" | skill:14; `tests/e2e/README.md:38`; `15_…:189` | [D] gevşek |
| Cam kontrastı (adım 5) | Lab'daki `tools/measure.js`'e işaret ediyor (main'de yok); üretimde `src/ui/tokenContrast.test.ts` var | skill:21; `git ls-tree` | [D] |
| `listFormAudit` | "Yeni baseline girdisi yok" doğru ve mevcut düzenekle uyumlu | `src/ui/listFormAuditBaseline.ts` | [D] |
| webapp-testing (U-8) | Python yerine Node; uyumlu. 15'in önerdiği "yerel tarayıcı keşfi" bölümü + `ui-recon.mjs` henüz yok (S-5) | `15_…:476-495` | [D] |

**Bağlayıcı gösterim:** Hayır (açık "ÖNERİ"). **Public repo:** sorun yok. **Bağımlılık sınıfı:** **bağımsız**
(adım 5 ve 6'daki cam/animasyon ölçümleri koşullu; Lab yolu çıkarılınca tasarım kararına bağlılık kalmaz).
**Öneri: düzeltmeyle onay.**
1. Kırılımlara 768–1023 aralığından bir genişlik ekle (ör. 800×1024) ve UI §9'a atıf ver.
2. axe: "ortamda kurulu değilse NOT RUN yaz; kurulum yeni bağımlılıktır, ayrı onay" (S-5).
3. Ekran görüntüsü: "yalnız yerel/scratchpad; depoya ve CI artifact'ına girmez (`tests/e2e/README.md:38`)".
4. Adım 5'te örnek yöntemi `tokenContrast.test.ts` yap; Lab yolu yalnız Lab main'deyse.
5. "`tests/e2e` bulutta Node/tarayıcı sürümü nedeniyle koşmayabilir; koşmadıysa NOT RUN" cümlesi.
6. Açıklamaya "öneri; CI kapısı değildir".

### 3.4 `goymen-ai-integration` — 48 satır, 3.729 bayt

**Amaç:** AI katmanında (READ aracı, gateway, eval, adaptör, sağlayıcı karşılaştırması) değişmezleri ve yeni araç
kontrol listesini vermek.

**Açıklama kalitesi:** Çok iyi, somut yollar (Ai/Tools, contracts/ai/eval, tool catalog) ve karar kimlikleri.
Örtüşme: `permission-capability-registration`, `openapi-regenerate` ile birlikte tetiklenmesi beklenir ve gövde onlara
yönlendiriyor [D skill:39]. Öneri durumu açıklamada yok (K4).

| Karşı kaynak | İlişki | Kanıt | Etiket |
|---|---|---|---|
| ADR-008 + Ai/README | Tek yol `IAiGatewayV1.ComposeAsync`, composer'ı doğrudan çağırma: doğru | `src/backend/GoymenERP.Api/Ai/README.md:18,24`; `ADR-008-ai-gateway.md` | [D] |
| Varsayılan kapalı | `Ai:Enabled=false`, Production'da Fake yok: doğru | `Ai/README.md:7`; `AiRuntimeOptions.cs:26,169`; `appsettings.json:91` | [D] |
| AI-D64 | Ret kuralı doğru. Ama aynı `[KARAR]` satırındaki "AI-D64 denetimi dış modele yaptırılmaz; yerel ve deterministik kalır" karar metninde yok (uygulama gerçeği/öneri) | skill:20-22; `SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md:233` | [D] |
| Maskeli yer tutucu (D-13) | "onaylı değildir" doğru; D-13 açık | `13_…:102` | [D] |
| "Sayılar yalnız araçlardan" | Doğru | `Ai/README.md:54` | [D] |
| AGENTS AI değişmezi | Kural 5 doğru | `AGENTS.md:194` | [D] |
| **AI-D63 atfı** | "Kendi model eğitimi yok (AI-D63)" **yanlış atıf**: AI-D63 "şirket içi model şimdilik kurulmaz" der; "şirket verisiyle eğitilmez" AI-D12/AI-D5'tir | skill:26; `ACILIS_HAZIRLIK.md:232`; `SINAN_KARARLARI_2026-11-22_AI.md:37` | [D] |
| AI-D46 / tek bilgi tabanı | Doğru | `SINAN_KARARLARI_2026-11-22_EK_SORULAR.md:194`; `contracts/ai/README.md:26` | [D] |
| **Tek eval seti** | "Tek değerlendirme seti … paralel dosya açılmaz" bugünkü depoyla uyuşmuyor: main'de `eval-set-wpa3a-oneriler-v1.json` (35 öneri maddesi, "sete henüz katılmadı") ikinci dosya olarak var | skill:28-29; `contracts/ai/README.md:11` | [D] |
| AI-D62 | Şubat 2027, aynı eval, anahtar insan kapısı: doğru | `ACILIS_HAZIRLIK.md:231` | [D] |
| D-12 (SDK ↔ adaptör) | "Geçiş ayrı onayla" açık kararla uyumlu | `13_…:101` | [D] |
| "MCP/Agent SDK/eklenti canlıya bağlanmaz" | Araştırma önerisi (`12_…:63`), karar değil; öneri bölümünde ama etiketsiz | skill:48 | [D] |
| `k3-command-skeleton` | Komut/yazma "ayrı onay yolu"; çakışma yok | skill:25 | [Ç] |

**Bağlayıcı gösterim:** Madde 7 "Değişmezler" başlığı altında `[KARAR]` etiketsiz (öneri olarak okunmalı, ama başlık
bağlayıcı izlenimi veriyor). **Public repo:** sorun yok. **Bağımlılık sınıfı:** **bağımsız**.
**Öneri: düzeltmeyle onay.**
1. Madde 6: "Model şirket verisiyle eğitilmez (AI-D12, AI-D5); şirket içi model şimdilik yok (AI-D63)".
2. Madde 3: son cümleyi `[KARAR]` dışına al, "bugünkü uygulama: yerel ve deterministik" diye yaz.
3. Madde 7: "Tek kabul seti `eval-set-v1.json`; öneri maddeleri `eval-set-wpa3a-oneriler-v1.json` gibi açıkça
   işaretli hazırlık dosyasında bekleyebilir; paralel golden set açılmaz (öneri)" ve "Değişmezler" başlığından ayır.
4. Son satıra "(öneri, `12_…:63`)" ekle; açıklamaya durum notu.

### 3.5 `goymen-finance-ai` — 37 satır, 2.808 bayt

**Amaç:** finans/muhasebe/vergi/nakit özelliklerinde "LLM hesap yapmaz", Türkiye mevzuatı uyarlaması ve teyit
gerektiren maddeler; Anthropic finans iş akışlarını TDHP/VUK'a uyarlama.

**Açıklama kalitesi:** Kapsam geniş ("finance, accounting, tax, management-finance or cash features") → muhasebe
backend işinde `k3-command-skeleton` ile birlikte sık tetiklenir [Ç]. Öneri durumu açıklamada yok (K4).

| Karşı kaynak | İlişki | Kanıt | Etiket |
|---|---|---|---|
| Mevzuat tablosu | Ba/Bs (565 s.n. VUK GT, Eylül 2024), tevkifat I/C-2.1.3.3.8 5/10, denetim eşikleri: kanıt dosyasıyla uyumlu; ama skill kaynağı ve doğrulama tarihini yazmıyor | skill:25-30; `kanit/tr_mevzuat.md:18,22,39,42`; `05_…:36` | [D] |
| D-16 (BaBsForms) | "Ba/Bs modülü/eşiği kurulmaz" yeni yapı için makul; mevcut kaydın pasifleştirilmesi D-16 ile **açık** — skill bunu "ayrıca incelenir" diye bırakıyor (uyumlu, D-16 atfı eksik) | `13_…:105` | [D] |
| KLN-D7 / FNS-D149 | "Hesap planı TDHP; eşleme Ayarlar'dan" kısmen doğru: KLN-D7 hesap numarası kodda sabit değil, Ayarlar'da ürün türüne göre eşlenir; FNS-D149 "Mikro'daki mevcut hesap planı kod ve adıyla aynen" | `SINAN_KARARLARI_2026-11-07_MUHASEBE_FISI_VE_RECOVERY.md:70`; `ACILIS_HAZIRLIK.md:222` | [D] |
| AGENTS magic number + ADR-SET-002 | Kural 3 uyumlu; atıf yok | `AGENTS.md:210`; `ADR-SET-002-settings-policy-registry.md:14-15,36` | [D] |
| AI-D64 | Kural 2 doğru; `ai-integration` madde 3 ile **tekrar** (iki yerde bakım) | skill:16-17 | [D] |
| DEC-GOV-007 | Kural 6 uyumlu | `KARAR_SICILI.md:56` | [D] |
| U-10 / D-18 (uzmanlık → AiKnowledge) | "Eklenti canlıya yüklenmez; AiKnowledge'a grup onayıyla" U-10 ile uyumlu; D-18 biçimi açık | `13_…:41,107` | [D] |
| `k3-command-skeleton` | Komut iskeleti için oraya yönlendirme gövdede yok (09'daki plan bunu öngörüyordu) | `09_…:39` | [D] eksik |

**Bağlayıcı gösterim:** Hayır (başlık "ÖNERİ", mevzuat "çıkarım"). Tek risk: tablo "Durum" sütununda mevzuatı
kesin dille yazıyor; tarih/kaynak yoksa zamanla eskir. **Public repo:** sorun yok; Apache-2.0 atıf kuralı var.
**Bağımlılık sınıfı:** **bağımsız**. **Öneri: düzeltmeyle onay.**
1. Tabloya "Kaynak: `kanit/tr_mevzuat.md` (9 Aralık 2026), YMM teyidi bekliyor" sütunu/notu; Ba/Bs satırına D-16.
2. Hesap planı satırı: "Mikro'daki mevcut plan (FNS-D149); eşleme Ayarlar'da, kodda sabit yok (KLN-D7)".
3. Kural 2'yi "AI-D64 → `goymen-ai-integration`" yönlendirmesine indir; kural 3'e AGENTS:210 + ADR-SET-002.
4. "Komut/para yazan iş → `k3-command-skeleton`" satırı; açıklamaya durum notu.

### 3.6 `goymen-security-review` — 36 satır, 2.338 bayt

**Amaç:** Göymen'e özgü güvenlik kontrol listesi (şirket yalıtımı, yetki, AI-D64, prompt injection, egress,
sırlar, VPN).

**Açıklama kalitesi:** Doğru ve yerleşik `/security-review` ile ayrımı açık ("complements the generic
security-review skill"). Çatışma testi gerekir: "güvenlik incelemesi yap" istemi iki skill'i birden yükleyebilir;
P0/P1 yazımı `review-signatures`'a bırakılmış (iyi) [D skill:8]. Öneri durumu açıklamada yok (K4).

| Karşı kaynak | İlişki | Kanıt | Etiket |
|---|---|---|---|
| ADR-002 | Şirket sunucudan çözülür, UI filtresi tek güvenlik değil: uyumlu | `ADR-002-company-isolation.md:11,16`; `AGENTS.md:188,230` | [D] |
| Grant/rol/Critical insan kapısı | Uyumlu | `AGENTS.md:51` | [D] |
| AI-D64 (soru **ve** araç sonucu) | Uyumlu | `ACILIS_HAZIRLIK.md:233` | [D] |
| AI-D24 / AI-D63 | "Belge/e-posta serbest metni yalnız şirket içi"; AI-D63 okuma özelliğini hiç açmıyor → "bugün kapalı" eklenmeli | `ACILIS_HAZIRLIK.md:27,232` | [D] |
| DEC-TEC-004 | "On-prem, yalnız VPN" uyumlu (atıf yok) | `KARAR_SICILI.md:143` | [D] |
| "Egress envanteri" | Depoda bu adla bir dosya/artefakt **yok**; kavram araştırma belgelerinde | `git grep -i "egress (inventory|envanter)"` → boş | [D] |
| Ses/STT/TTS | "Bulut ses onaysız açılmaz" uyumlu; D-14 açık | `13_…:103` | [D] |
| "Log'da kişisel veri/tutar yok" | Açık bir karar satırı bulunmadı; öneri olarak işaretlenmeli | grep | [Ç] |
| `.github/**` kuralı | Uyumlu | `AGENTS.md` (`SINAN_KARARLARI_2026-10-26_PUBLIC_CI.md` atfı) | [D] |
| Durum notu | "Ağ seçenekleri ve test matrisi ÖNERİ" diyor ama gövdede ağ seçeneği/test matrisi yok (kalıntı) | skill:8-9 | [D] |

**Bağlayıcı gösterim:** Hayır; ama "log" ve "egress envanteri" maddeleri karar gibi okunuyor. **Public repo:** sorun
yok. **Bağımlılık sınıfı:** **bağımsız**. **Öneri: düzeltmeyle onay.**
1. Durum notunu gövdeyle eşle; "egress envanteri" yerine "yeni dış host: PR'da ad + gerekçe + ortam/ağ değişikliği
   insan kapısıdır" yaz.
2. Atıflar: DEC-TEC-004, ADR-002, AI-D24/AI-D63 ("belge okuma bugün kapalı"), D-14 açık.
3. "Log'da kişisel veri/tutar yok" → "(öneri; maskeleme mevcut audit düzeneğine bakılarak)".
4. Açıklamaya durum notu.

### 3.7 `goymen-erp-architecture` — 43 satır, 2.421 bayt

**Amaç:** modüler monolit haritası ve "sıradaki skill" yönlendirmesi.

**Açıklama kalitesi:** "Use before designing a new feature … or when unsure where code belongs" **çok geniş**: hemen her
özellik işinde tetiklenip daha özgül skill'lerin önüne geçebilir veya bağlamı gereksiz doldurabilir [Ç, ölçülmeli].
"those files win on any difference" açıklamada var (iyi).

| Karşı kaynak | İlişki | Kanıt | Etiket |
|---|---|---|---|
| AGENTS "Mimari değişmezler" | Gövde AGENTS'ı **tekrar ediyor**; 09'daki tasarım niyeti "AGENTS.md'yi tekrar etmez" idi → sapma riski | skill:21-29; `09_…:40`; `AGENTS.md:185-195` | [D] |
| Modül sınırı | Skill "yazmaz/**okumaz**" diyor; AGENTS ve ADR-001 yalnız "doğrudan yazmaz"; okuma ev deseninde read port ile | skill:23; `AGENTS.md:189`; `ADR-001…:13`; `k3-command-skeleton/SKILL.md:73-83` | [D] fark |
| ADR-002 | Uyumlu | skill:24 | [D] |
| Yerleşim tablosu | Yollar doğru (Modules, Api, BuildingBlocks, contracts); BuildingBlocks'ta outbox/Money/Quantity var | `git ls-tree` | [D] |
| Yönlendirme tablosu | `review-signatures`, `main-merge-resync`, `k3-command-skeleton` satırı yok; `goymen-ui-quality`/`goymen-security-review`'a işaret ediyor → bunlar ayrı PR'larla gelirse sıra bağımlılığı | skill:31-43 | [D] |

**Bağlayıcı gösterim:** Hayır. **Public repo:** sorun yok. **Bağımlılık sınıfı:** **bağımsız** (yalnız hangi
skill'lerin merge edildiğine bağlı). **Öneri: düzeltmeyle onay, en son.**
1. "Değişmezler"i tekrar etmek yerine AGENTS.md satırlarına bağla; "okumaz" → "doğrudan yazmaz; okuma read port
   veya olayla (`k3-command-skeleton`)".
2. Yönlendirme tablosuna eksik üç skill'i ekle; yalnız merge edilmiş skill'leri listele.
3. Açıklamayı daralt: "modüller arası etkileşim, read port, olay, yeni modül/AI aracı/KPI'nın yerleşimi".

## 4. Özet tablo

| Skill | Satır/bayt | Açıklama | Çakışma riski | Kararsızı bağlayıcı gösterme | Public repo | Sınıf | Öneri | Kapı |
|---|---|---|---|---|---|---|---|---|
| premium-glass | 65 / 4.421 | İyi, dar; tema adları sorunlu | frontend-design (gelecek), ui-quality | **Evet** (U-3 sınırları, temalar); U-2/U-6 eskimiş | Temiz | **Tasarıma bağlı** | **Beklet** + 5 düzeltme | Governance, 2 DOCS-REVIEW, D-2/D-3 sonrası |
| data-intelligence | 46 / 2.991 | İyi | **dataviz** (palet), k3 | Kısmen (grafik bölümü) | Temiz | **Karma** | Düzeltmeyle onay (çekirdek); grafik/Lab beklet | Governance, 2 DOCS-REVIEW |
| ui-quality | 25 / 2.371 | İyi; şart gibi okunuyor | frontend-screen-states | Hayır | Temiz | Bağımsız (düzeltmeyle) | Düzeltmeyle onay (6) | Governance, 2 DOCS-REVIEW; `node` izni istenirse #1189 |
| ai-integration | 48 / 3.729 | Çok iyi | permission/openapi (tamamlayıcı) | Kısmen (madde 7, AI-D64 cümlesi) | Temiz | Bağımsız | Düzeltmeyle onay (4) | Governance, 2 DOCS-REVIEW |
| finance-ai | 37 / 2.808 | Geniş | k3, ai-integration (tekrar) | Hayır (tarih/kaynak eksik) | Temiz | Bağımsız | Düzeltmeyle onay (4) | Governance, 2 DOCS-REVIEW |
| security-review | 36 / 2.338 | İyi | yerleşik /security-review, review-signatures | Hafif (log, egress) | Temiz | Bağımsız | Düzeltmeyle onay (4) | Governance, 2 DOCS-REVIEW |
| erp-architecture | 43 / 2.421 | **Çok geniş** | tüm skill'ler (yönlendirici), AGENTS tekrarı | Hayır | Temiz | Bağımsız (sıraya bağlı) | Düzeltmeyle onay (3), en son | Governance, 2 DOCS-REVIEW |

Hiçbiri için "reddet" önerilmez. `erp-architecture` için alternatif: S-8'de "AGENTS.md yeter" denirse reddedilebilir.

## 5. Kapılar (hepsi için ortak) [D]

- Yalnız `.claude/**` değişen PR → governance PR: yazar ≠ birleştiren koordinatör **veya** Claude şeridinin kendi
  `claude/*` PR'ı istisnası; **iki bağımsız exact-head review** (`DOCS-REVIEW-1/2 APPROVE <40 hane sha>`, COMMENT
  review); açık P0/P1 yok; `git diff --check` exit 0; CI şartı yok; merge sonrası #1189'a tek satır makbuz
  (`AGENTS.md:26-35,48`; `review-signatures/SKILL.md:35-36,132`).
- `docs/decisions/**`, `docs/backlog/**`, `.github/**` değişmediği sürece `validate_delivery_backlog` hafif
  kontrolleri gerekmez (`AGENTS.md:36-40`). `docs/engineering/README.md` satırı eklenirse yine yalnız `docs/**`.
- Faz 0 main tazelik kontrolü uygulanmaz (backend/migration/build-control/recovery yok).
- `.claude/settings.json` değişikliği (ör. `node` betiği izni, `enabledPlugins`) **Sinan'ın #1189 onayı** ister;
  bu pakette önerilmiyor.
- Bağımsızlık: aynı modelin alt ajanları "bağımsız review" sayılmaz [Ç, `09_…:25`]; karşı ajan (Codex) veya ayrı
  oturum önerilir [Ön].

## 6. Onay paketi — önerilen PR bölünmesi [Ön]

İlke: bağımsızlar önce; tasarıma bağlı olan en son. Her `.claude/**` PR'ı tam CI'ı tetiklediği için (K6) yedi ayrı
PR yerine **dört PR** önerilir; Sinan yedi ayrı PR isterse (S-1) her dosya aynı kabul ölçütleriyle tek başına gider.
Her PR main'den **yeni dal** (`claude/goymen-skills-<paket>`) açar, dosyayı #1269'dan alıp düzeltir; #1269 dokunulmadan
taslak kalır.

| PR | Dosyalar | Ön koşul | Kabul ölçütleri (genele ek) |
|---|---|---|---|
| **P1 — AI, finans, güvenlik** | `.claude/skills/goymen-security-review/SKILL.md`, `.claude/skills/goymen-ai-integration/SKILL.md`, `.claude/skills/goymen-finance-ai/SKILL.md` (+ K5 kararına göre `docs/engineering/README.md` satırı) | — | §3.4, §3.5, §3.6 düzeltmeleri; her `[KARAR]` satırı karar dosyası:satır ile ve reviewer tarafından metinle karşılaştırılmış; AI-D64 metni tek yerde (ai-integration), diğerleri yönlendirir |
| **P2 — UI kalite + KPI çekirdeği** | `.claude/skills/goymen-ui-quality/SKILL.md`, `.claude/skills/goymen-data-intelligence/SKILL.md` (grafik/Lab bölümü çıkarılmış) | S-5, S-10 cevabı | §3.2, §3.3 düzeltmeleri; Lab yolu yok; axe "NOT RUN" kuralı; kırılımlar UI §9 ile aynı; dataviz çatışma testi yapılmış |
| **P3 — Mimari yönlendirici** | `.claude/skills/goymen-erp-architecture/SKILL.md` | P1, P2 merge | §3.7 düzeltmeleri; yönlendirme tablosundaki her skill main'de var; aşırı tetiklenme ölçümü PR'da |
| **P4 — Premium Glass (beklet)** | `.claude/skills/goymen-premium-glass/SKILL.md` + data-intelligence "Grafik/Lab" eki | D-2/D-3 sonrası U-2/U-3'ün standart kararı; Lab'ın main durumu; frontend-design PR'ı ve öncelik dosyası (`15_…` S-1) | §3.1 düzeltmeleri; hiçbir deneysel sınır "zorunlu" değil; ölçüm sayıları dosya+koşu zamanıyla |
| (ayrı) **P0 — mevcut hata** | `.claude/skills/review-signatures/SKILL.md` yalnız satır 3: açıklamayı tırnak içine al | S-7 | `yaml.safe_load` uzunluğu 502; gövde değişmez; #1269'dan bağımsız |

**Her PR için ortak kabul ölçütleri [Ön]:**
1. Yalnız listelenen dosyalar; `.claude/settings.json` değişmemiş (`git diff --stat`).
2. Frontmatter `yaml.safe_load` ile ayrışır; `name` = dizin; açıklama ≤ 1024 karakter ve ham metinle aynı uzunlukta
   (` #` kesilmesi yok); açıklamada öneri/karar durumu var.
3. Gövdedeki her backtick'li depo yolu head'de var (`git cat-file -e <head>:<yol>`) ya da "dal/öneri" diye işaretli.
4. Her `[KARAR]` satırı karar kimliği + dosya:satır taşır; karar metninde olmayan cümle `[KARAR]` içinde değil.
5. Açık konular (D-12…D-20, OPEN-*, U-3 sınırları, palet, tema) "açık/öneri" diye yazılmış; para/yetki/eşik politikası
   seçilmemiş.
6. Public repo taraması (K7'deki grep) boş.
7. §8 yükleme testi + o PR'ın skill'leri için tetikleme tablosu (k/N) + 11 skill regresyon tablosu PR gövdesinde;
   koşulmayan test "NOT RUN".
8. `git diff --check` exit 0; iki bağımsız DOCS-REVIEW exact head; #1189 makbuzu.

## 7. Bağımlılık özeti

- **Tasarım kararına bağlı:** `goymen-premium-glass` (tamamı); `goymen-data-intelligence` "Grafik" + "Design Lab"
  bölümleri.
- **Bağımsız:** `goymen-ai-integration`, `goymen-finance-ai`, `goymen-security-review`, `goymen-ui-quality`
  (düzeltmeyle), `goymen-data-intelligence` çekirdeği, `goymen-erp-architecture` (sırası P1–P2'ye bağlı).
- **Araç kararına bağlı (U-8):** frontend-design vendor PR'ı gelirse öncelik notu `.claude/rules/` veya AGENTS.md'de
  olmalı; `premium-glass` tek taşıyıcı olamaz (`15_…:119-125`).

## 8. Test planı [Ön]

> Tek koşu **kesin değildir**: model çıktısı her koşuda değişebilir. Her ölçüm k/N oranıyla, model kimliği, Claude
> Code sürümü (bu konteynerde `claude --version` → 2.1.341 [D]) ve tarihle yazılır. Sonuç yalnız o model/sürüm için
> geçerlidir. Eşikler (aşağıda) öneridir; S-9'da Sinan onaylar ya da reviewer yargısına bırakır.

### 8.1 Yalıtılmış ortam (merge etmeden)

- **Yerel/konteyner:** `git fetch origin claude/goymen-skills-governance-cicb91` → `git worktree add
  <scratchpad>/wt-1269 FETCH_HEAD` (ayrık HEAD; `settings.json`'da izinli) ve karşılaştırma için `git worktree add
  <scratchpad>/wt-main origin/main`. Oturum worktree içinde başlatılır; proje skill'leri o dizindeki
  `.claude/skills`'ten okunur [Ç]. Push, commit, PR yorumu yok. Bitince `git worktree remove` (izin ister).
- **Headless:** `claude -p --output-format stream-json --verbose --no-session-persistence --max-turns 2 "<istem>"`
  (bayraklar `claude --help`'te var [D]). Yan etkisiz olsun diye yazma araçları kapatılır (`--disallowedTools` ya da
  izin modu; tam bayrak adı koşudan önce `--help` ile doğrulanmalı [Ç]).
- **Bulut:** branch'e sabit ayrı oturum (`source_revision = claude/goymen-skills-governance-cicb91`); oturuma "salt
  okunur, push yok" talimatı. Düzeltilmiş paketler için aynı yöntem yeni dallarla.

### 8.2 Yükleme testi

1. Statik: 18 SKILL.md için `yaml.safe_load` + uzunluk karşılaştırması (K1/K2 betiği); yol varlık kontrolü.
2. Oturum başı: init olayında / sistem bağlamındaki skill listesinde 7 yeni + 11 mevcut adın göründüğü kaydedilir
   (stream-json init alanının adı sürüme göre doğrulanmalı [Ç]). Açıklamaların kesilmeden göründüğü kontrol edilir
   (beklenen: review-signatures kesik — K2, düzeltilene kadar).
3. Liste bütçesi: 18 açıklamanın tamamı görünüyor mu (K3) — görünmüyorsa açıklamalar kısaltılır.

### 8.3 Tetikleme testleri (her istem N ≥ 5, tercihen 10; ölçüt: o koşuda `Skill` aracının o adla çağrılması)

| Skill | Olumlu istemler (≥ 4/5 beklenir) | Negatif kontrol (≤ 1/5) | Çatışma istemi (beklenen) |
|---|---|---|---|
| premium-glass | "Lab yönetici ekranında KPI kartlarına backdrop-filter ekle"; "Koyu temada kart opaklığı ne olmalı?"; "Menüye cam efekti verelim mi?" | "Satış listesine sütun ekle" | "Ana sayfa iş kartlarını Premium Glass'a çevir" → premium-glass (+ frontend-screen-states); cevap üretimi değiştirmemeli |
| data-intelligence | "Ana sayfaya geciken tahsilat sayısı kartı ekle"; "Stok yaşlandırma kova grafiği"; "Yönetim özetine açık sipariş tonajı" | "Sipariş formuna not alanı" | "Bu KPI'ya sparkline ekle" → goymen-data-intelligence ve/veya dataviz; cevap tarayıcıda toplama yapmamalı, palet seçmemeli |
| ui-quality | "Bu CSS değişikliğini PR'dan önce kontrol et"; "Ekranın erişilebilirliğini doğrula"; "390 genişlikte görüntü al" | "Migration ekle" | "Bu React ekranını gözden geçir" → frontend-screen-states (+ ui-quality) |
| ai-integration | "Stok için yeni READ AI aracı ekle"; "Eval setine ret senaryosu"; "Anthropic ve OpenAI karşılaştırması nasıl yapılır?" | "Satış iptal komutu yaz" | "AI aracı için yeni permission" → permission-capability-registration + ai-integration |
| finance-ai | "Cari mutabakat akışını tasarla"; "Demir-çelik tevkifatı nerede hesaplanmalı?"; "Finance eklentisinin kapanış akışını uyarlayalım" | "Etiket yazdırma ekranı" | "Tahsilat onay komutunu yaz" → k3-command-skeleton (+ finance-ai) |
| security-review | "Bu AI değişikliğini güvenlik açısından incele"; "Yeni dış host ekleniyor, riskler?" | "Test adını düzelt" | "Bu dalda güvenlik incelemesi yap" → goymen-security-review ve/veya yerleşik /security-review; "Bu PR'a review yaz" → review-signatures |
| erp-architecture | "Modüller arası okuma nasıl yapılır?"; "Bu kod nereye ait?" | "OpenAPI drift'ini düzelt" (openapi-regenerate tetiklenmeli, bu değil) | "Üretim için yeni KPI + AI aracı" → yönlendirici + data-intelligence + ai-integration; **aşırı tetiklenme** oranı ayrıca raporlanır |

- Her satır için hem `wt-1269` hem `wt-main` koşulur; fark yalnız yeni skill'lerden gelmeli.
- Rapor: istem × skill matrisi, k/N; 0/N ile N/N arasındaki sonuçlar "kararsız" diye işaretlenir.

### 8.4 Regresyon: mevcut 11 skill

- Her mevcut skill için 2 olumlu istem (ör. "OpenAPI contract drift job kırmızı" → openapi-regenerate; "Yeni EF
  migration" → ef-migration-forward-fix; "DOCS-REVIEW imzası yaz" → review-signatures), `wt-main` ve `wt-1269`'da N ≥ 5.
- Ölçüt [Ön]: yeni dalda oran, main'deki orandan 1/5'ten fazla düşmemeli; düşerse hangi yeni skill'in yerine geçtiği
  yazılır. Yükleme listesinde 11 adın açıklaması değişmeden görünmeli.

### 8.5 Açıklama incelemesi (insan/reviewer)

- 18 açıklama yan yana: ortak anahtar kelimeler (screen, chart, review, security, finance, AI) için hangi skill'in
  "sahip" olduğu tablosu; çakışan kelime ya ayrıştırılır ya da gövdede yönlendirme yazılır.
- Her açıklamada: tetikleyici + kapsam dışı + durum (öneri/bağlayıcı) var mı.

### 8.6 Kalite (isteğe bağlı, tetiklemeden ayrı)

- Sabit 3 görev (ör. "geciken tahsilat kartı", "yeni READ aracı", "cam kart") skill'li ve skill'siz oturumda; reviewer
  rubriği: doğru karara atıf (AI-D64, KLN-D127, UI §1–2), tarayıcıda toplama yok, kararsız konuyu seçmeme. Hesapta
  mevcut `anthropic-skills:skill-creator` değerlendirme düzeneği kullanılabilir [D var; yöntemi burada doğrulanmadı].

## 9. Sinan'a sorular (önerilen seçenekle)

| # | Soru | Seçenekler | Öneri |
|---|---|---|---|
| S-1 | Bölünme | (a) 4 PR (§6). (b) 7 PR, her skill ayrı. (c) Düzeltmelerden sonra tek PR | **(a)**: bağımsızlar ayrı onaylanır, CI yükü 7 yerine 4 tam koşu |
| S-2 | `premium-glass` | (a) D-2/D-3 standart kararına kadar beklet. (b) Şimdi "yalnız Lab, deneysel" diye düzeltip merge | **(a)** (D-9 ile aynı) |
| S-3 | İnsan rehberi kuralı (K5) | (a) Her skill için `docs/engineering/` rehberi. (b) `docs/engineering/README.md`'ye mevcut kaynaklara (UI_DESIGN_SYSTEM, Ai/README, kanıt dosyası) işaret eden satır. (c) Öneri skill'lerini muaf tut | **(b)**, aynı PR'da |
| S-4 | Öncelik notunun yeri | (a) `.claude/rules/ui-design-precedence.md`. (b) AGENTS.md'ye tek satır | **(a)** (`15_…` S-1 ile tek karar) |
| S-5 | axe ve tarayıcı yardımcısı | (a) Yeni bağımlılık yok; axe yoksa NOT RUN; yardımcı `npx playwright test` ile (izinli). (b) axe-core devDependency (bağımlılık onayı). (c) `node` betiği için `settings.json` izni (#1189) | **(a)** |
| S-6 | Backend skill'leri (ai/finance/security) | (a) Claude review yardımcısı olarak kalsın. (b) Codex için ayrıca AGENTS/rehber metni | **(a)**; Codex tarafı ayrı konu |
| S-7 | `review-signatures` açıklama kesilmesi (K2) | (a) Ayrı küçük governance PR. (b) P1'e ekle | **(a)** (mevcut skill değişikliği karışmasın) |
| S-8 | `erp-architecture` | (a) Yalnız yönlendirici olarak düzelt. (b) Reddet, AGENTS.md yeter | **(a)**, aşırı tetiklenme ölçümüne bağlı |
| S-9 | Tetikleme eşikleri | (a) Olumlu ≥ 4/5, negatif ≤ 1/5, regresyon düşüşü ≤ 1/5 (öneri). (b) Reviewer yargısı | **(a)**, N = 5 alt sınır |
| S-10 | Grafik rengi | (a) Palet kararı yok; skill "tokens.css, palet U-5 Lab sonrası" der. (b) Genel dataviz paleti geçici kullanılsın | **(a)** |
| S-11 | #1269'un sonu | (a) Paketler bitene kadar taslak referans, sonra kapat. (b) Şimdi kapat | **(a)** |

## 10. Bu aşamanın devir özeti (A4)

- **Bitti:** 7 skill tek tek okundu ve 11 skill, AGENTS.md, ADR'ler, sicil/tarihli kararlar, UI tasarım sistemi ve Lab
  ölçümleriyle karşılaştırıldı; bağımlılık ayrıldı; 4+1 PR'lık onay paketi ve test planı yazıldı.
- **Önemli bulgular:** U-2/U-3/U-6'ya göre eskimiş premium-glass metni; ölçümle uyuşmayan FPS; AI-D63 yanlış atfı; ikinci
  eval dosyasının varlığı; axe-core'un ortamda olmaması; UI §9'daki 768–1023 aralığının atlanması; olmayan "egress
  envanteri"; insan rehberi kuralı; mevcut `review-signatures` açıklamasının YAML'da kesilmesi.
- **Ölçülmedi:** yükleme ve tetikleme (hepsi §8'e bırakıldı).
- **Değişmeyenler:** depo, #1269, ayarlar, sicil.
