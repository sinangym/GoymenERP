# GöymenERP: "Premium Glass & Data Intelligence" design reference library

> Research document, not a decision. Prepared 9 December 2026. Context: an enterprise ERP for a Turkish steel and metal manufacturer (finance, sales, purchasing including HRC coil prices, inventory, production, logistics). The frontend is React 19, TypeScript and Vite with CSS Modules, `--goy-ds-*` tokens and IBM Plex. It has no component library, no chart library and no CSP header, and ships a 6.13 MB single JS bundle. That stack description comes from `docs/ui/premium-glass/01_MEVCUT_DURUM_DENETIMI.md` in the repo. The target is a glass, bento, data-dense and motion look that stays fast and meets WCAG 2.2 AA.

---

## 1. Access log

**How this research was done.** This session has a restricted network allowlist, so most design sites could not be opened directly. Three channels worked:

| Channel | Status | What was obtained |
|---|---|---|
| `developer.apple.com` (WebFetch and the HIG JSON API `/tutorials/data/design/human-interface-guidelines/*.json`) | **OK** | Full text of the HIG pages Materials, Accessibility, visionOS (Designing for visionOS, Windows, Ornaments, Eyes); the WWDC25 session 219 "Meet Liquid Glass" transcript; and the docs "Adopting Liquid Glass" and "Applying Liquid Glass to custom views" |
| `raw.githubusercontent.com` | **OK** (only for raw files; the GitHub REST API answered "repository not enabled for this session") | Microsoft's own docs source (`MicrosoftDocs/windows-dev-docs`: `acrylic.md`, `mica.md`); IBM Carbon website source (`carbon-website`: themes, color, motion, data table); Flutter `motion.dart` (the official M3 duration and easing tokens); `siemens/ix` README; `rdev/liquid-glass-react` README |
| `registry.npmjs.org` | **OK** | `@mdn/browser-compat-data` 8.1.12 (data timestamp 2026-12-03), `web-features` 3.49.0 (Baseline status), and license fields for every library cited |
| WebSearch | **OK** | Search-result summaries for every blocked site. Claims that rest only on these summaries are marked *(via search)* below |

**Blocked at the network level.** These failed with DNS `ENOTFOUND` or HTTP 000. This is the sandbox's allowlist, not the site's own login wall. No retries were made.
`learn.microsoft.com`, `fluent2.microsoft.design`, `m3.material.io`, `material.io`, `developer.mozilla.org`, `caniuse.com`, `web.dev`, `www.w3.org`, `www.nngroup.com`, `axesslab.com`, `carbondesignsystem.com`, `experience.sap.com`, `atlassian.design`, `ant.design`, `vercel.com`, `linear.app`, `stripe.com`, `docs.stripe.com`, `tympanus.net` (Codrops), `www.awwwards.com`, `godly.website`, `land-book.com`, `dribbble.com`, `www.behance.net`, `mobbin.com`, `refero.design`, `css-tricks.com`, `kube.io`, `unpkg.com`.
- For Microsoft and Carbon, the same content was read from their GitHub doc sources instead, so it is verbatim.
- **Dribbble, Behance, Mobbin, Refero, Godly and Land-book:** their login walls or paywalls could not be tested, because the network blocked them first. Mobbin and Refero are generally known to gate full browsing behind an account or subscription, but that was **not verified in this session**. Gallery entries below use only search-result metadata such as titles and descriptions. No screenshot was inspected.
- **If you want primary-source verification**, these hosts need to be allowed in the session network settings: `learn.microsoft.com`, `m3.material.io`, `www.nngroup.com`, `carbondesignsystem.com`, `experience.sap.com` / `www.sap.com`, `linear.app`, `vercel.com`, `atlassian.design`.

**Items that could not be identified.** Two query variants were run for each, then the item was dropped.
| Query | Result |
|---|---|
| "xiaobima" creative websites | **Not identifiable.** No site, studio or handle by that spelling. The nearest hits ("Xiaoma DesignNav" on Notion, assorted Dribbble/Behance "xiao…" profiles) are unrelated or unconfirmed. |
| "ShipRadar" | **Not identifiable.** No product, studio or Awwwards entry by that name. Only generic logistics-dashboard shots (Contra/Dribbble) and an unrelated "ShipDaddy" case study came up. |
| Video phrase "Systems that hold up" | **Not identifiable** as an exact tagline. Weak thematic match: Anika Labs ("A studio built around systems… how things hold together over time"). Unconfirmed, so do not attribute it. |
| Video phrase "We build systems, not just software" | **Not identifiable.** No verbatim match. The idea appears in generic blog posts (Clevyr, DEV Community, the "Software Systems Aren't Just Software" podcast). Probably an agency reel line that is not indexed. |

---

## 2. Reference table (58 references)

Legend for **Idioms**: PE = Premium Enterprise, SP = Spatial UI, GM = Glassmorphism, LG = Liquid Glass, BE = Bento, DI = Data Intelligence, MI = Minimalism, ED = Editorial, GR = Gradient Mesh, LC = Luxury Corporate, CC = Creative Cinematic, KT = Kinetic Type, ST = Scrollytelling, MO = Motion, 3D.

Legend for **Class**: A = use directly, B = small adaptation, C = significant adaptation, D = design reference only, E = don't use.

### 2.1 Platform guidelines (glass, materials, spatial)

