# Göymen ERP frontend: reuse matrix for component, motion, 3D, chart, table and icon libraries

Date: 2026-12-09. Scope: `src/frontend/goymen-erp-web`, which uses React 19.2.8 (pinned in the lockfile), TypeScript ~6.0, Vite ^8.2, Vitest ^4.1, react-router 8.5.3 and @tanstack/react-query 5.102.8. It has no component library, no chart library and no Tailwind. The repo holds 79 `*.css` files: 75 `*.module.css` files plus the global `tokens.css`, `fonts.css`, `index.css` and `App.css`. Tokens are named `--goy-ds-*`. GOY-DS components live in `src/ui/` (Button, DataTable, Field, HelpTip, StatusIndicator, ConflictDiff).

## 0. What was checked in the repo (facts that change the recommendations)

- `src/frontend/goymen-erp-web/nginx.conf` sends **no CSP header today**: it has no `add_header` at all. CSP is therefore a design target, not a current constraint. Every library below is rated against a strict target: `script-src 'self'`, `style-src 'self'` with no `'unsafe-inline'`, no `'unsafe-eval'`, `connect-src 'self'`. Note that nginx serves a static `index.html`, so a per-request nonce would need `sub_filter` plus `$request_id`, or a hash-based policy. See the open questions.
- `src/ui/DataTable.tsx` is a deliberately "dumb" semantic `<table>`. It does no sorting, filtering, paging or virtualisation, and it supports sticky headers and pinned columns. Any table library has to sit **behind** this component rather than replace it.
- The CSS has 2 `@keyframes`, 0 `backdrop-filter` and 3 `prefers-reduced-motion` references in CSS (7 including TS files). Motion is close to zero today, so starting with CSS-only motion is cheap.
- React: `npm view react dist-tags` shows **`latest` is 19.3.1**. React 19.3 exports a stable `ViewTransition` (I confirmed the export in the `react@19.3.1` tarball; `react@19.2.8` does not have it). The project's range `^19.2.8` allows 19.3.x, but the lockfile pins 19.2.8.

## 1. Access log

| Source | Result | Used for |
|---|---|---|
| `npm view <pkg> version license time peerDependencies dependencies dist-tags` (registry.npmjs.org) | OK | Versions, licenses, publish dates, peers, deps |
| `npm pack react@19.3.1 react@19.2.8 react-router@8.5.3` into the scratchpad | OK | Checked the `ViewTransition` export and read react-router's `docs/how-to/view-transitions.md` |
| `npm install --ignore-scripts` into an **isolated scratch dir** ((session scratchpad; not in the repository), not the project) plus local esbuild 0.28.2 bundling | OK | **Measured** min+gzip sizes and grepped bundles for CSP signals (eval/Function, Worker/Blob, WebAssembly, `<style>` injection) |
| WebSearch | OK | License terms, pricing, browser support, a11y features, release notes |
| github.com, raw.githubusercontent.com (WebFetch) | OK | React Bits LICENSE, Magic UI LICENSE, liquid-glass repos |
| gsap.com, motion.dev, unpkg.com, ui.aceternity.com, 21st.dev | **Blocked** (DNS not allowed in this session) | Covered by search snippets instead; marked "secondary" below |
| bundlephobia.com, pkg-size.dev, packagephobia.com, esm.sh, cdn.jsdelivr.net, data.jsdelivr.com | **Blocked** (proxy 403) | Replaced by my own esbuild measurement |

**Size method.** I wrote a minimal realistic entry per library, for example dialog + popover + combobox, or a bar + line chart with tooltip, legend and aria. I bundled each with esbuild 0.28.2: minified, ESM, browser target, production define, with `react`/`react-dom` external because the app already ships them. I then gzipped at level 9. These numbers are **this method's numbers**, not bundlephobia's, so treat them as ±15%. Shared dependencies (e.g. `@floating-ui`, `use-sync-external-store`) are counted in each library's number.

## 2. Measured sizes and CSP signals (esbuild, react external)

