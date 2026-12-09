# prompt1 — GöymenERP Premium Glass & Data Intelligence Design System: Bütünleşik Araştırma Raporu

> **Güncelleme (9 Aralık 2026, review sonrası düzeltmeler):** (1) Depo **public**'tir (`gh api` `visibility: public`); satın alınan/lisanslı kod bu depoya hiçbir koşulda girmez. (2) Bağlayıcı tasarım sistemi `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css` olarak kalır; bu paketteki cam değerleri deneyseldir (Sinan U-2/U-3). (3) CodeXR satın alınmayacak, ücretli kod kopyalanmayacak (U-6). U-numaraları bütünleşik oturumun eşleştirme etiketidir, karar siciline işlenmemiştir (`docs/delivery/arastirma/goymen_butunlesik/13_KARAR_ESLESTIRMESI_VE_ASAMA_PLANI.md`).

> **9 Aralık 2026 kararlarının bu pakete yansıması (U-4/U-5/U-7/U-8; karar sicilinde değil):** U-4 — Design Lab yalnız tam yalıtılmış, sentetik veriyle ve 8 ekranla başlayabilir; ERP entegrasyonu yok. U-5 — ECharts / visx karşılaştırması yalnız Lab'de yapılır; seçim sonra. U-7 — React 19.3 yükseltmesi canlıdan sonradır, Premium Glass için ön koşul değildir (önce CSS + View Transitions API). U-8 — araç kurulumları ayrı onay paketiyle yapılır; bu paket kurulum yapmaz.


> **Araştırma raporu — karar değildir.** Bağlayıcı kaynaklar `docs/decisions/**`, Master Rapor V3 ve Issue #1189'dur. Tarih: 9 Aralık 2026 · Dal: `claude/goymen-premium-glass-design-0fnbu7` · Taban: `main@e84972a`.
> Metin içindeki `01`…`10` atıfları bu raporun aynı numaralı bölümlerini gösterir. İngilizce kanıt raporları (kaynak URL'leri, alıntılar, ölçümler) `docs/ui/premium-glass/research/` altındadır; skill taslakları Ek A'dadır.

## İçindekiler

- Bölüm 00 — Yönetici özeti ve ilk teslimat
- Bölüm 01 — Mevcut GöymenERP ön yüz denetimi (Premium Glass açısından)
- Bölüm 02 — CodeXR (CodeXr UI) analizi, paketler ve lisans
- Bölüm 03 — Global tasarım referans kütüphanesi
- Bölüm 04 — Anthropic Skills/Plugin araçları ve Göymen Skills planı
- Bölüm 05 — Göymen Premium Glass & Data Intelligence Design System (taslak standart)
- Bölüm 06 — Bileşen standartları (Premium Glass)
- Bölüm 07 — Data Intelligence: KPI kataloğu ve veri kaynağı denetimi
- Bölüm 08 — Hazır çözüm ve yeniden kullanım matrisi (A–E)
- Bölüm 09 — UI Design Lab ve kalite denetimi planı
- Bölüm 10 — Yol haritası, tahmin ve canlıya geçişle ilişki
- Ek A — Göymen skill taslakları (etkin değil)

## Bölüm 00 — Yönetici özeti ve ilk teslimat

### Tek paragraf

GöymenERP'nin ön yüzü çalışan, güvenlik ve iş kuralı açısından sağlam ama görsel olarak dağınık bir uygulama. Premium Glass, bunun **üstüne bir görsel katman** olarak kurulabilir; yeniden yazım gerekmez. Dünya standartlarında rehberler (Apple Liquid Glass, Microsoft Fluent, IBM Carbon, SAP Fiori) aynı şeyi söylüyor: **cam gezinme katmanıdır, veri değil.** CodeXR V25'in kendisi de buzlu görünümü büyük ölçüde önceden bulanıklaştırılmış arka planla ve blur'suz kartlarla elde ediyor. Önerilen yol: kabuk, menü, dock, komut paleti ve açılır paneller cam; tablolar ve formlar opak ve hızlı. Verideki gerçeklik (sahte KPI yok) korunuyor. Üretim koduna giriş **1 Ocak 2027 canlı açılışından sonra**; o zamana kadar bağımsız bir Design Lab ve bu belgeler.

### 17. bölümdeki soruların cevapları

#### 1. CodeXR Admin Dashboard V25'in hangi parçalarını kullanabiliriz?
**Kod olarak hiçbirini doğrudan; tasarım fikri olarak çoğunu.** Mekânsal tek pencere kompozisyonu, yüzen ray + alt sayfa sekmeleri, önceden bulanıklaştırılmış arka plan + blur'suz iç kartlar, büyük yarıçap ve iç vurgu çizgileri, gauge/sayaç KPI vurgusu, kayıt araması fikri. Kullanılmayacaklar: düşük opaklıklı metin kartları (WCAG'de kalır), `div` tablolar, klavyesiz sürükle-bırak, betikli AI, fotoğraf arka plan. V25 sahte veriyle çalışan bir sunum bileşeni; yetki/şirket/durum katmanı yok. Ayrıntı: `02` §3, §7.