| # | Name | URL | Cat. | Idioms | Strengths | Weaknesses for ERP | Technical basis | License | ERP fit | Class |
|---|---|---|---|---|---|---|---|---|---|---|
| 1 | Apple HIG: Materials (Liquid Glass + standard materials) | https://developer.apple.com/design/human-interface-guidelines/materials | guideline | LG, GM, SP, MI | The clearest rules anywhere on *where* glass belongs: navigation and controls only, never content. Regular vs clear variants. 35% dimming rule. Vibrancy levels | Native-platform material. On the web it can only be approximated, and system adaptivity (light/dark flip, frost) has to be hand-built | SwiftUI `glassEffect`, UIKit/AppKit materials | Docs © Apple (reference only) | High | B (the rules), E (the visuals as assets) |
| 2 | WWDC25 session 219 "Meet Liquid Glass" | https://developer.apple.com/videos/play/wwdc2025/219/ | guideline | LG, MO, SP | Design rationale in Apple's own words: no glass on glass, tint only primary actions, three conditions for clear glass, and accessibility adaptations | Media/consumer framing. Morphing and elastic motion are too playful for back-office work | Talk + transcript | © Apple | High | B |
| 3 | Apple "Adopting Liquid Glass" | https://developer.apple.com/documentation/technologyoverviews/adopting-liquid-glass | guideline | LG | Migration checklist: drop custom bar backgrounds, use scroll-edge effects, test with Reduce Transparency/Motion, provide an increased-contrast variant for every custom colour | Apple-API specific | SwiftUI/UIKit/AppKit | © Apple | High | B |
| 4 | Apple "Applying Liquid Glass to custom views" | https://developer.apple.com/documentation/swiftui/applying-liquid-glass-to-custom-views | tutorial | LG, MO | Performance principle: group glass in one `GlassEffectContainer` (one sampling pass, shapes merge) | SwiftUI only | SwiftUI | © Apple | Med | D (the principle carries over: one shared backdrop layer, not N blurred cards) |
| 5 | Apple HIG: Accessibility | https://developer.apple.com/design/human-interface-guidelines/accessibility | guideline | — | Uses WCAG AA values. If the default design misses them, an Increase Contrast scheme is required. Concrete reduce-motion list (no animating into/out of blurs, no z-axis depth animation, fades instead of slides) | — | — | © Apple | High | A (the rules) |
| 6 | Apple HIG visionOS: Windows (glass material) | https://developer.apple.com/design/human-interface-guidelines/windows | guideline | SP, LG, 3D | Glass as a grounding, light-adaptive window material. Keep the glass background. Minimise 3D depth in windows | Passthrough/spatial context does not exist on desktop web | visionOS/RealityKit | © Apple | Med | D |
| 7 | Apple HIG visionOS: Ornaments | https://developer.apple.com/design/human-interface-guidelines/ornaments | guideline | SP, LG | Floating control bar attached to a window edge, no wider than the window, borderless buttons, kept visible. A good model for an ERP floating bulk-action or toolbar bar | Spatial z-offset has to be faked with shadow | visionOS | © Apple | Med | C |
| 8 | Apple HIG: Eyes (hover effects) | https://developer.apple.com/design/human-interface-guidelines/eyes | guideline | SP, MO | Hover-highlight rules: one containing shape per interactive group; delay choice (none, short, long for tooltips); keep one primary view static during hover | Gaze input. On the web this maps to `:hover` / `:focus-visible` | visionOS | © Apple | Med | C |
| 9 | Apple Design Resources (iOS/macOS/visionOS 26 UI kits) | https://developer.apple.com/design/resources/ | design kit | LG, SP | Pixel-accurate Liquid Glass references for studying | The 2023 license PDF ties use to mock-ups of software for Apple platforms *(via search)*. **Not for a web ERP's visual assets** | Figma/Sketch | Apple Design Resources License (restrictive) | Low | E (as assets), D (to look at) |
| 10 | Microsoft Fluent: Acrylic material | https://learn.microsoft.com/windows/apps/design/style/acrylic (source: `MicrosoftDocs/windows-dev-docs/hub/apps/design/style/acrylic.md`) | guideline | GM, PE | The most explicit *where-and-when* plus fallback spec in the industry: transient surfaces only; solid colour when transparency is off, in Battery Saver, on low-end hardware, or in High Contrast; no accent text on acrylic; recipe = blur + exclusion blend + tint + noise | Windows-native; no automatic power/hardware fallback on the web | WinUI `AcrylicBrush` | Docs CC-BY-4.0 (MicrosoftDocs repo) | High | A (rules), B (recipe) |
| 11 | Microsoft Fluent: Mica / Mica Alt | https://learn.microsoft.com/windows/apps/design/style/mica (source as above, `mica.md`) | guideline | PE, MI | Opaque base layer sampled once, so it is cheap. Two-layer model: base + low-opacity "layer fill" content layer; card pattern; apply the backdrop material once per app | Wallpaper-derived tint has no web equivalent. Emulate it with a static, pre-blurred gradient image | WinUI `MicaBackdrop` | CC-BY-4.0 docs | High | B |
| 12 | Fluent 2 design system (material, layering) + Fluent UI React v9 | https://fluent2.microsoft.design/material · npm `@fluentui/react-components` | design system | PE, GM, MI | Enterprise-proven tokens, acrylic/smoke/solid layering, React implementation | Office look; heavy if adopted wholesale | React, Griffel CSS-in-JS | MIT | Med | D (the project already has its own tokens; borrow layering ideas) |

### 2.2 Enterprise design systems (density, tokens, motion, data viz)