| Entry (what was imported) | min KB | **gzip KB** | brotli KB | `eval`/`new Function` | Worker/Blob | WebAssembly | runtime `<style>` |
|---|---:|---:|---:|---:|---:|---:|---:|
| lucide-react, 10 icons | 5.3 | **2.5** | 2.2 | 0 | 0 | 0 | 0 |
| motion `motion/mini` `animate()` | 8.4 | **3.2** | 2.9 | 0 | 0 | 0 | 0 |
| motion `m` + `LazyMotion` (domAnimation, sync) | 95.4 | **36.4** | 33.4 | 0 | 0 | 0 | 0 |
| motion `m` + `LazyMotion` (domMax, layout) | 149.3 | **53.4** | 47.9 | 0 | 0 | 0 | 0 |
| motion full `motion.div` | 152.5 | **54.7** | 49.1 | 0 | 0 | 0 | 0 |
| gsap core | 69.5 | **27.2** | 24.7 | 0 | 0 | 0 | 0 |
| gsap + ScrollTrigger + @gsap/react | 114.1 | **44.8** | 40.3 | 0 | 0 | 0 | 0 |
| lenis | 21.7 | **6.1** | 5.5 | 0 | 0 | 0 | 0 |
| lottie-web full | 301.7 | **77.1** | 64.4 | 1 (expressions) | 2 | 0 | 0 |
| lottie-web `lottie_light` | 168.2 | **48.0** | 41.6 | 0 | 2 (Blob worker) | 0 | 0 |
| @lottiefiles/dotlottie-react (JS only) | 60.7 | **13.7** + WASM 1.23 MB raw / **~481 KB gz** | 12.2 | 0 | 0 | yes | 0 |
| @rive-app/react-canvas (JS only) | 393.2 | **100.7** + WASM 2.38 MB raw / **~969 KB gz** | 86.4 | 0 | 4 | yes | 0 |
| three (renderer + box + standard material) | 521.5 | **129.9** | 107.2 | 0 | 0 | 0 | 0 |
| @react-three/fiber `<Canvas>` + mesh (includes three) | 911.8 | **244.1** | 201.7 | 0 | 0 | 0 | 0 |
| @splinetool/runtime (core entry only; more chunks and WASM load at runtime) | 4019 | **1089.7** | 856.9 | 8 | 15 | yes | 1 |
| echarts full `import * as echarts` | 1107.2 | **371.5** | 302.3 | 1 | 1 | 0 | 0 |
| echarts tree-shaken bar+line+grid+tooltip+legend+aria+dataset, **SVG** | 540.9 | **185.5** | 157.0 | 0 | 0 | 0 | 0 |
| same, **Canvas** | 533.7 | **181.9** | 154.2 | 0 | 0 | 0 | 0 |
| recharts bar + axes + tooltip + legend | 451.3 | **130.0** | 108.7 | 0 | 1 | 0 | 0 |
| nivo `ResponsiveBar` | 259.8 | **90.3** | 76.2 | 0 | 0 | 0 | 1 |
| visx primitives (shape, scale, axis, group) | 65.3 | **23.4** | 20.6 | 1* | 0 | 0 | 0 |
| visx `XYChart` (+ @react-spring/web 10) | 150.3 | **53.5** | 46.3 | 1* | 0 | 0 | 0 |
| d3-scale + d3-shape only | 47.0 | **14.8** | 13.1 | 0 | 0 | 0 | 0 |
| d3 full | 310.4 | **104.9** | 82.1 | 1 (d3-dsv) | 0 | 0 | 0 |
| @tanstack/react-table v9 (sort + filter + paging features) | 45.0 | **14.3** | 12.9 | 0 | 0 | 0 | 0 |
| @tanstack/react-virtual | 38.9 | **11.4** | 10.4 | 0 | 0 | 0 | 0 |
| ag-grid-community + react, ClientSideRowModel only | 811.4 | **234.5** | 189.9 | 1 (string expressions) | 0 | 0 | 2 (theming API) |
| ag-grid-community + react, AllCommunityModule | 1325.4 | **376.8** | 301.6 | 1 | 1 | 0 | 2 |
| react-aria-components Dialog only | 84.3 | **28.2** | 25.1 | 0 | 0 | 0 | 2 (nonce-aware) |
| react-aria-components Dialog + Popover + ComboBox | 211.0 | **64.1** | 54.9 | 0 | 0 | 0 | 2 (nonce-aware) |
| radix-ui Dialog only | 44.9 | **15.6** | 13.9 | 0 | 0 | 0 | 1 (react-style-singleton, `get-nonce`) |
| radix-ui Dialog + Popover + Select | 107.7 | **36.4** | 31.8 | 0 | 0 | 0 | 1 |
| @base-ui/react Dialog only | 68.1 | **23.4** | 21.0 | 0 | 0 | 0 | 0 |
| @base-ui/react Dialog + Popover + Combobox | 189.5 | **64.4** | 56.1 | 0 | 0 | 0 | 0 |
| liquid-glass-react | 51.5 | **32.3** | 30.9 | 0 | 0 | 0 | 0 |
| @specy/liquid-glass-react (bundles three + html2canvas) | 911.7 | **224.4** | 153.1 | 1 | 0 | 0 | 2 |

\* The visx hit is a single `Function` reference in a dependency path. I did not trace it, and it is probably a `Function('return this')` global shim. Check it before turning on a strict CSP.

**Notes on CSP signals (from grepping the installed sources).**
- **ECharts:** `new Function('return (' + source + ')')` sits only in the full build's JSON-parse fallback (map/geo loading). It disappears in the tree-shaken bar+line build (0 hits).
- **AG Grid:** `new Function` is used by `createExpressionFunction`, i.e. only when you pass **string** valueGetters/expressions. Function callbacks avoid it. The v33+ Theming API **injects CSS at runtime** and needs `styleNonce` or `style-src 'unsafe-inline'`. Legacy themes need `font-src data:` (AG Grid security docs, secondary via search).
- **dotLottie:** by default it loads its WASM from `cdn.jsdelivr.net` with an `unpkg.com` fallback (the URLs are hard-coded in `dotlottie-web@0.83.2`). You must self-host it via `setWasmUrl` and allow `'wasm-unsafe-eval'`. Rive also references unpkg/jsdelivr defaults and needs `'wasm-unsafe-eval'`.
- **Spline:** the runtime calls `cdn.spline.design`, `apis.spline.design`, `hooks.spline.design` (events/telemetry endpoint) and `relayserver.spline.design` (AI assistant chunk). It needs WASM and workers. That is incompatible with a strict `connect-src 'self'` unless you add the vendor's hosts.
- **react-aria** (`usePreventScroll`), **Radix** (`react-style-singleton` via `get-nonce`) and **Motion** (`PopChild` via `MotionConfig nonce`) all inject a `<style>` tag in some paths, and all three support a nonce. React `style={{…}}` props are applied through the CSSOM (`el.style.x = …`), which CSP `style-src` does **not** block. So runtime-animated inline transforms (Motion, GSAP, TanStack Virtual positioning) are CSP-safe.

