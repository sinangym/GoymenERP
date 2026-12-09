# 01 — Mevcut GöymenERP ön yüz denetimi (Premium Glass açısından)

> **Araştırma belgesi — karar değildir.** Bağlayıcı kaynaklar `docs/decisions/**` ve Issue #1189'dur.
> Tarih: 9 Aralık 2026 · Kaynak: `claude/goymen-premium-glass-design-0fnbu7` dalı, `main@e84972a` tabanı · Yöntem: salt okuma, kaynak kod sayımı, yerel `vite build`, sentetik API yanıtlarıyla ekran görüntüsü.

## 1. Kısa özet (Sinan için)

- Ön yüz **büyük ve çalışan** bir uygulama: 2.374 kaynak dosya, 20 modül klasörü, 75 CSS modülü (+ 4 genel CSS; toplam 79 `*.css`), 375 sunucu yetenek kimliği. Bunlar korunur; Premium Glass bunların **üstüne bir görsel katman** olarak gelir, yeniden yazım değildir.
- **İyi temel var:** `GOY-DS-001` token dosyası (`src/ui/tokens.css`), IBM Plex yazı tipi, WCAG kontrast testi (`tokenContrast.test.ts`), token koruma testi (`tokens.test.ts`), ortak `Button/Field/DataTable/StatusIndicator`, durum taksonomisi (`StateBlock`, `RemoteViewState`), komut paleti (Ctrl+K) ve AI paneli.
- **Asıl engel görsel borç:** CSS'te 1.184 sabit renk kullanımı; Ürün, Organizasyon, Muhasebe, Lojistik, Belgeler, AI, Arama ve Denetim CSS'i token'ı **hiç** kullanmıyor. Tema (koyu/bordo/cam) ancak renkler token'a bağlandıktan sonra tek yerden değişebilir.
- **Performans uyarısı:** üretim paketi tek parça **6,13 MB JS (gzip 1,52 MB)**; rota bazlı kod bölme yok. Ağır animasyon/3D/grafik kütüphanesi eklemeden önce bu çözülmelidir.
- **Takvim:** canlıya geçiş **kesin 1 Ocak 2027**, UAT 21–30 Aralık (`SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md` S59–S61). Bu yüzden Premium Glass'ın üretim koduna girişi canlı sonrası önerilir; o zamana kadar bağımsız Design Lab ve belgeler.

## 2. Teknoloji yığını (korunacak)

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

## 3. Tasarım sistemi bugün

### 3.1 Token'lar (`src/ui/tokens.css`)

~45 değişken; yüzey, metin, vurgu (`#2a57e3`), semantik tonlar, IBM Plex yazı ailesi, 11,5–14 px yazı boyları, 4 px aralık ızgarası, 4/6/8 px köşe, 28/32 px kontrol yüksekliği, tek gölge. Dosyanın bilinçli ilkesi: **"A token changes nothing until a component reads it."** — yalnız `:root` üzerinde değişken, öğe stili yok.

Koruma testleri (Premium Glass bunlara uymak zorunda):