| # | Name | URL | Cat. | Idioms | Strengths | Weaknesses for ERP | Technical basis | License | ERP fit | Class |
|---|---|---|---|---|---|---|---|---|---|---|
| 13 | Material 3: motion easing and duration tokens | https://m3.material.io/styles/motion/easing-and-duration/tokens-specs (values verified in `flutter/packages/flutter/lib/src/material/motion.dart`) | design system | MO | A complete, named token scale: 16 durations from short1 50 ms to extralong4 1000 ms, plus standard, emphasized and legacy curves | Emphasized curve is a path; on the web it is approximated with `cubic-bezier(0.2,0,0,1)` | Tokens | Apache-2.0 (`@material/web`) | High | A (as token values) |
| 14 | Material 3: tone-based surfaces | https://material.io/blog/tone-based-surface-color-m3 | article | PE, MI | Elevation shown by **tonal surface roles** (surface-container low → highest), with shadows optional. Cheaper and more legible than glass for content cards | Google tonal palette needs mapping onto the GöymenERP palette | Color roles | Apache-2.0 | High | B |
| 15 | Material 3 Expressive `MotionScheme` (standard vs expressive springs) | https://developer.android.com/reference/kotlin/androidx/compose/material3/MotionScheme | design system | MO | Official split: **standard** for "utilitarian UI elements and recurring interactions", **expressive** for hero moments *(via search)* | Spring physics have no CSS equivalent apart from `linear()` approximations | Compose | Apache-2.0 | Med | B |
| 16 | IBM Carbon: themes and layering model (White / g10 / g90 / g100) | https://carbondesignsystem.com/elements/themes/overview/ · https://carbondesignsystem.com/elements/color/overview/ | design system | PE, MI, DI | Four themes with a deterministic **layering model**: light themes alternate White/Gray 10 per layer; dark themes go one step lighter per layer. Role-based tokens never change across themes. IBM Plex already in the project | Corporate-flat; no glass | Sass tokens, `@carbon/react` | Apache-2.0 | High | A/B |
| 17 | IBM Carbon: motion (productive vs expressive) | https://carbondesignsystem.com/elements/motion/overview/ | design system | MO | Exact cubic-beziers and a duration table (fast-01 70 ms … slow-02 700 ms). "Productive" motion covers data tables and visualisations: the right default for an ERP | — | Tokens | Apache-2.0 | High | A |
| 18 | IBM Carbon: data table | https://carbondesignsystem.com/components/data-table/usage/ | design system | DI, PE | Five row sizes (xs to xl), header row must match row size, toolbar pairing, zebra modifier, batch actions | Carbon React table is heavyweight; use it as the spec | React | Apache-2.0 | High | B |
| 19 | IBM Carbon: data-visualization colour palettes | https://carbondesignsystem.com/data-visualization/color-palettes/ | design system | DI | Categorical sequence order matters for accessibility; alert colours (red/orange/yellow/green); mono/duo-chrome sequential palettes; extended warm options *(via search)* | Cool-skewed brand palette | Tokens | Apache-2.0 | High | B |
| 20 | SAP Fiori Horizon theme family | https://www.sap.com/design-system/fiori-design-web/ (Theming; Morning/Evening Horizon) | design system | PE, MI | ERP-native visual language. Morning and Evening Horizon at **WCAG 2.2 AA**, High Contrast Black at **AAA**, plus HCW; Evening is for low-light settings and "does not replace high-contrast themes" *(via search)* | No glass; SAP-flavoured | UI5 theming parameters | Docs © SAP; UI5 Apache-2.0 | High | B |
| 21 | SAP Fiori Overview Page + analytical cards | https://www.sap.com/design-system/fiori-design-web/ (Overview Page / Analytical Card) | design system | BE, DI, PE | The original **enterprise bento**: role-based card grid with fixed and resizable layouts; an analytical card is one KPI/chart object without a footer; "fewer than three cards → use the object page" *(via search)* | Card chrome is dated | UI5 `sap.ovp` | © SAP / Apache-2.0 | High | B |
| 22 | SAP Fiori Dynamic Page / Object Page floorplans | https://www.sap.com/design-system/fiori-design-web/ (Dynamic Page, Object Page) | design system | PE, DI | Collapsible header with KPIs, anchor-bar sections, sticky header snapping. A good model for Cari, Ürün and Sipariş detail screens | Verbose | UI5 | © SAP / Apache-2.0 | High | B |
| 23 | SAP Fiori content density (cozy / compact / condensed) | https://www.sap.com/design-system/fiori-design-web/ (Content Density) | guideline | PE, DI | Compact for mouse and keyboard, cozy for touch; never mix within one hierarchy; set density at the app level; compact rows ≈ 2rem (32 px), cozy touch ≈ 2.75rem (44 px) *(via search)* | — | UI5 | © SAP | High | A (the rule) |
| 24 | UI5 Web Components (incl. Fiori) | npm `@ui5/webcomponents`, `@ui5/webcomponents-fiori` | code | PE | Framework-agnostic web components with Horizon themes built in | Shadow DOM styling friction with CSS Modules; bundle size | Web Components | Apache-2.0 | Low | D |
| 25 | Atlassian Design System: elevation surfaces | https://atlassian.design/foundations/elevation | design system | PE, MI | Four semantic surfaces: **sunken / default / raised / overlay**. Only raised and overlay carry paired shadow tokens (`elevation.surface.overlay` + `elevation.shadow.overlay`) *(via search)* | — | `@atlaskit/tokens` | Apache-2.0 | High | A (the naming model) |
| 26 | Atlassian Design System: motion tokens | https://atlassian.design/foundations/motion | design system | MO | Semantic motion tokens bundle duration + easing + property (e.g. `motion.popup.enter`); asymmetric enter/exit durations per component *(via search)* | Millisecond values not confirmed | `@atlaskit/tokens` | Apache-2.0 | Med | B |
| 27 | Ant Design / Ant Design Pro / ProComponents | https://ant.design/docs/spec/values · npm `antd`, `@ant-design/pro-components` | design system | DI, PE | The densest open patterns for back-office work: ProTable (query form + table + toolbar), ProForm, StepsForm, descriptions lists. Common in Chinese ERP/MES | Visual style is generic; full adoption breaks the existing CSS Modules and tokens setup | React, CSS-in-JS | MIT | Med | C (patterns), E (the library itself) |
| 28 | Vercel Geist: materials, colours, typography | https://vercel.com/geist/materials · https://vercel.com/geist/colors · font https://github.com/vercel/geist-font | design system | PE, MI | Named surface tiers: `material-base`/`small` 6 px radius, `medium`/`large` 12 px; floating `tooltip` 6 px, `menu`/`modal` 12 px, `fullscreen` 16 px; high-contrast 10-step colour scales *(via search)* | Developer-tool aesthetic; fonts would compete with IBM Plex | Tailwind/React | Geist fonts **OFL-1.1**; DS docs proprietary | High | B (tier model), D (look) |
| 29 | Siemens iX (Industrial Experience) | https://ix.siemens.io · https://github.com/siemens/ix | design system | PE, DI, MI | **Industrial software** DS: light and dark for every component, token CSS variables, dashboards, KPI, event lists. Closest open source match to a steel plant's production and logistics screens | Brand themes reserved for Siemens; only the classic open-source themes are free *(via search)* | Web components + React/Angular/Vue | **MIT** (README) | High | B/C |
| 30 | Palantir Blueprint | https://blueprintjs.com · npm `@blueprintjs/core` | design system | DI, PE | "Optimized for building complex, data-dense web interfaces for desktop applications". Spreadsheet-like Table, dark theme, keyboard focus | Plain styling; not mobile | React | Apache-2.0 (npm) | High | C (patterns), D |
| 31 | Stripe Apps design / UI toolkit | https://docs.stripe.com/stripe-apps/design · /components · /patterns | design system | PE, MI | A disciplined constrained-component model ("custom styling … intentionally limited"); drawer/ContextView pattern; Figma kit; patterns for loading/empty/error states | Constraints suit an extension platform, not a whole ERP | React UI extension SDK | MIT (`@stripe/ui-extension-sdk`); Figma kit Figma Community terms | Med | D |
| 32 | ISA-101 High-Performance HMI principles | https://blog.isa.org/the-high-performance-hmi · https://control.com/technical-articles/going-gray/ | guideline | DI, MI | Industrial control-room doctrine: **grey for normal, saturated colour only for abnormal or alarm states**; low glare. Directly fits furnace, line and coil tracking views | Standard text is paywalled; exact grey values vary by vendor *(via search)* | — | ANSI/ISA-101.01-2015 (paid standard) | High (production) | B |

### 2.3 Product UIs and design write-ups

| # | Name | URL | Cat. | Idioms | Strengths | Weaknesses for ERP | Technical basis | License | ERP fit | Class |
|---|---|---|---|---|---|---|---|---|---|---|
| 33 | Linear: "How we redesigned the Linear UI (part II)" | https://linear.app/now/how-we-redesigned-the-linear-ui | product UI / article | PE, MI, DI | Theme generator in **LCH with three inputs (base, accent, contrast)** instead of 98 variables; elevation surfaces derived perceptually; the contrast variable yields high-contrast themes automatically *(via search)* | Issue-tracker density differs from ERP forms | LCH → RGB tokens | Proprietary product | High | B |
| 34 | Linear: "Linear Liquid Glass" (iOS) | https://linear.app/now/linear-liquid-glass | product UI / article | LG, PE | **Model of controlled Liquid Glass**: built their own material, copied variable edge blur on scroll views and Apple's Increase-Contrast solid outlines, and **deliberately skipped refraction** *(via search)* | iOS | Native | Proprietary | High | B |
| 35 | Linear: 2026 UI refresh / "Behind the latest design refresh" | https://linear.app/now/behind-the-latest-design-refresh · https://linear.app/changelog/2026-03-12-ui-refresh | article | PE, MI | Calmer chrome: dimmed sidebar, muted inactive text, rolled out incrementally behind feature flags *(via search; the dimming detail rests on secondary sources)* | — | — | Proprietary | Med | D |
| 36 | Vercel dashboard redesign + sidebar navigation | https://vercel.com/blog/dashboard-redesign · https://vercel.com/changelog/dashboard-navigation-redesign-rollout | product UI | PE, MI, DI | Collapsible sidebar with consistent team/project links, mobile bottom bar, perf work (FMP −1.2 s) *(via search)* | — | Next.js | Proprietary | Med | D |
| 37 | Rauno Freiberg: "Invisible Details of Interaction Design" | https://rauno.me/craft/interaction-design | article | MO | Interruptible, momentum-preserving interactions; why motion "feels right" | Consumer gestures | — | © author | Med | D |