## 3. Matrix (facts)

Version/date = npm `latest` and its publish date as of 2026-12-09.

| Library | URL | Latest (date) | License / price | Tech / peer deps | React 19 | Styling |
|---|---|---|---|---|---|---|
| shadcn/ui (CLI `shadcn`) | ui.shadcn.com | shadcn 4.24.1 (2026-12-04) | MIT; free | Copies source into the repo. Components are written in **Tailwind v4** utility classes. Base: Base UI (default since Jul 2026), Radix, or React Aria (Jul 2026 changelog) | Yes | **Tailwind required** for the shipped source |
| Tailwind CSS | tailwindcss.com | 4.3.5 (2026-11-06) | MIT | v4 CSS-first config, Vite plugin | n/a | Utility classes |
| Radix UI Primitives | radix-ui.com | `radix-ui` 1.8.4 / react-dialog 1.3.4 (2026-12-07) | MIT; free | Per-primitive packages or the `radix-ui` meta-package | Yes (peer `^19.0`) | Unstyled; `data-state` attributes |
| Base UI (MUI) | base-ui.com | `@base-ui/react` 1.9.0 (2026-10-09). v1.0 stable Dec 2025 per secondary sources; the old name `@base-ui-components/react` stops at 1.0.0-rc.0 | MIT; free | `@floating-ui/react-dom`, `@base-ui/utils`; optional peers date-fns / @date-fns/tz | Yes | Unstyled; className/render props, data attributes |
| **React Aria Components** (Adobe) | react-aria.adobe.com | 1.23.0 (2026-12-02) | Apache-2.0; free | `react-aria`, `react-stately`, `@internationalized/date`/`string` | Yes | Unstyled; `className`/`style` as fn of state, `data-*` state attributes; vanilla CSS and Tailwind starter kits |
| 21st.dev | 21st.dev | Registry/website, not an npm library | Per-author component licenses (not verified, site blocked); paid "Magic" AI credits plans | shadcn registry, Tailwind | Varies | Tailwind |
| Magic UI | magicui.design | No runtime package (shadcn registry; `magicui-cli` 0.1.6 from 2024 is stale) | Free components **MIT** (LICENSE.md verified); Magic UI Pro is proprietary and paid | Tailwind + motion | Yes | Tailwind |
| Aceternity UI | ui.aceternity.com | Copy-paste, no package | Free components plus paid All-Access ($169 1-yr / $199 lifetime / $1,590 team, per brand-facts page via search); exact free-tier license **not verified** (site blocked) | Tailwind + motion | Yes | Tailwind |
| React Bits | reactbits.dev / github.com/DavidHDev/react-bits | Copy-paste via shadcn CLI / jsrepo, no npm package | **MIT + Commons Clause** (verified): free for commercial use, but you may not "sell, sublicense, or redistribute the components themselves" | Components variously use gsap, motion, three/ogl | Yes | JS/TS × CSS/Tailwind variants |
| Motion (ex-Framer Motion) | motion.dev | `motion` 15.0.2 (2026-12-08), which wraps `framer-motion` 15.0.2 | MIT; Motion+ paid one-time per developer (price not retrieved; motion.dev blocked) | none besides React | Yes (peer `^18 \|\| ^19`) | Inline style via CSSOM; `MotionConfig nonce` |
| GSAP + ScrollTrigger | gsap.com | gsap 3.15.1 (2026-11-04); @gsap/react 2.1.2 (2025-01-15) | **"Standard 'no charge' license"** (Webflow, effective 2025-04-30). Free commercial use incl. all plugins. **Not OSI open source.** It excludes use in tools that compete with Webflow's visual animation builder, and Webflow may terminate the license at its discretion (secondary sources; gsap.com blocked) | none | Yes (`useGSAP`) | Inline style via CSSOM |
| View Transitions API | MDN / web.dev | Platform | Free | `document.startViewTransition`; React 19.3 `<ViewTransition>` | React 19.3+ for the React component | CSS `::view-transition-*` |
| Lenis | lenis.darkroom.engineering | 1.3.30 (2026-12-01) | MIT | none | Yes (`lenis/react`) | n/a |
| lottie-web | airbnb.io/lottie | 5.13.0 (2025-05-21) | MIT | none | via wrapper | SVG/canvas |
| dotLottie (`@lottiefiles/dotlottie-web` / `-react`) | lottiefiles.com | 0.83.2 / 0.22.3 (Nov 2026) | MIT | Rust/ThorVG → WASM | Yes | canvas |
| Rive (`@rive-app/react-canvas`) | rive.app | 4.42.0 (2026-12-03) | Runtime MIT; editor free, but free-plan exports show a Rive splash screen; paid from $9/mo (Cadet) | WASM | Yes | canvas |
| Three.js | threejs.org | 0.187.0 (2026-10-30) | MIT | WebGL2, WebGPURenderer | n/a | canvas |
| React Three Fiber | r3f.docs.pmnd.rs | 9.8.2 (2026-10-14); v10 beta | MIT | peer `react >=19 <19.4`, three ≥0.156 | **v9 = React 19** | canvas |
| Spline | spline.design | runtime 2.0.231 (2026-12-08); react-spline 4.2.0 | **No license field in package.json**. Free plan publishes with a Spline logo; self-hosted export only on the top tier (secondary) | WebGPU with WebGL fallback, WASM, workers; react-spline peer lists `next` | Yes | canvas |
| Apache ECharts | echarts.apache.org | 6.1.0 (2026-05-19); 6.0 launched Aug 2025 | Apache-2.0 | zrender 6.1.0 | via thin wrapper (`echarts-for-react` 3.1.0, or a 30-line own hook) | canvas or SVG; theme objects (can read CSS vars at init) |
| Recharts | recharts.org | 3.11.3 (2026-11-29) | MIT | redux-toolkit, immer, reselect, victory-vendor (d3), es-toolkit | Yes | SVG; props |
| D3 | d3js.org | 7.9.2 (2026-11-03) | ISC | modular | n/a (math only) | you write SVG |
| Nivo | nivo.rocks | 0.99.0 (**2025-05-23**, 18+ months old) | MIT | d3, react-spring | peer includes ^19 | SVG/canvas, theme objects |
| visx (Airbnb) | airbnb.io/visx | 4.0.0 (2026-06-11) | MIT | d3 modules; xychart peers @react-spring/web | Yes (^18/^19) | Unstyled SVG primitives |
| TanStack Table | tanstack.com/table | 9.3.1 (2026-10-12); v9 stable since Aug 2026 (`useTable` + `features`) | MIT | @tanstack/table-core, @tanstack/react-store | Yes | Headless |
| TanStack Virtual | tanstack.com/virtual | 3.14.33 (2026-12-09) | MIT | none | Yes | Headless |
| AG Grid | ag-grid.com | 37.0.0 (2026-12-09) | Community MIT; **Enterprise commercial from $999/dev perpetual** (+1 yr support), Grid+Charts bundle from $1,498/dev | ag-stack, ag-charts-types | Yes | Theming API (JS-injected CSS) |
| lucide-react | lucide.dev | 1.89.0 (2026-12-08) | ISC | none | Yes | Inline SVG, `currentColor` |
| liquid-glass-react | github.com/rdev/liquid-glass-react | 1.1.1 (**2025-06-11**, no release since) | MIT | peer react ≥19 | Yes | SVG displacement + backdrop-filter |
| @specy/liquid-glass(-react) | github.com/Specy/liquid-glass | 1.12.1 / 1.0.2 (**2025-06-20**) | MIT | bundles three + html2canvas (screenshots the page) | Yes | WebGL canvas |

