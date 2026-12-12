# 08 — Hazır çözüm ve yeniden kullanım matrisi (A–E)

> **Araştırma belgesi — karar değildir.** Paket ekleme kullanıcı onayı ister. Sürümler npm `latest`, 9 Aralık 2026. Boyutlar bu oturumda proje dışı bir klasörde esbuild ile ölçüldü (React hariç, min+gzip, ±%15). Ayrıntı ve kaynaklar: `research/frontend-libraries.md`.
>
> **A** doğrudan kullanılabilir · **B** küçük uyarlama · **C** önemli teknik uyarlama · **D** yalnız tasarım referansı · **E** kullanılmamalı

Her benimsemede etkilenen dosyalar: `src/frontend/goymen-erp-web/package.json` + `package-lock.json` ve yeni `src/ui/*` sarmalayıcıları (`*.module.css` + `--goy-ds-*`). Modül ekranları sarmalayıcıyı kullanır, kütüphaneyi doğrudan değil.

## 1. Platform ve hareket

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

## 2. Bileşen temelleri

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

## 3. Tablo, grafik, ikon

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

## 4. Önerilen asgari yığın

1. **Cam ve tema:** yalnız CSS (token + tema dosyaları). Kütüphane yok.
2. **Hareket:** CSS → View Transitions API (React 19.3 `<ViewTransition>` U-7 gereği canlıdan sonra, isteğe bağlı) → `motion` (`m`) yalnız yay/yerleşim/sıralama.
3. **Erişilebilir temeller:** React Aria Components, `src/ui/*` içinde sarılı.
4. **Tablo:** TanStack Table v9 + Virtual, `DataTable.tsx` arkasında.
5. **Grafik:** ECharts 6 (veya visx), tembel.
6. **İkon:** lucide-react.

Toplam: 6 çalışma zamanı bağımlılığı; kabuğun ilk yüklemesine ~90 KB gzip (grafik ve Motion rota parçalarında). **Ön koşul:** rota bazlı kod bölme (bugün tek 1,52 MB gzip parça). React 19.3 yükseltmesi U-7 gereği ön koşul değildir; canlıdan sonra ayrı iştir.

## 5. CodeXR ve Anthropic araçları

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

## 6. Açık sorular (karar adayları)

- **OPEN-UI-CSP-01:** CSP politikası ve nonce mekanizması (nginx statik `index.html`).
- **Karara bağlananlar (9 Aralık 2026 U-etiketleri; karar sicilinde değil):** React 19.3 yükseltmesi (U-7: canlıdan sonra, ön koşul değil); grafik kütüphanesi (U-5: yalnız Lab'de karşılaştırılır). **NEEDS-SINAN:** tablo için elektronik tablo düzeyi ızgara (AG Grid Enterprise satın alma) gerekip gerekmediği.