### 2.4 Glass on the web: tutorials, specs, code, evidence

| # | Name | URL | Cat. | Idioms | Strengths | Weaknesses for ERP | Technical basis | License | ERP fit | Class |
|---|---|---|---|---|---|---|---|---|---|---|
| 38 | MDN browser-compat-data (`backdrop-filter`, media features) | https://github.com/mdn/browser-compat-data (npm 8.1.12) | spec / data | — | Machine-checked support versions (see §4) | — | JSON | CC0 | High | A |
| 39 | web-features / Baseline | https://github.com/web-platform-dx/web-features (npm 3.49.0) | spec / data | — | Baseline status: `backdrop-filter` Baseline *newly* since 2024-09-16; `prefers-reduced-transparency` **not** Baseline | — | JSON | Apache-2.0 | High | A |
| 40 | Josh W. Comeau: "Next-level frosted glass with backdrop-filter" | https://www.joshwcomeau.com/css/backdrop-filter/ | tutorial | GM | Fixes the "flat" look by extending the backdrop element beyond its box and cropping with `mask-image`, so nearby content bleeds in like real glass *(via search)* | Larger backdrop area means more GPU cost; use only on a single top bar | CSS `backdrop-filter`, `mask-image` | © author (code snippets usable) | High | B |
| 41 | web.dev: "Create OS-style backgrounds with backdrop-filter" | https://web.dev/articles/backdrop-filter | tutorial | GM | Canonical basics and fallbacks (`@supports`) | Older article | CSS | CC-BY-4.0 / Apache-2.0 samples | Med | A |
| 42 | kube.io: "Liquid Glass in the Browser: Refraction with CSS and SVG" | https://kube.io/blog/liquid-glass-css-svg | tutorial | LG, 3D | Physically grounded refraction: Snell's law displacement map in R/G channels plus specular rim *(via search)* | **Chromium-only** (`backdrop-filter: url()`); heavy; an experiment | SVG `feDisplacementMap`, `feImage` | © author | Low | D |
| 43 | LogRocket: "How to create Liquid Glass effects with CSS and SVG" | https://blog.logrocket.com/how-create-liquid-glass-effects-css-and-svg/ | tutorial | LG | Step-by-step displacement map + rim light | Same Chromium limitation | SVG filters | © LogRocket | Low | D |
| 44 | "Liquid glass needs a ladder" (tiered fallback) | https://dev.to/dimonb19a/liquid-glass-needs-a-ladder-394j | tutorial | LG | Explains why `@supports (backdrop-filter:url(#f))` lies on Safari (parses, renders nothing) and proposes a tier ladder ending in a solid surface *(via search)* | Blog-level source | CSS/SVG | © author | Med | B (the ladder idea) |
| 45 | Liqvued: browser compatibility page | https://ivoyt.github.io/liqvued/guide/browser-compatibility | doc | LG | States that SVG-filter backdrops are Chromium-only; Safari and Firefox fall back to blur *(via search)* | Vue library | — | OSS | Low | D |
| 46 | `liquid-glass-react` (rdev) | https://github.com/rdev/liquid-glass-react | code | LG | Ready-made refraction, chromatic aberration, elasticity | README: "Safari and Firefox only partially support the effect (displacement will not be visible)" (verified). Gimmicky for ERP | React + SVG filters | MIT | Low | E |
| 47 | Codrops: "SVG Filter Effects: Creating Texture with `<feTurbulence>`" | https://tympanus.net/codrops/2019/02/19/svg-filter-effects-creating-texture-with-feturbulence/ | tutorial | GM, GR | Deep dive into procedural noise, the basis of acrylic-style grain | Live SVG noise filters are CPU-heavy; pre-render to a tiny PNG/WebP tile | SVG | © Codrops (demo code MIT-style) | Med | B |
| 48 | Codrops: glass in Three.js (transmission 2021; glass torus 2025; "Infinite Liquid Glass Grid", WebGPU/TSL) | https://tympanus.net/codrops/2021/10/27/creating-the-effect-of-transparent-glass-and-plastic-in-three-js/ · https://tympanus.net/codrops/2025/03/13/warping-3d-text-inside-a-glass-torus/ | tutorial | 3D, CC, LG | State of the art for real 3D glass (transmission, IOR, dispersion); notes that transmission renders the scene behind into an extra buffer *(via search)* | WebGL/WebGPU plus three.js would add hundreds of KB to an already 6 MB bundle; not for working screens | three.js, R3F, TSL | MIT (three.js); article © Codrops | Low | E (app), D (login or brand hero at most) |
| 49 | CSS-Tricks "Grainy Gradients" + Frontend Masters "Grainy Gradients" | https://css-tricks.com/?p=351302 · https://frontendmasters.com/blog/grainy-gradients/ | tutorial | GR, GM | Noise layered on gradients to kill banding; blend-mode technique *(via search)* | Live filter cost (gggrain warns SVG noise is CPU-heavy) | SVG + CSS blend | © authors | Med | B |
| 50 | Motion.dev: "Web Animation Performance Tier List" | https://motion.dev/blog/web-animation-performance-tier-list | article | MO | Compositor-only S-tier: `transform`, `opacity`, `filter`, `clip-path`; layers aren't free and large blurred layers hurt mobile *(via search)* | — | — | © Motion | High | A (the rules) |
| 51 | Mozilla Bugzilla: `backdrop-filter` scroll-performance reports (1732817, 1742043, 1779085, 1988728) | https://bugzilla.mozilla.org/show_bug.cgi?id=1732817 · https://bugzilla.mozilla.org/show_bug.cgi?id=1988728 | evidence | — | Real-world proof: backdrop filters break picture caching, so the page is redrawn on every scroll; extreme lag **without GPU acceleration (e.g. remote desktop)** *(via search)* | Firefox-specific | — | — | High (VDI/RDP users) | A (as a constraint) |
| 52 | Chromium blink-dev "Intent to Implement and Ship: Backdrop Filter" | https://groups.google.com/a/chromium.org/g/blink-dev/c/GRl1_Qy97jM | evidence | — | Chrome team: "computationally intensive … may impact the performance"; every backdrop-filter element gets its own render surface *(via search)* | — | — | — | Med | A (as a constraint) |

### 2.5 Accessibility and critique

