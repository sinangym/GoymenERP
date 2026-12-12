# 15 — Anthropic geliştirme araçları değerlendirmesi (U-8 / D-8, A3)

Tarih: 9 Aralık 2026. Hazırlayan: araştırma ajanı (salt-okuma). **Karar değildir.**
Hiçbir şey kurulmadı, eklenti/skill açılmadı, ayar değişmedi, GitHub'a yazılmadı.
Üçüncü taraf kodu çalıştırılmadı; kaynaklar `git clone` ile düz metin olarak okundu.

Etiketler: **[D]** doğrulandı (kaynak/komut yanında) · **[Ç]** çıkarım · **[Ön]** öneri ·
**doğrulanmadı** = bu oturumda kontrol edilemedi.

## Kaynak kaydı

| Kaynak | Yöntem | Snapshot |
|---|---|---|
| `anthropics/skills` | `git clone` + `fetch --unshallow --filter=blob:none` | HEAD `c82f95bc9d46711013adb11f692bcd915f559ce0` (2026-12-04) [D] |
| `anthropics/claude-plugins-official` | aynı | HEAD `4f1a475e47fb7cc0cf237586d973cc3d14b2a9c2` (2026-12-09) [D] |
| `anthropics/claude-code` | `git clone --depth 1` | HEAD `f22c11b67e7a…` (2026-12-09) [D] |
| code.claude.com dokümanı | `curl …/docs/en/<sayfa>.md` (hepsi HTTP 200) | `plugins/code-intelligence`, `security-guidance`, `plugins/install`, `plugins/security`, `cloud-environments`, `claude-code-on-the-web`, `memory`, `skills`, `sub-agents` [D] |
| NuGet / npm meta verisi | `curl api.nuget.org`, `registry.npmjs.org` (paket açıldı, çalıştırılmadı) | `csharp-ls` 0.25–0.29, `typescript-language-server` latest, `playwright-core` 1.62.1 [D] |
| Depo | PR #1267 dalı `bc7fdbd99456…` (main tabanı `e84972a`, 2026-12-09) | salt-okuma [D] |
| Bulut ortamı | `get_environment` (salt-okuma) | ortam `goymenerp`, kişisel, ağ "limited", setup script yok [D] |

`gh api` bu oturumda `anthropics/*` için 403 verdi (depo oturuma bağlı değil); commit geçmişi bu yüzden yerel
klonun tam geçmişinden okundu [D].

---

## 0. Özet tablosu