## 4. Matrix (evaluation for Göymen ERP)

Fit columns: a11y quality · maintenance · ERP fit · effort (S/M/L) · benefit · maintenance cost · **class** (A direct use / B small adaptation / C significant adaptation / D design reference only / E don't use).
Affected files for any adoption: `src/frontend/goymen-erp-web/package.json` (+ lockfile) and new `src/ui/*` wrappers styled with `*.module.css` and `--goy-ds-*` tokens.

| Library | a11y | Maintenance | ERP fit | Effort | Benefit | Maint. cost | Class | One-line rationale |
|---|---|---|---|---|---|---|---|---|
| **React Aria Components** | Best in class: full ARIA patterns, keyboard, focus management, i18n (tr-TR dates, numbers, collation), screen-reader-tested, virtualised collections | Very active (monthly, last 2026-12-02) | High: ComboBox, DatePicker, NumberField, Table/GridList, Menu, Dialog, Popover, Toast | M | High: replaces hand-rolled a11y logic for hard widgets | Low–Med (single vendor, Apache-2.0) | **B** | Headless, styles through `className` + `data-*`, so it maps cleanly onto CSS Modules; heavier per widget (~64 KB gz for dialog+popover+combobox) |
| Radix UI Primitives | Good (WAI-ARIA patterns, focus trap); weaker on combobox/date (no Combobox, no DatePicker) | Active but slower; maintainers left; owned by WorkOS | Medium: good Dialog/Popover/Menu/Tooltip, missing ERP-critical Combobox/DatePicker | S–M | Medium | Med (bus-factor risk) | **B** (only if RAC is rejected) | Smallest (~36 KB gz for 3 widgets), but the gaps force a second library for combobox/date |
| Base UI | Good (Radix/Floating UI alumni); has Combobox, NumberField, Toast | Active (monthly to Oct 2026) | Medium–High | M | Medium–High | Low–Med | **B** (alternative to RAC) | MIT, no runtime `<style>` injection (cleanest CSP), but less mature i18n/date story than RAC |
| shadcn/ui | Inherits from Base UI/Radix/RAC | Very active | Low: source is Tailwind utilities; 79 CSS files would clash | L (Tailwind migration) | Low for this repo | High | **D** | Use as visual/pattern reference only; adopting means a Tailwind migration, which is ruled out |
| Tailwind v4 | n/a | Very active | Conflicts with the CSS Modules + tokens architecture | L | Negative | High | **E** | Explicit non-goal; would fork the styling system |
| 21st.dev | Unknown, per author | Active marketplace | Low | M–L per component | Low | High (heterogeneous authors) | **D** | Inspiration gallery; Tailwind-based, licenses vary per author |
| Magic UI | Mostly decorative, a11y not a focus | Active | Low (marketing effects) | M | Low | Med | **D** | MIT free tier allows copying ideas, but it is Tailwind + motion marketing UI, not ERP UI |
| Aceternity UI | Decorative, a11y not a focus | Active | Low | M | Low | Med | **D/E** | Paid tier, Tailwind; license terms not verified; reference only |
| React Bits | Decorative; many components are canvas/WebGL text effects | Active (54k stars) | Low | M | Low | Med | **D** (E for copying code) | MIT + Commons Clause is source-available, not open source; avoid vendoring code, use as visual reference |
| **Motion** (`motion`) | Has `useReducedMotion` / `MotionConfig reducedMotion="user"` | Very active (15.0.2, 2026-12-08) | Medium: springs, layout/shared-layout, AnimatePresence exit animations, which CSS cannot do well | S | Medium | Low | **A** (scoped) | MIT, CSP-safe (CSSOM + nonce), ~36 KB gz with `m`/LazyMotion sync (official claim ~5 KB initial with async features, not reproduced here). Adopt only when CSS/View Transitions fall short |
| GSAP + ScrollTrigger | Neutral; you implement reduced motion (`gsap.matchMedia`) | Active | Low: ERP has no scroll storytelling | S | Low | Med (license risk) | **E** | Free but proprietary, revocable Webflow license; duplicates Motion; ScrollTrigger has no ERP use case |
| View Transitions API | Native; must honour reduced motion in CSS; may not animate Back/Forward (React skips `popstate` sync updates) | Platform; same-document VT Baseline since Oct 2025 (Chrome/Edge 111+, Safari 18+, Firefox 144+; Firefox lacks VT *types*) | High: route cross-fades, list→detail shared elements | S (React component needs 19.3; after go-live per U-7) | High at zero bundle cost | Very low | **A** | react-router 8.5 deprecates its own `viewTransition` prop in favour of React 19.3 `<ViewTransition>`; bump React 19.2.8 → 19.3.x after go-live (U-7) |
| Lenis | Breaks or alters native scroll expectations (scroll-snap, iframes, some AT programmatic scroll); respects reduced motion since 1.3.26 | Active | None: an ERP needs native scrolling | S | Negative | Low | **E** | Smooth-scroll hijacking hurts data-dense screens and a11y |
| lottie-web | SVG output not semantic; needs `aria-hidden` + text alternative | **Stale** (last release 2025-05) | Low | S | Low | Med | **E** | Full build uses `eval` for expressions; light build spawns Blob workers (`worker-src blob:`) |
| dotLottie | canvas; same alternative-text duty | Active | Low–Medium (empty-state / success illustrations) | S–M | Low | Low–Med | **C** | MIT, ~14 KB JS + ~480 KB gz WASM; must self-host WASM (defaults to jsdelivr/unpkg) and allow `'wasm-unsafe-eval'` |
| Rive | canvas; state machines can expose a11y only through your wrapper | Active | Low | M | Low | Med (+ designer tool cost) | **E** (D for inspiration) | ~100 KB JS + ~970 KB gz WASM is far too heavy for ERP micro-interactions |
| Three.js | canvas, no a11y | Active (monthly) | Very low (no 3D domain need identified) | L | Low | High | **E** | 130 KB+ gz for a cube; only for a future, justified 3D feature (e.g. warehouse/rack view) |
| React Three Fiber v9 | same as three | Active (v10 beta) | Very low | L | Low | High | **E** | ~244 KB gz; peer `react <19.4` will lag React upgrades |
| WebGL / WebGPU | n/a | WebGL2 universal; WebGPU in Chrome/Edge (Win/mac/ChromeOS/Android), Safari 26, Firefox 141+ Windows and 145+ Apple-silicon macOS; Linux/Intel-mac/Firefox-Android still rolling out as of late-2025 sources | Very low | — | — | — | **E** for now | No ERP feature needs GPU rendering; revisit only with a concrete visualisation need |
| Spline | canvas, no a11y | Active | None | M | Low | High | **E** | ~1.1 MB gz core, vendor telemetry/CDN hosts, WASM + workers, no license field; incompatible with strict CSP and offline use |
| **Apache ECharts 6** | Opt-in `aria` module auto-generates chart descriptions; **decal patterns** (non-colour encoding); no per-point keyboard navigation (secondary source) | Active (6.1.0 May 2026; Apache PMC) | High: bar/line/pie/heatmap/sankey/gauge/large data, dataZoom, dark theme, SVG or canvas | M | High (breadth, large datasets) | Low–Med | **B** | Apache-2.0, tree-shakable (~182–186 KB gz for a typical set); wrap in one `src/ui/Chart` that reads `--goy-ds-*` tokens into the theme; add a visually hidden data table for SR users |
| Recharts 3 | `accessibilityLayer` on by default (tab + arrow keys); VoiceOver issues reported | Active | Medium | S | Medium | Low–Med | **C** | ~130 KB gz with Redux Toolkit/immer inside; weaker for large data; styling by props, not CSS |
| D3 | Whatever you build | Stable, slow | As a math layer only (scales, shapes, formats) | M–L | Medium | Med | **B** (submodules only) | Import `d3-scale`/`d3-shape` (~15 KB gz) if you go the visx route; never `d3` whole (`d3-dsv` uses `new Function`) |
| Nivo | Partial (some keyboard/aria props) | **Stale** (0.99.0, May 2025) | Medium | S | Medium | Med–High | **E** | No release for 18 months; theme-object styling; injects style |
| **visx 4** | Whatever you build (SVG, so you can add `<title>`, `role`, focusable marks) | Moderate cadence; v4.0.0 Jun 2026 | High *if* the team wants full control | M–L | High (fully token-styled SVG, CSS Modules-friendly) | Med | **B** | ~23 KB gz primitives, CSS-styleable SVG, but every chart type, tooltip and legend is hand-built |
| **TanStack Table v9** | Headless: semantics come from your `<table>`, which already exists in `DataTable.tsx` | Active (v9 stable Aug 2026) | High: sorting, filtering, grouping, column visibility/pinning/resizing as state, rendered by GOY-DS DataTable | M | High | Low | **A/B** | ~14 KB gz with sort+filter+page; keep `DataTable.tsx` dumb and add a `useErpTable` adapter; write v9 API from day one (no v8 migration) |
| **TanStack Virtual** | Headless; you keep `aria-rowcount`/`aria-rowindex` | Very active | High for 1k+ row lists | S–M | High | Low | **A** | ~11 KB gz; CSSOM transforms are CSP-safe |
| AG Grid Community | Good (ARIA grid, keyboard) | Very active (v37, 2026-12-09) | Medium: powerful, but its own DOM and theming bypass GOY-DS | M | Medium–High for spreadsheet-like screens | Med–High | **C** | ~235–377 KB gz; Theming API injects CSS (`styleNonce` needed); string expressions use `new Function`; second table system next to `DataTable.tsx` |
| AG Grid Enterprise | same | same | Only if pivot/Excel export/server-side row model become requirements | M | High for those features | High + $999+/dev | **E** now (OPEN decision) | Commercial license is a procurement/user decision, not an engineering default |
| **lucide-react** | Icons `aria-hidden` by default; you add labels on icon-only buttons | Very active | High | S | Medium | Very low | **A** | ISC, tree-shakes to ~0.25 KB/icon, `currentColor` + stroke width fit tokens |
| liquid-glass-react | Decorative; contrast over arbitrary backdrops is a WCAG 1.4.3/1.4.11 risk | **Abandoned-looking** (single burst Jun 2025, 23 open issues) | Very low | S | Low | Med | **E** | Displacement works only in Chromium (README: Safari/Firefox partial, no displacement); backdrop-filter repaint cost |
| @specy/liquid-glass | same | Abandoned-looking (Jun 2025, 149 stars) | None | M | Low | High | **E** | Screenshots the page with html2canvas into three.js (~224 KB gz); "initialization is expensive"; self-described "weird attempt" |

## 5. Recommendation per category

1. **Accessible primitives (popover, dialog, combobox, menu, date, number).** Use **React Aria Components**, wrapped as `src/ui/Dialog.tsx`, `Popover.tsx`, `ComboBox.tsx`, `DateField.tsx`, `Menu.tsx` with CSS Modules targeting `[data-focus-visible]`, `[data-selected]` and similar attributes.
   - Why: strongest WCAG 2.2 AA story, Turkish locale formatting through `@internationalized/*`, and it is the only one of the three with production-grade DatePicker + ComboBox + NumberField.
   - Trade-off: about 1.8× Radix's size per widget and Adobe's API idioms (`slot`, collections).
   - Fallback: **Base UI**, which is MIT, has no runtime style injection and does have Combobox. Choose Radix only if the widget list stays at Dialog/Popover/Menu/Tooltip.
   - Do **not** mix two primitive libraries.
2. **Component kits** (shadcn, 21st.dev, Magic UI, Aceternity, React Bits): **design reference only**. They all assume Tailwind. React Bits code is MIT + Commons Clause, so don't vendor it.
3. **Motion.** Use **CSS first**: transitions/keyframes on `transform`/`opacity`, plus `@starting-style` and `transition-behavior: allow-discrete` for enter/exit of popovers/dialogs (these are Baseline in current Chrome, Safari and Firefox; verify per-feature on caniuse before relying on them). Then **View Transitions** for route and list→detail changes, through `document.startViewTransition` now and React 19.3 `<ViewTransition>` (react-router 8.5's recommended path) after go-live per U-7. Add **Motion** (`motion/react-m` + `LazyMotion`) only for springs, drag/reorder, `layout` animations or exit animations of mapped lists. **No GSAP, no Lenis.**
4. **Vector animation.** None by default. If illustrations are needed, prefer static SVG plus CSS. Use dotLottie (class C) only with self-hosted WASM and `'wasm-unsafe-eval'`, lazy-loaded on the screen that needs it.
5. **3D / WebGL / WebGPU / Spline.** None (E). There is no ERP need. Revisit with a concrete feature and an ADR.
6. **Charts: exactly one library.**
   - **ECharts 6 (tree-shaken, SVG renderer by default, canvas for large series)** for breadth and large datasets. Its aria descriptions and decals help, but you still need a hidden data-table alternative and keyboard access through the table.
   - **visx (+ d3-scale/d3-shape)** if the priority is full token/CSS-Module styling and the smallest bundle, at the cost of hand-building every chart.
   - Decide by the reporting backlog. If heatmaps, sankey, gauges or dataZoom are needed → ECharts. If the backlog is bar/line/area/sparkline only → visx.
   - Recharts is a reasonable middle ground (C), but it is heavier than visx with less control and weaker on big data. Nivo is stale (E).
7. **Tables.** Use **TanStack Table v9 + TanStack Virtual** behind the existing `DataTable.tsx`, which stays the single rendering surface with its semantic `<table>`, sticky header and pins. AG Grid Community only if a spreadsheet-grade editing screen is specified (C). Enterprise is an `OPEN-*` procurement decision.
8. **Icons.** Use **lucide-react** (A), wrapped in `src/ui/Icon.tsx`. The wrapper enforces `aria-hidden` and requires a label prop on icon-only buttons.
9. **Liquid glass.** Don't use the npm libraries (E). If a "premium glass" look is wanted, do it with plain CSS: a static `backdrop-filter: blur()` on a few chrome surfaces (top bar, dialogs), with a solid fallback under `@supports not (backdrop-filter: blur(1px))`, under `prefers-reduced-transparency: reduce` (supported only in Chromium so far, so the solid default must be safe), and under `forced-colors: active`. Check token contrast against the worst-case backdrop; `tokenContrast.test.ts` already exists for this kind of check. Never use SVG-displacement refraction, which is Chromium-only and costly.

## 6. Recommended minimal stack

| Need | Choice | Deps added | gz KB (measured) |
|---|---|---|---:|
| Route/page/list→detail motion | CSS + View Transitions via React 19.3 `<ViewTransition>` | 0 (CSS + `document.startViewTransition` now; the 19.3.x bump comes after go-live per U-7) | 0 |
| Micro-interactions, enter/exit | CSS transitions, `@starting-style` | 0 | 0 |
| Springs / layout / reorder (when needed) | `motion` (`m` + `LazyMotion`, `MotionConfig reducedMotion="user"`) | 1 | ~36 (sync domAnimation) |
| Dialog / popover / combobox / date / menu | `react-aria-components` | 1 (+ its internal deps) | ~64 for 3 widgets; grows per widget |
| Table logic | `@tanstack/react-table` v9 | 1 | ~14 |
| Virtualisation | `@tanstack/react-virtual` | 1 | ~11 |
| Charts | `echarts` (tree-shaken, own `useEChart` hook, no `echarts-for-react`), **or** `@visx/*` + `d3-scale`/`d3-shape` | 1 (or ~5 small) | ~185 (or ~25–55) |
| Icons | `lucide-react` | 1 | ~2.5 per 10 icons |

That is six runtime dependencies in total. Charts and Motion should be **route-level lazy chunks** (`React.lazy`), so the shell's initial bundle grows only by RAC widgets, TanStack and icons, roughly 90 KB gz.

**Explicit trade-offs:**
- RAC instead of Radix: about 28 KB more gz, in exchange for real DatePicker/ComboBox/i18n and stronger a11y.
- ECharts instead of visx: about 130–160 KB more gz and canvas-first rendering (less CSS control; you style it through a JS theme read from tokens), in exchange for chart breadth and big-data performance.
- Motion added late: about 36 KB that CSS + View Transitions often make unnecessary, so it is gated per screen.
- TanStack instead of AG Grid: you build editing, resizing and keyboard grid navigation yourself, but you keep GOY-DS semantics and avoid 235+ KB plus runtime-injected CSS.
- React 19.3 bump: required for `<ViewTransition>`, but U-7 (9 Dec 2026) puts it after go-live and makes it not a prerequisite; until then use CSS and `document.startViewTransition`. The legacy react-router `viewTransition` prop works on 19.2 but is deprecated, so don't build on it.

## 7. Performance notes per animation type

- **Compositor-only (cheap, off the main thread):** `transform` (translate/scale/rotate) and `opacity`. In Chromium, `filter` on an already-composited layer can also animate on the compositor, but don't rely on that cross-browser. Everything else (`width`/`height`/`top`/`left`/`margin`/`padding`, `box-shadow`, `border-radius`, `background-color`, `clip-path` in most engines, `grid-template-*`) triggers layout and/or paint every frame.
- **Height/accordion:** animate `grid-template-rows: 0fr → 1fr` or `interpolate-size: allow-keywords` (Chromium-only today) for occasional use. Use transform/opacity for frequent use. Motion's `layout` uses FLIP (transform), so it stays compositor-friendly.
- **`backdrop-filter`:**
  - The browser must re-sample and blur everything *behind* the element on every frame in which the element or its backdrop changes. Cost grows with blurred area × blur radius.
  - Moving a glass panel, or scrolling content under it, repaints the blur each frame. Animating the blur radius itself is the most expensive option.
  - Rules: keep glass static; animate the panel's `opacity`/`transform` on a child layer, not the blur; cap the radius (≤ 12–16 px) and the area; avoid glass over virtualised/scrolling tables; avoid nested glass layers; and drop it under `prefers-reduced-transparency` and on low-end devices.
  - SVG `feDisplacementMap` "liquid glass" adds a full filter pass and is Chromium-only.
- **View Transitions:**
  - The browser snapshots old and new states as images, and a `::view-transition` overlay covers the page, so **input is blocked for the animation's duration**. Keep ERP transitions ≤ 200–250 ms.
  - Every named element (`view-transition-name`) is another captured layer. Don't name every table row; use `match-element` sparingly and give large lists one group.
  - Disable under `prefers-reduced-motion` (CSS snippet from the react-router docs). Back/Forward may not animate (React skips sync `popstate` updates).
- **`will-change`:** apply it just before an animation and remove it afterwards. Never apply it globally: each promoted layer costs GPU memory.
- **Charts:** use SVG for ≤ about 1–2k marks (DOM/CSS-styleable, focusable) and canvas beyond that. ECharts `large: true`/`progressive` and `sampling: 'lttb'` for big line series. Disable chart entry animations under reduced motion (`animation: false`).
- **Tables:** virtualise beyond about 200–300 rows. Combine sticky headers with `contain: layout paint` / `content-visibility: auto` on off-screen sections. Never animate row height in a virtual list.
- **Lottie/Rive/WebGL:** they run requestAnimationFrame loops on the main thread (or a WASM worker). Pause them offscreen (dotLottie `freezeOnOffscreen` is on by default) and on reduced motion.

## 8. Open questions (for Sinan / ChatGPT spec lane; candidates for `OPEN-*` / `NEEDS-SINAN`)

1. **CSP target and mechanism.** nginx currently sends no CSP. Should the policy be strict (`style-src 'self'` + nonce via nginx `sub_filter`/`$request_id`, or hashes)? This decides whether RAC/Radix/Motion style injection needs nonce plumbing (all three support it) and rules AG Grid's Theming API in or out. Security policy is a human decision.
2. **React 19.3 bump.** Decided by U-7 (9 Dec 2026): after go-live, not a prerequisite. It is needed only for `<ViewTransition>`; the range `^19.2.8` allows it but the lockfile pins 19.2.8.
3. **Chart scope.** Which chart types do the reporting/dashboard specs need (heatmap, sankey, gauge, dataZoom, >10k points)? The answer decides ECharts vs visx.
4. **Spreadsheet-grade grid.** Is there any screen requiring Excel-like cell editing, pivoting, server-side row model or Excel export? If yes, AG Grid Community/Enterprise becomes a candidate, and the Enterprise license ($999+/dev) is a procurement decision.
5. **Glass / premium look.** `docs/ui/premium-glass/` exists. Confirm whether glass is decorative chrome only (CSS `backdrop-filter`, fine) or expected on content surfaces (contrast and performance risk; do not use the npm liquid-glass libraries).
6. **Primitive library choice.** RAC (recommended) vs Base UI. The deciding factor is whether DatePicker/NumberField with Turkish locale semantics are required soon.
7. **Unverified items** (hosts blocked here): GSAP license exact wording (gsap.com), Motion+ current price and official LazyMotion sizes (motion.dev), Aceternity and 21st.dev license texts, Spline runtime license. Re-check if these hosts are allowed later. None of them is in the recommended stack.
8. **Firefox and View Transition *types*.** Firefox 144 shipped same-document VT without types. Avoid type-based styling or provide a fallback.

## Sources

- npm registry metadata, tarballs and an isolated install (2026-12-09)
- react-router 8.5.3 `docs/how-to/view-transitions.md` (from the npm tarball)
- [web.dev: same-document view transitions Baseline](https://web.dev/blog/same-document-view-transitions-are-now-baseline-newly-available) · [caniuse view-transitions](https://caniuse.com/view-transitions)
- [web.dev: WebGPU supported in major browsers](https://web.dev/blog/webgpu-supported-major-browsers)
- [Webflow: GSAP becomes free](https://webflow.com/blog/gsap-becomes-free) · [GSAP standard license (scancode mirror)](https://scancode-licensedb.aboutcode.org/gsap-standard-no-charge-2025.html) · [Pinegrow forum discussion](https://forum.pinegrow.com/t/gsap-has-been-acquired-by-webflow/9906)
- [Motion LazyMotion docs](https://motion.dev/docs/react-lazy-motion) · [Motion reduce bundle size](https://motion.dev/docs/react-reduce-bundle-size) · [Motion+](https://motion.dev/plus) (via search; host blocked)
- [AG Grid license pricing](https://www.ag-grid.com/license-pricing/) · [AG Grid security/CSP](https://www.ag-grid.com/react-data-grid/security/) · [AG Grid theming](https://www.ag-grid.com/react-data-grid/theming/)
- [TanStack Table v9 announcement](https://tanstack.com/blog/announcing-tanstack-table-v9)
- [shadcn changelog: Base UI default (2026-07)](https://ui.shadcn.com/docs/changelog/2026-07-base-ui-default) · [shadcn React Aria (2026-07)](https://ui.shadcn.com/docs/changelog/2026-07-react-aria) · [shadcn Tailwind v4](https://ui.shadcn.com/docs/tailwind-v4)
- [InfoQ: Base UI v1](https://www.infoq.com/news/2026/02/baseui-v1-accessible) · [Radix alternatives 2026](https://designrevision.com/alternatives/radix-ui)
- [React Aria styling](https://react-aria.adobe.com/styling)
- [React Bits repo + LICENSE](https://github.com/DavidHDev/react-bits) · [Magic UI LICENSE](https://raw.githubusercontent.com/magicuidesign/magicui/main/LICENSE.md) · [Aceternity licence](https://ui.aceternity.com/licence) / [brand facts](https://ui.aceternity.com/brand-facts) (via search) · [21st.dev pricing](https://21st.dev/pricing.md) (via search)
- [ECharts ARIA handbook](https://echarts.apache.org/handbook/en/best-practices/aria) · [ECharts 6 features](https://echarts.apache.org/handbook/en/basics/release-note/v6-feature)
- [Recharts 3.0.0 release](https://newreleases.io/project/npm/recharts/release/3.0.0) · [Recharts VoiceOver discussion](https://github.com/recharts/recharts/discussions/4662)
- [visx discussion #1908](https://github.com/airbnb/visx/discussions/1908)
- [Rive pricing docs](https://rive.app/docs/account-admin/pricing.md) · [Spline pricing](https://spline.design/pricing)
- [Lenis README](https://raw.githubusercontent.com/darkroomengineering/lenis/main/README.md) · [GSAP forum: ScrollSmoother accessibility](https://greensock.com/forums/topic/34032-scrollsmoother-accessibility/)
- [liquid-glass-react](https://github.com/rdev/liquid-glass-react) · [Specy/liquid-glass](https://github.com/Specy/liquid-glass)