| # | Name | URL | Cat. | Idioms | Strengths | Weaknesses for ERP | Technical basis | License | ERP fit | Class |
|---|---|---|---|---|---|---|---|---|---|---|
| 53 | NN/g: "Glassmorphism: Definition and Best Practices" | https://www.nngroup.com/articles/glassmorphism/ | guideline | GM | Use sparingly; prefer established systems (SwiftUI) over hand-made glass; check contrast of text **and** graphics over complex backgrounds; too little blur is distracting and illegible *(via search)* | — | — | © NN/g | High | A (the rules) |
| 54 | NN/g: "Liquid Glass Is Cracked, and Usability Suffers in iOS 26" (Raluca Budiu) | https://www.nngroup.com/articles/liquid-glass/ | critique | LG | Evidence that floating glass controls obscure content, compete for attention and replace established patterns *(via search)* | — | — | © NN/g | High | A (as an anti-pattern list) |
| 55 | Axess Lab: "Glassmorphism Meets Accessibility: Can Glass Be Inclusive?" | https://axesslab.com/?p=5111 | guideline | GM | "Do not rely solely on blur"; test on light, dark **and vivid** backgrounds *(via search)* | — | — | © Axess Lab | High | A |
| 56 | WebAIM contrast + W3C Understanding SC 1.4.3 / technique G18 | https://webaim.org/articles/contrast/ · https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html | guideline | — | WCAG has no method for translucent or gradient backgrounds, so test the **lowest-contrast area**; G18: the ratio must hold across the entire background behind the text *(via search)* | — | — | W3C document license | High | A |

### 2.6 Galleries (inspiration only, access-limited)

| # | Name | URL | Cat. | Idioms | Strengths | Weaknesses for ERP | Technical basis | License | ERP fit | Class |
|---|---|---|---|---|---|---|---|---|---|---|
| 57 | Awwwards "Data Visualization" collection; Muzli "50 Best Dashboard Design Examples for 2026" and Bento collection; Mobbin "What good dashboard design looks like" (study of 2,108 dashboards) | https://www.awwwards.com/websites/data-visualization · https://www.muz.li/blog/best-dashboard-design-examples-inspirations-for-2026 · https://muz.li/inspiration/bento-grid/ · https://mobbin.com/blog/what-good-dashboard-design-looks-like | gallery | BE, DI, GM, CC, ST, KT | Trend radar; Mobbin's essay is a sober principles source *(via search)* | Awwwards winners skew to marketing scrollytelling; not usable for working screens. Not opened (network) | — | Each work © its author | Low/Med | D |
| 58 | Dribbble / Behance / Contra glass ERP concepts (e.g. "Glassmorphism ERP Dashboard Concept A", Contra, July 2026; "Lumina Premium Glassmorphism SaaS"); Superdesign "Glassmorphism dashboard" style page; Godly, Land-book, Refero | https://contra.com/p/mObkqFee-glassmorphism-erp-dashboard-concept-a · https://superdesign.dev/styles/glassmorphism/dashboard · https://dribbble.com/tags/liquid-glass · https://godly.website · https://land-book.com · https://refero.design | gallery | GM, LG, BE, GR, LC | Superdesign's useful pattern: **frosted glass for nav and KPI cards, data-heavy areas mostly opaque** *(via search)* | Concept shots ignore real data volume, contrast and performance; Godly/Land-book/Refero not reachable | — | © authors | Low | D/E |

---

## 3. Glass in enterprise UIs: rules distilled from Apple, Fluent, Material, Carbon and others

Each rule gives the source quote, then the GöymenERP translation (**→**).