- `src/ui/tokens.test.ts` — tek `:root` kuralı, `@media/@layer/@supports` **yasak**, yalnız `--goy-ds-*`, `url()` yok; `index.css` yalnız iki import + iki kural içerebilir.
- `src/ui/tokenContrast.test.ts` — metin çiftleri 4,5:1, odak göstergesi 3:1 (WCAG 2.2 1.4.3 / 1.4.11).
- `src/ui/listFormAudit.ts` + `listFormAuditBaseline.ts` — yalnız küçülebilen statik denetim (ör. adsız tablo, `scope`'suz başlık).

**Sonuç:** Tema/cam katmanı bugünkü `tokens.css`'e `@media (prefers-color-scheme)` veya `[data-theme]` eklenerek yapılamaz; test bunu bilinçli olarak engelliyor. Doğru yol: **ayrı tema dosyaları** (`src/ui/themes/*.css`) ve bunlar için ayrı koruma testleri — DS sahibinin onayıyla (bkz. `05_TASARIM_SISTEMI.md` §4).

### 3.2 Token benimseme ölçümü (bu oturumda, `src/**/*.css`)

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

### 3.3 Hareket ve erişilebilirlik

- `prefers-reduced-motion` yalnız 3 CSS dosyasında (`AppShell`, `CommandPalette`, `SwitchConfirmDialog`). `@keyframes`/`transition`/`backdrop-filter` toplam 6 satır: bugün uygulama **neredeyse hareketsiz ve opak**.
- 36 `@media` kuralı; mobil kabuk menü düğmesine dönüşüyor (ekran görüntüsü 90).
- Erişilebilirlik borcu (baseline): adsız tablo 42, `scope`'suz başlık 79, iç içe `main` 34.

## 4. Ekran görüntüsü kanıtı

Sentetik API yanıtlarıyla (yalnız tarayıcıda `route.fulfill`; şirket "Sentetik Demo Metal A.Ş.", bütün yetenekler açık, modül uçları 503) 1440×900 ve 390×844'te 13 görüntü alındı. **Depoya konmadı** (yalnız oturum çalışma alanında). Gözlemler:

| Ekran | Gözlem |
|---|---|
| Ana sayfa (`/`) | Koyu lacivert 240 px menü, beyaz araç çubuğu, düz metin başlıklar ("Ortak kabuk hazır", "Sahte gösterge yok" — UX-02 geliştirici dili), kart yok, KPI yok. D-01 aday referansından çok uzak. |
| Komut paleti | Çalışıyor; yetkili ekranlar + son ekranlar. Cam yüzey için doğal aday (kısa ömürlü, üst katman). |
| Stok pozisyonu | Arama + "Tüm filtreler"/"Sütunlar" var; başlık altında yapışık bağlantılar (UX-06). Yoğun tablo ekranı — **cam uygulanmamalı, yalnız kabuk**. |
| Satın alma talepleri | Georgia tırnaklı başlık, `P-01` ekran kodu, yeşil düğme (UX-05). |
| Mobil ana sayfa | Menü düğmesi + şirket seçici + arama; araç çubuğu üç satıra taşıyor. Mobil yönetim paneli ayrı tasarım ister. |

Hata/servis yok durumları (`StateBlock`) tutarlı ve dürüst; Premium Glass bunları **görsel olarak** iyileştirir, metin/taksonomi korunur.

## 5. Yeniden kullan / iyileştir / dokunma

| Sınıf | Parçalar | Gerekçe |
|---|---|---|
| **Aynen yeniden kullan** | `shellState`/`contextFence` (CompanyContext çiti), `authBoundary`, `capabilities.ts` + `CapabilityRoute`, `navEntries.ts` (menü ve paletin tek kuralı), `uiState.ts` (`RemoteViewState`), modül API istemcileri ve katı decoder'lar, react-query kancaları, `listFormAudit` mekanizması, `tokenContrast` testi, IBM Plex | İş kuralı, yetki ve güvenlik taşıyorlar; görsel katmandan bağımsızlar. |
| **Görsel olarak iyileştir (davranışa dokunmadan)** | `AppShell.module.css` (menü, araç çubuğu), `CommandPalette.module.css`, `StateBlock.module.css`, `AiPanel.module.css`, `ui/primitives.module.css`, `dataTable.module.css`, `ShellHome.tsx` (KLN-D127 iş kartları) | Kabuk ve ortak bileşenler bütün ekranları etkiler: en yüksek görsel kazanç / en düşük iş riski. |
| **Önce token'a çek, sonra temala** | `product/`, `organization/`, `manufacturing/`, `cari/` CSS'i (~790 sabit hex) | Tema değişkeni okumayan CSS cama/koyu temaya geçemez. DS-01 ile aynı iş. |
| **Dokunma / risk** | `shellState.ts` reducer, yetki kapıları, `pendingAttempt` idempotency akışları, `*Contract.ts` decoder'ları, `navigation.ts` menü ağacı içeriği (KLN-D124 ayrı dilim), e2e kanıt sözleşmeleri (`tests/e2e/**` — viewport 1600, iz/ekran görüntüsü kapalı) | Görsel bir değişikliğin bunları kırması canlı açılışı riske atar. Seçici/sınıf adı değişikliği e2e'yi kırabilir: role/label tabanlı seçicilere dokunulmaz. |

## 6. Mimari riskler ve ön koşullar

1. **Paket boyutu (P1):** tek 6,13 MB JS. Rota bazlı `lazy()` bölme olmadan grafik/animasyon eklemek ilk açılışı daha da ağırlaştırır. Ön koşul iş: modül rotalarını `lazy` ile bölmek (davranış değişmez; CI build + test).
2. **Tema altyapısı (P1):** `tokens.test.ts` öğe stili/`@media` yasağı → tema dosyaları için yeni, ayrı koruma testi ve DS sahibi onayı.
3. **Sabit renk borcu (P1):** ~1.184 hex; temalar ancak bundan sonra tam çalışır. `listFormAudit` tarzı "yalnız küçülebilen" hex baseline önerilir (DS-01).
4. **CSP yok (P2):** WebGL/worker/inline-style kullanan kütüphane eklenirse ileride CSP sıkılaştırması zorlaşır. Kütüphane seçimi CSP dostu olmalı.
5. **E2E kanıt sözleşmeleri:** görsel değişiklik role/label seçicilerini korumalı; `tests/e2e` viewport'u 1600×900.
6. **Canlı takvimi:** 21–30 Aralık UAT ve 31 Aralık–3 Ocak geçiş penceresinde kabuk/tema değişikliği **yapılmamalı** (kullanıcı eğitimi ve UAT ekran görüntüleri bozulur).

## 7. Mevcut kararlarla ilişki

- **KLN-D124** (menü sadeleştirme, "+ Yeni", menü daraltma), **KLN-D127** (ana sayfada yetki filtreli gerçek sayılı rol iş kartları), **KLN-D128** (favoriler kalıcı) — Premium Glass kabuğu bunları **taşır**, değiştirmez.
- **ERP-000K §11 / KLN-D127** — sahte/mock KPI yasağı sürer: Data Intelligence yalnız sahip modülün okuma portundan sunucuda hesaplanan değeri gösterir.
- **DEC-DOC-010** — her şirketin logo/anteti kullanıcı tarafından sağlanır; kurumsal renk kesinleşmeden marka rengi kilitlenmez (`OPEN-*` adayı, bkz. `05_TASARIM_SISTEMI.md` §5).
- **S93/S96** — AI canlıda kapalı başlar; AI Command Center tasarımı yalnız Lab'da prototiplenir.
- `docs/ui/UI_DESIGN_SYSTEM.md` ve `UX_MENU…` raporundaki **DS-01…DS-11** işleri Premium Glass'ın doğal ön koşuludur; bu plan onları tekrar etmez, sıralar.