#### 2. Hangi CodeXR paketini almalıyım?
**Karara bağlandı (9 Aralık 2026, U-6): şimdilik satın alma yok.** Aşağıdaki paket analizi yalnız kayıt amaçlıdır.
Referans incelemesi için **Source code 2.0** (V25, V30, V58, V63, V64, AI Sidebar Friday; arama özetine göre ≈ ₹1.300) + isteğe bağlı tekil **V60 Claret** (bordo tema; ≈ ₹210). **V31 alınmamalı** (WebGL; ERP'de kullanılmaz). Membership gerekmez. **Satın almadan önce** satıcıdan yazılı cevap alınmalı: iç tasarım sistemi/bileşen kütüphanesinde kullanım (lisans §4 "design system"i yasaklı kategoride sayıyor), depo dışı ekip içi inceleme (bu depo **public**; satın alınan kod depoya hiçbir koşulda girmez), Claude Code gibi AI asistanlarının kodu işlemesi, "6 ay geçerlilik"in anlamı, kullanılan TypeScript/Tailwind/React sürümleri. Fiyatlar birinci elden doğrulanamadı (Topmate bot denetimi).

#### 3. Ücretli paket gerçekten gerekli mi?
**Hayır.** Gözlenen teknikler standart CSS ve SVG; aynı kalite açık kaynak yığınla özgün olarak elde edilir. Paket yalnız kesin oranları ve zamanlamaları okumayı kolaylaştırır. U-6 ile satın alma yapılmayacak; depo public olduğu için yazılı teyit gelse bile satın alınan kod depoya girmez.

#### 4. Hangi açık kaynak alternatifler var?
Asgari yığın (`08` §4): **CSS** (cam, tema) · **View Transitions** (rota geçişi; önce CSS/View Transitions API — React `<ViewTransition>` için 19.3 yükseltmesi U-7 gereği canlıdan sonra ve ön koşul değil) · **Motion** (yalnız yay/yerleşim; MIT) · **React Aria Components** (erişilebilir combobox, tarih seçici, menü, dialog; Apache-2.0) · **TanStack Table v9 + Virtual** (yoğun tablolar; MIT) · **Apache ECharts 6** veya **visx** (tek grafik kütüphanesi) · **lucide-react** (ikon; ISC). Tasarım referansı (kod değil): shadcn/ui, Magic UI, Aceternity, React Bits (MIT + Commons Clause), 21st.dev. Kullanılmamalı: Tailwind'e geçiş, GSAP, Lenis, Three.js/R3F, Spline, liquid-glass npm paketleri.

#### 5. Anthropic'in hangi hazır Skills araçlarını eklemeliyiz?
- **frontend-design** — değiştirilmeden `.claude/skills/` altına (Apache-2.0), Göymen brief'ine tabi.
- **skill-creator** — oturumda zaten var; Göymen skill'lerini yazıp test etmek için.
- **webapp-testing** — Python yerine kurulu Node Playwright ile `goymen-ui-quality` içine uyarlanarak.
- Yerleşik `/code-review`, `/security-review`.
- Eklenmeyecekler: web-artifacts-builder (Tailwind/shadcn), theme-factory, brand-guidelines, canvas-design, algorithmic-art, mcp-builder.
- Yeni proje skill'leri: `goymen-premium-glass`, `goymen-data-intelligence`, `goymen-ui-quality` (taslaklar `skills-taslak/`).
- Uyarı: repo'ya **`CLAUDE.md` eklenmemeli** — eklenirse Claude Code `AGENTS.md`'yi okumayı bırakır.

#### 6. Hangi ekranlar minimum değişiklikle Premium Glass'a geçer?
Token'ı zaten yoğun kullanan modüller: **Satış** (364 token / 34 hex), **Ayarlar** (35 / 0), **Raporlama**, **Finans**, **Stok**, **Çalışma Merkezi**, **Satın Alma** (Georgia/yeşil istisnası düzelince). Kabuk (menü, araç çubuğu, komut paleti, AI paneli, StateBlock) tek seferde değişir ve bütün ekranlara yansır — en yüksek kazanç / en düşük risk.

#### 7. Hangi ekranlar önemli yeniden geliştirme gerektirir?
**Ürün** (204 hex, 0 token), **Organizasyon** (193 / 0), **Üretim** (104 / 12), **Cari** (286 hex), ayrıca Muhasebe, Lojistik, Belgeler, AI, Arama, Denetim CSS'i (token kullanmıyor). Yeni geliştirme gerekenler: **Ana sayfa / yönetici ekranı** (bugün kart ve KPI yok), **Data Intelligence panoları** (grafik altyapısı yok), **275 yerel tablo**'nun ortak DataTable'a geçişi, **form kontrolleri** (321 stilsiz `<select>`), **mobil yönetim paneli**, **AI Command Center**.

#### 8. Data Intelligence için mevcut ERP verileri yeterli mi?
**Kısmen.** Bugün sunucu hesaplı uç noktayla kurulabilecek 12 kart var: onay/görev istisnaları, sabah özeti, açık sipariş tonajı, müşteri kabulü bekleyen, satış kontrol merkezi, alacak/borç yaşlandırma, stok yaşlandırma, kritik stok, OTIF, kaybedilen teklifler, kayıt istisnaları. **Yok:** ciro/brüt kâr toplamı, nakit akışı, bütçe, kur riski, hat/vardiya performansı, makine duruşu, ölü stok, satış hedefi, ülke/bölge, HRC fiyat trendi. Ayrıca yaşlandırma/OTIF özetleri sayfa bazında; şirket geneli tek rakam için backend toplama portu gerekir (Codex şeridi, K3). EK-26 KPI'larının hiçbiri henüz etkin değil. Ayrıntı: `07`.

#### 9. Hangi dosyalar ve bileşenler etkilenir?
- Token/tema: `src/frontend/goymen-erp-web/src/ui/tokens.css`, **yeni** `src/ui/themes/{glass,dark,burgundy}.css`, `src/ui/tokens.test.ts`, `tokenContrast.test.ts`, **yeni** `themes.test.ts`, `src/index.css`.
- Kabuk: `src/shell/AppShell.tsx` + `AppShell.module.css`, `ShellHome.tsx` (KLN-D127), `commandPalette/*`, `StateBlock.module.css`, `SwitchConfirmDialog.module.css`, `src/ai/AiPanel.module.css`.
- Ortak bileşenler: `src/ui/{Button,Field,DataTable,StatusIndicator,HelpTip}.tsx`, `primitives.module.css`, `dataTable.module.css` + yeni `src/ui/*` (Select, Combobox, DateInput, NumberInput, Tabs, Drawer, Toast, PageHeader, FilterBar, EmptyState, KpiCard, Chart).
- Modül CSS'i: 75 `*.module.css` + 4 genel CSS (toplam 79 `*.css`; sabit renk → token).
- Yapı: `src/shell/router.tsx` (rota bazlı `lazy`), `package.json` (onaylı bağımlılıklar; React yükseltmesi U-7 gereği canlıdan sonra, ayrı iş).
- Claude Code: `.claude/skills/*` (yeni), `.claude/rules/frontend-styles.md` (yeni); `AGENTS.md` en fazla 1 satır; `.claude/settings.json` değişmez.
- **Dokunulmayacaklar:** `shellState.ts`, yetki kapıları, decoder'lar, `pendingAttempt`, menü ağacı içeriği, backend, e2e kanıt sözleşmeleri.

#### 10. İlk prototip ne olmalı?
**Design Lab L1 (ayrı paket, sentetik veri, ~6–8 iş günü):**
1. **P1 — Enterprise Glass kabuk + 1.000 satırlık stok tablosu** (en büyük riski çözer: cam + yoğun veri + performans).
2. **P2 — Yönetici ana ekranı** (V25 görsel yönünde özgün kompozisyon + 12 gerçek-kaynaklı kartın sentetik hâli).
3. **P3 — Tema ve cam yoğunluğu karşılaştırması** (L0…L4 × Açık/Koyu/Bordo, kontrast ve FPS ölçümüyle).

#### 11. Tahmini geliştirme süresi ve maliyeti
Ön yüz toplamı **≈ 90–135 iş günü** (tek geliştirici + Claude; paralel şeritle 3–4 ay) + backend toplama portları **10–20 iş günü** (Codex). Para: önerilen yığın ücretsiz/açık lisanslı; CodeXR satın alınmayacak (U-6); ücretli kaynak ve abonelik yok. Döküm: `10` §3.

#### 12. Canlıya geçişi geciktirmeden neler yapılabilir?
- **Şimdi (ERP'ye dokunmadan):** bu paketin onayı; kurumsal renk/logo kaynağını belirlemek; Lab L1'i ayrı pakette kurmak (frontend şeridi canlı işleriyle çakışmıyorsa).
- **Zaten planlı ve aynı yönde:** UX-01…06, DS-04 HelpTip, MN-01, KLN-D124 menü sadeleştirme — sürer.
- **31 Aralık'a kadar yapılmamalı:** kabuk/tema/renk değişikliği (UAT 21–30 Aralık ekranları ve eğitim bugünkü görünümle).
- **18 Ocak sonrası (destek nöbeti bitince):** kod bölme, tema altyapısı (React 19.3 U-7 gereği canlıdan sonra ayrı iş; ön koşul değil), skills'in `.claude/` altına alınması; Şubat'tan itibaren Enterprise Glass kabuk.

### Öne çıkan riskler

1. **Paket boyutu:** tek parça 6,13 MB JS (gzip 1,52 MB). Ağır kütüphane eklemeden önce kod bölme şart.
2. **Uzak masaüstü / ince istemci:** canlı `backdrop-filter` GPU'suz RDP'de kaydırmayı kilitler → üretim/depo rollerinde varsayılan opak (L0), "bir kez örnekle" tekniği.
3. **Lisans:** CodeXR lisansı "design system"i yasaklı kategoride sayıyor; AI asistan kullanımı belirsiz.
4. **Liquid Glass kırılması** yalnız Chromium'da çalışır ve Safari'de özellik testi yanıltır → üretimde yok.
5. **Marka rengi** kesin değil (kod `#2a57e3`, belge `#0B6FE8`).

### Karar bekleyen konular

`10` §5'te 9 madde: araştırmanın onayı ve Lab L1 zamanı · ~~CodeXR satın alma + yazılı teyit~~ (U-6: satın alma yok) · kurumsal renk/logo (`OPEN-UI-BRAND-01` adayı) · asgari yığın (React 19.3: U-7 ile karara bağlandı — canlıdan sonra, ön koşul değil) · grafik kütüphanesi (U-5: yalnız Lab'de ECharts/visx karşılaştırması) · CSP politikası (`OPEN-UI-CSP-01` adayı) · sesli asistan (yeni karar) · skills'in `.claude/` altına alınması · backend toplama portları.

### Erişilemeyen kaynaklar

Topmate (Cloudflare bot denetimi), Instagram code.xr (giriş duvarı), Dribbble/Behance/Mobbin/Refero/Awwwards/Godly/Land-book ve çoğu tasarım sistemi sitesi (oturum ağ izin listesi; içerik arama özetiyle veya resmî GitHub kaynaklarından okundu). "xiaobima", "ShipRadar", "Systems that hold up", "We build systems, not just software" kaynakları belirlenemedi.

---

## Bölüm 01 — Mevcut GöymenERP ön yüz denetimi (Premium Glass açısından)

### 1. Kısa özet (Sinan için)

- Ön yüz **büyük ve çalışan** bir uygulama: 2.374 kaynak dosya, 20 modül klasörü, 75 CSS modülü (+ 4 genel CSS; toplam 79 `*.css`), 375 sunucu yetenek kimliği. Bunlar korunur; Premium Glass bunların **üstüne bir görsel katman** olarak gelir, yeniden yazım değildir.
- **İyi temel var:** `GOY-DS-001` token dosyası (`src/ui/tokens.css`), IBM Plex yazı tipi, WCAG kontrast testi (`tokenContrast.test.ts`), token koruma testi (`tokens.test.ts`), ortak `Button/Field/DataTable/StatusIndicator`, durum taksonomisi (`StateBlock`, `RemoteViewState`), komut paleti (Ctrl+K) ve AI paneli.
- **Asıl engel görsel borç:** CSS'te 1.184 sabit renk kullanımı; Ürün, Organizasyon, Muhasebe, Lojistik, Belgeler, AI, Arama ve Denetim CSS'i token'ı **hiç** kullanmıyor. Tema (koyu/bordo/cam) ancak renkler token'a bağlandıktan sonra tek yerden değişebilir.
- **Performans uyarısı:** üretim paketi tek parça **6,13 MB JS (gzip 1,52 MB)**; rota bazlı kod bölme yok. Ağır animasyon/3D/grafik kütüphanesi eklemeden önce bu çözülmelidir.
- **Takvim:** canlıya geçiş **kesin 1 Ocak 2027**, UAT 21–30 Aralık (`SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md` S59–S61). Bu yüzden Premium Glass'ın üretim koduna girişi canlı sonrası önerilir; o zamana kadar bağımsız Design Lab ve belgeler.

### 2. Teknoloji yığını (korunacak)

| Katman | Bugün | Kaynak |
|---|---|---|
| Çatı | React 19.2, TypeScript ~6.0, Vite 8.2 | `src/frontend/goymen-erp-web/package.json` |
| Yönlendirme | `react-router` 8.5.3 (`createBrowserRouter`) | `src/shell/router.tsx` |
| Sunucu durumu | `@tanstack/react-query` 5.102 | `src/shell/ShellProvider.tsx` |
| Uygulama durumu | reducer + context (CompanyContext çit/fence) | `src/shell/shellState.ts`, `shellContext.ts` |
| Stil | CSS Modules + `--goy-ds-*` custom property; Tailwind **yok**; bileşen kütüphanesi **yok** | ADR-013, `src/ui/tokens.css` |
| Grafik | **Yok** (grafik kütüphanesi ve SVG grafik bileşeni yok) | kaynak tarama |
| İkon | Satır içi SVG (`AppShell.tsx`, 2 dosya) | `src/shell/AppShell.tsx` |
| Test | Vitest 4 + Testing Library + jsdom; ayrı Playwright 1.62 e2e kabul paketleri | `tests/e2e/**` |
| Lint | oxlint | `package.json` |
| Sunum | nginx (statik + `/api` proxy). **CSP başlığı yok.** | `src/frontend/goymen-erp-web/nginx.conf` |
| CI | `npm ci` → `npm audit --audit-level=high` → lint → build → parçalı test | `.github/workflows/ci.yml:547-640` |

### 3. Tasarım sistemi bugün

#### 3.1 Token'lar (`src/ui/tokens.css`)

~45 değişken; yüzey, metin, vurgu (`#2a57e3`), semantik tonlar, IBM Plex yazı ailesi, 11,5–14 px yazı boyları, 4 px aralık ızgarası, 4/6/8 px köşe, 28/32 px kontrol yüksekliği, tek gölge. Dosyanın bilinçli ilkesi: **"A token changes nothing until a component reads it."** — yalnız `:root` üzerinde değişken, öğe stili yok.

Koruma testleri (Premium Glass bunlara uymak zorunda):

- `src/ui/tokens.test.ts` — tek `:root` kuralı, `@media/@layer/@supports` **yasak**, yalnız `--goy-ds-*`, `url()` yok; `index.css` yalnız iki import + iki kural içerebilir.
- `src/ui/tokenContrast.test.ts` — metin çiftleri 4,5:1, odak göstergesi 3:1 (WCAG 2.2 1.4.3 / 1.4.11).
- `src/ui/listFormAudit.ts` + `listFormAuditBaseline.ts` — yalnız küçülebilen statik denetim (ör. adsız tablo, `scope`'suz başlık).

**Sonuç:** Tema/cam katmanı bugünkü `tokens.css`'e `@media (prefers-color-scheme)` veya `[data-theme]` eklenerek yapılamaz; test bunu bilinçli olarak engelliyor. Doğru yol: **ayrı tema dosyaları** (`src/ui/themes/*.css`) ve bunlar için ayrı koruma testleri — DS sahibinin onayıyla (bkz. `05_TASARIM_SISTEMI.md` §4).

#### 3.2 Token benimseme ölçümü (bu oturumda, `src/**/*.css`)

| Modül | CSS dosyası | Sabit hex kullanımı | `--goy-ds-*` kullanımı | Premium Glass'a geçiş zorluğu |
|---|---:|---:|---:|---|
| sales | 8 | 34 | 364 | **Düşük** — büyük ölçüde token'lı |
| purchasing | 5 | 52 | 169 | Düşük–orta (Georgia/yeşil/krem istisnası, UX-05) |
| inventory | 5 | 29 | 146 | Düşük |
| cari | 17 | 286 | 145 | Orta |
| work | 1 | 31 | 85 | Düşük |
| finance | 3 | 13 | 44 | Düşük |
| settings | 1 | 0 | 35 | **Çok düşük** |
| identity | 2 | 25 | 36 | Düşük |
| reporting | 1 | 4 | 16 | Çok düşük |
| manufacturing | 5 | 104 | 12 | Orta–yüksek |
| shell | 4 | 42 | 13 (+ kendi `--shell-*` seti) | Orta — kabuk ilk hedef |
| product | 7 | 204 | **0** | Yüksek |
| organization | 8 | 193 | **0** | Yüksek |
| ui (ortak: `tokens.css`, `fonts.css`, `primitives`, `dataTable`) | 4 | 25 | 124 (token tanımları dahil) | — (token kaynağı) |
| accounting | 1 | 12 | **0** | Düşük (küçük) |
| logistics | 1 | 33 | **0** | Düşük–orta |
| documents | 1 | 34 | **0** | Düşük–orta |
| ai | 1 | 20 | **0** | Düşük–orta |
| search | 1 | 16 | **0** | Düşük |
| audit | 1 | 27 | **0** | Düşük |
| **Toplam** | **79** | **1.184** | **~1.195** | |

Ek bulgular (`docs/delivery/UX_MENU_FRONTEND_INCELEME_2026-12-08.md` §4.2 ile tutarlı): 321 yerli `<select>`, ~430 sınıfsız `<button>`, 275 `<table>` / 21 `DataTable`, 30 farklı yazı boyu, 15 farklı köşe yarıçapı, 22 yerel durum rozeti; Tooltip/Popover/Tabs/PageHeader/EmptyState/Combobox/Drawer bileşeni yok. Üç ayrı değişken ailesi yaşıyor: `--goy-ds-*`, `--shell-*`, `--color-*`/`--space-*`.

#### 3.3 Hareket ve erişilebilirlik

- `prefers-reduced-motion` yalnız 3 CSS dosyasında (`AppShell`, `CommandPalette`, `SwitchConfirmDialog`). `@keyframes`/`transition`/`backdrop-filter` toplam 6 satır: bugün uygulama **neredeyse hareketsiz ve opak**.
- 36 `@media` kuralı; mobil kabuk menü düğmesine dönüşüyor (ekran görüntüsü 90).
- Erişilebilirlik borcu (baseline): adsız tablo 42, `scope`'suz başlık 79, iç içe `main` 34.

### 4. Ekran görüntüsü kanıtı

Sentetik API yanıtlarıyla (yalnız tarayıcıda `route.fulfill`; şirket "Sentetik Demo Metal A.Ş.", bütün yetenekler açık, modül uçları 503) 1440×900 ve 390×844'te 13 görüntü alındı. **Depoya konmadı** (yalnız oturum çalışma alanında). Gözlemler:

| Ekran | Gözlem |
|---|---|
| Ana sayfa (`/`) | Koyu lacivert 240 px menü, beyaz araç çubuğu, düz metin başlıklar ("Ortak kabuk hazır", "Sahte gösterge yok" — UX-02 geliştirici dili), kart yok, KPI yok. D-01 aday referansından çok uzak. |
| Komut paleti | Çalışıyor; yetkili ekranlar + son ekranlar. Cam yüzey için doğal aday (kısa ömürlü, üst katman). |
| Stok pozisyonu | Arama + "Tüm filtreler"/"Sütunlar" var; başlık altında yapışık bağlantılar (UX-06). Yoğun tablo ekranı — **cam uygulanmamalı, yalnız kabuk**. |
| Satın alma talepleri | Georgia tırnaklı başlık, `P-01` ekran kodu, yeşil düğme (UX-05). |
| Mobil ana sayfa | Menü düğmesi + şirket seçici + arama; araç çubuğu üç satıra taşıyor. Mobil yönetim paneli ayrı tasarım ister. |

Hata/servis yok durumları (`StateBlock`) tutarlı ve dürüst; Premium Glass bunları **görsel olarak** iyileştirir, metin/taksonomi korunur.

### 5. Yeniden kullan / iyileştir / dokunma

| Sınıf | Parçalar | Gerekçe |
|---|---|---|
| **Aynen yeniden kullan** | `shellState`/`contextFence` (CompanyContext çiti), `authBoundary`, `capabilities.ts` + `CapabilityRoute`, `navEntries.ts` (menü ve paletin tek kuralı), `uiState.ts` (`RemoteViewState`), modül API istemcileri ve katı decoder'lar, react-query kancaları, `listFormAudit` mekanizması, `tokenContrast` testi, IBM Plex | İş kuralı, yetki ve güvenlik taşıyorlar; görsel katmandan bağımsızlar. |
| **Görsel olarak iyileştir (davranışa dokunmadan)** | `AppShell.module.css` (menü, araç çubuğu), `CommandPalette.module.css`, `StateBlock.module.css`, `AiPanel.module.css`, `ui/primitives.module.css`, `dataTable.module.css`, `ShellHome.tsx` (KLN-D127 iş kartları) | Kabuk ve ortak bileşenler bütün ekranları etkiler: en yüksek görsel kazanç / en düşük iş riski. |
| **Önce token'a çek, sonra temala** | `product/`, `organization/`, `manufacturing/`, `cari/` CSS'i (~790 sabit hex) | Tema değişkeni okumayan CSS cama/koyu temaya geçemez. DS-01 ile aynı iş. |
| **Dokunma / risk** | `shellState.ts` reducer, yetki kapıları, `pendingAttempt` idempotency akışları, `*Contract.ts` decoder'ları, `navigation.ts` menü ağacı içeriği (KLN-D124 ayrı dilim), e2e kanıt sözleşmeleri (`tests/e2e/**` — viewport 1600, iz/ekran görüntüsü kapalı) | Görsel bir değişikliğin bunları kırması canlı açılışı riske atar. Seçici/sınıf adı değişikliği e2e'yi kırabilir: role/label tabanlı seçicilere dokunulmaz. |

### 6. Mimari riskler ve ön koşullar

1. **Paket boyutu (P1):** tek 6,13 MB JS. Rota bazlı `lazy()` bölme olmadan grafik/animasyon eklemek ilk açılışı daha da ağırlaştırır. Ön koşul iş: modül rotalarını `lazy` ile bölmek (davranış değişmez; CI build + test).
2. **Tema altyapısı (P1):** `tokens.test.ts` öğe stili/`@media` yasağı → tema dosyaları için yeni, ayrı koruma testi ve DS sahibi onayı.
3. **Sabit renk borcu (P1):** ~1.184 hex; temalar ancak bundan sonra tam çalışır. `listFormAudit` tarzı "yalnız küçülebilen" hex baseline önerilir (DS-01).
4. **CSP yok (P2):** WebGL/worker/inline-style kullanan kütüphane eklenirse ileride CSP sıkılaştırması zorlaşır. Kütüphane seçimi CSP dostu olmalı.
5. **E2E kanıt sözleşmeleri:** görsel değişiklik role/label seçicilerini korumalı; `tests/e2e` viewport'u 1600×900.
6. **Canlı takvimi:** 21–30 Aralık UAT ve 31 Aralık–3 Ocak geçiş penceresinde kabuk/tema değişikliği **yapılmamalı** (kullanıcı eğitimi ve UAT ekran görüntüleri bozulur).

### 7. Mevcut kararlarla ilişki

- **KLN-D124** (menü sadeleştirme, "+ Yeni", menü daraltma), **KLN-D127** (ana sayfada yetki filtreli gerçek sayılı rol iş kartları), **KLN-D128** (favoriler kalıcı) — Premium Glass kabuğu bunları **taşır**, değiştirmez.
- **ERP-000K §11 / KLN-D127** — sahte/mock KPI yasağı sürer: Data Intelligence yalnız sahip modülün okuma portundan sunucuda hesaplanan değeri gösterir.
- **DEC-DOC-010** — her şirketin logo/anteti kullanıcı tarafından sağlanır; kurumsal renk kesinleşmeden marka rengi kilitlenmez (`OPEN-*` adayı, bkz. `05_TASARIM_SISTEMI.md` §5).
- **S93/S96** — AI canlıda kapalı başlar; AI Command Center tasarımı yalnız Lab'da prototiplenir.
- `docs/ui/UI_DESIGN_SYSTEM.md` ve `UX_MENU…` raporundaki **DS-01…DS-11** işleri Premium Glass'ın doğal ön koşuludur; bu plan onları tekrar etmez, sıralar.

---

## Bölüm 02 — CodeXR (CodeXr UI) analizi, paketler ve lisans

> Canlı önizlemeler yalnız görüntülendi ve genel stil gözlemi yapıldı; lisans §4 yalnız görüntülemeye açıkça izin verir, ölçülen değerlerin yayımlanması gri alandır. Depo public'tir; satın alınan kod depoya girmez. CodeXR satın alınmayacak (U-6, 9 Aralık 2026).

### 1. Erişim

| Kaynak | Durum |
|---|---|
| codexrui.com (ana sayfa, `/components`, `/source-code`, `/membership`, `/license`, 8 ürün sayfası) | **Okundu** (kullanıcı ağ izni verdikten sonra). `/pricing` 404. |
| Canlı önizlemeler | Yalnız satıcının "Full preview" gömmesi içinde açılıyor; 13 V25 sayfası + 7 dashboard gezildi. |
| topmate.io (satış mağazası) | Ağ izinli ama Cloudflare bot denetimi (403) — **aşılmadı**. Fiyatlar [S], ~2 aya kadar eski. |
| Instagram code.xr | Erişilemedi (giriş duvarı). Bağlantılı tek mağaza Topmate. Dikkat: başka bir Topmate satıcısı da "Glassy Dashboard V30" adıyla ürün listeliyor. |

### 2. Katalog doğrulaması

| Bileşen | Bulundu | Önizlemede gözlenen | Paket |
|---|---|---|---|
| **Admin Dashboard V25 — Northwind** | ✓ [V] | Fotoğraflı oda arka planı üstünde tek **mekânsal cam pencere**, solda yüzen dikey ray, altta sayfa sekmeleri + "+" eylemi; 13 sayfa (Overview, Pipeline, Contacts, Tasks, Reports, Inbox, Automations, Calendar, Messages, Invoices, Team, Settings, Insights) | Source code 2.0 |
| Admin Dashboard V30 — Cove | ✓ | ‹değer yayımlanmadı› paneller, asimetrik yarıçaplarla kavisli tek pencere, Safari tarzı araç çubuğu, gerçek tablolar | 2.0 |
| Glassy Dashboard V31 — Refract | ✓ | **WebGL2**, tam ekran canvas katmanları, CSS `backdrop-filter` yok → kırılma shader ile | **Paket dışı** (tekil veya Membership) |
| Dashboard V60 — Claret | ✓ | Bordo buzlu cam, slot makinesi sayaçları, ⌘K paleti | **Paket dışı** |
| Dashboard V63 | ✓ | Açık, sıcak cam; odometre sayaçları, CSV dışa aktarma | 2.0 |
| Dashboard V64 — Spectra | ✓ | Cam **değil**, düz; çalışan koyu mod, renk paleti menüsü | 2.0 |
| Glassy Dashboard V58 | ✓ | Açık sıcak cam, ⌘K, geri al | 2.0 |
| AI Sidebar — Friday | ✓ | ⌘J ile sohbet; "Kaç fatura vadesi geçti?" → kısa, betikli bir sayı cümlesi — dış AI isteği yok, **cevaplar betikli** | 2.0 |
| Glassy V57, V42, V30, V24; Glassy CRM; AI Admin "Sage"; AI Dashboard v5/v2 | ✓ [V/S] | — | V57 ve AI v5 paket dışı |
| Glassy Sidebar (v5/v10/v20), Glassy Navigation Tabs (v5–v20), Glassy Navbar (+v2), Animated Apple Dock, Glassy Menu Navigation, Glassy Buttons | ✓ | — | çoğu 1.0/2.0; Sidebar v20 paket dışı |
| "Glassy Kit UI" | "Liquid Glass Kit" adıyla | — | — |
| "Glassy Login" | Glassy Login v2/v3 | — | — |
| Search / Loading | "Animated Search Bar", "Loading Screen" | — | — |

### 3. Admin Dashboard V25 — çalışma prensipleri

#### 3.1 Gözlenen [O] (tarayıcının hesapladığı stil; kod kopyalanmadı)

| Konu | Gözlem |
|---|---|
| Mekânsal cam pencere | Büyük yarıçaplı tek cam kap; kenardan boşluklu, sahnede "yüzüyor". |
| Buzlu görünümün kaynağı | Asıl buzlanma **arka plan fotoğrafı katmanının kendisine ‹değer yayımlanmadı›** uygulanmasından geliyor (her çerçevede `backdrop-filter` değil). → Fluent Mica'nın "bir kez örnekle" yaklaşımıyla aynı ilke; `05` §3.1 madde 3'te bu yüzden önerildi. |
| Yüzen ray (sidebar) | ‹değer yayımlanmadı› + ‹değer yayımlanmadı› dolgu + çift ince iç vurgu + ‹değer yayımlanmadı› gölge. |
| İç kartlar | `backdrop-filter` **yok**; düşük opaklıklı dolgu, büyük yarıçap (kesin değerler yayımlanmadı). → Göymen R3/R7 (kartlar blur'suz) ile aynı yön. |
| Grafikler | Tamamı SVG; DOM'da grafik kütüphanesi sınıf adı yok. Canvas yalnız canlı "reps online" panelinde. |
| Sayaçlar | Yüklemede kısa bir sayaç yuvarlanması (kesin süre/değer yayımlanmadı). |
| Sürükle-bırak | İşaretçiyle çalışıyor (Pipeline sütunları arasında kart taşınıyor). Klavye alternatifi gözlenmedi. |
| Global arama / komut paleti | ⌘K ve Ctrl+K **çalışmıyor**. "Ask Nova" kayıt araması: "Acme" → anlaşma, kişi, görev, fatura, toplantı; soru → "Nothing matches". |
| Tema | Birkaç renkli vurgu seçici (koyu/açık tema değil). |
| Tablolar | `<table>` değil, `div` ızgaraları (ekran okuyucu tablo semantiği yok). |
| Erişilebilirlik | Klavye odağında görünür beyaz kontur var; `prefers-reduced-motion` kısmen: döngüler duruyor, giriş animasyonları sürüyor. |
| Responsive (390 px) | Ray üstte simge çubuğuna dönüşüyor, kartlar tek kolon. |
| Veri | Tarayıcıda sahte veri; avatarlar `randomuser.me`'den, arka plan demo fotoğrafı. |

#### 3.2 Çıkarım [I]

V25 bir **görsel sunum bileşeni**dir: yetki, şirket bağlamı, sunucu durumları, katı decoder, idempotency, audit yok. ERP'ye "takılıp" çalışmaz; değeri **görsel dil, oran, katmanlama ve etkileşim fikirleri**ndedir. Metin taşıyan iç kartlar çok düşük opaklıklı beyaz dolgu kullanıyor — koyu, bulanık fotoğraf üstünde işliyor; ERP'nin değişken içeriği ve WCAG en kötü durum hesabıyla (`03` R11: ≥ ~%72) **aynen alınamaz**.

### 4. Teknoloji yığını

Ana sayfa "her şey TypeScript ve Tailwind" diyor [V]; satıcının kendi bağımlılık tablosu (package.json'lardan sayım) ise React 153, Vite 153, Framer Motion 64, Lucide 43, **Tailwind yalnız 4**, TypeScript listelenmemiş, sürüm yok [V]. V25 önizlemesinde Tailwind değişkeni gözlenmedi [O]. → Büyük olasılıkla **bağımsız Vite + React demo uygulamaları, çoğunlukla düz CSS** [I]. Göymen yığınıyla (React 19 + Vite + CSS) kavramsal uyum yüksek; ama React/Framer Motion sürümleri ve TypeScript durumu satın almadan önce satıcıya sorulmalı.

### 5. Satın alma seçenekleri

| | Source code 1.0 | **Source code 2.0** | Membership | Tekil bileşen |
|---|---|---|---|---|
| İçerik [V] | 75 bileşen | 71 bileşen (glassy dashboard'lar + şablonlar) | "153 bileşenin tamamı + her gün yeni" | Tek bileşen projesi |
| Fiyat | [S] ₹1.030 | [S] ₹1.300 | **Bilinmiyor** | [S] ₹30–230 (V25 ₹200, V31 ₹230, V60 ₹210) |
| Model | Tek seferlik, hesap gerekmez [V] | aynı | Süreli/yinelenen, koşullar bilinmiyor | tek seferlik [I] |
| Geçerlilik | [S] "Package validity: 6 months" | aynı | ? | bir üründe "Lifetime Access" |
| Güncelleme | Lisans §7: güncelleme de lisans kapsamında; teslim taahhüdü yok | aynı | günlük yeni | aynı |
| Destek | Belirtilmemiş; e-posta / Topmate mesajı | aynı | aynı | aynı |
| Koltuk | Şirket alımı: çalışanlar + yükleniciler (§2) | aynı | aynı | aynı |
| Proje sayısı | Sınırsız kendi/müşteri projesi | aynı | aynı | aynı |

**Hedef setin kapsanması [V]:** 2.0 → V25, V30, V58, V63, V64, AI Sidebar Friday. V31 ve V60 paket dışı. En ucuz [S] rota: 2.0 (₹1.300) + V31 (₹230) + V60 (₹210) ≈ **₹1.740** (≈ 20 ABD doları civarı; fiyatlar doğrulanmadı). "6 ay geçerlilik" büyük olasılıkla indirme penceresidir, lisans süresi değil (lisans süresiz) [I] — yazılı teyit gerekir.

### 6. Lisans analizi (https://codexrui.com/license, "Last updated December 7, 2026")

| Konu | Hüküm | Göymen için anlamı |
|---|---|---|
| Kapsam §1 | Tekil, 1.0/2.0 paketleri ve üyelik dahil (Topmate alımları da) [V] | — |
| Ticari / şirket içi §2–3 | Süresiz, münhasır olmayan lisans; şirket alımında çalışan + yükleniciler; sınırsız ticari "end product" (web app dahil) [V] | Şirket içi ERP web uygulaması "end product" tanımına uyar [I] |
| **Tasarım sistemi §4** | Yasak: ürünü "template, theme, starter kit, UI kit, component library, **design system** … whose buyers or users would get its source code or could build with it" içine koymak [V] | **Gri alan:** Göymen'in iç bileşen kütüphanesi (`src/ui`) ve bu tasarım sistemi açıkça adı geçen kategori. Depo public olduğu ve U-6 ile satın alma yapılmadığı için satın alınan kod `src/ui`'ye **hiçbir koşulda** konmaz; yazılı teyit bunu değiştirmez. |
| Herkese açık depo §4 | Yasak [V] | Repo **PUBLIC** — `gh api repos/sinangym/GoymenERP` → `visibility: public` [V, 9 Ara 2026]; `docs/ui/README.md`'deki Ağustos "private" notu eskidir. Satın alınan CodeXR kodu **hiçbir koşulda** bu depoya (Lab dahil) giremez. |
| **AI eğitimi §4** | Yasak: "train, fine-tune or test an AI or machine-learning model, or put it in a dataset" [V] | Claude Code ile kod okumak/düzenlemek eğitim veya model testi değildir [I]; ancak üçüncü taraf AI hizmetine göndermenin "share" sayılıp sayılmadığı belirsiz. §4: "Not sure… Ask us before you do it." → **Yazılı izin şart.** |
| Önizlemeler §4 | Görüntüleme dışında kullanım yasak; önizlemeden kopyalamak lisans vermez [V] | Bu çalışma görüntüledi ve genel stil gözlemi yaptı; ölçüm/ölçülen değerlerin yayımlanması açıkça izinli değildir (gri alan; `research/codexr.md` §6.2/§7 yalnız genel gözlem). |
| Atıf | Arayüzde kredi gerekmez; kaynak dosyalardaki telif bildirimleri silinmez [V] | — |
| Üçüncü taraf §6 | React/Vite/Tailwind vb. kendi lisansıyla; fotoğraflar demo içeriği, değiştirilmeli [V] | — |
| Hukuk §8–10 | İhlalde lisans kendiliğinden biter; "as is"; sorumluluk ödenen bedelle sınırlı; Hindistan hukuku/mahkemeleri [V] | Tek kişilik satıcı riski |

### 7. Cevaplar

**V25'in hangi parçalarını kullanabiliriz?**
Satın almadan: **yalnız tasarım fikirleri** (D sınıfı) — mekânsal tek pencere kompozisyonu, yüzen ray + alt sayfa sekmeleri + "+" eylemi, önceden bulanıklaştırılmış arka plan + blur'suz iç kartlar, büyük yarıçap ve çift iç vurgu çizgisi, gauge/sayaç ile KPI vurgusu, kayıt araması (Ask Nova). Bunlar Göymen token'larıyla **özgün** olarak yeniden çizilir. Kullanılmayacaklar: düşük opaklıklı metin kartları, `div` tablolar, klavyesiz sürükle-bırak, betikli AI, fotoğraf arka plan (ERP'de soyut gradyan).

**Hangi paketi almalı?**
**U-6 (9 Aralık 2026): paket alınmayacak.** Aşağıdaki metin yalnız karar ileride değişirse yeniden değerlendirme için kayıttır.
Amaç **referans incelemesi** ise: **Source code 2.0** (V25, V30, V58, V63, V64, Friday) + isteğe bağlı tekil **V60** (bordo tema referansı). **V31 alınmamalı** (WebGL, ERP'de kullanılmaz). Membership'e gerek yok (fiyat ve koşullar belirsiz). Satın almadan **önce** satıcıdan yazılı cevap: (1) iç ERP bileşen kütüphanesi/tasarım sisteminde kullanım, (2) depo dışı ekip içi inceleme (bu depo **public**; satın alınan kod depoya hiçbir koşulda girmez), (3) Claude Code gibi AI kodlama asistanlarının kodu okuması/düzenlemesi, (4) "6 ay geçerlilik"in anlamı, (5) TypeScript/Tailwind/React sürümleri.

**Ücretli paket gerçekten gerekli mi?**
**Hayır, zorunlu değil.** Gözlenen teknikler standart CSS (blur, saturate, yarı saydam dolgu, çok katmanlı gölge/iç vurgu) ve SVG grafiklerdir; açık kaynak yığınla (`08` §4) aynı kalite özgün olarak elde edilebilir. Paketin katkısı: kesin oranlar, mikro etkileşim zamanlamaları ve sayfa kompozisyonlarını kaynak koddan okuyabilmek. U-6 ile satın alma yapılmayacak; satın alınan kod public depoya hiçbir koşulda taşınamaz.

**Yalnız U-6 ileride değişirse değerlendirilecekler (bugün sınıf D, `08` ile aynı):** dock/ray etkileşim zamanlaması, sayaç eğrisi, gauge SVG yapısı, kart katman reçetesi — her biri satın alınan kaynak **kopyalanmadan**, yalnız genel prensipten Göymen token'larına, React Aria erişilebilirliğine ve `src/ui` desenine göre **özgün olarak yeniden yazılarak**; satın alınan kod veya türevi bu public depoya girmez; asla `div` tablo veya betikli AI olarak değil.

> **Güncelleme (9 Aralık 2026, Sinan — U-6):** CodeXR şimdilik satın alınmayacak; ücretli kaynak kopyalanmayacak; genel prensiplerle özgün Göymen bileşenleri yapılacak.

---

## Bölüm 03 — Global tasarım referans kütüphanesi

### 1. Erişim durumu (dürüst kayıt)

Bu oturumun ağ izin listesi kısıtlıdır. **Birinci elden okunan:** Apple HIG (Materials, Accessibility, visionOS Windows/Ornaments/Eyes), WWDC25 "Meet Liquid Glass" dökümü, Apple Liquid Glass geliştirici belgeleri; Microsoft Fluent Acrylic/Mica belge kaynakları (GitHub); IBM Carbon site kaynağı (tema, renk, hareket, tablo); Material 3 hareket token'ları (Flutter `motion.dart`); Siemens iX README; MDN tarayıcı uyumluluk verisi (8.1.12, 3 Aralık 2026) ve npm lisansları.

**Ağ tarafından engellenen (yalnız arama özetleri, "via search" işaretli):** learn.microsoft.com, m3.material.io, MDN sitesi, caniuse, web.dev, w3.org, nngroup.com, axesslab.com, carbondesignsystem.com, SAP, Atlassian, Ant Design, Vercel, Linear, Stripe, Codrops, Awwwards, Godly, Land-book, Dribbble, Behance, Mobbin, Refero. Galerilerin giriş duvarı test edilemedi; hiçbir galeri ekran görüntüsü incelenmedi.

**Belirlenemeyen:** "xiaobima", "ShipRadar", "Systems that hold up" ve "We build systems, not just software" ifadeleri — her biri için iki arama yapıldı, özgün proje/stüdyo bulunamadı (zayıf, doğrulanmamış eşleşme: Anika Labs). Videonun kendisi veya bağlantısı verilirse yeniden araştırılabilir.

### 2. Kurumsal cam kuralları (R1–R13, kaynak alıntılı)

| # | Kural | Kaynak | Göymen karşılığı |
|---|---|---|---|
| R1 | Cam gezinme/kontrol katmanıdır, içerik değil; tablo görünümü yanlış yer | Apple HIG Materials, WWDC25-219 | Tablo, form, KPI değeri, grafik alanı, belge önizlemesi **asla** cam değil |
| R2 | Cam geçici yüzeyler içindir; kalıcı bölme panelleri opak | Fluent Acrylic | Sabit menü renk tonlu opak; yalnız kayan overlay cam |
| R3 | Cam üstüne cam yok; yan yana cam paneller yok | WWDC25, Fluent | Yığılma yolunda tek blur |
| R4 | Az kullan, yalnız en önemli kontrollerde | Apple, NN/g | ≤ 3 görünür blur, ≤ ~%15 alan (`ASSUMPTION`) |
| R5 | Buzlu (regular) varsayılan; şeffaf (clear) yalnız medya üstünde | Apple | Clear cam yasak |
| R6 | Renk içerik katmanında; yalnız birincil eylem renklenir; cam üstünde vurgu renkli metin yok | WWDC25, Fluent | Kabuk nötr; marka rengi yalnız ana eylem + odak halkası |
| R7 | İçerik içinde yükseklik ton/opak katmanla, blur'la değil | Fluent Mica, Carbon, M3, Atlassian | `sunken/base/raised/overlay` yüzey ölçeği |
| R8 | Zorunlu opak yedek (şeffaflık kapalı, pil tasarrufu, zayıf donanım, yüksek kontrast) | Fluent, Apple | Uygulama içi "Saydamlığı azalt / Performans modu" + medya sorguları |
| R9 | Kaydırılan içerik üstünde kenar efekti, tam blur değil | Apple, Linear | Yapışkan başlıkta gradyan solma |
| R10 | Hareket varsayılan "üretken" (productive), nadiren "etkileyici"; azaltılmış hareket yolu | Carbon, M3, Apple | Carbon eğrileri motion token'ı; blur canlandırılmaz |
| R11 | Saydam üstünde kontrast en kötü arka plana göre | WebAIM, Axess Lab, Apple | Metin taşıyan cam ≥ ~%72 opak (hesap tablosu `research` §3 R11) |
| R12 | Yüzen kontrollerde hover/odak, içerikten dar ve görünür kalır | Apple visionOS Eyes/Ornaments | Toplu işlem çubuğu, dock |
| R13 | Endüstriyel ekran: gri taban, renk yalnız istisna | ISA-101 | Üretim/lojistik canlı panoları opak düşük doygunluk |

### 3. En uygulanabilir 15 referans

| # | Referans | Neden | Sınıf |
|---|---|---|---|
| 1 | Apple HIG Materials + WWDC25 "Meet Liquid Glass" | "Kontrollü Liquid Glass"ın çekirdek kuralları | B |
| 2 | Fluent Acrylic + Mica | Geçici yüzey kuralı, tam opak yedek listesi, "bir kez örnekle" tekniği | A/B |
| 3 | IBM Carbon (tema katmanları, hareket, tablo, veri görselleştirme) | Repo ile aynı yazı ailesi (IBM Plex); doğrudan taşınabilir değerler | A/B |
| 4 | SAP Fiori (Horizon, Overview Page kartları, Object/Dynamic Page, yoğunluk) | ERP'ye özgü sayfa kalıpları; kurumsal bento'nun atası | B |
| 5 | Siemens iX (MIT) | Endüstriyel tasarım sistemi, tam koyu tema; üretim/lojistiğe en yakın alan | B/C |
| 6 | Linear — "How we redesigned the Linear UI" | Üç tema değişkeniyle (LCH) premium kurumsal görünüm; 1.184 sabit rengi yeniden token'lamanın planı | B |
| 7 | Linear — iOS Liquid Glass uygulaması | Gerçek dünyada **kontrollü** Liquid Glass: kenar blur'u ve kontrast konturu var, kırılma yok | B |
| 8 | Atlassian yükseklik yüzeyleri | Dört seviyeli yüzey adlandırması | A |
| 9 | Vercel Geist materyalleri | Yüzey/yüzen katman ve yarıçap kademeleri | B |
| 10 | Material 3 hareket token'ları + tonal yüzeyler | Doğrulanmış süre/eğri ölçeği | A/B |
| 11 | ISA-101 HPHMI | Üretim panoları için renk disiplini | B |
| 12 | Palantir Blueprint | Yoğun masaüstü veri arayüzü desenleri | C |
| 13 | Josh Comeau backdrop-filter + web.dev | Standart, tarayıcılar arası buzlu cam tekniği | B |
| 14 | NN/g glassmorphism + Liquid Glass eleştirisi, WebAIM, Axess Lab | Kabul ölçütleri ve iOS 26'da başarısız olanların listesi | A |
| 15 | Ant Design Pro / ProComponents | Yoğun arka ofis etkileşim yapıları (sorgu formu + tablo + araç çubuğu) — kütüphane olarak değil | C |

Diğer sistemler (Material 3 bileşenleri, shadcn/ui, Radix, Base UI, Magic UI, Aceternity, React Bits, 21st.dev, Motion, GSAP, Three.js, Spline, LottieFiles) `08_YENIDEN_KULLANIM_MATRISI.md`'de sınıflandırıldı.

### 4. Tasarım anlayışlarının ERP'ye uygulanabilirliği

| Anlayış | ERP'de yeri | Not |
|---|---|---|
| Premium Enterprise | Bütün sistem | Sakin yüzey, net hiyerarşi, tutarlı token |
| Spatial UI | Yönetici ekranı, AI paneli | Yüzen pencere, dock, katman derinliği |
| Glassmorphism | Kabuk ve geçici yüzeyler | R1–R11 sınırları içinde |
| Liquid Glass | Dock/ana eylem (Lab), sunum | Kırılma yalnız Chromium → üretimde yok |
| Bento Grid | Yönetici ve analiz panoları | Opak/tonlu kartlar, tek arka plan |
| Data Intelligence | Analiz ekranları, iş kartları | Yalnız gerçek sunucu verisi (`07`) |
| Modern Minimalism, Editorial | Detay sayfaları, raporlar | Tipografi ölçeği, boşluk ritmi |
| Gradient Mesh | Ambient arka plan | Statik, önceden bulanıklaştırılmış |
| Luxury Corporate | Bordo tema | Marka kararına bağlı |
| Creative Cinematic, Kinetic Typography, Scrollytelling, 3D | Kurumsal tanıtım, giriş/marka açılışı | İş ekranlarında **yok** |
| Motion Design | Her yerde, amaçlı ve kısa | `05` §8 |

### 5. Kaçınılacak anti-desenler (özet)

İçerik katmanında cam; N adet blur'lu kart; düşük opaklıklı "Dribbble camı" (`rgba(255,255,255,.1)` + 20 px blur); cam üstünde vurgu/bağlantı metni; her şeyi renklendirmek; uzun kaydırılan tablo üstünde büyük `backdrop-filter`; blur yarıçapını canlandırmak; `@supports (backdrop-filter: url(#f))` testine güvenmek; üretimde SVG kırılma kütüphanesi; yalnız işletim sistemi erişilebilirlik ayarına güvenmek; içeriği örten yüzen cam; iş ekranında pazarlama idiomları; operasyon ekranında gökkuşağı KPI kutuları; aynı hiyerarşide yoğunluk karıştırmak; Apple Design Resources varlıklarını web ERP'de kullanmak (lisans Apple platformu maketleriyle sınırlı).

---

## Bölüm 04 — Anthropic Skills/Plugin araçları ve Göymen Skills planı

### 1. Sonuç

| Araç | Lisans | Karar önerisi | Gerekçe |
|---|---|---|---|
| **frontend-design** (skill; plugin sürümüyle bayt bayt aynı, 71 satır) | Apache-2.0 | **Ekle** — `.claude/skills/frontend-design/` altına değiştirilmeden, `LICENSE.txt` ve kaynak commit'i (`c82f95bc9d46`) ile | Kalite tabanı (responsive, görünür odak, azaltılmış hareket, kontrast), "AI şablonu" görünümü uyarıları, CSS özgüllük uyarısı, ekran görüntüsüyle öz-eleştiri. "Brief kazanır" kuralı sayesinde proje skill'ine tabi kılınabilir. |
| **skill-creator** | Apache-2.0 | **Kullan (kopyalama)** — oturumda zaten mevcut | Göymen skill'lerini yazmak ve tetikleme açıklamasını test etmek için. |
| **webapp-testing** | Apache-2.0 | **Sonra / uyarla** | Python Playwright kullanıyor; bulut konteynerinde yok. Node Playwright 1.63 + Chromium (`/opt/pw-browsers`) hazır ve `npx playwright` `.claude/settings.json`'da izinli → aynı "keşif → eylem" kalıbı Node ile `goymen-ui-quality` içinde. |
| Yerleşik `/code-review`, `/security-review`, `/simplify` | Claude Code yerleşik | **Kullan** | Kurulum gerekmez. |
| Playwright MCP | Apache-2.0 (Microsoft) | Sonra (ayrı karar) | README'si "güvenlik sınırı değildir" diyor; CLI + skill yolunu öneriyor. |
| web-artifacts-builder | Apache-2.0 | **Kullanma** | React 18 + Tailwind 3 + shadcn; repo'nun CSS token yaklaşımını bozar. |
| theme-factory | Apache-2.0 | Kullanma | Hazır paletler token sistemiyle yarışır. |
| brand-guidelines | Apache-2.0 | Kullanma (yalnız şablon fikri) | Anthropic'in kendi markası. |
| canvas-design, algorithmic-art | Apache-2.0 | Kullanma (ERP için) | Afiş/sanat çıktısı; Creative Cinematic sunumlarında ayrıca düşünülebilir. |
| mcp-builder | Apache-2.0 | Kullanma | Tasarım dışı; AI'ya ham SQL yasağı (AGENTS.md). |
| doc-coauthoring | **lisans dosyası yok** | Kopyalama | |
| `claude-security` plugin | **Proprietary** | Kopyalama | |

Önemli teknik bulgular:

- **Bulut oturumları:** `.claude/` altına commit edilen skill/rule/agent dosyaları klondan yüklenir. Repo `settings.json`'undaki marketplace'ler bulut oturumunda eklenmez; plugin'ler kullanıcı başına claude.ai'da etkinleştirilir. → **Sıfır kurulumlu tek yol `.claude/` altına dosya commit etmektir.**
- **AGENTS.md uyarısı:** Claude Code `AGENTS.md`'yi yalnız `CLAUDE.md`, `.claude/CLAUDE.md` veya `CLAUDE.local.md` **yoksa** okur. Repo'da `CLAUDE.md` yok; **eklenmemeli** (eklenirse ilk satırı `@AGENTS.md` olmalı). Kullanıcının "mevcut CLAUDE.md dosyalarını koru" isteği bu nedenle "AGENTS.md'yi koru" olarak uygulanır.
- `.claude/rules/*.md` gerçek bir özellik: yalnız `paths` frontmatter alanını okur; eşleşen dosya okunduğunda/düzenlendiğinde yüklenir.
- Skill sıkıştırmadan sonra yalnız **ilk ~5.000 token** korunur → öncelik ve kesin kurallar SKILL.md'nin başında olmalı. SKILL.md < 500 satır.
- İki farklı skill arasında yükleyicinin içerik önceliği yok; öncelik **ifadeyle** kurulur. frontend-design'ın kendi cümlesi: *"Where the brief pins down a visual direction, follow it exactly — the brief's own words always win."*

### 2. frontend-design ile Göymen kurallarının birleşimi

| Katman | Sahip olduğu | İçermemesi gereken |
|---|---|---|
| `docs/ui/UI_DESIGN_SYSTEM.md` (+ `tokens.css`) | Bağlayıcı tasarım sistemi: token değerleri ve kurallar (insan + tüm ajanlar için tek bağlayıcı kaynak) | Ajan talimatı |
| `docs/ui/premium-glass/**` | Araştırma, gerekçe, deneysel standart (bağlayıcı değil; U-3) | Ajan talimatı |
| `.claude/skills/goymen-premium-glass/` | Taslak brief (ayrı onaydan sonra; bağlayıcı kaynak `UI_DESIGN_SYSTEM.md`): öncelik, kesin kurallar, cam bütçesi, profil seçimi, kontrol listesine bağlantı | Token tablosu kopyası |
| `.claude/skills/frontend-design/` (değiştirilmemiş) | Genel süreç, kalite tabanı, öz-eleştiri | Projeye özgü değer |
| `.claude/rules/frontend-styles.md` (`paths` ile) | 5–10 mekanik kural (ham hex yok, token'dan oku, cam tabloda yok) | Uzun prosedür |
| `.claude/agents/design-reviewer.md` (isteğe bağlı) | Salt okuma görsel/a11y review; iki skill'i `skills:` ile önceden yükler | Düzenleme aracı |
| Test/lint | "Her zaman" geçerli kurallar (ham hex baseline'ı, kontrast) | — |

frontend-design'ın **"take aesthetic risk"** ilkesi yalnız kullanıcının onayladığı vitrin yüzeylerinde (yönetici ekranı, Creative Cinematic) geçerlidir; standart liste/form/detay ekranlarında Göymen brief'i kazanır. Bu, proje skill'inde açıkça yazılır.

### 3. Planlanan Göymen skill'leri (taslaklar `skills-taslak/` altında; etkin değil)

| Skill | Ne zaman tetiklenir | İçerik | Bağlantı verdiği kaynak |
|---|---|---|---|
| `goymen-premium-glass` | Her UI/CSS/düzen/renk/tipografi/hareket işi | Öncelik bildirimi, 12 kesin kural, profil ve cam seviyesi seçimi, bileşen tarifine yönlendirme | `05_TASARIM_SISTEMI.md`, `06_BILESEN_STANDARTLARI.md`, `src/ui/tokens.css` |
| `goymen-data-intelligence` | KPI, grafik, pano, rapor ekranı | KPI ekleme kontrol listesi (kaynak uç nokta, yetki, birim, `FormulaId`, drill-down, boş/yetkisiz durum), grafik türü seçimi, sahte veri yasağı | `07_DATA_INTELLIGENCE.md`, mevcut `dataviz` yaklaşımı |
| `goymen-ui-quality` | Görsel değişiklik sonrası, PR öncesi | Node Playwright ekran görüntüsü (1440/1024/390), axe taraması, klavye turu, azaltılmış hareket/şeffaflık kontrolü, performans ölçümü, kanıtın PR'a yazılması | `09_DESIGN_LAB_VE_KALITE.md`, mevcut `frontend-screen-states` skill'i |

Mevcut repo skill'leri (`frontend-screen-states` vb.) **korunur**; yeni skill'ler onlara bağlantı verir, tekrar etmez.

### 4. Önerilen dosya yerleşimi (onaydan sonra, ayrı governance PR'ı)

```
AGENTS.md                                    # bu PR'da değişmez; ileride 1 satırlık öneri ayrı governance kararıdır
docs/ui/UI_DESIGN_SYSTEM.md                  # bağlayıcı tasarım sistemi (değişmez; tokens.css ile)
docs/ui/premium-glass/**                     # araştırma + deneysel standart (bağlayıcı değil)
.claude/rules/frontend-styles.md             # paths: src/frontend/goymen-erp-web/src/**/*.{css,ts,tsx}
.claude/skills/goymen-premium-glass/SKILL.md
.claude/skills/goymen-data-intelligence/SKILL.md
.claude/skills/goymen-ui-quality/SKILL.md
.claude/skills/frontend-design/{SKILL.md,LICENSE.txt}   # değiştirilmemiş, upstream commit sabit
.claude/agents/design-reviewer.md            # isteğe bağlı
```

`.claude/settings.json` **değişmez** (plugin/hook etkinleştirmesi gerekmez) → Sinan'ın #1189 onayı gerekmez; yine de iki bağımsız review gerekir.

### 5. Amaç: model eğitimi değil

Skills ve kurallar yalnız oturum bağlamına okunan talimat/başvuru dosyalarıdır; hiçbir veri model eğitimine gönderilmez. Lisanslı üçüncü taraf kod (ör. CodeXR) bu dosyalara **kopyalanmaz** (bkz. `02_CODEXR_ANALIZI_VE_LISANS.md`).

---

## Bölüm 05 — Göymen Premium Glass & Data Intelligence Design System (taslak standart)

> Bağlayıcı tasarım sistemi `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css` olarak kalır; bu bölümdeki değerler deneysel standarttır (U-3) ve ancak Lab ölçümü + kullanıcı onayıyla ayrı UI kararına dönüşebilir.

### 1. Tasarım prensipleri

1. **Cam gezinme katmanıdır, içerik değil.** Menü, araç çubuğu, dock, komut paleti, açılır paneller ve modallar camdır; tablo, form ve rakam okunan yüzeyler opak ya da opağa yakındır. (Apple Liquid Glass ve Fluent Acrylic/Mica rehberleriyle aynı yön — `03` §3.)
2. **Veri önce gelir.** Her cam efekti okunabilirliği, işlem hızını ve klavye akışını bozmuyorsa vardır. Yoğun veri ekranında efekt bütçesi kabukla sınırlıdır.
3. **Derinlik anlam taşır.** Yükseklik (elevation) = etkileşim önceliği: arka plan < uygulama kabuğu < çalışma yüzeyi < yüzen kontroller < modal. Süs için katman eklenmez.
4. **Hareket açıklar.** Her animasyon "nereden geldi / nereye gitti / ne değişti" sorusunu cevaplar; 400 ms'yi aşmaz (sayaçlar hariç); `prefers-reduced-motion`'da anında ya da yalnız opaklık geçişine iner.
5. **Gerçek veri, dürüst durum.** Sahte KPI, örnek grafik veya "yakında" rakamı üretim ekranında yoktur (KLN-D127, ERP-000K §11). Boş/yetkisiz/eski veri durumları güzel ama açık söyler.
6. **Kademeli zenginleştirme.** Her cam/3D/refraction efektinin opak bir yedeği vardır; efekt kapalıyken ekran eksiksiz çalışır.
7. **Tek kaynak.** Renk, boşluk, yarıçap, gölge, blur, süre ve eğri yalnız token'dan okunur; modül CSS'inde ham değer yeni eklenmez.

### 2. Profiller (aynı sistemin kullanım biçimleri)

| Profil | Nerede | Cam seviyesi (§3) | Hareket | Not |
|---|---|---|---|---|
| **Spatial Premium Glass** | Yönetici ana ekranı (Admin Dashboard V25 *görsel* yönü), yönetim özetleri | L3 kabuk + L2 kartlar | Tam (sayaç, giriş stagger, grafik geçişi) | Ambient arka plan, yüzen menü ve alt dock bu profilde. |
| **Enterprise Glass** | Muhasebe, finans, satış, satın alma, sipariş, üretim, stok, sevkiyat ekranları | L2 kabuk, L0–L1 içerik | Azaltılmış (yalnız geri bildirim, çekmece/modal) | Tablolar opak; satır yüksekliği 36–40 px; klavye önce. |
| **Data Intelligence** | Finans/üretim/satış/satın alma/stok analizleri | L2 kabuk, L1 grafik kartları | Grafik geçişleri ≤ 300 ms | Grafik alanı opak; renk paleti §6.4. |
| **Dark Premium Glass** | Tema seçeneği (grafit/nötr) | Tüm seviyeler | Aynı | Kontrast her token çiftinde yeniden ölçülür. |
| **Burgundy Premium Glass** | Tema seçeneği (bordo/krem/sıcak nötr) | Tüm seviyeler | Aynı | Marka incelemesine kadar aday. |
| **AI Command Center** | Sağ AI paneli / tam ekran asistan | L3 | Dinleme/düşünme/konuşma durum animasyonları | AI canlıda kapalı başlar (S93/S96): yalnız Lab. Ses = yeni karar (§9). |
| **Creative Cinematic** | Kurumsal tanıtım, sunum, özel yönetim ekranı | L4 + kontrollü 3D | Sinematik | ERP iş ekranlarında **kullanılmaz**; ayrı paket/rota. |
| **Factory / Light** | Fabrika terminali, düşük donanım | L0 (opak) | Yalnız geri bildirim | Büyük dokunma hedefleri (≥ 44 px), yüksek kontrast. |

### 3. Cam yoğunluk seviyeleri

| Seviye | Ad | Teknik | Kullanım | Maliyet |
|---|---|---|---|---|
| **L0** | Solid Enterprise | Opak yüzey, 1 px kenar, hafif gölge | Tablolar, formlar, fabrika terminali, "cam kapalı" tercihi, `prefers-reduced-transparency`, `forced-colors` | Yok |
| **L1** | Soft Glass | Yüksek opaklıklı renk tonu (≈ %86–94) + 8–12 px blur | Kart ve grafik yüzeyleri; içerik okunur kalır | Düşük |
| **L2** | Premium Glass | Orta opaklık (≈ %74–82; metin taşıyan camda **en az %72**) + 12–20 px blur + doygunluk 140–170 % + iç vurgu çizgisi + kenar | Kabuk (menü, araç çubuğu), çekmece, popover, komut paleti | Orta |
| **L3** | Spatial Glass | L2 + yüzen yerleşim (kenardan boşluklu, büyük yarıçap), çok katmanlı gölge, ambient ışık yansıması | Yönetici ekranı kabuğu, alt dock, AI paneli | Orta–yüksek |
| **L4** | Liquid Glass | L3 + kenar kırılması (SVG `feDisplacementMap`), speküler vurgu, imleç/eğim tepkili ışık | **Üretim ERP ekranlarında önerilmez.** Yalnız Lab ve Creative Cinematic; en fazla 1–2 dekoratif öğe | Yüksek; kırılma yalnız Chromium'da çalışır, Safari `@supports` testine "var" deyip hiçbir şey çizmez |

Kurallar:

- Bir ekranda **aynı anda en fazla 3 blur katmanı** görünür (ör. menü + araç çubuğu + açık popover). Cam üstüne cam yığılmaz; modal açılınca arkadaki cam katmanların blur'u ek maliyet doğurmasın diye perde (scrim) opaklaştırılır.
- **Tablo hücresine, satıra, form alanına blur uygulanmaz.** Tablo kapsayıcısı L0/L1'dir.
- Kaydırılan büyük alanlara `backdrop-filter` uygulanmaz; sabit (sticky/fixed) kabuk öğelerine uygulanır.
- Animasyon sırasında `backdrop-filter` değeri değiştirilmez; yalnız `opacity`/`transform` canlandırılır.
- L4 kırılma efekti `@supports` ile güvenilir biçimde tespit edilemez (Safari yanlış pozitif verir); bu yüzden iş ekranlarında kullanılmaz. Kırılma asla içerik metninin üstünde değildir.
- **Uzak masaüstü / ince istemci:** GPU hızlandırması olmayan RDP oturumlarında `backdrop-filter` kaydırmada ciddi gecikme yapar (Firefox mühendislik bulguları, `03` §2). Üretim ve depo rolleri ile RDP kullanıcıları için varsayılan **L0** önerilir (yönetici ayarı).

#### 3.1 Platform rehberlerinden gelen sıkılaştırmalar (`03` §2, R1–R13)

1. **Tek yol kuralı:** bir yığılma yolunda (ör. araç çubuğu → açılan menü) **en fazla bir** blur katmanı. Cam araç çubuğundan açılan menü opak/yüksek opaklıklı yüzeydir (Apple "glass on glass", Fluent "layering acrylic").
2. **Kalıcı bölme panelleri opaktır:** sabitlenmiş (docked) sol menü Enterprise Glass'ta **renk tonlu opak** yüzeydir (Fluent Mica yaklaşımı); yalnız içeriğin **üstüne kayarak açıldığında** (daraltılmış/overlay mod, mobil) camdır.
3. **"Bir kez örnekle" tekniği (Mica):** Spatial profildeki ambient arka plan **önceden bulanıklaştırılmış statik bir görsel/gradyan** olarak çizilir; üstündeki yüzeyler `backdrop-filter` olmadan, yarı opak renk tonuyla aynı cam görünümünü verir. Canlı `backdrop-filter` yalnız hareketli içeriğin üstüne gelen küçük, geçici yüzeylerde (komut paleti, popover, toast) kullanılır. Bu, RDP/ince istemci ve düşük GPU için ana performans önlemidir.
4. **Bento kartları blur'lu değildir:** kart ızgarası paylaşılan tek arka plan üstünde `raised` opak/tonlu kartlardır (1 px iç vurgu çizgisi). Yüzey ölçeği her temada dört adım: `sunken` · `base` · `raised` · `overlay`; yalnız `overlay` cam olabilir (Atlassian/Carbon/M3).
5. **Kaydırılan tablo üstündeki yapışkan başlık:** tam blur yerine `mask-image`/gradyan solma veya yüksek opaklıklı düz yüzey (Apple "scroll edge effect").
6. **Ekran alanı bütçesi:** aynı anda görünür blur'lu yüzey ≤ 3 ve görünüm alanının ≤ ~%15'i (`ASSUMPTION-UI-GLASS-01 adayı`, Lab ölçümüne kadar).
7. **Üretim/lojistik canlı panoları:** ISA-101 yaklaşımı — gri/düşük doygunluklu opak tema, renk yalnız istisna/alarm için; cam ve gradyan yok.

### 4. Token mimarisi

#### 4.1 Katmanlar

```
Primitive (ham palet, yalnız tema dosyalarında)   → --goy-ref-blue-600: #2a57e3
Semantic  (bileşenlerin okuduğu, bugünkü --goy-ds-*) → --goy-ds-color-accent
Material  (yeni: cam/yüzey reçeteleri)             → --goy-ds-glass-l2-bg, --goy-ds-glass-l2-blur
Motion    (yeni)                                   → --goy-ds-duration-short, --goy-ds-ease-standard
```

Bileşenler yalnız **semantic + material + motion** okur. Tema değiştirmek = primitive→semantic eşlemesini değiştirmek.

#### 4.2 Bugünkü testlerle uyumlu yerleşim (öneri; DS sahibi onayı gerekir)

`src/ui/tokens.test.ts`, `tokens.css` içinde `@media`, `@supports`, ikinci seçici ve `url()` kullanımını yasaklıyor. Bu ilke korunur:

- `src/ui/tokens.css` — bugünkü açık tema değerleri + yeni material/motion token'larının **L0 (opak) varsayılanları**. Tek `:root` kuralı kalır.
- **Yeni** `src/ui/themes/glass.css` — `:root[data-goy-glass="soft|premium|spatial"]` seçicileriyle material token'larını cam değerlerine çevirir; `@supports (backdrop-filter: blur(1px))` ve `@media (prefers-reduced-transparency: reduce)`, `(prefers-contrast: more)`, `(forced-colors: active)` burada.
- **Yeni** `src/ui/themes/dark.css`, `burgundy.css` — `:root[data-goy-theme="dark|burgundy"]`.
- **Yeni** koruma testi `src/ui/themes.test.ts` — tema dosyaları yalnız `--goy-ds-*` değişkeni atar, öğe stili vermez; her temada `tokenContrast` çiftleri yeniden ölçülür (cam yüzeyde en kötü arka plan varsayımıyla, §7.2).
- `index.css` testine iki import eklenmesi (test güncellemesi, aynı PR'da).

#### 4.3 Önerilen yeni token'lar (L0 varsayılan → Premium Glass açık tema önerisi)

| Token | L0 (opak) | Premium Glass (açık) | Not |
|---|---|---|---|
| `--goy-ds-bg-canvas` | `#f6f7f9` | ambient gradyan (tema dosyasında) | Arka plan katmanı |
| `--goy-ds-glass-l1-bg` | `#ffffff` | `rgb(255 255 255 / 0.88)` | Kart |
| `--goy-ds-glass-l2-bg` | `#ffffff` | `rgb(255 255 255 / 0.78)` | Kabuk, popover (metin taşır → ≥ 0.72) |
| `--goy-ds-glass-l3-bg` | `#ffffff` | `rgb(255 255 255 / 0.72)` | Dock, yüzen pencere (daha güçlü blur, aynı okunurluk tabanı) |
| `--goy-ds-glass-scrim` | `rgb(20 25 32 / 0.40)` | `rgb(20 25 32 / 0.32)` | Modal perdesi |
| `--goy-ds-glass-blur-1/2/3` | `0px` | `8px / 14px / 20px` | `backdrop-filter: blur()`; 16 px üstü yalnız küçük sabit yüzeyde |
| `--goy-ds-glass-saturate` | `100%` | `160%` | |
| `--goy-ds-glass-border` | `var(--goy-ds-color-border)` | `rgb(255 255 255 / 0.55)` | Dış kenar |
| `--goy-ds-glass-highlight` | `none` | `inset 0 1px 0 rgb(255 255 255 / 0.65)` | Üst iç ışık çizgisi |
| `--goy-ds-shadow-2` | `0 2px 6px rgb(20 25 32 / .08)` | aynı | Kart |
| `--goy-ds-shadow-3` | `0 8px 24px rgb(20 25 32 / .10)` | `0 12px 32px rgb(16 24 48 / .14), 0 2px 6px rgb(16 24 48 / .06)` | Yüzen |
| `--goy-ds-shadow-4` | `0 16px 48px rgb(20 25 32 / .16)` | `0 24px 64px rgb(16 24 48 / .20)` | Modal |
| `--goy-ds-radius-lg / xl / 2xl` | `12 / 16 / 20px` | `14 / 20 / 28px` | Cam yüzey büyük yarıçap ister |
| `--goy-ds-noise-opacity` | `0` | `0.03` | Doku; görsel yalnız tema dosyasında |

Koyu tema önerisi (grafit): canvas `#0d1015`, L1 `rgb(22 27 34 / 0.88)`, L2 `rgb(22 27 34 / 0.78)` (beyaz metin için en kötü durumda ≥ 0.58, ikincil metin için 0.71–0.81 gerekir), kenar `rgb(255 255 255 / 0.10)`, vurgu çizgisi `inset 0 1px 0 rgb(255 255 255 / 0.08)`. Bordo önerisi: vurgu `#7a1f33` (metin üstünde `#ffffff` ≥ 4,5:1 hedefi), yüzey krem `#f7f1e8`, sıcak nötr metin `#2a1f1c`. **Hepsi `tokenContrast` benzeri testten geçmeden kabul edilmez.**

#### 4.4 Boşluk, ızgara, yarıçap

- 4 px ızgara korunur; eklenecek adımlar: `--goy-ds-space-5: 20px`, `--goy-ds-space-8: 32px`, `--goy-ds-space-10: 40px`, `--goy-ds-space-12: 48px`.
- Yönetici ekranı: 12 kolonlu bento ızgara, 16/20/24 px boşluk (yoğunluk ayarına göre). İş ekranı: içerik tam genişlik, form 2–3 kolon (UX raporu §4.3: sabit 560–960 px formlar geniş ekranda boşluk bırakıyor).
- Yoğunluk: **Kompakt** (satır 32 px, kontrol 28 px) / **Standart** (36–40 / 32) / **Rahat** (44 / 36). `[data-goy-density]` ile.

### 5. Renk sistemi

- **Cam üstünde vurgu rengi:** yalnız birincil eylem renklendirilir (Apple: "tint only the primary action"); vurgu renginde metin cam üstüne yazılmaz. Apple'ın "clear" cam varyantı (arkasında görsel/video ister) kullanılmaz, yalnız buzlu (frosted) varyant.
- **Marka:** Bugün kodda vurgu `#2a57e3`, belgede `#0B6FE8`, D-01 aday görselinde mavi "G" logosu. Şirket kimlik kılavuzu repoda yok; DEC-DOC-010 logo/anteti kullanıcının sağlamasını şart koşuyor. **Öneri:** `OPEN-UI-BRAND-01` — "kurumsal birincil renk ve logo kaynağı" — kesinleşene kadar `#2a57e3` korunur.
- **Semantik:** başarı/uyarı/tehlike/bilgi bugünkü token'lar; durum her zaman metin + ikon + renk.
- **Cam üstünde renk:** canlı renkler (vurgu, durum) cam yüzeyin üstünde opak "chip" içinde verilir; cam tonuna karışarak solmasın.
- **Ambient arka plan:** 2–3 yumuşak radyal gradyan (marka mavisi + soğuk mor/turkuaz; bordo temada sıcak ton), düşük doygunluk; içerik altında kontrastı düşürmeyecek şekilde. Varsayılan statik; isteğe bağlı 40–60 s yavaş kayma, `prefers-reduced-motion`'da kapalı.

### 6. Tipografi ve sayılar

- **IBM Plex Sans / Mono** korunur (OFL, yerel, Türkçe glifler tamam). Yeni yazı tipi eklenmez.
- Ölçek (DS-08 ile birleşik, 30 boyut → 8): `11.5 / 12.5 / 13.5 / 14 / 16 / 20 / 28 / 40 px`. 40 px yalnız KPI ana rakamı.
- Rakamlar: `font-variant-numeric: tabular-nums` (tablo, KPI, sayaç). Birim ayrı ve daha küçük (`1.840 t`, `12,8 M TL`); Türkçe biçim (`Intl.NumberFormat('tr-TR')`).
- Cam üstünde metin ağırlığı en az 500 (14 px altı) — ince yazı bulanık zeminde kaybolur.

#### 6.4 Grafik renkleri

- Kategorik palet 6–8 renk, renk körlüğü simülasyonunda ayırt edilebilir; açık ve koyu temada ayrı değerler; seriler ayrıca desen/etiketle ayrılabilir.
- Sıralı (sequential) ve iki yönlü (diverging: kâr/zarar, hedef sapması) paletler ayrı token: `--goy-ds-chart-cat-1…8`, `--goy-ds-chart-seq-*`, `--goy-ds-chart-div-neg/neutral/pos`.
- Grafik alanı L1/L0 yüzeyde; ızgara çizgileri `--goy-ds-color-border` %60.

### 7. Erişilebilirlik (WCAG 2.2 AA)

#### 7.1 Zorunlular

- Metin 4,5:1, büyük metin ve UI bileşen sınırı 3:1, odak göstergesi 3:1 ve en az 2 px (2.4.11/2.4.13 yönü).
- Klavye: her etkileşim Tab/Shift+Tab, Enter/Space, Esc; komut paleti Ctrl+K; dock ve menüde ok tuşları; odak tuzağı yalnız modal/çekmecede.
- `prefers-reduced-motion: reduce` → hareket yok/opaklık; sayaç son değeri doğrudan gösterir.
- `prefers-reduced-transparency: reduce` (yalnız Chrome/Edge'de çalışır; Firefox'ta ayar arkasında, Safari'de yok) ve **uygulama içi "Cam efekti: Kapalı / Hafif / Tam" tercihi** → L0. Tarayıcı desteğine güvenilmez; uygulama tercihi şarttır.
- `prefers-contrast: more` ve `forced-colors: active` → L0, kenarlar `CanvasText`/sistem renkleri.
- Dokunma hedefi ≥ 24×24 px (2.5.8), fabrika terminalinde ≥ 44 px.
- Grafiklerin metin alternatifi (özet cümle + "tablo olarak gör").

#### 7.2 Cam üstünde kontrast ölçümü

Saydam yüzeyin kontrastı arkasına göre değişir. Hesap (`research/design-references.md`): saf beyaz/siyah arka plan varsayımıyla, metin taşıyan cam renk tonu **en az ~%72 opak** olmalı. Kural: cam yüzey üzerindeki metin kontrastı, **arka plan katmanının en açık ve en koyu noktası** üzerine bindirilmiş cam renginin hesaplanan karışımına göre ölçülür (en kötü durum). Test: tema başına `glass-l*-bg` alfa karışımı × ambient gradyanın uç renkleri → `tokenContrast` çiftleri. Geçmeyen seviye o temada içerik yüzeyi olamaz.

### 8. Hareket standardı

| Token | Değer | Kullanım |
|---|---|---|
| `--goy-ds-duration-instant` | `80ms` | Hover rengi, basılı durum |
| `--goy-ds-duration-short` | `140ms` | Odak, küçük geçiş, tooltip |
| `--goy-ds-duration-medium` | `220ms` | Popover, sekme, menü daraltma |
| `--goy-ds-duration-long` | `320ms` | Çekmece, modal, sayfa geçişi |
| `--goy-ds-duration-counter` | `900ms` | KPI sayacı (yalnız ilk yükleme) |
| `--goy-ds-ease-standard` | `cubic-bezier(0.2, 0, 0.38, 0.9)` (Carbon *productive*) | Varsayılan — IBM Plex ile aynı aileden, iş ekranı odaklı |
| `--goy-ds-ease-enter` | `cubic-bezier(0, 0, 0.38, 0.9)` | Giriş |
| `--goy-ds-ease-exit` | `cubic-bezier(0.2, 0, 1, 0.9)` | Çıkış (girişten %20 kısa) |
| `--goy-ds-ease-expressive` | `cubic-bezier(0.4, 0.14, 0.3, 1)` | Yalnız yönetici ekranı/sunum |
| Yay (JS gerekirse) | stiffness 380, damping 32, mass 1 | Dock büyütme, paylaşımlı yerleşim |

| Animasyon | Amaç | Süre | Maliyet | Azaltılmış hareket |
|---|---|---|---|---|
| Sayfa geçişi | Bağlam değişimini göstermek | 220–320 ms, opaklık + 4–8 px kayma | Düşük (View Transitions / CSS) | Anında |
| Yay animasyonları | Dock/aktif gösterge doğallığı | ≤ 350 ms | Orta (JS) | Anında |
| Paylaşımlı yerleşim | Kart→detay sürekliliği | 320 ms | Orta | Opaklık |
| Kademeli giriş (stagger) | KPI/kart sırası | 30–40 ms aralık, toplam ≤ 400 ms | Düşük | Yok |
| Animasyonlu dock | Konum ve hedef geri bildirimi | 140–220 ms | Orta (transform) | Büyütme yok |
| Menü daraltma | Alan kazanımı | 220 ms (genişlik yerine transform/grid) | Düşük | Anında |
| Animasyonlu sayaç | Değerin geldiğini göstermek | 900 ms, yalnız ilk yükleme | Düşük | Son değer |
| Grafik geçişi | Filtre değişiminde süreklilik | 250–300 ms | Orta (kütüphane) | Anında |
| Hover/odak | Etkileşim geri bildirimi | 80–140 ms | Çok düşük | Aynı (renk değişimi hareket değildir) |
| İskelet (skeleton) | Yükleniyor algısı | 1,2–1,6 s nabız | Düşük | Statik gri |
| Modal/çekmece | Katman açılışı | 220–320 ms | Orta (blur'lu perde) | Opaklık |
| Sürükle-bırak | Yeniden sıralama | anlık + 200 ms yerleşme | Orta | Klavye alternatifi zorunlu |
| Ses dalga formu / AI dinliyor-düşünüyor-konuşuyor | Asistan durumu | Sürekli, düşük kare (≤ 30 fps) | Orta | Metin durum etiketi ("Dinliyor…") |

Kurallar: yalnız `transform` ve `opacity` canlandırılır (kompozitör); `width/height/top/left/filter/backdrop-filter` canlandırılmaz. Aynı anda en fazla bir "büyük" hareket. Kullanıcı yazarken arayüz hareket etmez.

### 9. Responsive davranış

| Aralık | Kabuk | Yönetici ekranı |
|---|---|---|
| ≥ 1600 px | Yüzen cam menü (L3) + araç çubuğu + isteğe bağlı sağ AI paneli | 12 kolon bento |
| 1280–1599 | Daraltılabilir menü | 12 kolon, kart birleşir |
| 1024–1279 | Simge menü (64–72 px) | 8 kolon |
| 768–1023 | Kaplama menü; alt dock isteğe bağlı | 2 kolon |
| < 768 | Alt dock (4–5 ana hedef) + "Diğer" sayfası; araç çubuğu tek satır | Tek kolon KPI kartları; tablolar kart görünümüne iner |

Mobil yönetim paneli ayrı tasarım akışıdır (salt okuma ağırlıklı, onay kartları, KPI). Blur mobilde en fazla L2.

### 10. Performans bütçesi

| Ölçü | Hedef | Bugün |
|---|---|---|
| İlk yükleme JS (gzip) | ≤ 350 KB kabuk + rota parçaları | **1,52 MB tek parça** |
| LCP (masaüstü, test sunucusu) | ≤ 2,0 s | ölçülmedi |
| INP | ≤ 200 ms | ölçülmedi |
| CLS | ≤ 0,05 | ölçülmedi |
| Kaydırma | 60 fps, uzun görev yok (1000 satırlık sanallaştırılmış tabloda) | ölçülmedi |
| Görünür blur katmanı | ≤ 3 | — |
| Animasyon kütüphanesi | ≤ 1 (CSS önce) | 0 |
| Grafik kütüphanesi | 1, rota bazlı tembel yükleme | 0 |

Düşük donanım otomatik algılaması yapılmaz (güvenilmez); bunun yerine kullanıcı tercihi + `prefers-reduced-*` + fabrika terminali için yönetici varsayılanı.

### 11. Kaçınılması gereken hatalar

1. Tablo/form arkasına hareketli veya renkli arka plan koymak.
2. Her karta blur — GPU taşması ve bulanık okuma.
3. Cam üstüne ince/gri küçük yazı.
4. Durumu yalnız renkle (yeşil/kırmızı) vermek.
5. Sahte KPI, "demo" grafik, örnek rakamın üretimde kalması.
6. Sürekli dönen/parlayan dekoratif öğeler; iş ekranında parallax.
7. Sayaç animasyonunu her yeniden render'da oynatmak.
8. Koyu temada saf siyah `#000` ve saf beyaz metin (titreme/halation).
9. 3D/WebGL'i ana iş akışına koymak.
10. Modül CSS'ine yeni ham hex eklemek; ikinci token ailesi kurmak.
11. Liquid Glass kırılmasını metin üstünde kullanmak.
12. Klavye alternatifi olmayan sürükle-bırak.

---

## Bölüm 06 — Bileşen standartları (Premium Glass)

### 1. Ortak durum modeli

Her etkileşimli bileşen yedi görsel durumu tanımlar. Değerler token'dan gelir (`05_TASARIM_SISTEMI.md` §4).

| Durum | Görsel kural | Erişilebilirlik |
|---|---|---|
| Normal | Profilin yüzeyi (cam veya opak) + 1 px kenar | — |
| Hover | Yüzey tonu +%4 / kenar `border-hover`; 80 ms | Yalnız işaretçi; bilgi taşımaz |
| Focus-visible | 2 px vurgu halkası + 2 px boşluk, ≥ 3:1; cam üstünde halka dışına ince opak kontur | `:focus-visible`; asla `outline: none` tek başına |
| Active/pressed | `surface-pressed`, `transform: scale(0.98)` (azaltılmış harekette yok) | `aria-pressed` / `aria-current` / `aria-selected` |
| Disabled | Opaklık değil, renk token'ı (`text-tertiary`, `surface-muted`) — cam üstünde opaklık okunurluğu öldürür | `disabled` veya `aria-disabled` + neden (HelpTip) |
| Loading | İskelet veya satır içi döner gösterge; düzen kayması yok; düğmede metin korunur | `aria-busy`, canlı bölge mesajı |
| Error | `danger` kenar + ikon + metin; alanın altında ilişkili mesaj | `aria-invalid`, `aria-describedby` |

### 2. Bileşen tablosu

| Bileşen | Bugün | Premium Glass hedefi | Cam seviyesi | İş türü |
|---|---|---|---|---|
| **Sidebar** | `AppShell.tsx` 240 px koyu lacivert, simge yalnız grup başlığında, daraltma yok | Sabitken renk tonlu opak (Mica); Spatial profilde önceden bulanıklaştırılmış arka plan üstünde yüzen görünüm (kenardan 12 px, `radius-2xl`); daraltılmış 72 px simge modu (KLN-D124); overlay modunda cam; aktif gösterge yay animasyonu; favoriler (KLN-D128) | L0+ton / overlay'de L2 | Görsel + daraltma (davranış kararı var) |
| **Header / araç çubuğu** | Beyaz şerit; şirket `<select>`, arama, Komutlar, AI | Cam şerit (kaydırılan içerik üstünde gradyan solma, büyük blur yok), şirket seçici combobox, "+ Yeni" (KLN-D124), bildirim, kullanıcı menüsü | L2 | Görsel + "+ Yeni" |
| **Floating dock** | Yok | Yönetici profili ve mobilde alt dock: 4–6 hedef, yetkiye göre; büyütme yalnız işaretçide; ok tuşu gezinmesi | L3 (isteğe bağlı L4 kenar) | Yeni |
| **Navigation / Tabs** | Tabs bileşeni yok (DS-05) | Cam altı çizgili sekmeler, kaydırılabilir; `role="tablist"` | L1 | Yeni (DS-05) |
| **Breadcrumb** | Yok | Kabukta, rota meta verisinden; son öğe `aria-current="page"` | — | Yeni |
| **Command palette** | `shell/commandPalette/*` çalışıyor (yetkili ekranlar, son ekranlar) | Cam modal, gruplu sonuç, kayıt numarasıyla açma (MN-08/MN-11 backend'e bağlı), klavye ipuçları | L3 | Görsel; davranış korunur |
| **Global search** | `search/GlobalSearchBox.tsx` + `/arama` | Palete bağlı tek giriş; sonuç türü rozetleri | L2 | Görsel |
| **KPI card** | Yok (`ExceptionHome` sayı gösteriyor) | Değer + birim + dönem + kaynak + güncelleme zamanı + drill-down; sayaç ilk yüklemede | L1 | Yeni (`goymen-data-intelligence`) |
| **Charts** | Yok | Tek kütüphane, tembel yükleme, token renkleri, tablo alternatifi | L1 kart / L0 çizim alanı | Yeni |
| **Data table** | `ui/DataTable.tsx` (21 kullanım) + 275 yerel `<table>` | Opak yüzey; yapışkan başlık; yoğunluk; sütun seçici; sanallaştırma (1000+ satır); satır hover; seçim ≠ açma | **L0** (kapsayıcı L1) | Genişlet (DS-07) |
| **Forms** | `ui/Field.tsx` (kontrolü biçimlemez) + 718 `<input>`, 321 `<select>` | `TextInput`, `Select`, `Combobox` (async), `NumberInput` (birimli), `DateInput`, `Textarea`, `Checkbox/Radio` (DS-02); alanlar opak | L0 | Yeni (DS-02) |
| **Filters** | "Tüm filtreler" düğmeleri yerel | `FilterBar` + cam çekmece; aktif filtre çipleri; kaydedilmiş görünüm | L1/L2 | Yeni (DS-03) |
| **Dropdown / menu** | Yerel | Popover; cam araç çubuğundan açılıyorsa opak (tek yol kuralı); tip-ahead, ok tuşları | L2 / L0 | Yeni |
| **Modal** | `SwitchConfirmDialog` (odak dönüşü var) | Cam kart + opak içerik; perde opaklaşır; odak tuzağı; Esc | L3 kabuk / L0 içerik | Genişlet |
| **Drawer** | Yok (DS-05) | Sağdan 360–480 px; detay/filtre/AI; odak yönetimi | L2 | Yeni |
| **Notifications / toast** | Yok | Sağ üst cam toast; `role="status"`; eylem sonucu metni ("Yayımlandı") | L2 | Yeni |
| **Tooltip / HelpTip** | `ui/HelpTip.tsx` var | Cam balon, 140 ms, klavye ile açılır, Esc | L2 | Görsel |
| **Date picker** | Yerel `<input type="date">` | Türkçe takvim, klavye ızgarası, `dd.MM.yyyy` | L2 popover | Yeni |
| **Empty state** | `StateBlock` metinleri | İkon + tek cümle + eylem düğmesi (UX-08); "boş ekran eyleme davettir" | L1 | Görsel |
| **Loading state** | `StateBlock` | Bileşen biçiminde iskelet | — | Görsel |
| **Error state** | `StateBlock` (503, 403, çatışma…) | Aynı taksonomi; ikon + açık neden + "Tekrar dene" | L1 | Görsel; metinler korunur |
| **Authentication** | `identity/*` giriş/parola | Ambient arka plan üstünde cam giriş kartı; parola yöneticisi uyumu; hata metinleri korunur | L3 | Görsel |
| **AI Sidebar** | `ai/AiPanel.tsx` 360 px beyaz panel | Cam panel; öneri kartı (amaç, kaynak, güven, etki, gereken yetki, fark); "AI kapalı" durumu | L3 | Görsel (AI canlıda kapalı) |
| **AI Chat** | AI panel içinde | Mesaj balonları, kaynak çipleri, araç çağrısı izi (`ExplainTrace`) | L1 | Görsel |
| **Voice assistant** | Yok | Dinliyor/düşünüyor/konuşuyor durumları, dalga formu, bas-konuş, metin dökümü | L3 | **Karar gerekir** (kişisel veri, mikrofon, sağlayıcı) |
| **Approval card** | İş kutusu listeleri | Kayıt özeti + fark + risk + gerekli yetki + Onayla/Reddet (gerekçe) — karar ekranları ve yetki kapıları aynen | L1 | Görsel |
| **Risk card** | Yok (kredi paneli hesap bazında) | Seviye (metin+ikon+renk), neden, kaynak, sonraki eylem | L1 | Yeni; veri kaynağına bağlı |

### 3. Uygulama sırası (canlı sonrası)

1. **Temel:** token genişletmesi + tema dosyaları + "Cam efekti" tercihi (yalnız kabuk okur).
2. **Kabuk:** Sidebar, Header, Command palette, Modal, Toast, HelpTip, StateBlock görünümü.
3. **Form/tablo çekirdeği:** DS-02 form kontrolleri, DataTable genişletmesi, FilterBar, Drawer, Tabs.
4. **Data Intelligence:** KPI card, chart kartları (yalnız `07`'deki VAR kaynaklarla), Approval/Risk card.
5. **Yönetici ekranı + dock** (Spatial profil).
6. **AI Command Center** (AI etkinleştirme kararından sonra).

Her adım ayrı PR; davranış testleri değişmeden geçmeli, yalnız görsel/sınıf değişir.

---

## Bölüm 07 — Data Intelligence: KPI kataloğu ve veri kaynağı denetimi

### 1. Kısa cevap: mevcut ERP verisi yeterli mi?

**Kısmen.** Data Intelligence vitrininin istediği KPI'ların yaklaşık **üçte biri bugün sunucuda hesaplanan bir uç noktadan** okunabilir (onaylar, açık sipariş tonajı, yaşlandırma, stok yaşlandırma, kritik stok, OTIF, satış kontrol merkezi, mizan). Ciro, brüt kâr, nakit akışı, bütçe, kur riski, hat/vardiya performansı, makine duruşu, ölü stok, satış hedefi, ülke/bölge, HRC fiyat trendi **yok** ya da yalnız tek kayıt düzeyinde var. Bunlar için önce **sunucu tarafı toplama (aggregate) okuma portu + `FormulaId`'li hesaplayıcı** gerekir (Codex şeridi, K3). Ekranda "varmış gibi" gösterilmez.

### 2. Bağlayıcı kurallar (özet)

| Kural | Kaynak |
|---|---|
| Sunucu kaynağı/formülü/yetkisi olmayan sayı veya rozet gösterilmez; KPI dekoratif değildir. | `docs/features/ERP-000K_SHELL_CONTRACT_v1.md:349-356` |
| Sahte/mock KPI yasağı sürer. | KLN-D127 (`SINAN_KARARLARI_2026-12-08_ACILIS_HAZIRLIK_EK2.md:30-33`), ERP-000K §11 |
| Ana sayfada **rol bazlı iş kartları gerçek, yetki filtreli sayılarla**; sayı sunucuda, sahip modülün okuma portundan; istemci tahmini yok. İş kartı sayısı EK-26 KPI'ı değildir. | KLN-D127 (`SINAN_KARARLARI_2026-12-08_ACILIS_HAZIRLIK_EK2.md:143`) |
| v1 KPI listesi: D-01 günlük sevk tonajı, D-03 açık sipariş tonajı, D-04 kantar istisna oranı, PR-01 hat verimliliği + kütle dengesi sapması, F-01 vadesi geçmiş alacak (SRC), M-01 bekleyen/hatalı kayıt (SRC). **Aktivasyon yok**; her KPI `FormulaId` ile hesaplayıcıda. | EK-26 / No 124 (`SINAN_KARARLARI_2026-10-21.md:216`) |
| Her KPI işlem zincirine iner (drill-down); özet şeridi 3–6 karar KPI'ı. | `GOYMEN_ERP_MASTER_RAPOR_V3.md:65,140,256` |
| Açık sipariş: toleransta eksik sevk açık sayılmaz; müşteri kabulü bekleyen ayrı gösterilir. | SAT-D130, SAT-D137 |
| Sayfalı listeleri tarayıcıda toplayıp KPI yapmak = istemci tahmini → **yasak**. | KLN-D127 yorumu |

### 3. KPI kataloğu

Durum: **VAR** = sunucu hesaplı uç nokta · **KISMİ** = kayıt/sayfa düzeyinde var, şirket toplamı yok · **SPEC** = kararla tanımlı, uç nokta yok · **YOK**.

#### 3.1 Yönetim

| KPI | Durum | Kaynak (rota) | Yetki | Birim | Güncelleme | Drill-down |
|---|---|---|---|---|---|---|
| Bekleyen / geciken / sahipsiz onay, geciken görev | **VAR** | `GET /api/v1/work/exception-home` (`knownCount`, `hasMore`) | her kaynağın onay yetkisi; `Work:ExceptionHome` seçeneği | adet | sayfa girişinde (`staleTime 0`) | Onaylarım / iş kutusu |
| Sabah özeti sayıları | **VAR** | `GET /api/v1/work/morning-summary` (`Counts[{kind,count}]`, 204 = özet yok) | kaynak yetkileri | adet | günlük | ilgili kuyruk |
| Açık sipariş tonajı (EK-26 D-03) | **VAR** (gruplu) | `GET /api/v1/sales/reports/open-orders` | `sales.reports.read` | t / kg | istek anında | sipariş satırı |
| Satış istisnaları (faturalanmamış sevk vb.) | **VAR** | `GET /api/v1/sales/control-center` | satış izinleri | adet, yaş (gün) | istek anında | belge |
| Ciro / satış tutarı | KISMİ | `GET /api/v1/sales/invoices` (liste), dışa aktarım | `sales.invoices.read` | TL / döviz | — | fatura |
| Brüt kâr | **YOK** (satır açıklaması var) | `…/lines/{lineId}/margin-explanation` | `sales.orders.margin.read` (yalnız GM/Admin) | TL | — | — |
| Tahsilat / ödeme | KISMİ | `GET /api/v1/finance/manual-receipts`, `/manual-bank-payments` (liste) | finans okuma | TL | — | belge |
| Banka bakiyesi | KISMİ (HTTP yok) | `IFinanceTreasuryBalanceReadV1` yalnız AI aracında | `finance.treasury-balance.read` | TL / döviz | — | hesap |
| Vadesi geçen alacak (EK-26 F-01) | KISMİ | `GET /api/v1/reporting/reports/party-aging?direction=receivable` | `finance.open-items.read` + `.amount.read` | TL / döviz | istek anında | cari |
| Günlük sevk tonajı (EK-26 D-01) | SPEC | — (sevk listeleri var, tarih toplamı yok) | — | t | — | irsaliye |
| Üretim tonajı | KISMİ | `GET /api/v1/manufacturing/orders` (emir bazında) | `manufacturing.orders.read` | kg | — | emir |
| Stok değeri | KISMİ | ortalama maliyet portu; şirket toplamı yok | `inventory.average-cost.read` | TL | — | etiket |

#### 3.2 Finans

| KPI | Durum | Kaynak | Not |
|---|---|---|---|
| Alacak/borç yaşlandırma (notDue, 0-30, 31-60, 61-90, 90+, bilinmiyor) | **VAR** | `GET /api/v1/reporting/reports/party-aging?asOf&direction=receivable\|payable` | Satır = cari × para birimi; şirket toplamı sunucuda yok |
| Cari risk / kredi limiti / teminat kullanımı | **VAR** (hesap bazında) | `GET /api/v1/finance/party-credit-panel/parties/{p}/accounts/{a}`, `/finance/credit-limits`, `/finance/customer-instruments/risk` | Portföy özeti yok |
| Cari bakiyeleri | **VAR** (liste) | `GET /api/v1/finance/party-accounts`, `/party-balance`, `/party-ledger` | |
| Muhasebe kayıt istisnaları (EK-26 M-01) | KISMİ | `GET /api/v1/accounting/posting-queues` | Finance STOP kapsamında |
| Mizan | **VAR** | `GET /api/v1/accounting/trial-balance` | |
| Kurlar | **VAR** | `GET /api/v1/settings/exchange-rates` | Kur **riski** yok |
| Nakit akışı, ödeme takvimi, bütçe-gerçekleşen, finansman maliyeti, işletme sermayesi, kur riski | **YOK** | — | Yeni okuma portu + karar |

#### 3.3 Üretim

| KPI | Durum | Kaynak | Not |
|---|---|---|---|
| Hat verimliliği + kütle dengesi (EK-26 PR-01) | KISMİ | `GET /api/v1/manufacturing/orders/{id}/mass-balance` (+`/explanation`) | Emir bazında; hat/vardiya toplamı ve `FormulaId` yok |
| Girdiden fazla çıktı kapanışları | **VAR** | `GET /api/v1/manufacturing/reports/output-above-input-closures` | |
| Üretim maliyeti | KISMİ | `…/orders/{id}/production-cost`, `-usd`, `/cost-trace` | Emir bazında |
| Fire/hurda | KISMİ | `GET /api/v1/manufacturing/scrap-prices`; etiket bazlı hurda | Oran yok |
| Kapasite | KISMİ | `GET /api/v1/settings/work-center-capacities`, plan kuyruğu | Kullanım oranı yok |
| Makine duruşu, vardiya performansı | **YOK** | — | Duruş modeli kodda yok |
| Termin performansı | KISMİ | satış OTIF var; üretim OTIF yok | |

#### 3.4 Stok

| KPI | Durum | Kaynak | Not |
|---|---|---|---|
| Stok pozisyonu (hammadde/mamul, ürün/etiket/ebat filtreli) | KISMİ | `GET /api/v1/inventory/positions` | Sayfalı, toplam yok, değerleme yok |
| Kritik stok / tarihli eksik uyarısı | **VAR** | `GET /api/v1/inventory/shortage-warnings?onlyWarnings=true` | KLN-D42 (minimum stok yerine) |
| Stok yaşlandırma (kg, kova) | **VAR** (sayfa toplamı) | `GET /api/v1/reporting/reports/stock-aging?asOf` | `bucketKg:*` sayfa bazında |
| Eksi stok denemeleri | **VAR** | `GET /api/v1/inventory/negative-stock-attempts` | |
| Etiket izi / geri çağırma | **VAR** | `GET /api/v1/inventory/labels/{id}/trace`, `reporting/reports/recall` | |
| Stok değeri, devir hızı, ölü stok | **YOK** | — | 90+ yaş kovası geçici gösterge olabilir (karar gerekir) |

#### 3.5 Satış ve ihracat

| KPI | Durum | Kaynak |
|---|---|---|
| OTIF % | **VAR** (sayfa bazında) | `GET /api/v1/reporting/reports/otif?from&to` |
| Kaybedilen teklifler | **VAR** | `GET /api/v1/sales/reports/lost-opportunities` |
| Teklif sayıları | KISMİ | `GET /api/v1/sales/quotes` |
| Fiyat sapması | SPEC (`NoSource`) | `GET /api/v1/sales/reports/price-variance` |
| Müşteri/ürün/ülke/bölge kırılımı, satış hedefi, müşteri kârlılığı, ton başına kâr, ödeme performansı | **YOK** | Hedef ve ülke modeli kodda yok |

#### 3.6 Satın alma

| KPI | Durum | Kaynak |
|---|---|---|
| Alış siparişleri, tutarlar, kur | KISMİ | `GET /api/v1/purchasing/orders`, `/{id}/totals`, `/{id}/exchange-rate` |
| Alış faturaları | KISMİ | `GET /api/v1/purchasing/invoices` |
| Hammadde ihtiyacı / gelecek arz | KISMİ | shortage-warnings (satın alma arz tarihleri), `/purchasing/requests` |
| HRC alış fiyat trendi, tedarikçi karşılaştırması, teslimat gecikmesi | **YOK** | Fiyat geçmişi modeli yok |

#### 3.7 Raporlama modülü

Kapalı katalog: `stock-aging`, `otif`, `recall`, `intercompany`, `party-aging` (`ReportingCatalogV1.cs:55-146`); CSV/XLSX dışa aktarım; denetçi paketi (mizan dahil). Genel analitik/toplama uç noktası yok; `summary` dizileri sayfa bazındadır.

### 4. Bugün kurulabilecek ilk Data Intelligence kartları (gerçek veri)

1. Onay/görev istisnaları — `work/exception-home` (KLN-D127 iş kartının doğal kaynağı)
2. Sabah özeti — `work/morning-summary`
3. Açık sipariş tonajı (müşteri × ürün) — `sales/reports/open-orders`
4. Müşteri kabulü bekleyen miktar — aynı uç nokta
5. Satış kontrol merkezi istisnaları (önem derecesine göre) — `sales/control-center`
6. Alacak yaşlandırma kovaları — `reporting/reports/party-aging` (cari bazında tablo; şirket toplamı için sunucu toplamı gerekir)
7. Borç yaşlandırma — aynı, `direction=payable`
8. Stok yaşlandırma (kg) — `reporting/reports/stock-aging`
9. Kritik stok listesi — `inventory/shortage-warnings`
10. OTIF — `reporting/reports/otif` (dönem toplamı için sunucu toplamı gerekir)
11. Kaybedilen teklif nedenleri — `sales/reports/lost-opportunities`
12. Kayıt istisnaları (M-01, Finance STOP) — `accounting/posting-queues`

**Uyarı:** 6, 8 ve 10'da "şirket geneli tek rakam" göstermek için sunucu tarafı toplam gerekir; bugün yalnız sayfa/satır gösterilebilir. Bu kartlar ilk aşamada **tablo + mini dağılım** olarak tasarlanır, büyük tek rakam olarak değil.

### 5. Backend'den istenecek toplama portları (Codex şeridi, her biri ayrı karar/K3)

| Öncelik | Port | Neden |
|---|---|---|
| P1 | Günlük sevk tonajı (EK-26 D-01) — `FormulaId` | Yönetici ekranının birinci KPI'ı; kararı var, uç noktası yok |
| P1 | Açık sipariş tonajı **şirket toplamı** (D-03) | Bugün yalnız gruplu |
| P1 | Vadesi geçen alacak **şirket toplamı** (F-01) | Finance STOP kalkınca |
| P2 | Hat verimliliği / kütle dengesi toplamı (PR-01) | Üretim panosu |
| P2 | Banka/kasa bakiyesi HTTP okuması | Bugün yalnız AI aracında |
| P2 | Kantar istisna oranı (D-04) | Operasyon nabzı |
| P3 | Ciro/brüt kâr dönem toplamı, ton başına kâr | Margin yetkisi dar (GM/Admin) |
| P3 | HRC fiyat geçmişi / tedarikçi karşılaştırması | Fiyat geçmişi modeli yok |
| P3 | Nakit akışı / ödeme takvimi | Yeni model |

### 6. Görselleştirme kuralları

- Her kartta: başlık, değer + birim, karşılaştırma bağlamı (dönem), kaynak ve "son güncelleme" zamanı, drill-down bağlantısı, yetkisiz/boş/eski durum.
- Para ve miktar ayrı kartlar; para birimleri dönüştürülmeden toplanmaz (kaybedilen teklif kendi para biriminde).
- Grafik türü veri şekline göre: zaman serisi → çizgi/alan; kova dağılımı → yığılmış yatay çubuk; karşılaştırma → çubuk; oran → tek değer + hedef çizgisi (hedef kararı yoksa çizgi yok).
- Her grafiğin "tablo olarak gör" alternatifi ve özet cümlesi vardır.
- Grafik kütüphanesi rota bazlı tembel yüklenir (bkz. `08_YENIDEN_KULLANIM_MATRISI.md`).
- Design Lab'da yalnız **sentetik** veri kullanılır ve ekranda "Sentetik demo verisi" etiketi görünür.

---

## Bölüm 08 — Hazır çözüm ve yeniden kullanım matrisi (A–E)

Her benimsemede etkilenen dosyalar: `src/frontend/goymen-erp-web/package.json` + `package-lock.json` ve yeni `src/ui/*` sarmalayıcıları (`*.module.css` + `--goy-ds-*`). Modül ekranları sarmalayıcıyı kullanır, kütüphaneyi doğrudan değil.

### 1. Platform ve hareket

| Çözüm | Sürüm | Lisans / fiyat | Boyut | ERP uyumu | Süre | Fayda | Bakım | Sınıf | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|
| Modern CSS (custom property, `backdrop-filter`, `@supports`, `color-mix`, container query) | platform | — | 0 | Tam | — | Yüksek | Çok düşük | **A** | Cam katmanının tamamı CSS ile yapılabilir. |
| View Transitions API | platform (Chrome/Edge 111+, Safari 18+, Firefox 144+) | — | 0 | Yüksek | S | Yüksek | Çok düşük | **A** | Rota geçişleri. React `<ViewTransition>` için React 19.2.8 → 19.3.x yükseltmesi gerekir; U-7 gereği bu yükseltme canlıdan sonradır ve ön koşul değildir, o zamana kadar CSS + `document.startViewTransition` kullanılır (react-router 8.5 kendi `viewTransition` prop'unu kullanımdan kaldırıyor; ona yatırım yapılmaz). |
| Motion (`motion`) | 15.0.2 | MIT (Motion+ ücretli, gerekmez) | ~36 KB (`m` + LazyMotion) | Orta | S | Orta | Düşük | **A** (sınırlı) | Yalnız yay, paylaşımlı yerleşim, çıkış animasyonu, sürükle-sırala; rota bazlı yüklenir. CSP dostu (nonce). |
| GSAP + ScrollTrigger | 3.15.1 | Ücretsiz ama açık kaynak değil; Webflow lisansı, geri alınabilir | — | Düşük | S | Düşük | Orta | **E** | Motion ile çakışır; ERP'de scrollytelling yok. Creative Cinematic tanıtım sitesinde ayrıca değerlendirilebilir. |
| Lenis | 1.3.30 | MIT | — | Yok | — | Negatif | — | **E** | Yerel kaydırmayı ele geçirir; yoğun veri ve erişilebilirlik zarar görür. |
| lottie-web | 5.13.0 | MIT | — | Düşük | — | — | — | **E** | Bakımsız; tam sürüm `eval` kullanır. |
| dotLottie | 0.83 / 0.22 | MIT | ~14 KB + ~480 KB WASM | Düşük–orta | S–M | Düşük | Orta | **C** | Boş durum/başarı illüstrasyonu için; WASM kendi sunucumuzdan, CSP `wasm-unsafe-eval`. |
| Rive | 4.42 | Runtime MIT; editör ücretli | ~100 KB + ~970 KB WASM | Düşük | M | Düşük | Orta | **E** (D ilham) | Mikro etkileşim için çok ağır. |
| Three.js / React Three Fiber v9 | 0.187 / 9.8 | MIT | 130–244 KB+ | Çok düşük | L | Düşük | Yüksek | **E** | ERP iş akışında 3D ihtiyacı yok; yalnız ileride somut ihtiyaç (depo/raf görünümü) olursa. |
| WebGL / WebGPU / GLSL | platform | — | — | Çok düşük | — | — | — | **E** (şimdilik) | Cam için gerekmez; CSS yeterli. |
| Spline | 2.0.231 | `package.json`'da lisans yok; ücretsiz planda logo | ~1,1 MB | Yok | M | Düşük | Yüksek | **E** | CDN/telemetri, WASM, sıkı CSP ile uyumsuz. Yalnız sunum (Creative Cinematic) için D. |
| SVG filtreleri (`feDisplacementMap`) — Liquid Glass | platform (kırılma yalnız Chromium) | — | 0 | Düşük | M | Düşük–orta | Orta | **C** | L4 için 1–2 dekoratif öğede, özellik tespitiyle. |
| liquid-glass-react, @specy/liquid-glass | 1.1.1 / 1.12.1 | MIT | — / ~224 KB | Çok düşük | — | — | — | **E** | Haziran 2025'ten beri sürüm yok; Chromium'a özgü; ikincisi sayfayı html2canvas ile görüntüler. |

### 2. Bileşen temelleri

| Çözüm | Sürüm | Lisans | Boyut (Dialog+Popover+liste) | Sınıf | Gerekçe |
|---|---|---|---|---|---|
| **React Aria Components** (Adobe) | 1.23.0 | Apache-2.0 | ~64 KB | **B** (önerilen) | En güçlü erişilebilirlik; Combobox, DatePicker, NumberField, Table, Menu, Toast; Türkçe tarih/sayı/sıralama. `className` + `data-*` ile CSS Modules'a doğal oturur. DS-02 form kontrollerinin temeli. |
| Base UI | 1.9.0 | MIT | ~64 KB | **B** (yedek) | Çalışma zamanında `<style>` enjekte etmez (en temiz CSP); tarih/i18n daha zayıf. |
| Radix UI Primitives | 1.8.4 | MIT | ~36 KB | **B** (yalnız RAC reddedilirse) | Combobox ve DatePicker yok → ikinci kütüphane gerekir. |
| shadcn/ui | 4.24.1 | MIT | — | **D** | Tailwind v4 sınıflarıyla gelir; 75 CSS modülünü (+ 4 genel CSS) Tailwind'e taşımak hedef dışı. Desen referansı. |
| Tailwind CSS | 4.3.5 | MIT | — | **E** | Stil sistemini ikiye böler. |
| 21st.dev | site | yazar başına | — | **D** | Tailwind tabanlı galeri. |
| Magic UI | — | Ücretsiz kısım MIT; Pro ücretli | — | **D** | Pazarlama efektleri. |
| Aceternity UI | — | Ücretsiz + ücretli (All-Access $169–199) | — | **D** | Tailwind + motion; lisans doğrulanamadı. |
| React Bits | — | **MIT + Commons Clause** | — | **D** (kod kopyalama **E**) | Kaynak-erişimli, açık kaynak değil. |

### 3. Tablo, grafik, ikon

| Çözüm | Sürüm | Lisans / fiyat | Boyut | Sınıf | Gerekçe |
|---|---|---|---|---|---|
| **TanStack Table v9** | 9.3.1 | MIT | ~14 KB | **A/B** | Mevcut `src/ui/DataTable.tsx` arkasında `useErpTable` adaptörü; sıralama, filtre, sütun görünürlüğü/sabitleme. |
| **TanStack Virtual** | 3.14.33 | MIT | ~11 KB | **A** | 1.000+ satır; `aria-rowcount/rowindex` korunur. |
| AG Grid Community | 37.0.0 | MIT | 235–377 KB | **C** | İkinci tablo sistemi; tema CSS'i enjekte eder. |
| AG Grid Enterprise | 37.0.0 | Ticari, $999+/geliştirici | — | **E** (şimdilik) | Pivot/Excel gerekirse satın alma kararı. |
| **Apache ECharts 6** | 6.1.0 | Apache-2.0 | ~182–186 KB (çubuk+çizgi, kırpılmış) | **B** | Geniş grafik türü, büyük veri, `aria` açıklaması, renk dışı desen (decal); tek `src/ui/Chart` sarmalayıcısı token okur; tam sürüm `eval` içerir → kırpılmış import. |
| **visx 4** (+ d3-scale/shape) | 4.0.0 | MIT | ~23 KB | **B** | Tam token/CSS kontrolü, küçük; her grafik elle kurulur. |
| Recharts 3 | 3.11.3 | MIT | ~130 KB | **C** | İçinde Redux Toolkit; büyük veride zayıf; stil prop ile. |
| D3 (tamamı) | 7.9.2 | ISC | — | **B** (yalnız alt modüller) | `d3-dsv` `new Function` kullanır. |
| Nivo | 0.99.0 | MIT | — | **E** | Mayıs 2025'ten beri sürüm yok. |
| **lucide-react** | 1.89.0 | ISC | ~0,25 KB/ikon | **A** | `currentColor`, çizgi kalınlığı token'a uyar; mevcut satır içi SVG'lerin yerine. |

**Grafik kütüphanesi kararı (tek seçilecek):** ısı haritası, sankey, büyük zaman serisi, yakınlaştırma gerekiyorsa **ECharts**; yalnız çubuk/çizgi/alan/halka ve tam görsel kontrol isteniyorsa **visx**. Öneri: Data Intelligence kapsamı (yaşlandırma, trend, karşılaştırma, ileride HRC fiyat serisi) için **ECharts 6, rota bazlı tembel yükleme, SVG render**. Kesin seçim Lab P2'den sonra.

### 4. Önerilen asgari yığın

1. **Cam ve tema:** yalnız CSS (token + tema dosyaları). Kütüphane yok.
2. **Hareket:** CSS → View Transitions API (React 19.3 `<ViewTransition>` U-7 gereği canlıdan sonra, isteğe bağlı) → `motion` (`m`) yalnız yay/yerleşim/sıralama.
3. **Erişilebilir temeller:** React Aria Components, `src/ui/*` içinde sarılı.
4. **Tablo:** TanStack Table v9 + Virtual, `DataTable.tsx` arkasında.
5. **Grafik:** ECharts 6 (veya visx), tembel.
6. **İkon:** lucide-react.

Toplam: 6 çalışma zamanı bağımlılığı; kabuğun ilk yüklemesine ~90 KB gzip (grafik ve Motion rota parçalarında). **Ön koşul:** rota bazlı kod bölme (bugün tek 1,52 MB gzip parça). React 19.3 yükseltmesi U-7 gereği ön koşul değildir; canlıdan sonra ayrı iştir.

### 5. CodeXR ve Anthropic araçları

| Çözüm | Sınıf | Gerekçe |
|---|---|---|
| CodeXR Admin Dashboard V25 ve diğer dashboard'lar | **D** (U-6: satın alma yok; depo public olduğu için satın alınan kod depoya hiçbir koşulda girmez — yalnız genel prensip) | Ayrıntı `02_CODEXR_ANALIZI_VE_LISANS.md`. Demolar sahte veriyle çalışan sunum bileşenleri; ERP'nin yetki/durum/decoder katmanına sahip değil; yığın (Tailwind?) belirsiz. |
| CodeXR Animated Apple Dock, Glassy Sidebar/Navbar, Command/Search | **D** | Aynı desenler CSS + React Aria ile özgün olarak kurulur. |
| frontend-design skill | **A** | Değiştirilmeden `.claude/skills/`'e (Apache-2.0). |
| skill-creator | **A** | Oturumda mevcut. |
| webapp-testing | **C** | Python → Node Playwright'a uyarlama. |
| web-artifacts-builder, theme-factory, brand-guidelines | **E** | Yığın/marka çakışması. |
| canvas-design, algorithmic-art | **D** | Yalnız sunum görselleri için. |
| Playwright (Node, kurulu) | **A** | Lab ve kalite kapısı. |
| `@axe-core/playwright` | **B** | Geliştirme bağımlılığı (onay). |
| Lighthouse CLI | **B** | Yerel ölçüm (onay). |

### 6. Açık sorular (karar adayları)

- **OPEN-UI-CSP-01:** CSP politikası ve nonce mekanizması (nginx statik `index.html`).
- **Karara bağlananlar (9 Aralık 2026 U-etiketleri; karar sicilinde değil):** React 19.3 yükseltmesi (U-7: canlıdan sonra, ön koşul değil); grafik kütüphanesi (U-5: yalnız Lab'de karşılaştırılır). **NEEDS-SINAN:** tablo için elektronik tablo düzeyi ızgara (AG Grid Enterprise satın alma) gerekip gerekmediği.

---

## Bölüm 09 — UI Design Lab ve kalite denetimi planı

> **U-4 (9 Aralık 2026; karar sicilinde değil) bu planın önüne geçer:** Lab tam yalıtılmış olur, `src/**` altına girmez ve ERP `src/ui` dosyalarını okumaz (konum `prototypes/goymen-design-lab/` ya da ayrı dal), yalnız sentetik veri kullanır ve U-4'teki 8 ekranla sınırlıdır. Aşağıdaki konum, göreli token yolları ve P1–P8 listesi U-4'ten önceki öneridir; çelişkide U-4 geçerlidir.

### 1. Lab'ın yeri ve sınırları

| Konu | Öneri |
|---|---|
| Konum | Ayrı paket: `src/frontend/goymen-design-lab/` (kendi `package.json`, Vite + React 19 + TS; ERP ile aynı sürümler). ERP paketine bağımlılık eklemez. |
| Paylaşılan kod | ERP'nin `src/ui/tokens.css`, `fonts.css` ve önerilen `src/ui/themes/*.css` dosyaları göreli yolla **okunur**; Lab'da geliştirilen bileşen olgunlaşınca ERP `src/ui/` altına ayrı PR ile taşınır. |
| Veri | Yalnız sentetik, deterministik veri üreticisi (`lab/data/*.ts`); ekranda kalıcı "Sentetik demo verisi" etiketi; gerçek cari/ürün adı yok. |
| Ağ | Hiçbir dış servis, font CDN'i, analitik yok; `/api` yok. |
| Yayın | Yalnız yerel `npm run dev` / `vite preview` ve ekran görüntüsü; deployment yok (insan kapısı). |
| CI | İlk aşamada CI'a eklenmez (ana `frontend` işini etkilememek için); olgunlaşınca ayrı iş, kullanıcı onayıyla. |
| Lisans | Üçüncü taraf ücretli kod (CodeXR dahil) Lab'a da kopyalanmaz; yalnız görsel ilham. |

### 2. Prototip sırası

Önce **en çok riski çözen küçük grup** (Faz L1, ~6–8 iş günü):

| # | Prototip | Neden ilk | Kapsadığı istekler |
|---|---|---|---|
| **P1** | **Enterprise Glass kabuk + yoğun stok tablosu** — cam menü/araç çubuğu, komut paleti, 1.000 satırlık sanallaştırılmış stok tablosu, filtre çekmecesi, yoğunluk ve "Cam efekti" anahtarı | En büyük risk: cam + yoğun veri okunabilirliği + performans. İş ekranlarının %80'i bu kalıp. | 2, 6, 10 |
| **P2** | **Yönetici ana ekranı (Spatial Premium Glass + Data Intelligence)** — V25 *görsel yönünde* özgün yerleşim: ambient arka plan, yüzen cam pencere, alt dock, KLN-D127 iş kartları + `07` §4'teki 12 gerçek-kaynaklı kartın sentetik hâli, 2 grafik | Kullanıcının ana görsel hedefi; kabul edilirse tüm sistemi besler | 1, 6 |
| **P3** | **Tema ve cam yoğunluğu karşılaştırma sayfası** — L0…L4 yan yana; Açık / Koyu (grafit) / Bordo; kontrast ölçüm çıktısı; FPS/uzun görev ölçümü | Tema ve marka kararı için somut seçim ekranı | 5, 10 |

Sonra (Faz L2, kararlara bağlı): P4 finans panosu, P5 üretim panosu, P6 AI Sidebar (Friday *tarzı*, özgün) + AI Command Center, P7 mobil yönetim paneli, P8 Creative Cinematic tanıtım ekranı.

### 3. Kalite ölçümü

| Ölçü | Araç | Eşik / yöntem | Durum |
|---|---|---|---|
| Görsel kalite | Playwright ekran görüntüsü (1440/1024/390) + Göymen kontrol listesi (§4) + kullanıcı değerlendirmesi | Kontrol listesi tam | Planlandı |
| İşlevsellik | Vitest + Testing Library (bileşen), Playwright (Lab akışları) | Yeşil | Planlandı |
| UX | Görev senaryosu: "kritik stok bul → etikete in → filtrele" süresi, tık sayısı | Bugünkü ekranla karşılaştırma | Planlandı |
| Veri yoğunluğu | Ekran başına görünür satır (1440×900, Standart yoğunluk) | ≥ 18 satır | Planlandı |
| Tutarlılık | Ham hex / token dışı değer taraması (`listFormAudit` benzeri) | Lab'da 0 | Planlandı |
| Erişilebilirlik | `@axe-core/playwright` (WCAG 2.2 AA etiketleri), klavye turu, `forcedColors`/`reducedMotion` emülasyonu, kontrast testi | 0 ciddi/kritik ihlal | Planlandı — **yeni geliştirme bağımlılığı, onay gerekir** |
| Responsive | 390 / 768 / 1024 / 1440 / 1600 | Yatay taşma yok, görev tamamlanabilir | Planlandı |
| CPU/GPU | Chromium performance trace (CDP), kaydırma + modal aç/kapat + dock hover | Uzun görev > 50 ms yok; 60 fps hedef | Planlandı |
| Bellek | `performance.measureUserAgentSpecificMemory` / CDP heap | 10 dk gezinti sonrası büyüme yok | Planlandı |
| Bundle | `vite build` çıktısı | Kabuk ≤ 350 KB gzip; grafik ayrı parça | Planlandı |
| Scroll / yoğun tablo | 1.000 ve 10.000 satır sanallaştırılmış | INP ≤ 200 ms | Planlandı |
| Core Web Vitals | Lighthouse CLI (masaüstü profili, yerel) | LCP ≤ 2 s, CLS ≤ 0,05 | Planlandı — Lighthouse kurulumu onay ister |
| Kod kalitesi | oxlint, tsc, `/code-review` | Yeşil | Planlandı |
| ERP regresyonu | Mevcut `npm test` (CI parçaları), `tests/e2e` T-lane paketleri | Değişmeden yeşil | Planlandı |

**Bu araştırma aşamasında hiçbir Premium Glass ölçümü yapılmadı.** Yapılan tek ölçüm: mevcut üretim paketi (`vite build`: JS 6.134 KB / gzip 1.517 KB, CSS 216 KB / gzip 33 KB) ve sentetik yanıtlı ekran görüntüleri.

### 4. UI kalite kontrol listesi (her ekran/PR)

1. Profil ve cam seviyesi doğru mu (tablo/form opak mı)?
2. Görünür blur katmanı ≤ 3; `backdrop-filter` canlandırılmıyor.
3. Bütün değerler token'dan; yeni ham hex yok.
4. Yedi durum (normal…error) ve ekran durumları (yükleniyor, boş, filtre-boş, yetkisiz, çatışma, servis yok, eski veri) tasarlanmış.
5. Kontrast: metin 4,5:1 (cam üstünde en kötü arka plan), odak 3:1.
6. Klavye: tam tur, görünür odak, Esc, Ctrl+K.
7. Azaltılmış hareket / şeffaflık / yüksek kontrast / forced-colors altında kullanılabilir.
8. Sayılar `tr-TR`, `tabular-nums`, birim ayrı; para birimleri karışmıyor.
9. Her KPI'ın sunucu kaynağı ve yetkisi belli; sahte veri yok.
10. Mobil 390 px'de görev tamamlanabiliyor.
11. Paket boyutu artışı gerekçeli; yeni bağımlılık onaylı.
12. Mevcut testler ve e2e seçicileri değişmeden geçiyor.
13. Kullanıcı metni Türkçe, geliştirici dili yok (UX-01/02), eylem/sonuç fiilleri tutarlı.
14. Ekran görüntüsü kanıtı PR'da; çalıştırılmayan kontrol "NOT RUN" yazılı.

---

## Bölüm 10 — Yol haritası, tahmin ve canlıya geçişle ilişki

### 1. İlke: canlıyı geciktirme

- **31 Aralık'a kadar ERP üretim koduna Premium Glass değişikliği girmez.** UAT ekranları, kullanıcı eğitimi ve kabul kanıtları bugünkü görünümle alınır.
- Canlıya katkı sağlayan **zaten planlı** işler (UX-01…UX-06, DS-04 HelpTip, MN-01, KLN-D124 menü) olduğu gibi sürer; bunlar Premium Glass'ın ön koşullarıyla aynı yöndedir, yeni görsel dil getirmez.
- Bu dönemde yapılabilecekler ERP'ye dokunmaz: bu belgeler, Lab (ayrı paket), marka/renk girdisi toplama.

### 2. Fazlar

| Faz | Zaman | İş | ERP koduna etkisi |
|---|---|---|---|
| **F0 — Araştırma** | 9 Ara (bu belge) | Rapor, standartlar, skill taslakları | Yok (yalnız `docs/ui/premium-glass/`) |
| **F1 — Lab L1** | Onaydan sonra; frontend şeridi canlı işleriyle çakışmıyorsa Aralık, aksi hâlde 18 Ocak sonrası (U-4: yalıtılmış Lab için 16 Ocak beklenmez) | P1 Enterprise Glass kabuk + yoğun tablo, P2 yönetici ekranı, P3 tema/cam karşılaştırması (sentetik veri) | Yok (ayrı paket) |
| **F2 — Ön koşullar** | 18 Ocak – Şubat başı (destek nöbeti sonrası) | Rota bazlı kod bölme; token genişletmesi + `src/ui/themes/*` + koruma testleri; DS-01 hex baseline; skills'in `.claude/` altına alınması | Düşük risk, davranış değişmez |
| **F3 — Enterprise Glass kabuk** | Şubat | Sidebar/araç çubuğu/komut paleti/modal/toast/HelpTip/StateBlock cam görünümü; "Cam efekti" tercihi; lucide | Yalnız görsel; tüm ekranlar etkilenir |
| **F4 — Form/tablo çekirdeği** | Şubat–Mart | DS-02 (React Aria temelli form kontrolleri), DS-03 PageHeader/FilterBar/EmptyState, DS-05 Tabs/Drawer, DS-07 DataTable + TanStack | Orta; modül modül geçiş |
| **F5 — Data Intelligence** | Mart | KLN-D127 rol iş kartları (gerçek sayı), `07` §4 kartları; grafik kütüphanesi; backend toplama portları (Codex, K3) | Orta; backend bağımlı |
| **F6 — Yönetici ekranı + dock + temalar** | Mart–Nisan | Spatial profil, alt dock, Koyu/Bordo tema (marka kararından sonra) | Düşük–orta |
| **F7 — AI Command Center + mobil** | AI etkinleştirme kararından sonra (S96: karşılaştırma Şubat) | Cam AI paneli, öneri kartları, ses (ayrı karar) ; mobil yönetim paneli | Karar bağımlı |

### 3. Tahmini efor (tek ön yüz geliştiricisi + Claude; iş günü)

| İş | Efor | Not |
|---|---:|---|
| Lab L1 (P1–P3) | 6–8 | Ayrı paket; sentetik veri |
| Kod bölme (React 19.3 U-7 gereği ayrı, canlıdan sonra) | 3–5 | Test/CI ile |
| Tema altyapısı + testler + "Cam efekti" tercihi | 4–6 | |
| Sabit renk → token (≈1.184 kullanım; ürün/organizasyon/üretim/cari ağırlıklı) | 8–12 | DS-01; modül modül |
| Enterprise Glass kabuk | 6–10 | |
| DS-02/03/05 bileşenleri | 15–20 | React Aria sarmalayıcıları |
| DataTable + TanStack, ~25 ana liste geçişi | 10–15 | DS-07 |
| Data Intelligence kartları (ön yüz) | 8–12 | |
| Backend toplama portları (Codex şeridi) | 10–20 | Her biri K3, iki review |
| Yönetici ekranı + dock | 8–12 | |
| Koyu + Bordo tema | 5–8 | Kontrast testleri dahil |
| AI Command Center (ses hariç) | 8–12 | Karar sonrası |
| Mobil yönetim paneli | 8–12 | |
| **Toplam ön yüz** | **≈ 90–135** | ~4,5–6,5 ay tek kişi; paralel şeritle 3–4 ay |

**Para maliyeti:** önerilen yığın tamamen ücretsiz/açık lisanslı. CodeXR satın alınmayacak (U-6, 9 Aralık 2026). AG Grid Enterprise ($999+/geliştirici) yalnız ileride gerekirse. Ek SaaS/abonelik gerekmiyor. İnsan maliyeti şirket iç ücretine göre hesaplanır (bu belge seçmez).

### 4. İlk prototip önerisi

**P1 + P2 + P3 birlikte (Lab L1)** — P1 riskin, P2 vizyonun, P3 tema/marka kararının cevabıdır. Kabul ölçütü: `09` §4 kontrol listesi + 1.000 satırlık tabloda uzun görev yok + kullanıcı onayı.

### 5. Kullanıcıdan beklenen kararlar

1. Bu araştırmanın ve önerilen yönün onayı; Lab L1'in başlatılması ve zamanı (Aralık / Ocak).
2. ~~CodeXR: satın alma (yalnız referans için) ve satıcıdan yazılı lisans teyidi istenmesi.~~ **Karara bağlandı (9 Aralık 2026, U-6): satın alma yok, ücretli kod kopyalanmaz.**
3. Kurumsal renk/logo kaynağı (`OPEN-UI-BRAND-01` adayı).
4. Önerilen asgari yığın (`NEEDS-SINAN`); React 19.3 yükseltmesi U-7 ile karara bağlandı: canlıdan sonra, ön koşul değil.
5. Grafik kütüphanesi (ECharts / visx) — Lab P2 sonrası.
6. CSP politikası (`OPEN-UI-CSP-01` adayı).
7. Sesli asistan: mikrofon/ses verisi, sağlayıcı ve saklama — yeni karar gerektirir (AI-D24, S93 ile ilişkili).
8. Skills'in `.claude/` altına alınması (governance PR'ı, iki review).
9. Backend toplama portları (D-01, D-03 toplamı, F-01 toplamı…) için Codex şeridine iş açılması.


---

## Ek A — Göymen skill taslakları (etkin değil)

Claude Code yalnız `.claude/skills/` altını yükler; aşağıdakiler taslaktır ve onaydan sonra ayrı governance PR'ı ile taşınır.

### goymen-premium-glass

````markdown
---
name: goymen-premium-glass
description: DRAFT, not binding — Göymen ERP Premium Glass & Data Intelligence research brief (experimental values; binding design system stays docs/ui/UI_DESIGN_SYSTEM.md + tokens.css). Use for ANY UI, CSS, layout, colour, typography, spacing, elevation, glass/blur, motion or visual-review work in src/frontend/goymen-erp-web — new screens, restyling, shell, dock, sidebar, command palette, design-system components, themes. Never overrides docs/ui/UI_DESIGN_SYSTEM.md or tokens.css.
license: Proprietary. Internal to the repository.
paths:
  - "src/frontend/goymen-erp-web/src/**/*.css"
  - "src/frontend/goymen-erp-web/src/ui/**"
  - "src/frontend/goymen-erp-web/src/shell/**"
---

# Göymen Premium Glass — draft research brief (NOT binding)

> Binding design system: `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css`. Values below are experimental (9 Dec 2026, U-3) until Design Lab measurement and user approval.

## 0. Precedence (read first)
1. `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css` are binding and always win over this draft. This draft is an experimental brief for Design Lab work only, until a separate approved UI decision (U-2/U-3). `frontend-design` applies only where neither leaves an axis free.
2. Business rules, permissions, CompanyId, decoders and states are never changed for a visual reason. Decisions: `docs/decisions/**` > this brief.
3. Binding source today: `docs/ui/UI_DESIGN_SYSTEM.md` + `src/frontend/goymen-erp-web/src/ui/tokens.css`. Experimental proposals (not binding): `docs/ui/premium-glass/05_TASARIM_SISTEMI.md` (+ `src/ui/themes/*.css` only after a separate approved UI decision). Read them before editing. Do not copy values into this skill.
4. "Take aesthetic risk" is allowed only on user-approved showcase surfaces (executive dashboard, Creative Cinematic). Standard list/form/detail screens follow the Enterprise Glass profile.

## 1. Proposed rules (experimental, U-3; not binding)
1. Read colours, spacing, radius, shadow, blur, duration and easing only from `--goy-ds-*` tokens. No new raw hex/rgb/px shadow in module CSS. Missing value → add a token (and doc row) in the same change, say so.
2. Glass is the navigation layer: shell, dock, command palette, popover, drawer, modal. Tables, form fields and numeric reading surfaces are L0/L1 (opaque or near-opaque). Never blur a table cell/row.
3. Max 3 visible blur layers per screen; never animate `backdrop-filter`; never put `backdrop-filter` on a large scrolling area.
4. Every glass effect has an L0 fallback: app setting "Cam efekti: Kapalı", `prefers-reduced-transparency`, `prefers-contrast: more`, `forced-colors: active`, no `backdrop-filter` support.
5. L4 Liquid Glass (SVG displacement refraction) is not used on production ERP screens (Chromium-only; Safari passes `@supports` and draws nothing). Lab/Creative Cinematic only, max 2 decorative elements, never over text. Text-bearing glass tint ≥ 72 % opaque.
6. Animate only `transform`/`opacity`; durations from motion tokens (≤ 320 ms, counters 900 ms first load only); `prefers-reduced-motion` → instant or opacity.
7. Text on glass ≥ 4.5:1 against the worst-case backdrop; weight ≥ 500 below 14 px; numbers `tabular-nums`, unit separate, `tr-TR` formatting.
8. Status = text + icon + colour, never colour alone.
9. No fake/mock KPI or sample chart in production code (KLN-D127, ERP-000K §11). Use `goymen-data-intelligence` for any KPI/chart.
10. Keep role/label based selectors, `RemoteViewState` texts and `StateBlock` taxonomy intact (e2e and screen-state contracts). Use `frontend-screen-states` for states.
11. One component per pattern: extend `src/ui/*` (Button, Field, DataTable, StatusIndicator…) instead of local copies.
12. No new dependency without approval; CSS first, then the approved minimal stack (`docs/ui/premium-glass/08_YENIDEN_KULLANIM_MATRISI.md`). Never copy third-party licensed code (e.g. CodeXR) into the repo.

## 2. Choose the profile
| Screen | Profile | Glass |
|---|---|---|
| Executive home / management summary | Spatial Premium Glass | L3 shell, L2 cards |
| Finance, sales, purchasing, production, stock, logistics work screens | Enterprise Glass | L2 shell, L0–L1 content |
| Analytics | Data Intelligence | L2 shell, L1 chart cards |
| Factory terminal / low-end | Factory | L0 |
| AI panel | AI Command Center | L3 (Lab only until AI is enabled) |

## 3. Before you finish
- Component states: normal, hover, focus-visible, active, disabled, loading, error (`06_BILESEN_STANDARTLARI.md`).
- Run `goymen-ui-quality` (screenshots 1440/1024/390, axe, keyboard pass, reduced motion/transparency).
- `npm run lint`, `npm run build`, `npm test` in `src/frontend/goymen-erp-web`.
````

### goymen-data-intelligence

````markdown
---
name: goymen-data-intelligence
description: DRAFT, not binding — Rules for KPIs, dashboards, charts, analytics cards and report screens in Göymen ERP. Use whenever adding or changing a KPI, number card, chart, sparkline, aging/bucket view, home work card or management dashboard in src/frontend/goymen-erp-web. Enforces real server-computed data only.
license: Proprietary. Internal to the repository.
---

# Göymen Data Intelligence

> Binding design system: `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css` always win over this draft.

## Proposed rules (draft)
1. A number is shown only if a server endpoint computes it for this user/company (KLN-D127, ERP-000K §11). Never sum paged list responses in the browser to make a KPI.
2. Before building a card, fill the KPI row: source endpoint (verified in `src/backend/GoymenERP.Api/Endpoints/**`), permission/capability, unit, currency rule, refresh, drill-down target, empty/forbidden/stale states, `FormulaId` (EK-26 KPIs). Catalogue: `docs/ui/premium-glass/07_DATA_INTELLIGENCE.md`.
3. EK-26 KPIs are "aktivasyon yok" until decided; work-card counts (KLN-D127) are not KPIs.
4. Currencies are never added together; quantities keep their unit (kg/t/adet).
5. Strict decoder (exact keys, company check, fail-closed null) — follow `frontend-screen-states`.
6. Chart choice by data shape: time → line/area; buckets → stacked horizontal bar; comparison → bar; single ratio → value + target line only if a target is decided.
7. Every chart: title, unit, period, source + "son güncelleme", summary sentence, "tablo olarak gör", keyboard reachable data, colour-blind safe palette from `--goy-ds-chart-*` tokens.
8. Chart library is lazy-loaded per route; no chart code in the shell bundle.
9. Design Lab only: synthetic data, visibly labelled "Sentetik demo verisi"; never imported by production code.
10. Missing server aggregate → render the honest table/list and raise a backend request (Codex lane), not a placeholder number.
````

### goymen-ui-quality

````markdown
---
name: goymen-ui-quality
description: DRAFT, not binding — Visual and accessibility quality gate for Göymen ERP UI changes. Use after any visual change and before opening a PR: screenshots at 1440/1024/390 with the preinstalled Node Playwright, axe-core scan, keyboard walk, reduced motion/transparency and forced-colors checks, bundle size and interaction performance, then record evidence in the PR.
license: Proprietary. Internal to the repository.
---

# Göymen UI quality gate

> Binding design system: `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css` always win over this draft.

1. Use the preinstalled Node Playwright (`require('playwright')`, Chromium in /opt/pw-browsers). Do not `playwright install`. Mock API in the browser with `page.route` + synthetic data, or use an existing `tests/e2e` T-lane harness. Screenshots for your own review at deviceScaleFactor 1; keep them out of the repo unless asked.
2. Viewports: 1440×900, 1024×768, 390×844 (+1600×900 where e2e contracts use it).
3. Emulate: `reducedMotion: 'reduce'`, `forcedColors: 'active'`, `colorScheme: 'dark'`; and the app's "Cam efekti: Kapalı" setting. Each must remain fully usable and legible.
4. Accessibility: axe-core scan (WCAG 2.2 AA tags) on each changed screen; keyboard-only walk (Tab order, focus visible ≥ 3:1, Esc closes overlays, Ctrl+K palette); no new `listFormAudit` baseline entries.
5. Performance: `npm run build` chunk sizes vs previous; for glass/animation changes record a Chromium performance trace of scroll + open/close overlay (no long task > 50 ms on a 1000-row virtualized table); no animated `backdrop-filter`.
6. Visual regression: compare only against approved references (`LOCKED_VISUAL` or approved Lab baselines), never against unlocked candidates.
7. Report: per check PASS / FAIL / NOT RUN with the command and output; never mark an unrun check as passed.
````