### R1. Glass is for the navigation and control layer, never the content layer
- Apple HIG Materials: *"Liquid Glass forms a distinct functional layer for controls and navigation elements — like tab bars and sidebars — that floats above the content layer"* and *"Don't use Liquid Glass in the content layer … including it in the content layer can result in unnecessary complexity and a confusing visual hierarchy."* (https://developer.apple.com/design/human-interface-guidelines/materials)
- WWDC25-219: *"You may be tempted to use Liquid Glass everywhere but it is best reserved for the navigation layer that floats above the content of your app."* and *"Consider this tableview: making it Liquid Glass would make it compete with other elements and muddy the hierarchy. So keep it in the content layer instead"* (https://developer.apple.com/videos/play/wwdc2025/219/)
- **→** Allowed glass surfaces are the app top bar, the left navigation rail (only when it overlays content in collapsed or overlay mode), the command palette (Ctrl+K), popovers, menus, the toast stack, the AI side panel and a floating bulk-action bar. **Never** use glass on data tables, forms, KPI value text, chart plot areas or document previews (invoice/irsaliye).

### R2. Glass is for transient surfaces; persistent sectioning panes are opaque
- Fluent Acrylic: *"Use background acrylic for transient UI elements … context menus, flyouts, non-modal popups, or light-dismiss panes"*; *"For vertical panes or surfaces that help section off content of your app, we recommend you use an opaque background instead of acrylic."*; Do's and don'ts: *"Don't put desktop acrylic on large background surfaces of your app."* (acrylic.md, MicrosoftDocs)
- **→** A docked sidebar is opaque (Mica-like tinted solid). It becomes glass only when it slides *over* content.

### R3. No glass on glass, and no adjacent glass panes
- WWDC25-219: *"always avoid glass on glass … When placing elements on top of Liquid Glass, avoid applying the material to both layers. Instead, use fills, transparency, and vibrancy for the top elements"*.
- Fluent: *"Avoid layering multiple acrylic surfaces"*; *"Don't place multiple acrylic panes next to each other because this results in an undesirable visible seam."*; Mica: *"Don't apply backdrop material more than once in an application."*
- **→** At most **one blurred layer in any stacking path**. A menu opened from a glass top bar uses a solid or high-opacity surface. Do not build bento grids out of N blurred cards; use one shared backdrop with tonal cards (R7).

### R4. Use glass sparingly and only for the most important controls
- Apple: *"Use Liquid Glass effects sparingly … Limit these effects to the most important functional elements in your app."*; NN/g: works best used sparingly *(via search)*.
- **→** Budget: **≤ 3 simultaneously visible blurred surfaces per screen** and **≤ ~15% of viewport area** blurred. (These are internal performance and legibility budgets proposed here, not quoted from a source; mark them `ASSUMPTION-*` until measured.)

### R5. Regular (frosted) by default; clear only for media under strict conditions
- Apple: *"Use the regular variant when background content might create legibility issues, or when components have a significant amount of text, such as alerts, sidebars, or popovers."* WWDC: Clear only when *"the element you're applying it to is over media-rich content … your content layer won't be negatively affected by introducing a dimming layer … the content sitting above it is bold and bright."* HIG: *"If the underlying content is bright, consider adding a dark dimming layer of 35% opacity."*
- **→** The ERP has no media-rich content layer, so **clear glass is effectively banned**. Use only the "regular" recipe (strong blur, a high-opacity tint and a luminosity adjustment).

### R6. Colour goes in the content layer; tint only primary actions; no accent text on glass
- WWDC: *"Tinting should only be used to bring emphasis to primary elements and actions … Avoid tinting all your elements … If you want to imbue color into your app, do it in the content layer instead."*
- Fluent: *"We don't recommend placing accent-colored text on your acrylic surfaces … Try to avoid placing hyperlinks over acrylic elements."*
- Apple Adopting LG: *"define a custom color with light and dark variants, and an increased contrast option for each variant."*
- **→** Glass chrome stays neutral. Brand burgundy or accent appears only on the single primary CTA and the focus ring. Status colours (ISA-101 style) belong to data, not chrome.

### R7. Elevation inside content uses tonal or solid layers, not blur
- Fluent Mica: base layer + *"content layer … using the `LayerFillColorDefaultBrush`, a low-opacity solid color"*; card pattern.
- Carbon: *"In the light themes, layers alternate between White and Gray 10 with each added layer. In the dark themes, layers become one step lighter with each added layer."*
- M3: surface-container low/default/high/highest replace elevation levels +1…+5; shadows optional *(via search)*.
- Atlassian: sunken / default / raised / overlay; only raised and overlay carry shadows *(via search)*.
- **→** A four-step surface scale (`sunken`, `base`, `raised`, `overlay`) per theme. Bento cards are `raised` solids with a 1 px inner highlight border. Only `overlay` (popovers/menus) may be glass.

### R8. Mandatory solid fallback (the Fluent list is the spec)
- Fluent Acrylic: appears *"as a solid color: When the user turns off Transparency effects … When Battery Saver mode is activated. When the app runs on low-end hardware."* Also *"In High Contrast mode, users continue to see the familiar background color of their choosing in place of acrylic."* Mica adds *"An app window on desktop deactivates."* Note: *"Rendering acrylic surfaces is GPU-intensive, which can increase device power consumption and shorten battery life."*
- Apple: Reduced Transparency *"makes Liquid Glass frostier and obscures more of the content behind it. Increased contrast, makes elements predominantly black or white and highlights them with a contrasting border and Reduced Motion … disables any elastic properties"* (WWDC25-219).
- **→** Web triggers for the solid variant: `prefers-reduced-transparency: reduce` (Chromium only), `prefers-contrast: more`, `forced-colors: active`, **plus an in-app setting** ("Saydamlığı azalt / Performans modu", persisted per user). The browser cannot report battery saver or a weak GPU reliably, and Safari/Firefox lack the reduced-transparency query, so the setting is required. Consider making **solid the default** for the production and warehouse roles, which often run on shared terminals or remote desktops.

### R9. Legibility over scrolling content: an edge effect, not a full blur
- Apple: *"Scroll edge effects further enhance legibility by blurring and reducing the opacity of background content."* *"Optimize for legibility when content scrolls beneath controls."*
- Linear iOS: reproduced *"a variable blur at the top and bottom edges of scroll views"* *(via search)*.
- **→** For the sticky top bar over a scrolling grid, use a cheap `mask-image` / gradient fade or a high-opacity solid. Avoid a large `backdrop-filter` over a scrolling table (see §4.1 performance).

### R10. Motion: productive by default, expressive rarely, and a reduce-motion path
- Carbon: *"Productive motion is appropriate for moments when the user needs to focus on completing tasks … rendering data tables and visualizations were all designed with productive motion."* Tokens: standard productive `cubic-bezier(0.2, 0, 0.38, 0.9)`, entrance `cubic-bezier(0, 0, 0.38, 0.9)`, exit `cubic-bezier(0.2, 0, 1, 0.9)`; expressive standard `cubic-bezier(0.4, 0.14, 0.3, 1)`. Durations: fast-01 70 ms, fast-02 110 ms, moderate-01 150 ms, moderate-02 240 ms, slow-01 400 ms, slow-02 700 ms (background dimming).
- M3 (Flutter `motion.dart`): durations short1 50 → short4 200, medium1 250 → medium4 400, long1 450 → long4 600, extralong1 700 → extralong4 1000 ms; easing `standard` (0.2,0,0,1), `standardDecelerate` (0,0,0,1), `standardAccelerate` (0.3,0,1,1), `emphasizedDecelerate` (0.05,0.7,0.1,1), `emphasizedAccelerate` (0.3,0,0.8,0.15).
- Apple HIG Accessibility (Reduce Motion): *"Tightening animation springs to reduce bounce effects … Avoiding animating depth changes in z-axis layers … Replacing transitions in x-, y-, and z-axes with fades … Avoiding animating into and out of blurs."*
- **→** Adopt the Carbon productive curves and durations as `--goy-ds-motion-*` (class A). Never animate `backdrop-filter` blur radius (also a performance rule). Under `prefers-reduced-motion`, swap to opacity fades of ≤ 150 ms.

### R11. Contrast over translucency: measure against the worst-case backdrop
- WebAIM: *"WCAG does not provide any guidance on how to measure their contrast. We recommend usually testing the area where contrast is lowest."* G18: the ratio must hold across the entire background *(via search)*. Apple HIG Accessibility uses WCAG AA values and requires an Increase Contrast scheme otherwise. Axess Lab: *"do not rely solely on blur"*.
- **→ Method used here.** Treat the backdrop as an unknown uniform patch larger than the blur radius, so blur cannot help. Composite tint over backdrop the way browsers do (sRGB space): `C = α·tint + (1−α)·backdrop`. Require ≥ 4.5:1 for body text (≥ 3:1 for UI component boundaries and focus, SC 1.4.11) against **both** the lightest and darkest content that can ever sit behind the surface (in practice pure white and pure black). Results computed in this session:

| Glass tint | Text | Worst backdrop | Min α for 4.5:1 | Min α for 7:1 |
|---|---|---|---|---|
| #0F141C (dark) | #FFFFFF | white | **0.58** | 0.71 |
| #0F141C (dark) | #C9D1DC (secondary) | white | **0.71** | 0.83 |
| #FFFFFF (light) | #1B1F24 | black | **0.53** | 0.67 |
| #F4F6F8 (light) | #4A5361 (secondary) | black | **0.81** | 0.99 |

So an ERP-legible glass needs **≥ ~0.72 tint opacity** if secondary text sits on it. Anything below that is decoration, not a surface. `backdrop-filter: brightness()/saturate()` shifts the backdrop and can be included in the calculation, but should not be relied on because it is not applied in every fallback path. Add an automated test next to the existing `tokenContrast.test.ts` that computes these worst cases from tokens.

### R12. Hover and focus on floating controls (visionOS → web)
- Apple Eyes: *"provide an overall containing shape that visionOS can highlight"*; *"Aim to keep one or more of the element's primary views unchanged in both states"*; tooltip-type effects use *"a slightly longer delay"*.
- Apple Ornaments: *"Aim to keep an ornament's width the same or narrower than the width of the associated window"*; *"In general, keep an ornament visible."*
- **→** A floating action bar (ornament-style) stays narrower than its table, stays visible while a selection exists, and uses borderless buttons that highlight on `:hover` and `:focus-visible` with a 3:1 focus ring (WCAG 2.2 SC 2.4.11/2.4.13) and targets of at least 24×24 px (SC 2.5.8).

### R13. Industrial and production screens: grey baseline, colour only for exceptions
- ISA-101 HPHMI: grey-scale for normal operation, bright colour reserved for abnormal or alarm conditions; low glare *(via search)*.
- **→** Production and logistics live boards (furnace or line status, coil tracking) use an opaque low-chroma theme. Glass and gradients are excluded from these views.

---

## 4. Web glass: technical findings (performance, support, accessibility)

### 4.1 Performance
- **Mechanism.** A `backdrop-filter` element must read back what is already painted behind it, filter it, then composite the result. Chromium always gives such an element its own render surface. The Chrome team flagged the feature as *"computationally intensive … may impact the performance of sites that use it"* (blink-dev intent thread, *via search*). A third-party Chromium research note calls backdrop filters the most expensive compositor effect and mentions input downscaling (`backdrop_filter_quality`) *(via search; not an official source)*.
- **Scrolling is the main risk.** Firefox engineers report that a backdrop filter **disrupts picture caching, so the whole page is redrawn on each scroll** (Bugzilla 1732817). The same bug family covers Twitter on Android, privacyguides.org and apple.com scroll jank. Most relevant for an enterprise: **extreme lag when GPU acceleration is unavailable, e.g. remote desktop sessions**, while Chromium copes (Bugzilla 1988728; the Red Hat bug 2395768 is similar). Plant and office users on RDP, Citrix or thin clients are exactly that case.
- **Cost scales with blur radius × area.** Motion.dev puts `filter` in the compositor-only tier, but layers are not free and large blurred layers hurt mobile *(via search)*. Fluent notes acrylic is GPU-intensive and drains battery. Mica is cheap because it *"capture[s] the background wallpaper only once"*.
- **Practical rules:**
  1. Blur only small, fixed-size surfaces (top bar ≤ 56 px tall, popovers, the palette).
  2. Never put `backdrop-filter` on per-row or per-cell elements or on cards in a scrolling list.
  3. **Never animate the blur radius**; animate `opacity` / `transform` of a pre-blurred layer instead.
  4. For "glass over a gradient mesh" backgrounds, **pre-render the blur into a static image** (Mica approach) and use plain translucent fills on top. That gives the look at near-zero runtime cost.
  5. Keep radius moderate (≈ 12–24 px) and pair it with a high-opacity tint (R11), so a lower blur still reads as frosted.
  6. Pre-render noise as a ≤ 4 KB PNG/WebP tile rather than a live `feTurbulence` filter. Live SVG noise is CPU-heavy (gggrain warning, *via search*).
  7. Avoid three.js/WebGL glass (Codrops) in the app: the bundle is already 6.13 MB with no route splitting (repo audit doc).

### 4.2 Browser support as of December 2026 (MDN BCD 8.1.12, data dated 2026-12-03; web-features 3.49.0)

| Feature | Chrome | Edge | Firefox | Safari / iOS | Baseline |
|---|---|---|---|---|---|
| `backdrop-filter` (blur, brightness…) | 76 | 79 | 103 (BCD note: before 123 not enabled on systems with unknown GPU vendor) | 18 unprefixed; `-webkit-` prefixed since 9 | **Newly available since 2024-09-16** (not yet "widely") |
| `backdrop-filter: url(#svg-filter)` (liquid-glass refraction) | Works (Chromium) | Works | **No.** Mozilla "Ideas" thread; the backdrop path doesn't draw non-GPU filters, and enabling the `feDisplacementMap` pref crashed for one reporter (Bugzilla 1972363) | **No.** WebKit bug 245510 / 313914: `-webkit-backdrop-filter: url()` doesn't work on macOS/iOS. **Parses but renders nothing, so `@supports` gives a false positive** | Not listed in BCD; not Baseline |
| `prefers-reduced-transparency` | 118 (BCD) / 119 (web-features) | 118/119 | Behind pref `layout.css.prefers-reduced-transparency.enabled` since 113 | **No** | **Not Baseline** (experimental) |
| `prefers-contrast` | 96 | 96 | 101 | 14.1 / 14.5 | Widely available (2024-11-30) |
| `forced-colors` | 89 | 79 | 89 | 16, but BCD: *"`forced-colors: active` is never true, as Apple platforms have no forced colors mode"* | Widely available (2025-03-12) |
| `prefers-reduced-motion` | 74 | 79 | 63 | 10.1 / 10.3 | Widely available |
| `color-mix()` (tint math in tokens) | 111 | 111 | 113 | 16.2 | Widely available (2025-11-09) |
| Relative colour syntax | 125 | 125 | 128 | 18 | Newly available |
| View Transitions (same-document) | 111 | 111 | 144 | 18 | Newly available (2025-10-14) |
| Container queries (bento reflow) | 105 | 105 | 110 | 16 | Widely available |

**Consequences:**
- Plain frosted glass (blur + tint) works in all evergreen engines. Keep `-webkit-backdrop-filter` for Safari < 18 if older iPads are in the field.
- Refraction or "liquid" glass is **Chromium-only, with a misleading feature test**. If ever used, gate it by engine, not by `@supports`, and treat it as decoration over an already-legible base. Recommendation for GöymenERP production screens: **E (do not use)**.
- `prefers-reduced-transparency` cannot be the only switch. Pair it with an in-app setting.

### 4.3 Recommended CSS skeleton for a "controlled glass" surface (illustrative)
```css
.goyGlassBar {
  /* Base: solid, legible everywhere (this is also the fallback) */
  background: var(--goy-ds-surface-overlay-solid);
  border-bottom: 1px solid var(--goy-ds-border-subtle);
}
@supports ((backdrop-filter: blur(1px)) or (-webkit-backdrop-filter: blur(1px))) {
  :root:not([data-transparency="reduced"]) .goyGlassBar {
    background: color-mix(in srgb, var(--goy-ds-surface-overlay-solid) 78%, transparent); /* α ≥ 0.72, see R11 */
    -webkit-backdrop-filter: blur(16px) saturate(140%);
            backdrop-filter: blur(16px) saturate(140%);
    box-shadow: inset 0 1px 0 rgb(255 255 255 / 0.10); /* inner highlight, not a second glass layer */
  }
}
@media (prefers-reduced-transparency: reduce), (prefers-contrast: more) {
  .goyGlassBar { background: var(--goy-ds-surface-overlay-solid); backdrop-filter: none; -webkit-backdrop-filter: none; }
}
@media (forced-colors: active) {
  .goyGlassBar { background: Canvas; color: CanvasText; border-bottom: 1px solid CanvasText; backdrop-filter: none; }
}
```
Caveat for the repo: `src/ui/tokens.test.ts` forbids `@media`/`@supports`/`url()` inside the tokens file. Media and supports rules must therefore live in component CSS modules (or a dedicated material module) rather than `tokens.css`. If a CSP is added later, `data:` noise tiles need `img-src data:`; same-document SVG filter references (`url(#id)`) do not need CSP changes.

### 4.4 Accessibility summary
- Contrast: worst-case method and minimum α table in R11. Never use quaternary/low-vibrancy text on glass (Apple: *"avoid using quaternary on top of the thin and ultraThin materials, because the contrast is too low"*).
- Provide High-Contrast themes, as SAP Horizon does with HCB/HCW (HCB at WCAG 2.2 AAA) and Linear does with its contrast variable. Glass is disabled in them.
- Under Increase Contrast, mirror Apple and Linear: solid surfaces plus a **1 px solid contrasting outline** around formerly glass elements.
- Reduced motion: no blur-in/blur-out, no z-depth animation, fades ≤ 150 ms.
- Liquid Glass critique (NN/g 2025, Infinum, Apple Developer Forums thread 811219): readability complaints persisted even with system settings on, which shows that platform toggles alone are not enough. The default theme itself must pass.

---

## 5. Top 15 most applicable references and why

| Rank | Reference (#) | Why it matters for GöymenERP | Class |
|---|---|---|---|
| 1 | Apple HIG Materials (1) + WWDC25 "Meet Liquid Glass" (2) | Authoritative statement that glass is a **navigation-layer** material; the regular/clear, tint and no-glass-on-glass rules are the core of "controlled Liquid Glass" | B |
| 2 | Fluent Acrylic (10) + Mica (11) | The only source with an explicit **transient-surface rule and a complete solid-fallback trigger list**, plus a cheap "sample once" base-layer pattern for the web | A/B |
| 3 | IBM Carbon themes/layering, motion, data table, dataviz (16–19) | Same typeface family as the repo (IBM Plex); deterministic light/dark layering; exact productive motion tokens; table row sizes; accessible chart palettes. Most directly portable values | A/B |
| 4 | SAP Fiori: Horizon, OVP/analytical cards, Object/Dynamic Page, density (20–23) | ERP-native floorplans; the original enterprise bento (OVP); WCAG 2.2 AA/AAA theme family; density rules for mouse-and-keyboard power users | B |
| 5 | Siemens iX (29) | MIT-licensed **industrial** design system with full dark mode; closest domain fit for production and logistics | B/C |
| 6 | Linear "How we redesigned the Linear UI" (33) | Premium-enterprise look from three theme variables in LCH, including high-contrast variants. A blueprint for re-tokenising the 1,184 hard-coded colours | B |
| 7 | Linear "Linear Liquid Glass" (34) | Real-world **controlled** Liquid Glass: kept edge blur and contrast outlines, dropped refraction. Exactly the stance recommended here | B |
| 8 | Atlassian elevation surfaces (25) | Clean four-level surface naming (sunken/default/raised/overlay) with shadows only on the top two; maps 1:1 to R7 | A |
| 9 | Vercel Geist materials (28) | Concrete surface and floating tiers with radii (6/12/16 px). Premium minimal finish for cards, menus and modals | B |
| 10 | Material 3 motion tokens + tonal surfaces (13–14) | Verified duration and easing scale; tonal elevation as a cheaper, more legible alternative to blur | A/B |
| 11 | ISA-101 HPHMI (32) | Production boards: grey baseline, colour only for alarms. Keeps "data intelligence" honest on the shop floor | B |
| 12 | Palantir Blueprint (30) | Patterns for dense desktop data UIs (spreadsheet-like table, keyboard-first) | C |
| 13 | Josh Comeau backdrop-filter (40) + web.dev (41) | The best-looking *standards-only* frosted glass technique, usable cross-browser on a single top bar | B |
| 14 | NN/g Glassmorphism (53) + NN/g Liquid Glass critique (54) + WebAIM/W3C (56) + Axess Lab (55) | Acceptance criteria: sparing use, worst-case contrast, no reliance on blur alone; a documented list of what failed in iOS 26 | A |
| 15 | Ant Design Pro / ProComponents (27) | Mature dense back-office patterns (query form + ProTable + toolbar, step forms) to borrow as interaction structure, not as a library | C |

Honourable mentions: Mozilla backdrop-filter bugs (51) as a hard constraint for RDP/VDI users; Stripe Apps (31) for disciplined loading/empty/error patterns; Codrops feTurbulence (47) for the pre-rendered grain tile.

---

## 6. Anti-patterns observed

1. **Glass on the content layer.** Blurred table rows, form panels or KPI numbers. Apple explicitly cites a table view as the wrong place.
2. **Glass on glass, or a bento of N blurred cards.** Every card samples the backdrop: visual mud plus N render surfaces. Fluent warns of "distracting optical illusions" and seams between adjacent panes.
3. **Low-opacity "Dribbble glass".** `rgba(255,255,255,.1)` + `blur(20px)` + a white hairline over a vivid gradient (described as "everywhere and … a bit tired", AWS Builder Center, *via search*). It fails 4.5:1 the moment the backdrop changes (R11: needs α ≥ ~0.55–0.8).
4. **Accent or link text on translucent surfaces.** Fluent: unlikely to pass contrast at 14 px.
5. **Tinting everything.** WWDC: "When every element is tinted, nothing stands out".
6. **Clear glass without a dimming layer**, or clear glass over non-media content.
7. **Large `backdrop-filter` on sticky headers over long scrolling grids.** Breaks caching and janks scroll; catastrophic on RDP or without a GPU (Bugzilla 1732817 / 1988728).
8. **Animating blur radius**, or blurring in and out on open/close. Expensive, and Apple's reduce-motion list says avoid it.
9. **Trusting `@supports (backdrop-filter: url(#f))`.** Safari reports support and renders nothing, so the liquid effect silently disappears and leaves an under-tinted, illegible surface.
10. **Shipping SVG-refraction "Liquid Glass" (e.g. `liquid-glass-react`) in production.** Chromium-only; Safari and Firefox show no displacement (README).
11. **Relying on OS accessibility toggles alone.** `prefers-reduced-transparency` is missing in Safari and Firefox; `forced-colors` never activates on Apple platforms; NN/g and Infinum showed iOS 26 still had legibility problems with settings on.
12. **Floating glass chrome covering content** (iOS 26 tab and search bars, per the NN/g critique), and **same glass weight for search bars and icon buttons**. Flattens hierarchy.
13. **Marketing idioms in working screens.** Scrollytelling, kinetic type, cinematic 3D and WebGL hero glass (Awwwards/Codrops) belong at most on a login or brand splash. They hurt the 6 MB bundle and task focus.
14. **Colourful dashboards for operations.** Rainbow KPI tiles contradict ISA-101 practice: colour should signal abnormal states (e.g. a coil-price spike or a furnace alarm), not decorate.
15. **Mixing densities** (cozy and compact in one hierarchy). SAP forbids it; it breaks the scanning rhythm in dense ERP tables.
16. **Using Apple Design Resources assets in a web ERP.** The license ties them to Apple-platform mock-ups.

---

*Sources not opened directly (network allowlist) are marked "via search". All Apple, Microsoft (acrylic/mica), Carbon, Material/Flutter token, BCD/web-features and npm-license facts were read from primary files in this session.*