| Araç | Öneri | Gerekli onay |
|---|---|---|
| `frontend-design` | **Ekle** — ayrı governance PR'ında `.claude/skills/frontend-design/` altına **değiştirilmeden** (SKILL.md + LICENSE.txt) + depo sahibi README. Öncelik notu Claude'a ulaşsın diye ayrıca kısa, yol kapsamlı bir `.claude/rules/` dosyası ya da AGENTS.md'ye tek satır (§1.6) [Ön] | D-8 kapsamında. İki bağımsız `DOCS-REVIEW` (exact head), `git diff --check`. `.claude/settings.json`'a dokunmadığı için #1189 onayı **gerekmez**. Kural dosyası mı AGENTS satırı mı: Sinan seçer (§7-1) |
| `csharp-lsp`, `typescript-lsp` | **Bulutta kurma** — bulut oturumlarında Claude Code eklentilerin dil sunucularını **başlatmıyor** [D doküman]. Yerel terminal kullanan geliştirici için kullanıcı kapsamında, sürümleri sabitlenmiş kurulum planı (§2.6). Bulutta tanı kaynağı `tsc`/`npm run build` ve (.NET SDK kurulursa) `dotnet build` [Ön] | Yerel kullanıcı kurulumu depoyu değiştirmez → depo onayı yok; Sinan'ın "kullanacak mıyım" kararı. Bulut ortamına .NET SDK kurulum betiği ayrı ortam değişikliği (onay penceresi) (§7-3/4) |
| `security-guidance` | **Kurma (erteleme sürer)** — hook'lar her turda diff'i model API'sine gönderir, ilk oturumda PyPI'dan sürümü sabitlenmemiş `claude-agent-sdk` kurar, bulgularla oturumu yeniden uyandırır. Gerekirse yalnız regex katmanı (`ENABLE_CODE_SECURITY_REVIEW=0`) kullanılabilir (§3.7) [Ön] | Açılacaksa: claude.ai hesabında eklenti (hesabın **bütün** bulut oturumlarını etkiler) + ortam değişkeni yeri (`.claude/settings.json` `env` → Sinan #1189) |
| PR Review Toolkit | **Kurma**. İki bağımsız review'un yerini tutmaz; yerleşik `/code-review` zaten var. İsteğe bağlı: `silent-failure-hunter` ve `type-design-analyzer` fikirleri salt-okuma proje ajanı olarak uyarlanır (A4) [Ön] | Uyarlama yapılırsa `.claude/agents/**` governance PR'ı (iki review). Eklenti kurulumu ayrı karar |
| `webapp-testing` | **Kurma, vendor etme**. Deseni ("önce keşif, sonra eylem", sunucu yaşam döngüsü, konsol yakalama) Node Playwright ile `goymen-ui-quality` skill'ine bölüm + yardımcı olarak al. Python bağımlılığı yok (§5) [Ön] | A4 skill PR'ı (governance, iki review). `node` komutu için izin satırı istenirse `.claude/settings.json` → #1189 |
| `code-review`, `skill-creator`, `xlsx`, `pdf`, `docx`, `pptx` | Zaten mevcut; yeniden kurulmaz | — |

---

## 1. frontend-design

### 1.1 Resmî kaynak, sürüm, commit

| Alan | Değer | Etiket |
|---|---|---|
| Birincil kaynak | `https://github.com/anthropics/skills/tree/main/skills/frontend-design` (marketplace `anthropic-agent-skills`, eklenti `example-skills`) | [D] `.claude-plugin/marketplace.json` |
| İkinci kaynak | `anthropics/claude-plugins-official/plugins/frontend-design/skills/frontend-design/` — `plugin.json` **v1.1.1** | [D] |
| İki kaynak aynı mı | SKILL.md ve LICENSE.txt **bayt bayt aynı** | [D] `diff` |
| Dizin içeriği | Yalnız 2 dosya: `SKILL.md` (71 satır), `LICENSE.txt` (177 satır) | [D] `find` |
| SHA-256 | `SKILL.md` `d91970639e9f5c37682ac7ab60094d35f1c7c1f38d731bd56396563aee10c1d3` · `LICENSE.txt` `0d542e0c8804e39aa7f37eb00da5a762149dc682d7829451287e11b938e94594` | [D] `sha256sum` |
| İçeriği son değiştiren commit | `41bbe19d1a1a7eaab5e7bb9050a417e5c6cffc8f` (2026-09-03, "Update frontend-design skill to avoid generic design defaults (#1713)") | [D] `git log -- skills/frontend-design` |
| Snapshot commit | `c82f95bc9d46711013adb11f692bcd915f559ce0` (depo HEAD) — `41bbe19d..c82f95bc` arasında bu dizinde fark **yok** | [D] `git diff --stat` boş; raw dosyalar iki commit'te de aynı hash |
| Skill içinde sürüm alanı | Yok (frontmatter: `name`, `description`, `license`) | [D] |

**Düzeltme (önceki araştırmalara):** `12_NIHAI…` §7 ve `pr1276/.../04_…` yalnız `c82f95bc9d46`'yı "sabitlenmiş
commit" olarak yazıyor. Bu, depo HEAD'idir; içeriğin oluştuğu commit `41bbe19d`'dir. Governance PR'ında **ikisi de**
ve iki dosyanın SHA-256'sı yazılmalı [Ön]. Eklentinin `marketplace.json` girdisindeki `homepage`
`anthropics/claude-plugins-public` adlı başka bir depoyu gösteriyor [D]; vendor kaynağı olarak
`anthropics/skills` kullanılmalı [Ön].

**Uyarı:** Eklentinin `README.md`'si eski metni taşıyor ("Bold aesthetic choices… High-impact animations") ve
güncel SKILL.md ile çelişiyor [D]. Bu README vendor edilmez [Ön].

### 1.2 Lisans

- `LICENSE.txt`: **Apache License 2.0** tam metni; "END OF TERMS AND CONDITIONS" ile biter, **ek (Appendix) ve
  telif satırı yok** [D] (eklentinin `LICENSE` dosyası aynı metin + Appendix [D] `diff`).
- `anthropics/skills` kökünde LICENSE dosyası yok; `THIRD_PARTY_NOTICES.md` frontend-design'dan söz etmiyor [D]
  `ls`, `grep`. README: "Many skills in this repo are open source (Apache 2.0)" [D].
- Upstream'de **NOTICE dosyası yok** → Apache §4(d) yükümlülüğü doğmuyor [D]/[Ç].
- Apache §4 özeti (bizim için): lisans metni kopyayla birlikte verilir (§4a); değiştirilen dosyalar işaretlenir
  (§4b) — değiştirmeyeceğimiz için gerekmez; kaynak atıfları korunur (§4c). Ticari kullanım ve public depoda
  yeniden dağıtım serbest [D lisans metni]. Depo **public** olduğundan atıf görünür biçimde README'de durmalı [Ön].

### 1.3 SKILL.md özeti (71 satır)

Rol: "farklı kimlik veren tasarım stüdyosu lideri"; konuya dayan (sektör, malzeme, dil); tipografi (1–2 aile, net
ölçek, < 80 karakter satır); kaçınılacak "AI şablonu" işaretleri (tek kelime vurgusu, BÜYÜK HARF etiket, gereksiz
üst etiket, 01/02/03 numaralandırma, her kartta hover animasyonu); 5 şablon kümesi (krem+terracotta, siyah+asit
yeşili, gazete düzeni, SaaS kart kiti, "şablon süsü": ALL-CAPS eyebrow, `A · B · C`, küçük veri etiketinde
monospace, `→`); **"brief'in kendi sözü her zaman kazanır"**; iki geçiş (önce 4–6 hex'lik token planı, brief'e karşı
gözden geçir, sonra kod); CSS özgüllük uyarısı; kısıtlama ve öz-eleştiri (tek cesur öğe, kalite tabanı: mobil,
görünür odak, azaltılmış hareket, erişilebilir renk; ekran görüntüsüyle eleştiri); yazım (kullanıcı dili, etken
çatı, "Kaydet" → "Kaydedildi" tutarlılığı, özür dilemeyen ve belirsiz olmayan hata, boş ekran = eyleme davet) [D].

### 1.4 Proje kurallarıyla çatışma analizi

Bağlayıcı kaynaklar: `docs/ui/UI_DESIGN_SYSTEM.md` (128 satır), `src/frontend/goymen-erp-web/src/ui/tokens.css`,
AGENTS.md kodlama kuralları, 11 proje skill'i.

| frontend-design ilkesi | Göymen kuralı | Sonuç |
|---|---|---|
| "Ayırt edici kimlik, estetik risk al" | "Fazla yumuşak veya dekoratif değildir; kurumsal, net ve kontrollüdür" (UI_DESIGN_SYSTEM §1) [D] | **Çatışma.** Brief kazanır; risk yalnız Sinan'ın onayladığı vitrin yüzeyinde [Ön] |
| "Brief'ten 4–6 hex'lik palet üret" | Sabit token tablosu (§2: `nav-bg #071F3D`, `primary #0B6FE8` …) + `tokens.css` `--goy-ds-*` [D] | **Çatışma.** Yeni hex yazılmaz; token dosyası ve UI_DESIGN_SYSTEM aynı değişiklikte genişletilir [Ön] |
| "Varsayılan olmayan yazı ailesi seç" | `--goy-ds-font-sans`, `--goy-ds-font-mono: 'IBM Plex Mono', …` [D] `tokens.css:48` | **Çatışma.** Aile seçimi token'da kilitli |
| "Küçük veri etiketinde monospace bir AI işaretidir" | Kod/kimlik alanlarında `--goy-ds-font-mono` kullanılıyor (ör. `SalesPool.module.css:177`) [D] | Bilinçli tercih; brief kazanır |
| "BÜYÜK HARF etiket kullanma" | `text-transform: uppercase` 2 dosyada var [D] `grep -rl` | Uyumlu yön; mevcut kullanımlar ayrı UI işi |
| "SaaS kart kiti, tek radius" uyarısı | Radius "çoğunlukla 8–12 px", `--goy-ds-radius-xs/sm/md…` ölçeği; "ağır gölge, geniş degrade kullanılmaz" [D] | Uyumlu |
| Hareket az ve anlamlı | Ağır efekt yok; azaltılmış hareket (§9) [D] | Uyumlu |
| Kalite tabanı (mobil, odak, kontrast) | §9: klavye, görünür focus, kontrast, renk dışı durum işareti zorunlu; 4 kırılım [D] | Uyumlu (frontend-design daha zayıf; Göymen'inki bağlayıcı) |
| "Hero ile aç" | Kabuk sırası: menü → araç çubuğu → başlık+ana işlem → filtre/KPI → liste (§3) [D] | Uygulanmaz (ERP ekranı landing page değil) |
| "Konu belli değilse müşteriye onaylat" | Konu, ekran kataloğu ve spec'ten bellidir | Gereksiz soru riski [Ç]; brief = repo dokümanı |
| Metni tasarımcı yazar | AGENTS: "kullanıcı metinleri Türkçe ve kaynak dosyalı/localizable"; `frontend-screen-states` Türkçe metin dosyaları [D] | **Çatışma (biçim).** Metin ilkeleri uyumlu, ama metin satır içi değil `*Text.ts` dosyalarına gider |
| Hata/boş durum yönlendirir | `frontend-screen-states` durum listesi (loading, empty, forbidden, conflict, 503 …) [D] | Uyumlu, tamamlayıcı |
| Ekran görüntüsüyle öz-eleştiri | C-01/BROWSER-CI: CI'da trace/screenshot/video **kapalı** (gizlilik) [D] `tests/e2e/README.md`, `browser-ci/README.md` | Uyumlu, şartla: görüntüler yalnız yerel/scratchpad, depoya ve CI artifact'ına girmez [Ön] |

11 skill ile ad çakışması yok; UI'ye dokunan tek skill `frontend-screen-states` (durum/decoder/metin) ve
tamamlayıcıdır [D] `ls .claude/skills`. Hesapta aynı anda eklenti olarak da açılırsa iki kopya görünür
(`frontend-design` ve `frontend-design:frontend-design`) [Ç] → vendor edildikten sonra hesapta eklenti açılmaz [Ön].

### 1.5 Önceliğin Claude'a ulaşması (kritik bulgu)

- Skill dizinindeki ek dosyalar yalnız SKILL.md onlara atıf yaparsa okunur ("Reference supporting files from
  SKILL.md…") [D] `skills.md` "Add supporting files". Değiştirilmemiş SKILL.md bir README'ye atıf yapmaz →
  **README'deki öncelik notunu Claude görmez** [Ç, güçlü].
- frontend-design'ın kendi kuralı ("the brief's own words always win") ancak brief bağlamdaysa işler. Bugün
  depoda brief'i her UI işinde bağlama sokan bir mekanizma yok; `goymen-premium-glass` henüz taslak
  (`pr1276/.../skills-taslak/`, depoda değil) [D].
- Bu yüzden governance PR'ı, SKILL.md'ye dokunmadan, öncelik cümlesini her zaman yüklenen bir yere koymalı [Ön]:
  - **Seçenek A (önerilen):** `.claude/rules/ui-design-precedence.md`, `paths:` frontend dosyaları. Kural dosyası
    eşleşen dosyaya dokunulduğunda yüklenir, sıkıştırma sonrası yeniden yüklenir [D] `memory.md`
    "Path-specific rules". `.claude/rules/` depoda henüz yok [D]; yeni bir mekanizmadır.
  - **Seçenek B:** AGENTS.md "Kodlama kuralları"na tek satır. Her oturumda yüklenir; AGENTS.md değişikliği daha
    ağır governance etkisi taşır.
  - `goymen-premium-glass` A4'te gelince öncelik oraya da yazılır; kural dosyası kısa kalır.

### 1.6 Governance PR'ı için tam dosya planı

Dal: `claude/frontend-design-vendor` (main'den). Seviye: Docs/governance. CI şartı yok (yalnız `.claude/**`; test,
`docs/decisions/**`, `.github/**` yok) [D] AGENTS.md 22 Ekim kuralı.

| Dosya | İçerik |
|---|---|
| `.claude/skills/frontend-design/SKILL.md` | Upstream'in **bayt bayt** kopyası. SHA-256 `d9197063…c10c1d3` |
| `.claude/skills/frontend-design/LICENSE.txt` | Upstream'in bayt bayt kopyası. SHA-256 `0d542e0c…e94594` |
| `.claude/skills/frontend-design/README.md` | İnsan için atıf + öncelik (aşağıdaki taslak). Claude'a yüklenmez |
| `.claude/rules/ui-design-precedence.md` (Seçenek A) | 6–8 satır, `paths:` ile (aşağıdaki taslak) |

Önerilen kopyalama komutu (yazar, kendi worktree'sinde):

```bash
C=c82f95bc9d46711013adb11f692bcd915f559ce0
mkdir -p .claude/skills/frontend-design
for f in SKILL.md LICENSE.txt; do
  curl -fsSL "https://raw.githubusercontent.com/anthropics/skills/$C/skills/frontend-design/$f" \
    -o ".claude/skills/frontend-design/$f"
done
sha256sum .claude/skills/frontend-design/SKILL.md .claude/skills/frontend-design/LICENSE.txt
git diff --check
```

(`curl` ve raw adresi bu oturumda çalıştı; iki commit'te de hash'ler yukarıdakilerle aynı çıktı [D].)
Reviewer'lar aynı `sha256sum`'ı exact head'de koşar ve PR'a yazar [Ön].

`README.md` taslağı (Türkçe, düz):

```markdown
# frontend-design (dış kaynak, değiştirilmemiş)

Kaynak: https://github.com/anthropics/skills/tree/c82f95bc9d46711013adb11f692bcd915f559ce0/skills/frontend-design
İçeriği son değiştiren upstream commit: 41bbe19d1a1a7eaab5e7bb9050a417e5c6cffc8f (2026-09-03).
Lisans: Apache License 2.0 (LICENSE.txt; dosyada ayrı telif satırı yoktur). Upstream'de NOTICE dosyası yoktur.
SKILL.md ve LICENSE.txt değiştirilmemiştir. SHA-256:
- SKILL.md    d91970639e9f5c37682ac7ab60094d35f1c7c1f38d731bd56396563aee10c1d3
- LICENSE.txt 0d542e0c8804e39aa7f37eb00da5a762149dc682d7829451287e11b938e94594

Öncelik: Bu skill genel tasarım sürecidir. Bağlayıcı brief `docs/ui/UI_DESIGN_SYSTEM.md` ve
`src/frontend/goymen-erp-web/src/ui/tokens.css`'tir; çelişkide onlar kazanır (skill'in kendi kuralı:
"the brief's own words always win"). Yeni renk, yazı ailesi, radius veya gölge uydurulmaz; token dosyası ve
UI_DESIGN_SYSTEM.md aynı değişiklikte güncellenir. Kullanıcı metinleri Türkçe metin dosyalarına yazılır.
Güncelleme: upstream değişirse ayrı governance PR'ında yeni commit ve hash ile bütün dosya değiştirilir;
yerel düzenleme yapılmaz (yapılırsa Apache §4(b) gereği dosya işaretlenir).
```

`.claude/rules/ui-design-precedence.md` taslağı (Seçenek A):

```markdown
---
paths:
  - "src/frontend/**"
---

# UI tasarım önceliği
- Bağlayıcı brief: docs/ui/UI_DESIGN_SYSTEM.md ve src/frontend/goymen-erp-web/src/ui/tokens.css.
- frontend-design skill'i yalnız brief'in boş bıraktığı eksende uygulanır; "estetik risk" standart
  liste/form/detay ekranlarında uygulanmaz.
- Yeni hex, yazı ailesi, radius, gölge yazma; gerekirse token dosyasını ve UI_DESIGN_SYSTEM.md'yi birlikte güncelle.
- Kullanıcı metni Türkçe ve metin dosyasında (frontend-screen-states).
- Ekran görüntüleri yalnız yerel inceleme içindir; depoya veya CI artifact'ına konmaz.
```

PR gövdesi satırları [Ön]: D-8 referansı · kaynak URL + iki commit + iki hash · "SKILL.md/LICENSE.txt
değiştirilmedi" · `git diff --check` exit 0 · `.claude/settings.json` değişmedi (→ #1189 onayı gerekmez) ·
`Modül bağlantıları: yok`. Merge: iki bağımsız `DOCS-REVIEW-1/2 APPROVE <40-char sha>` (COMMENT review, exact
head); Claude şeridi kendi `claude/*` governance PR'ını 25 Ekim istisnasıyla merge edebilir; ardından #1189'a tek
satır makbuz [D] `.claude/skills/review-signatures/SKILL.md` §1–§5. Faz 0 tazelik kontrolü bu PR'a uygulanmaz
(backend/migration/build-control/recovery dosyası yok) [D] AGENTS.md.

---

## 2. csharp-lsp ve typescript-lsp

### 2.1 Neden ertelendi (gerçek gerekçe)

1. **Bulutta çalışmıyor.** "Code intelligence plugins work in terminal sessions. In cloud sessions, Claude Code
   doesn't start plugin language servers, so Claude gets no diagnostics or code navigation there." [D]
   `plugins/code-intelligence.md`. Bu projenin ana çalışma yüzeyi claude.ai/code bulut oturumlarıdır [Ç] → bu
   yüzeyde fayda **sıfır**.
2. **İkili dosyalar yok.** Bu konteynerde `csharp-ls`, `typescript-language-server` yok; **`dotnet` de yok** [D]
   `which`, `ls /usr/share/dotnet ~/.dotnet` → bulunamadı. `tsc` (TypeScript 6.0.2, global) var [D] `npm ls -g`.
3. **Sürüm tuzağı (yeni bulgu).** `csharp-ls` 0.29.0 (2026-11-18) `net11.0` hedefler; çalışma zamanı .NET 11
   ister (`CSharpLanguageServer.runtimeconfig.json`: `tfm net11.0`, `rollForward` yok) [D] nupkg açıldı. Depo
   `global.json`: SDK `10.0.300`, `rollForward latestFeature`, `allowPrerelease false` [D]. 0.25.0–0.28.0 `net10.0`
   hedefler [D]. → .NET 10 makinede **`--version 0.28.0` sabitlenmeli** [Ön]. (Eklenti README'si ".NET SDK 6.0 or
   later" diyor; güncel değil [D].)
4. Proje kapsamında açmak `.claude/settings.json` `enabledPlugins` değişikliği demektir (→ #1189) ve buna rağmen
   her geliştirici `claude plugin install … --scope project` çalıştırmak zorundadır [D] `plugins/install.md`.

**Düzeltme:** `12_NIHAI…` §7 "ortam kurulum betiğine eklenir; eklenti claude.ai hesabından açılır" diyor. Doküman
bulutta dil sunucusunun başlatılmadığını söylediği için bu yol **işe yaramaz** [D]. `09_GELISTIRICI…` satırı
("bulut oturumlarında dil sunucusu eklentileri başlatılmaz") doğrudur. `pr1268/.../02_…` "Plugins ✔ (LSP/bin hariç)"
da doğrudur.

### 2.2 Eklenti ne içeriyor, ne çalıştırıyor

| | csharp-lsp | typescript-lsp |
|---|---|---|
| Dosyalar | `README.md`, `LICENSE` (Apache-2.0), `.claude-plugin/plugin.json` — **kod yok** [D] | aynı [D] |
| Yapılandırma (`marketplace.json`) | `lspServers.csharp-ls: { command: "csharp-ls", .cs → csharp }` [D] | `command: "typescript-language-server", args ["--stdio"]`, `.ts .tsx .js .jsx .mts .cts .mjs .cjs` [D] |
| Sürüm | 1.0.0 [D] | 1.0.0 [D] |
| İkili | `csharp-ls` 0.28.0 (MIT, `razzmatazz/csharp-language-server`) [D nuspec] | `typescript-language-server` 6.1.0 (Apache-2.0, `engines.node >=22.22.2`) [D npm] |

### 2.3 Geliştirme faydası

- Her düzenlemeden sonra tanı ("Found N new diagnostic issues"), sembolle go-to-definition/references için salt-okuma
  `LSP` aracı [D] doküman.
- Depo büyüklüğü: 7.031 `.cs`, 2.232 `src/frontend` `.ts/.tsx` dosyası [D] `git ls-files | wc -l`. Metin araması
  yerine sembol araması büyük faydadır [Ç]; özellikle K3 komut iskeletinde tip hatasını derlemeden görmek.
- Ancak bulutta aynı faydanın büyük kısmı mevcut izinli komutlarla alınır: `npx tsc -b`, `npm run build`,
  `npm run lint` (izinli [D] `.claude/settings.json`) ve `dotnet build` (izinli, ama .NET SDK konteynerde yok [D]).

### 2.4 Güvenlik etkisi

- Eklenti dosyası yalnız komut adı verir; çalışan şey yerel ikilidir, kullanıcı yetkisiyle [D]/[Ç].
- `csharp-ls` çözümü MSBuild ile yükler (pakette `Microsoft.CodeAnalysis.Workspaces.MSBuild.BuildHost` var [D]).
  MSBuild değerlendirmesi depodaki `Directory.Build.*`/`.csproj` hedeflerini işletir → depo içeriği kod olarak
  çalışır [Ç]. Yalnız güvenilen checkout'ta (bu hesabın dalları) kullanılmalı; public depodaki fork PR'ları yerelde
  bu şekilde açılmamalı [Ön]. NuGet restore tetikleyip tetiklemediği **doğrulanmadı** (ağ erişimi olasılığı).
- `typescript-language-server` `tsserver` başlatır; çalışma alanındaki `typescript`'i mi globali mi kullandığı ve
  otomatik tip edinimi (ATA) ile npm'e çıkıp çıkmadığı **doğrulanmadı**.
- Bellek: büyük projede indeksleme belleği artırır [D] doküman troubleshooting.
- Depoya, NuGet/npm bağımlılıklarına, CI'a hiçbir şey eklenmez [D/Ç].

### 2.5 Canlı ERP ile ilişki

**Yok.** Eklenti geliştiricinin Claude Code'undaki yapılandırmadır; `src/**`, `package.json`, `.csproj`,
`Directory.Packages.props`, Docker imajı veya çalışma zamanı değişmez [D: eklenti dizinlerinde kod yok] [Ç: kurulum
yalnız `~/.claude` ve global araç dizinlerine yazar].

### 2.6 Somut plan

**Bulut (bu ortam):** LSP kurulmaz [Ön] (fayda sıfır, gerekçe 2.1-1). Bunun yerine tanı kaynağı:

- Frontend: `cd src/frontend/goymen-erp-web && npm ci && npx tsc -b && npm run lint` (komutlar izinli [D]).
- Backend: .NET SDK konteynerde yok [D]. Ortam ağı `dot.net`, `builds.dotnet.microsoft.com`,
  `dotnetcli.azureedge.net` vb. hostlara izin veriyor ve setup script yok [D] `get_environment`. **Ayrı bir ortam
  kararı** olarak kişisel `goymenerp` ortamına `global.json`'a göre .NET SDK kuran kısa bir setup script önerilebilir
  (ör. resmî `dotnet-install.sh --jsonfile global.json`) [Ön]; bu oturumda **çalıştırılmadı / doğrulanmadı**.
  Gönderilmeden önce betik tam olarak koşulup görülmeli; onay penceresinden Sinan onaylar (§7-4).

**Yerel terminal (Claude Code CLI kullanan geliştirici, kullanıcı kapsamı, depo değişmez) [Ön]:**

```bash
# 1) Ön koşul: depo SDK'sı
dotnet --list-sdks                     # 10.0.3xx görünmeli (global.json 10.0.300, latestFeature)
node -v                                # >= 22.22.2

# 2) İkililer (sürüm sabit)
dotnet tool install --global csharp-ls --version 0.28.0   # 0.29.0 .NET 11 ister
npm install -g typescript-language-server@6.1.0 typescript@6.0.2
which csharp-ls typescript-language-server               # PATH kontrolü

# 3) Eklentiler: kullanıcı kapsamı (~/.claude/settings.json → enabledPlugins)
claude plugin install csharp-lsp@claude-plugins-official --scope user
claude plugin install typescript-lsp@claude-plugins-official --scope user

# 4) Doğrulama: yeni oturumda bir .cs ve bir .tsx dosyasına bilerek tip hatası ekletip geri aldır;
#    "Found N new diagnostic issues" satırı görünmeli; yoksa /plugin → Errors sekmesi.
```

- Yapılandırma yeri: `~/.claude/settings.json` (`enabledPlugins`), global araç dizinleri (`~/.dotnet/tools`, npm
  global) [D doküman / Ç yol]. Depoda **hiçbir dosya** değişmez → AGENTS/#1189 onayı gerekmez.
- Proje kapsamı (`.claude/settings.json`) **önerilmez**: bulutta etkisiz, yine de kişi başı kurulum ister ve #1189
  onayı gerektirir [D/Ön].
- Geri alma: `claude plugin uninstall csharp-lsp@claude-plugins-official`, `dotnet tool uninstall -g csharp-ls`,
  `npm uninstall -g typescript-language-server`.

---

## 3. security-guidance (kaynak okunarak değerlendirme)

Kaynak: `claude-plugins-official/plugins/security-guidance`, **v2.0.23**, yazar David Dworken (Anthropic),
Apache-2.0 [D] `plugin.json`, `LICENSE`. ~17.900 satır Python + bash başlatıcı (`hooks/*.py`, `sg-python.sh`) ve
~100 test dosyası [D] `wc -l`. Çok hareketli: son 4 commit 8–9 Aralık 2026 [D] `git log`. Eklentiyi Anthropic'in
`core-apps` ekibi `.claude/approvals.yml` ile yönetiyor [D].

### 3.1 Hook'lar (`hooks/hooks.json`) [D]

| Olay | Ne yapar |
|---|---|
| `SessionStart` (timeout 180 s) | `ensure_agent_sdk.py`: `claude_agent_sdk` içe aktarılamıyorsa `~/.claude/security/agent-sdk-venv` venv'i kurar ve `pip install claude-agent-sdk` çalıştırır; venv başarısızsa `pip install --target` |
| `UserPromptSubmit` | Çalışma ağacı taban çizgisini alır (tur sonu diff'i buna göre) [D doküman tablo] |
| `PostToolUse` `Edit\|Write\|MultiEdit\|NotebookEdit` | Regex desen kontrolü, anlık uyarı |
| `PostToolUse` `Bash` (`git*commit*`, `git*push*`, `gt *`) ve `PowerShell` (`git*commit*/push*`) | Arka planda **ajan tabanlı commit/push review**; bulgu varsa `asyncRewake` ile oturumu yeniden uyandırır |
| `Stop` | Arka planda **LLM diff review**; bulgu varsa `asyncRewake` |

**PreToolUse hook'u yoktur** [D]; eklenti yazmayı engellemez, bulguyu sonradan bildirir ("does not block writes")
[D] doküman. Hook'lar `exit(2)` + `decision:"block"` ile ajanı "düzelt" turuna zorlar [D]
`security_reminder_hook.py` 494, 1936, 2642, 3133.

### 3.2 Dışarı ne gidiyor, nereye

- **Evet, Stop hook diff'i LLM API'sine gönderir.** "each Stop-hook diff review transmits the changed file paths,
  the diff hunks, and the relevant file contents in the diff" [D] README "Privacy". Kod yolu: `urllib` ile
  doğrudan `POST {ANTHROPIC_BASE_URL|https://api.anthropic.com}/v1/messages` [D] `llm.py:1522`, `:284`; model
  listesi için `GET /v1/models?limit=100` (günlük önbellek) [D] `llm.py:811`.
- Commit/push review ek olarak reviewer'ın `Read/Grep/Glob` ile çektiği dosyaları gönderir; Agent SDK üzerinden
  iç bir Claude Code çalıştırır [D] README.
- Kimlik: claude.ai girişiyle Claude Code oturum token'ını hook'lara verir; inceleme bu hesapla yapılır [D] README
  "Credentials". Varsayılan model en yeni Opus; **Claude Code maliyet göstergelerinde görünmez** (doğrudan API) [D].
- Bulut özel davranışı: `CLAUDE_CODE_REMOTE` ayarlıysa `api.anthropic.com`'u yoklar; ulaşılamazsa kendi süreç
  ortamındaki `NO_PROXY`'den `anthropic.com` girdilerini siler [D] `llm.py:555-583`. Bu konteynerde
  `CLAUDE_CODE_REMOTE=true` [D].
- Telemetri: hook çıktısındaki `metrics` alanı Claude Code kullanım metriklerine gidebilir; kod/diff/yol içermez
  [D] README "Usage data".
- Yerel log: `~/.claude/security/log.txt` (yüklenmez) [D].
- Proje kuralları: `.claude/claude-security-guidance.md` (LLM istemine eklenir, 8 KB) ve
  `.claude/security-patterns.{yaml,yml,json}` (ek regex) [D] `extensibility.py:61`, README.

[Ç] Veri, oturumun zaten kod gönderdiği aynı sağlayıcıya ve aynı şartlara gider; depo public olduğundan gizlilik
artışı sınırlı. Asıl yeni riskler: (a) izlenmeyen yerel dosyaların diff'e girmesi, (b) hook'ların izin
kurallarının (`deny: Read(.env)`) dışında çalışması [Ç — hook'lar komut olarak doğrudan çalışır], (c) ek
maliyet/kota.

### 3.3 Ek bağımlılıklar

- Python ≥ 3.7 (ajan review ≥ 3.10) [D doküman]; README "3.8+" diyor (küçük tutarsızlık) [D]. Konteynerde 3.13.18 [D].
- `pip install claude-agent-sdk` **sürüm sabitlenmeden** PyPI'dan (`--prefer-binary --no-cache-dir`) [D]
  `ensure_agent_sdk.py:658-661, 948-950`; venv "birkaç yüz MB" [D] test docstring. Başarısızlıkta 10 dk'dan 4 saate
  artan yeniden deneme [D] README. → tedarik zinciri ve disk etkisi [Ç].
- Claude Code CLI ≥ v2.1.144 [D] README.

### 3.4 Regex listesi (37 kural) [D]

`patterns.py` (25): `github_actions_workflow`, `child_process_exec`, `new_function_injection`, `eval_injection`,
`react_dangerously_set_html`, `document_write_xss`, `innerHTML_xss`, `pickle_deserialization`,
`os_system_injection`, `python_subprocess_shell`, `go_exec_shell_injection`, `unsafe_yaml_load`,
`node_createcipher_no_iv`, `aes_ecb_mode`, `tls_verification_disabled`, `marshal_loads`, `shelve_open`,
`xml_unsafe_parse`, `pickle_variants_load`, `outerHTML_xss`, `insertAdjacentHTML_xss`, `script_src_without_sri`,
`torch_unsafe_load`, `yaml_unsafe_load_variants`, `pickle_wrapper_load`.
`crypto_patterns.py` (12): `server_not_verified`, `timing_unsafe_compare`, `weak_random_secret`, `broken_cipher`,
`fixed_nonce`, `hash_as_mac`, `jwt_not_verified`, `fallback_verification_key`, `weak_password_hash`,
`key_in_code`, `weak_key_size`, `old_tls_version`.

Uzantı listelerinde `.cs` yok (JS/TS, Python, doküman uzantıları var) [D] `grep`. → Regex katmanı C# backend'i
neredeyse kapsamaz; React tarafında `dangerouslySetInnerHTML`/`innerHTML` ve `.github/workflows` uyarıları işe
yarar [Ç].

### 3.5 Bulutta nasıl açılır

Bulut oturumu kullanıcı ayarlarındaki eklentileri yüklemez; claude.ai hesabında (claude.ai/customize/plugins)
açılır [D] `security-guidance.md`, `plugins/install.md`. Bu **hesabın bütün bulut oturumlarına** (her depo) uygulanır
[Ç]. Depoya özgü sınırlama ancak `.claude/settings.json` (`enabledPlugins`, `env`) ile olur → #1189.

### 3.6 Depo süreciyle etkileşim riski

- `asyncRewake` commit/push sonrası oturumu "düzelt" diye uyandırır [D]. `REVIEW-READY <sha>` sonrası "review
  gelene kadar push yok" kuralıyla ve exact-head imzalarla çakışabilir: ajan istenmeden yeni head üretebilir [Ç].
- GOV-D8/D9 tren akışında aynı worktree'de çok ajan: README `ENABLE_STOP_REVIEW=0`'ı bu durum için öneriyor [D].
- Bulgular "öneri"dir; insan review'u ve CI'ın yerini tutmaz [D] README "Limitations".

### 3.7 Dış aktarım kapalıyken kullanılabilir mi?

**Kısmen, evet.** `ENABLE_CODE_SECURITY_REVIEW=0` → bütün LLM review'ları kapanır **ve SDK kurulmaz**
(`SKIP_REVIEWS_OFF`) [D] `ensure_agent_sdk.py:85, 827`, `tests/test_sdk_bootstrap_switches.py`. Kalan: yerel
regex uyarıları (ağ yok) + yerel Python hook'ları her düzenlemede çalışır [D/Ç]. `DISABLE_TELEMETRY`/
`CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC` claude.ai girişinde de LLM review'u durdurur [D] README.
Bu modun değeri düşüktür: C# kuralı yok; React tarafı zaten decoder/escape kuralları ve review ile korunuyor [Ç].

### 3.8 Öneri

Kurulmaz [Ön]. Mevcut karşılık: yerleşik `/security-review` (dal diff'i; bu oturumda mevcut [D] skill listesi),
review kapıları, CI. İleride açılırsa sıra: (1) önce `.claude/claude-security-guidance.md` taslağı (CompanyId
filtresi, AI'a ham SQL yok, outbox, secret yok) ve maliyet sınırı; (2) `ENABLE_STOP_REVIEW=0` (çok ajan); (3) Sinan
#1189 onayı; (4) sürüm sabitleme imkânı olmadığı not edilir.

---

## 4. PR Review Toolkit ↔ depo review mekanizması

Kaynak: `claude-plugins-official/plugins/pr-review-toolkit` **v1.0.1**, Apache-2.0 [D]. İçerik: komut
`/pr-review-toolkit:review-pr` (`allowed-tools: Bash, Glob, Grep, Read, Task`) + 6 ajan [D].

| Ajan | Model | `tools:` alanı |
|---|---|---|
| `code-reviewer` | opus | yok → **bütün araçları devralır** [D doküman `sub-agents.md`: "Inherits every tool… if omitted"] |
| `code-simplifier` | opus | yok → Edit/Write dahil; **kodu değiştirir** [D] |
| `comment-analyzer`, `pr-test-analyzer`, `silent-failure-hunter`, `type-design-analyzer` | inherit | yok |

Davranış [D] `commands/review-pr.md`: kapsam `git diff --name-only` (varsayılan **commit'lenmemiş değişiklik**),
`gh pr view` ile PR var mı bakar; GitHub'a **yorum göndermez** (`gh pr comment`/`gh api` yok [D] `grep`);
bulgular sohbet içinde Critical/Important/Suggestions özeti. `code-reviewer` güveni ≥ 80 bulguları raporlar ve
"CLAUDE.md" kurallarını arar; depoda CLAUDE.md yok, AGENTS.md var [D] → kural kontrolü zayıflar [Ç]
(Claude Code AGENTS.md'yi bağlama yine de yükler [Ç, önceki araştırma `memory.md`]).

| Boyut | Depo mekanizması | Toolkit |
|---|---|---|
| Bağımsızlık | Yazar ≠ reviewer; kendi worktree'si; diğer review'u okumama beyanı [D] `review-signatures` §2 | Aynı oturumun alt ajanları; bağımsız değil |
| Exact head | İmza 40 karakter SHA'ya bağlı, `git diff origin/main...<sha>` [D] | `git diff` (çalışma ağacı); SHA bağlamı yok |
| Seviye | K1/K2 bir, K3 iki, docs iki review; `DELTA-OK`, GOV-D1/D6/D7 [D] | Seviye kavramı yok |
| Kayıt | GitHub'da head'e bağlı COMMENT review + #1189 makbuz [D] | Yalnız sohbet çıktısı |
| İçerik kontrol listesi | CompanyId, yetki, idempotency/replay, audit, eşzamanlılık, migration/rollback, OpenAPI ↔ decoder, UI durumları [D] | Genel kalite, test kapsamı, sessiz hata, tip tasarımı, yorum doğruluğu |
| Merge yetkisi | Kapılar + makbuz [D] | Yok |

**Örtüşme:** genel hata avı ve test boşluğu (yerleşik `/code-review` ile de örtüşür; o zaten mevcut [D]).
**Ek katkı:** `silent-failure-hunter` (catch/fallback'lerin sessiz yutulması) depodaki "fail-closed decoder" ve
refusal kaydı desenine; `type-design-analyzer` Money/Quantity/BusinessDate değer nesnelerine uygun [Ç].
**Riskler:** `code-simplifier` ve devralınan Edit araçları `REVIEW-READY` dondurmasını bozabilir [Ç]; toolkit
çıktısının "bağımsız review" sayılması yanlış güven yaratır [Ç]; hesapta açmak bütün bulut oturumlarını etkiler [Ç].

**Öneri [Ön]:** Eklenti kurulmaz. Yazar, `REVIEW-READY` öncesi öz-kontrol olarak yerleşik `/code-review`'u
kullanabilir; çıktı review imzası yerine geçmez. İstenirse A4'te iki ajan fikri Apache-2.0 atfıyla, değiştirildiği
işaretlenerek, `tools: Read, Grep, Glob, Bash` (salt-okuma) ve depo kontrol listesiyle `.claude/agents/` altına
uyarlanır (governance PR, iki review). Bu uyarlama review sayısını veya seviyesini değiştirmez.

---

## 5. webapp-testing ↔ depodaki Node Playwright

### 5.1 webapp-testing [D]

`anthropics/skills/skills/webapp-testing` (Apache-2.0; içeriği son değiştiren commit `b9e19e6f…`, 2026-04-20):
`SKILL.md`, `scripts/with_server.py` (sunucuları `subprocess.Popen(shell=True)` ile başlatır, portu yoklar),
`examples/{element_discovery,static_html_automation,console_logging}.py`. "write native Python Playwright scripts";
karar ağacı: statik HTML → dosyayı oku; dinamik → sunucu yoksa `with_server.py`, varsa "önce keşif sonra eylem"
(`networkidle` bekle, ekran görüntüsü/DOM, sonra seçici). Python `playwright` modülü konteynerde **yok** [D]
`python3 -I -c "import playwright"` → ModuleNotFoundError.

### 5.2 Depodaki Node Playwright [D]

- `tests/e2e/package.json`: `@playwright/test` **1.62.1**, `engines.node >=24`, 17 suite betiği
  (`c01:ci`, `sab:ci`, `browser:<suite>:ci` …), 17 `playwright.*.config.ts`.
- `.github/workflows/c01-real-browser-e2e.yml` ve `browser-acceptance.yml`: `ubuntu-latest`, `npm ci`,
  `npm audit --audit-level=high`, `playwright install chromium`, kütüphane kontrolü, `npm run …`; artifact
  saklama 7 gün.
- Kurallar: tek worker, **retry 0**, `forbidOnly`, **trace/screenshot/video kapalı** (gizlilik), env değişkenleri
  varsayılansız (`BROWSER_E2E_*`) — yığın yoksa test koşmaz [D] `playwright.browser-smoke.config.ts`,
  `browser-ci/README.md`.
- Konteyner: Node 22.23.5; global `playwright` **1.63.0** (`/opt/node-tools/node_modules/playwright`,
  `NODE_PATH` ile `require('playwright')` çözülür); tarayıcılar `/opt/pw-browsers/chromium-1243` [D]. 1.63.0
  `chromium-1243` bekler (eşleşir) [D] `browsers.json`.
- **Uyumsuzluk (yeni bulgu):** depo 1.62.1 → `chromium-1234` bekler [D] `playwright-core-1.62.1/browsers.json`;
  konteynerde yalnız 1243 var. Ayrıca depo Node ≥ 24 ister, konteyner 22 [D]. → `tests/e2e` suite'leri bu
  konteynerde ek indirme veya `executablePath` geçersiz kılma olmadan koşmaz [Ç]; zaten gerçek yığın (SQL + API)
  gerektirir ve .NET yok [D].
- Frontend: `vite` dev sunucusu, `/api` → `http://localhost:5080` proxy [D] `vite.config.ts`.

### 5.3 Entegrasyon önerisi (Python yok, kurulum yok) [Ön]

İki katman ayrı tutulur:

1. **Kanıt katmanı (değişmez):** `tests/e2e` + CI iş akışları. webapp-testing buraya girmez; kabul kanıtı yalnız
   buradan çıkar.
2. **Geliştirici öz-kontrol katmanı (yeni):** frontend-design'ın "ekran görüntüsüyle eleştir" adımı ve taslak
   `goymen-ui-quality` skill'i için. webapp-testing'den alınan desenler Node'a çevrilir:

| webapp-testing | Node karşılığı |
|---|---|
| `with_server.py` (Popen, port yoklama) | Playwright Test `webServer` seçeneği (`command`, `port`/`url`, `reuseExistingServer`) — global 1.63 tiplerinde var [D] `types/test.d.ts:953+`; ya da kısa bir Node betiğinde `spawn('npx',['vite','--port',P,'--strictPort'])` + port bekleme; `shell=True` kullanılmaz |
| "önce keşif" | `page.goto` → `waitForLoadState('networkidle')` → `page.screenshot` (scratchpad'e) + erişilebilirlik ağacı/DOM özeti; sonra seçici yaz |
| `console_logging.py` | `page.on('console')`, `page.on('pageerror')` |
| Backend gerektiren veri | `.NET` yok → `page.route('/api/**', …)` ile **sentetik** fixture (taslak skill zaten böyle diyor [D] `skills-taslak/goymen-ui-quality/SKILL.md` madde 1) |
| Python tarayıcı kurulumu | Yok; global `playwright` 1.63 + `/opt/pw-browsers`; `playwright install` çalıştırılmaz |

Somut dosya planı (A4 skill PR'ı içinde, bu belgede uygulanmaz):

- `.claude/skills/goymen-ui-quality/SKILL.md` içine bölüm: "Yerel tarayıcı keşfi (webapp-testing deseninden,
  Node)": ne zaman (her görsel değişiklik sonrası, PR öncesi), nasıl (aşağıdaki yardımcı), kurallar (görüntüler
  yalnız scratchpad'e; depoya/CI artifact'ına değil; sonuç PASS/FAIL/NOT RUN; bu kanıt kabul kanıtı değildir),
  Apache-2.0 atfı (webapp-testing'den fikir alındığı).
- `.claude/skills/goymen-ui-quality/scripts/ui-recon.mjs`: argümanlar `--route`, `--fixture <json>`,
  `--viewports 1440x900,1024x768,390x844`, `--out <scratchpad>`; vite'ı boş bir portta başlatır, `/api/**`'yi
  fixture'a bağlar, her viewport için ekran görüntüsü + konsol hataları + `reducedMotion: 'reduce'` ve
  `forcedColors: 'active'` emülasyonu, JSON özet yazar.
- İzin: `npx playwright` zaten izinli [D]; `node <betik>` izinli değil [D] `.claude/settings.json` → her
  çalıştırma onay ister. Kalıcı izin satırı (`Bash(node .claude/skills/goymen-ui-quality/scripts/*)`)
  `.claude/settings.json` değişikliğidir → #1189 [Ön]. Alternatif: yardımcıyı Playwright Test config+spec olarak
  yazıp `npx playwright test --config …` ile koşmak; global paketin ESM `import 'playwright/test'` çözümü
  **doğrulanmadı** — A4 PR'ında kuru koşu ile denenmeli.

---

## 6. Finance / Small Business / Financial Services eklentileriyle ilişki (kısa)

- Bu belgedeki dört aracın hiçbiri bu eklentilerin kurulmasını veya içeriğini gerektirmez [Ç]. `12_NIHAI…` §7-B:
  Finance ve Small Business **kurulmaz**; içerikleri AiKnowledge'a Apache-2.0 atfıyla "uzmanlık" kaynağı olarak
  girer (D-18) [D]. İçerik kataloğu başka ajanın işidir.
- Önceki analiz: Finance eklentisi `anthropics/knowledge-work-plugins/finance` 1.3.0, Apache-2.0 [D]
  `pr1268/.../03_FINANCE_PLUGIN_ANALIZI.md` (bu belgede yeniden doğrulanmadı). Financial Services eklenti seti bu
  belgede **doğrulanmadı**.
- `claude-plugins-official` içindeki finans eklentileri üçüncü taraf (`intuit-quickbooks`,
  `netsuite-finance-analyst`, `blackrock-…`, `vanguard-…` vb.) [D] `marketplace.json`; Anthropic değil, kapsam dışı.
- Temas noktaları [Ç]: frontend-design "finansal analist panosu" örneğini kendi metninde verir; finans ekranlarında
  konu bağlamı Finance/SMB içeriğinden beslenebilir ama renk/tipografi yine Göymen brief'inden gelir.
  `type-design-analyzer` fikri para/miktar değer nesnelerine uyar. security-guidance açılırsa
  `claude-security-guidance.md` içine finans kuralları (CompanyId, çift kayıt yok) yazılabilir. Grafikler için bu
  oturumda `dataviz` skill'i mevcut [D].

---

## 7. Sinan'a sorulacak onaylar

1. **frontend-design governance PR'ı** (D-8 kapsamında): öncelik notu için **Seçenek A** (yeni
   `.claude/rules/ui-design-precedence.md`, yalnız `src/frontend/**`'ta yüklenir) mi, **Seçenek B** (AGENTS.md'ye tek
   satır) mı? Öneri: A. (İki DOCS review yeter; #1189 onayı gerekmez.)
2. Vendor pin'i: snapshot `c82f95bc…` + içerik commit'i `41bbe19d…` + iki SHA-256 yazılsın mı? Öneri: evet (bilgi).
3. **LSP'ler:** bulutta kurulmaması (fayda yok) kabul mü? Yerel Claude Code CLI kullanıyorsan §2.6 kullanıcı
   kapsamı planını (csharp-ls **0.28.0** sabit) uygulamak ister misin? Depo değişmez.
4. **Bulut ortamına .NET SDK** (ayrı ortam değişikliği): kişisel `goymenerp` ortamına `global.json`'a göre SDK kuran
   setup script önerilsin mi? (Bulutta `dotnet build/test` tanısı için; LSP ile ilgisi yok. Onay penceresiyle.)
5. **security-guidance:** "şimdilik kurulmaz" sürsün mü? İleride açılırsa yalnız regex modu
   (`ENABLE_CODE_SECURITY_REVIEW=0`) mı, tam mod mu; değişken yeri `.claude/settings.json` `env` → #1189.
6. **PR Review Toolkit:** kurulmasın; A4'te `silent-failure-hunter` / `type-design-analyzer` fikirleri salt-okuma
   proje ajanı olarak uyarlansın mı?
7. **webapp-testing → Node:** A4'te `goymen-ui-quality`'ye "yerel tarayıcı keşfi" bölümü + `ui-recon.mjs` eklensin mi?
   `node` betiği için kalıcı izin satırı istenirse #1189 onayı.
8. (İsteğe bağlı) Bulut oturumunda Claude'un eklenti önerme kartındaki **Add** düğmesi eklentiyi claude.ai hesabının
   **bütününde** açar [D] `claude-code-on-the-web.md`. Önerileri kapatmak için `SearchPlugins` ve
   `SuggestPluginInstall` `.claude/settings.json` `deny`'a eklenebilir (#1189). İstiyor musun?

### Önceki belgelere düzeltmeler (özet)

| Belge | İddia | Düzeltme |
|---|---|---|
| `12_NIHAI…` §7 | LSP: "ortam kurulum betiğine eklenir; eklenti claude.ai hesabından açılır" | Bulutta dil sunucusu başlatılmaz [D]; bu yol etkisiz. `09_…` doğru |
| `12_NIHAI…` §7, `pr1276/04_…` | frontend-design pin `c82f95bc9d46` | Depo HEAD; içerik commit'i `41bbe19d`; ikisi + hash yazılmalı |
| `pr1268/02_…` | webapp-testing / frontend-design "LICENSE.txt okunmadı" | Okundu: Apache-2.0 [D] |
| `pr1268/12_…` P0/A2 | csharp-lsp, security-guidance kurulumu | D-8 ile geçersiz: LSP bulutta etkisiz, security-guidance ertelendi |
| Görev metni | security-guidance "PreToolUse" | PreToolUse yok; `SessionStart`, `UserPromptSubmit`, `PostToolUse`, `Stop` [D] |
| eklenti README | csharp-ls ".NET SDK 6.0 or later" | 0.25–0.28 `net10.0`, 0.29 `net11.0` ister [D] |
