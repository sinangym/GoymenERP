# CodeXR / CodeXr UI: vendor research for an ERP design-system study

> **Update (9 Dec 2026, Sinan, U-6):** CodeXR will not be bought for now; paid source is not copied; original Göymen components are built from general principles learned from V25 and other references. The repository is public: purchased code never enters it. Purchase discussion below is a record only.

Date: 2026-12-09. Second, first-hand pass, done after the user allowed `codexrui.com`, `www.codexrui.com` and `topmate.io` in the session network. This report replaces the first pass, which had to rely on search snippets.

**Evidence labels**
- **[V] Verified from source:** text read directly on the vendor's public pages (HTML fetched with curl and rendered in Chromium).
- **[O] Observed in the public demo:** what was visible in the vendor's own embedded live preview. Correction (9 Dec 2026): exact computed values (sizes, radii, fills, blur, timings) were noted during viewing but are **not published** in this public repository; only qualitative observations remain.
- **[S] Search-index snippet:** second-hand. Only used where a page could not be reached (Topmate).
- **[I] Inference:** my own technical reading. Unverified.

**Rules followed**
- Nothing was bought and no account was created.
- No JS bundle was downloaded, read or reconstructed. The preview was only viewed and interacted with in the browser, through the vendor's own "Full preview" embed.
- The preview URL returns 404 when opened directly, so it was never accessed outside the vendor's embed.
- The Cloudflare bot check on Topmate was not bypassed.

---

## 1. Access log

| URL | Result |
|---|---|
| https://codexrui.com/ | **Reached** (curl + Chromium). WebFetch still fails with DNS ENOTFOUND (that tool uses a different network path). |
| https://codexrui.com/license | **Reached.** Full text read. "Last updated December 7, 2026". |
| https://codexrui.com/source-code | **Reached.** Package lists, stack table and counts read. |
| https://codexrui.com/membership | **Reached.** |
| https://codexrui.com/components | **Reached** (catalog of 153 items). |
| https://codexrui.com/pricing | **404** (no such page). The homepage `#pricing` section has no prices. |
| https://codexrui.com/components/admin-dashboard-v25 (+ v30, glassy-v31, glassy-v58, v60, v63, v64, ai-sidebar) | **Reached.** The live preview is an iframe `/previews/<slug>/index.html`, which only works embedded (direct navigation gives 404). |
| https://topmate.io/code_xr and product pages (2368237, 2263396, 2433847, community, …) | **Blocked by a Cloudflare bot challenge** (HTTP 403, `cf-mitigated: challenge`; `challenges.cloudflare.com` is not reachable). Not bypassed. Prices below come from search snippets [S]. Screenshot of the challenge: `topmate_cloudflare_challenge_1440.png`. |
| https://www.instagram.com/code.xr/ | Not allowed in the network. Would normally be behind a login wall. Not attempted. |

Note: every "Get now", "Get Source code 1.0/2.0" and "Get membership" button on codexrui.com links to **Topmate** [V]:

| Product | Topmate link |
|---|---|
| Source code 1.0 | `topmate.io/code_xr/2263396` |
| Source code 2.0 | `topmate.io/code_xr/2368237` |
| Membership | `topmate.io/code_xr/community` |
| V25 | `/2433847` |
| V30 | `/2446992` |
| V31 | `/2404534` |
| V58 | `/2435668` |
| V60 | `/2432330` |
| V63 | `/2442788` |
| V64 | `/2444594` |
| AI Sidebar | `/2445066` |

Topmate is therefore the only checkout.

---

## 2. Catalog verification

Source: `/components` sidebar and `/source-code` package lists [V], read 2026-12-09. The catalog says "All 153 components with live previews". The `/source-code` page says "75 components in Source code 1.0, **71** in 2.0" (some older indexed copies say 70).

| Requested name | URL slug | Found | Name / version on site | In package [V] | Single item on Topmate [S, INR] |
|---|---|---|---|---|---|
| Admin Dashboard V25 — Northwind | admin-dashboard-v25 | Y | "Admin Dashboard v25", New; preview title "Admin Dashboard v25 — Northwind CRM" [O] | **2.0** (Dashboards) | ₹200 |
| Admin Dashboard V30 — Cove | admin-dashboard-v30 | Y | New; preview title "Overview · Cove CRM" [O] | **2.0** (Dashboards) | link /2446992; price not indexed |
| Glassy Dashboard V31 — Refract | glassy-dashboard-v31 | Y | New; "Refract — Liquid Glass CRM" [O] | **Not in 1.0 or 2.0 list** | ₹230 |
| Dashboard V60 — Claret | dashboard-v60 | Y | New; "Claret CRM" [O] | **Not in 1.0 or 2.0 list** (a Topmate snippet says the 2.0 bundle had it, which conflicts) | ₹210 |
| Dashboard V63 | dashboard-v63 | Y | New; "Dashboard v63 — Code XR" (no codename) | **2.0** (Featured + Dashboards) | ₹200 |
| Dashboard V64 — Spectra | dashboard-v64 | Y | New; "Spectra" | **2.0** (Featured + Dashboards) | ₹230 |
| Glassy Dashboard V58 | glassy-dashboard-v58 | Y | New | **2.0** (Glassy dashboards) | ₹220 |
| AI Sidebar — Friday | ai-sidebar | Y | "AI Sidebar", New; assistant "Friday" | **2.0** (Featured + Navigation) | ₹200 |
| Glassy Dashboard V57 | glassy-dashboard-v57 | Y | New | **Not in either list** | ₹210 |
| Glassy Dashboard V42 | glassy-dashboard-v42 | Y | New | 2.0 | not found |
| Glassy Dashboard V30 | glassy-dashboard-v30 | Y | New (distinct from Admin v30) | 2.0 | ₹190 |
| Glassy Dashboard V24 | glassy-dashboard-v24 | Y | — | 2.0 | not found |
| Glassy CRM Dashboard | glassy-crm-dashboard | Y | — | 2.0 | ₹170 |
| AI Admin Dashboard — Sage | ai-admin-dashboard | Y | — | Not by that name; 2.0 lists "AI Dashboard" (whether it is the same item is unclear) | not found |
| AI Dashboard V5 | ai-dashboard-v5 | Y | — | **Not in either list** | not found |
| AI Dashboard V2 | ai-dashboard-v2 | Y | — | 2.0 | not found |
| Glassy Sidebar | glassy-sidebar-v5/-v7/-v10/-v15/-v20 | Y | v5, v7, v10, v15 in 2.0 lists; v20 New | 2.0 (v5/v7/v10/v15); **v20 not listed** | "Side bar ui" listing |
| Glassy Navigation Tabs | v5, v7, v10, v20 | Y | — | 2.0 (v5, v10, v20); v7 not listed | not found |
| Animated Apple Dock | — | Y | — | **1.0 and 2.0** | not found |
| Glassy Navbar | original + v2 | Y | — | 1.0 (original), 2.0 (original + v2) | ₹30 |
| Glassy Menu Navigation | — | Y | New | 2.0 | not found |
| Glassy Buttons | — | Y | — | 2.0 | not found |
| Glassy Kit UI | — | Y | "Glassy Kit UI" in the 2.0 list (catalog card text calls it "Liquid Glass Kit") | 2.0 | not found |
| Glassy Login | Glassy Login (Form), v2, v3 | Y | — | 1.0: Glassy Login Form, v2; 2.0: Glassy Login Form v2; v3 not listed | ₹30–50 range |
| Search | "New Search Feature" (1.0); "Animated Search Bar" card | Y | — | 1.0 | ₹30–50 |
| Loading animations | "Loading Animation" (2.0); "Loading Screen" card | Y | — | 2.0 | not found |

Other relevant items in 2.0 [V]: Liquid Glass Footer, Skeuomorphism CRM Dashboard, Dashboard v62/v55/v50/v40…, 3D Admin Dashboard, Finance Dashboard, Sales Dashboard, CRM Dashboard v2/v10, Curved Sidebar v2, Glassy Payment Checkout v2, OTP v11, Glassy OTP v15, plus 2 landing-page templates.

**Packaging takeaway [V]:** the newest items (Glassy V31, V57, Dashboard V60, AI Dashboard v5, Glassy Sidebar v20) are currently in **neither** fixed package. They are available as single Topmate items or through the Membership, which promises "all 153 components".

---

## 3. Tech stack

What the vendor says:

| Claim [V] | Where |
|---|---|
| "Production-Ready React & Tailwind CSS Components"; "Just React. Just Tailwind." | homepage `<title>` and hero |
| "The full source of every component, written in TypeScript and styled with Tailwind CSS" | homepage FAQ |
| "The components work with Next.js, Vite and any other React setup that uses Tailwind CSS" | homepage FAQ |
| "Most components are plain HTML and CSS, so they add almost no JavaScript" | homepage FAQ |
| "Every component is a React project you can run on its own" (`npm install` / `npm run dev`); you get "source, styles, assets and package.json" | `/source-code` |
| Dependency counts "read from their package.json": **React 153, Vite 153, Framer Motion 64, Lucide icons 43, GSAP 5, Tailwind CSS 4, Lottie 3, Drei 2, React Three Fiber 2, Three.js 2, canvas-confetti 2, Motion 2, React Icons 1, Phosphor icons 1, D3 1, TopoJSON 1, Flubber 1** | `/source-code` |
| Totals: "source files 3,387", "lines of code 812,138" | `/source-code` |
| Topmate listings: "Made with react and css" | [S] |

**Contradiction [V]:** the vendor's own dependency table says only **4 of 153** components use Tailwind CSS, while the homepage says everything is Tailwind + TypeScript. TypeScript does not appear in the dependency table at all. Framework versions (React, Vite, Framer Motion) are **not published**.

**[O]** In the V25 preview, Tailwind's usual per-element CSS variable (`--tw-ring-offset-width`) was not present. Fonts were Inter + system stack. Preview assets follow Vite's build naming (`/assets/index-<hash>.js|css`).

**[I]** Most dashboards appear to be standalone **Vite + React projects styled with plain CSS**, sometimes with Framer Motion. They are not Tailwind/TS components you drop into an existing codebase. Each one would be a separate app to port.

---

## 4. Purchase options

| | Source code 1.0 | Source code 2.0 | Membership | Single component |
|---|---|---|---|---|
| Where sold [V] | Topmate `/2263396` | Topmate `/2368237` | Topmate `/code_xr/community` | Topmate per-item ("Get now" on each page) |
| Price | **Not shown on codexrui.com.** [S] ₹1,030 (struck-through ₹3,874) | **Not shown on codexrui.com.** [S] ₹1,300 (struck-through ₹13,155 / ₹12,925 in different snapshots) | **Unknown** (not on codexrui.com; Topmate blocked; not indexed) | [S] ₹30–₹230 (dashboards ₹170–₹230) |
| Contents [V] | "75 components, ready to drop in" (dashboards, logins, OTP, navigation, carts, effects) | "71 components, advanced and glassy, plus templates": Featured 7, Glassy dashboards 10, Dashboards 32, Navigation 15, plus logins, OTP, buttons, checkout, effects, 2 landing pages | "every component already on the site, plus a brand-new one every day"; "all 153 components" | the one component's project |
| Model [V] | "One-time purchase. No account required." | same | Recurring/term unknown ("Join once and keep getting them") | one-time [I] |
| Validity [S] | One snippet says "Package validity: 6 months", another shows none | "Package validity: 6 months" | unknown | "Lifetime Access" seen on one item (Fly To Cart) |
| Updates [V] | License §7: "When we update a Product you bought, the update is covered by this license too." Does not promise that updates are delivered. | same | new components daily | same |
| Support | Not stated. License §11: questions by email or Topmate message. | same | same | same |
| Seats | License §2: company purchase covers "its employees and contractors … for the company's work" | same | same | same |
| Projects | "as many of your own and your clients' projects as you like" | same | same | same |

**What "6 months validity" means:** it cannot be verified from Topmate because of the bot challenge. **[I]** On Topmate "Package" products, validity usually means the window to use or redeem the package's items (here, to download them). The license itself is **perpetual** (§2). Ask the vendor to confirm in writing whether downloads or updates expire after 6 months.

**Coverage of the target set [V]:**
- **Source code 2.0** covers V25, V30 Cove, V58, V63, V64 and AI Sidebar Friday.
- **V31 Refract and V60 Claret** are not in 2.0 (nor 1.0). Getting them needs single items (₹230 + ₹210 [S]) or the Membership.
- Cheapest snippet-based route for all eight: 2.0 (₹1,300) + V31 (₹230) + V60 (₹210) ≈ **₹1,740**. Prices are unconfirmed and taken from snippets up to ~2 months old.

---

## 5. License clause analysis

Quoted verbatim from https://codexrui.com/license, "CodeXr UI License, Last updated December 7, 2026" [V].

**Scope, §1:**
> "It covers every component, template and source code package you get from CodeXr UI: bought on its own, in a package such as Source code 1.0 or 2.0, or through the membership (each one a "Product"). By downloading or using a Product, you agree to this license."

This answers an earlier open question: Topmate purchases are covered.

**Grant and company/internal use, §2:**
> "When you buy a Product, you get a non-exclusive, non-transferable, worldwide and perpetual license to use it. If you buy for a company, the license goes to the company, and its employees and contractors may use the Product for the company's work. Anyone else needs a license of their own."

**Commercial, SaaS and internal apps, §3:**
> "Use the Product in unlimited personal and commercial end products. An end product is a website, web app, mobile app or other software where the Product is one part of a bigger piece of work, and which is not sold or given out as source code for others to build with."
> "Build end products for clients, and charge for your work. …"
> "Change, restyle, translate and combine the Product with other code."
> "Sell an end product built with the Product, as long as the end product is not itself a template, theme, UI kit or code product."

[I] An internal ERP web app fits "end product" (web app, one part of a bigger work). No separate SaaS clause exists; a hosted SaaS also fits "web app … not … given out as source code".

**Redistribution and design systems, §4:**
> "Resell, sublicense, rent, share, give away or distribute the Product or any part of its source code, changed or unchanged, for free or for money."
> "Put the Product in a template, theme, starter kit, UI kit, component library, **design system**, website builder or any other product whose buyers or users would get its source code or could build with it."

[I] **Key point for this study.** Putting purchased code into an internal ERP *design system / component library* is a grey zone. The clause targets products "whose buyers or users would get its source code or could build with it". An internal library used only by the company's own employees and contractors (§2) arguably isn't such a product, but "design system" is named explicitly. Correction (9 Dec 2026): the repository is public and U-6 rules out a purchase, so purchased code never goes into `src/ui` or any other file in this repository, with or without written confirmation.

**Open source / public repo, §4:**
> "Publish the source code where others can get it: a public code repository (such as a public GitHub repo), a marketplace (…), a file-sharing site, a forum, a chat group or a social network."
> "Share your download links, zip files, or Topmate or membership access with anyone else."

**Private GitHub repo:** not mentioned explicitly. *(Correction 9 Dec 2026: `sinangym/GoymenERP` is **public** — `gh api` `visibility: public`. Licence §4 forbids public repos, so purchased code must never enter this repository.)* [I] A private company repo, accessible only to the company's employees and contractors, is consistent with §2 + §4 (only *public* repos are named). **Important for this project:** the ERP repository is public (verified 9 Dec 2026), so purchased code cannot be committed to it.

**AI training, fine-tuning, model testing, §4:**
> "Use the Product to train, fine-tune or test an AI or machine-learning model, or put it in a dataset for that."

Prohibited.

**Feeding code to AI coding assistants (e.g. Claude Code reading or editing the code):** **not addressed explicitly.** [I] Normal assistant use (reading or editing code during development) is neither "train", "fine-tune" nor "test a model". Whether sending code to a third-party AI service counts as "share" under §4 is unclear. §4 ends: "Not sure whether something is allowed? Ask us before you do it." Recommendation: get written permission from the vendor.

**Live previews, §4:**
> "Use the live previews on this site for anything but viewing them. Copying code out of a preview does not give you a license."

This study viewed the previews and recorded general style observations; the clause explicitly permits only viewing, so measuring and publishing measured values is a grey area (correction 9 Dec 2026: the §6.2/§7 tables are general observations, not values to copy). No code was copied.

**Attribution, §4:**
> "Claim the Product … as your own original work, or remove the copyright and license notices from its source files. You don't have to credit CodeXr UI anywhere in your end product's interface."

**Third-party parts, §6:**
> "Some Products use open-source libraries (such as React, Vite or Tailwind CSS), fonts or icons. Those keep their own licenses … Photos and other images in a Product are demo content: replace them with your own …"

[O] The demos load avatar photos from `randomuser.me`, and the room backgrounds are demo photos.

**Termination §8, warranty §9, governing law §10:**
- "If you break this license, it ends automatically … delete every copy."
- Provided "as is"; liability "limited to what you paid".
- "governed by the laws of India … courts of India."

**Changes and other licenses, §11:**
> "A change applies to purchases made after it is published here. For questions, or for a different license (…), email us at [a Gmail address on the page] or message us on Topmate."

---

## 6. Admin Dashboard V25 (Northwind): deep analysis

Viewed through the vendor's "Full preview" embed at 1440×900 and 390×844.

### 6.1 Verified from source [V]
- Product page text:
  > "Northwind, a spatial CRM in one glass window over a photographed room. Four pages along the bottom (an overview with a quota dial, a drag-and-drop pipeline, contacts and tasks) and nine more on the rail: reports, inbox, automations, calendar, messages, invoices, team, settings and insights, all reading the same deals."
  > "This is the real component running. Click, type and hover: everything works."
- Page keywords: "React, Tailwind CSS, Dashboards". Buy link: Topmate `/2433847`. Package: 2.0.

### 6.2 Observed in public demo [O]

**Layout**
- One large rounded "window" ((value withheld), radius (value withheld)) centred over a blurred photo of a room.
- On the left, outside the window: a floating vertical **pill rail** ((value withheld), radius (value withheld)) with 9 page icons, badges, a "CodeXr · back to Overview" button, "Sync now", "Insights" and "Fold the rail".
- Top bar inside the window: workspace card, an "Ask Nova…" search pill with a mic button, a filter button, and the profile "Hi, Mira".
- **Bottom dock** straddling the window's lower edge: 4 text tabs (Overview, Pipeline, Contacts, Tasks) with a sliding active pill, plus a round blue "+" FAB.
- Below it, a 13-dot page indicator.

**All 13 views reached** (screenshots `admin-dashboard-v25_02…14`):

| View | What's on it |
|---|---|
| Overview | Quota dial; Deals/Calls/Emails switch; "now playing"-style deal card with prev/next/shuffle; toggle cards; LIVE reps panel |
| Reports | 4 KPI tiles; "Revenue by month" bar chart with a target line and Export CSV; donut "Pipeline by stage"; "Lead sources" bars |
| Inbox | filter tabs (All / Unread / Deals / Mentions / Billing), "Mark all read" |
| Automations | WHEN/THEN workflow cards with Run buttons |
| Calendar | week grid with a now-line and coloured events; "Book a meeting" form with selects |
| Messages | chat list |
| Invoices | KPI tiles; filter tabs; table-like list (INVOICE / CLIENT / DUE / STATUS / AMOUNT) |
| Team | rep cards with quota bars |
| Settings | profile form; **accent colour picker (5 swatches)** with live preview; notification toggles; integrations connect/disconnect; "Reset the demo" |
| Insights | revenue vs forecast line chart; churn-risk notices |
| Pipeline | 4 KPI tiles; 5-column kanban (Lead / Qualified / Proposal / Negotiation / Won) |
| Contacts | segment tabs; table-like list |
| Tasks | grouped checklist (Today / Tomorrow / Later), quick-add input, "This week" bar chart, "Next up" card |

**Create menu**
- The FAB opens a glass popover: New deal / New contact / New task.
- It registers as `role=dialog` with (value withheld) (computed style).

**Glass recipe (qualitative)**

> Correction (9 Dec 2026): the licence (§4) permits only viewing previews, so exact computed values measured in the vendor's preview are withheld from this public repository. U-6: no purchase; Göymen components are written originally from general principles.

| Surface | backdrop-filter | Fill | Edge | Shadow |
|---|---|---|---|---|
| Rail (NAV) | (value withheld) | (value withheld) | `0 0 0 (value withheld)` inset (value withheld) + `0 (value withheld) 0` inset (value withheld) | (value withheld) |
| Active bottom-tab pill | (value withheld) | (value withheld) | same two-layer inset edge | (value withheld) |
| Small badges | (value withheld) | (value withheld) | — | — |
| Inner cards (Quota, deal, revenue…) | **none** | (value withheld), radius (value withheld) | (value withheld) inset hairline (value withheld) + (value withheld) top inset highlight (value withheld) | — |
| Coloured cards (e.g. green "Email sequences") | — | solid colour | — | coloured glow (value withheld) |
| Background photo layer | — | — | — | — |

- The background photo layer has (value withheld). So most of the "frosted" look comes from blurring the photo itself, not from per-card `backdrop-filter`.
- SVG `drop-shadow` filters are used on chart strokes and dots (e.g. (value withheld)).
- Page body: (value withheld).

**Refraction / reflection / ambient light**
- No WebGL in V25.
- The overview has a single 2D-size canvas ((value withheld)) in the LIVE reps panel (glowing moving dots).
- Highlights are inset (value withheld) top lines. Coloured cards cast tinted glows.

**Charts**
- All charts are **SVG**: 22–54 `<svg>` per view, 0 canvas on chart pages.
- No chart-library class signatures in the DOM (no recharts/apexcharts/echarts/chartjs/nivo/visx/victory prefixes).
- [I] Charts are hand-built SVG. That fits the vendor's wording on sibling items ("hand-drawn SVG charts"), and its stack table lists D3 for only 1 of 153 components.

**Animated counters**
- The attainment value counts up after load. Exact timings withheld.
- Several Web Animations run at load and few once idle (counts withheld).

**Drag and drop**
- Pointer-dragging the first Lead card into Qualified changed the column counts from Lead 3 / Qualified 3 to **2 / 4**.
- No `draggable="true"` attributes exist. [I] Pointer-event-based DnD (it could be Framer Motion or custom code).

**Global search / command palette**
- **⌘K and Ctrl+K do nothing in V25**: no dialog opened and focus didn't move.
- The "Ask Nova, your CRM assistant" field is a **global record search**. Typing "Acme" listed Deal / Contact / Task / Invoice / Meeting matches.
- A natural-language question ("Which deals are at risk?") returned "Nothing matches …". [I] Despite the "assistant" label, it is a keyword filter over local records, not an AI chat.

**Forms**
- Settings profile inputs; Calendar "Book a meeting" (title, day, start, length, kind selects); Tasks quick-add.

**Modals and drawers**
- Create popover (`role=dialog`). No side drawers seen in V25.

**Tables**
- Invoices and Contacts are **div grids**: 0 `<table>` elements in V25.

**Theme**
- Accent-colour switch (5 colours) in Settings. No light/dark switch was found in V25.

**Micro-interactions**
- Tooltips on rail icons ("Reports", "Calendar", "Settings").
- Sliding active pill on the bottom tabs; badge counters change; toggles; the rail folds.

**Responsive ((value withheld))** (`admin-dashboard-v25_m2_preview_390.png`)
- The window becomes full width.
- The side rail turns into a **horizontal icon bar at the top** (scrolls sideways).
- Cards stack in one column; the page scrolls vertically (scrollHeight ≈ 1,(value withheld)). No horizontal overflow (scrollWidth = 390).
- The product page itself doesn't preload the preview below (value withheld); it shows "Tap for the full preview".

**Keyboard and accessibility quick check**
- Tab moves through rail buttons with a **visible solid white outline** (`:focus-visible` true).
- Controls have aria-labels (e.g. "Fold the rail", "Create a deal, contact or task").
- **Reduced motion**, comparing `reducedMotion: reduce` with `no-preference`:
  - With reduce, the counter showed its final value (72) immediately.
  - Continuously running animations after 4.7 s: 0 with reduce vs 3 without.
  - Entry animations still ran (36 vs 50 Web Animations at 0.7 s).
  - Verdict: **partially respected**.
- Contrast was not measured. [I] Grey-on-photo secondary text (e.g. "Revenue today · yesterday") looks low-contrast and should be checked before reuse.

### 6.3 Inferred [I]
- The window surface and dock styling look like layered translucent fills plus a blurred background image. The visionOS look comes from big radii ((value withheld)), double inset highlights and deep soft drop shadows, not from real refraction.
- All 13 views share one in-memory dataset (consistent with "all reading the same deals"). Nothing indicates an API layer, loading/error/empty states, permissions or i18n. As an ERP module, every data path, state, permission and translation would have to be rebuilt; the demo is a **visual / interaction reference**.
- Number formatting is hard-coded US style ($, "k"). Turkish locale and currency would need reworking.

---

## 7. Other dashboards: lighter pass [O] unless marked

Glass notes below are qualitative; computed values are withheld (licence §4 permits viewing only).

**V30 Cove** (`admin-dashboard-v30_*`)
- Description [V]: curved visionOS window; "the window can be dragged, minimised or put in focus mode".
- Glass: sidebar NAV and MAIN panels at (value withheld) with transparent fill, a double inset highlight and a two-layer deep shadow ((value withheld), …). Asymmetric radii form one curved window: NAV (value withheld), MAIN `0 (value withheld) (value withheld) 0`, cards (value withheld).
- Safari-style toolbar: Back / Forward / Reload / "Copy link to this page", a fake URL "cove.app/overview", "Focus: hide sidebar…".
- **2 real `<table>`** elements.
- ⌘K focuses "Search deals, people, companies" (inline, not a dialog).
- Focus outline (value withheld).
- Mobile 390: fits the viewport (scrollHeight = 844), so it scrolls internally.

**V31 Refract** (`glassy-dashboard-v31_*`)
- **WebGL confirmed:** the page requested a `webgl2` context, with two full-viewport canvases ((value withheld)).
- **No CSS `backdrop-filter` at all.** The glass and refraction are shader-rendered: visible chromatic fringing and lens distortion at card edges in the screenshot.
- ⌘K opens a dialog "Search deals, people, pages, actions…". Focus outline (value withheld) visible.
- Mobile: single column, scrollHeight ≈ 4,177.
- [I] Highest GPU cost, and no graceful fallback was observed. Accessibility and low-end hardware are concerns for an ERP.
- **Not in any package.**

**V58** (`glassy-dashboard-v58_*`)
- **Light, warm glass:** ASIDE (value withheld) with (value withheld); cards (value withheld); radius (value withheld); white top inset highlight (value withheld); brown-tinted shadow (value withheld).
- Charts in SVG.
- ⌘K opens a dialog "Search deals, contacts, leads, accounts…".
- **After two Tabs, focus was still on BODY** (no focusable element reached yet). Keyboard reachability is inconclusive.
- Mobile scrollHeight ≈ 3,278.

**V60 Claret** (`dashboard-v60_*`)
- Light burgundy frosted page. The main container is (value withheld) with (value withheld), radius (value withheld), a wine-tinted shadow and a top inset highlight.
- Icon dock sidebar; slot-reel digit counters (the DOM contains 0–9 digit strips); "Replay intro"; "Switch to dark mode".
- ⌘K opens a dialog "Jump to a page, run an action or find a deal…".
- 193 SVGs at load.
- Mobile is very long (scrollHeight ≈ 17,652).
- **Not in any package.**

**V63** (`dashboard-v63_*`)
- Light warm glass: panels (value withheld) / (value withheld) with high-opacity fills ((value withheld), (value withheld)).
- Dock sidebar ("Fold sidebar into a dock"), "Replay intro animation", notifications popover open at load.
- ⌘K opens a dialog "Search projects, clients, invoices…".
- Mobile scrollHeight ≈ 9,218.

**V64 Spectra** (`dashboard-v64_*`)
- **Not glassmorphism:** a flat light SaaS style with **no `backdrop-filter`** visible at load.
- Top tab bar; left icon rail with **Light mode / Dark mode / Colour palette** controls. Dark mode works (`dashboard-v64_03_dark_mode_1440.png`); a palette menu exists.
- A real data-table look (checkbox column, Order ID / Activity / Price / Status / Date), although it is not a `<table>` element.
- ⌘K opens a dialog "Search pages, transactions, people…".

**AI Sidebar Friday** (`ai-sidebar_*`)
- Burgundy glass sidebar panels: (value withheld); chips (value withheld).
- **⌘J** focuses "Ask Friday anything…" in a separate glass chat panel. ⌘K opens a palette dialog ("Search pages and actions…").
- Asked "How many invoices are overdue?", Friday answered **"3 invoices are overdue."** with an "Open Invoices" action button.
- **No external API/LLM request was observed.** The only non-codexrui requests were Google Tag Manager and randomuser.me portraits. [I] The answers are scripted locally over demo data. For the ERP, any real assistant must call the schema'd backend tools (AGENTS.md: AI never gets DB / raw SQL).
- Mobile: a full-screen command list.

---

## 8. Instagram code.xr
- Not accessed: not allowed in the network, and normally behind a login wall.
- Search did not surface the profile.
- Search snippets of the Topmate profile mention the handle `code.xr` [S].
- The vendor's demo identity ("Code XR", hello@codexr.studio in demos) matches.
- No YouTube, Gumroad, Lemon Squeezy or Patreon links were found. codexrui.com links only to Topmate.
- [S] A different Topmate seller ("buildwithaura") lists a "Glassy Dashboard V30". It is unclear whether that is related or a copy. Avoid buying from anyone but `topmate.io/code_xr`.

---

## 9. Recommendation inputs
1. **Package fit**
   - 2.0 covers 6 of the 8 targets (V25, V30, V58, V63, V64, AI Sidebar).
   - V31 and V60 need single purchases (or the Membership, price unknown).
   - Prices are not visible on codexrui.com. Topmate is behind a bot challenge, so the snippet prices (₹1,300 / ₹230 / ₹210) must be confirmed at checkout.
2. **License fit**
   - Commercial, internal and SaaS use in an end product is allowed.
   - A company purchase covers employees and contractors.
   - Public repo and redistribution are forbidden. AI training, fine-tuning and model testing are forbidden.
   - **Open:** (a) putting code into an internal "design system / component library" is explicitly listed as forbidden when users "could build with it"; (b) whether AI coding assistants may process the code; (c) what "6 months validity" means.
   - Get written answers from the vendor (§4 invites "Ask us").
3. **Technical fit**
   - Despite the "Tailwind + TypeScript" marketing, the vendor's own package.json counts say Tailwind is used in 4/153 components, and TypeScript is unconfirmed.
   - Each dashboard is a standalone Vite + React demo app with local mock data, hand-made SVG charts, div-grid tables and partial reduced-motion handling.
   - [I] Most value is as a **visual reference**: radius scale, double-inset highlight, tinted deep shadows, blur and saturate pairs, dock/rail patterns, ⌘K palettes. Treat it as a reference, not a code drop-in for an ERP with strict screen-state, permission, i18n and a11y requirements.
4. **Risks**
   - Single-person vendor (Indian law and courts; liability capped at the price paid).
   - Fast-moving catalog: package lists already differ from indexed copies (70 vs 71 items; V60 in vs out of 2.0).
   - WebGL (V31) performance and accessibility.
   - Third-party demo images (randomuser.me, room photos) must be replaced.
   - Google Tag Manager in the demos.

---

## 10. Screenshot files
All in (session scratchpad; not in the repository). 1440×900 unless named `_390` (390×844, mobile).

| File | Shows |
|---|---|
| admin-dashboard-v25_02_overview_1440.png | V25 Overview: quota dial, deal card, toggles, live reps, rail + bottom dock |
| …_03_reports_1440.png | Reports: KPI tiles, SVG bar chart with target, donut, lead-source bars, rail tooltip |
| …_04_inbox / 05_automations / 06_calendar / 07_messages / 08_invoices / 09_team / 10_settings / 11_insights | the matching rail pages (calendar with booking form; settings with accent picker) |
| …_12_pipeline / 13_contacts / 14_tasks | bottom-dock pages (kanban, contact grid, task list) |
| …_15_create_1440.png | FAB create popover (glass dialog) |
| …_30_control_k / 30_meta_k | no palette opens in V25 |
| …_31_nova_focus / 32_nova_answer | "Ask Nova" field; natural-language query → "Nothing matches" |
| …_37_search_acme_1440.png | Nova as global record search (Deal / Contact / Task / Invoice / Meeting results) |
| …_33_pipeline_dragging / 34_pipeline_after_drop | pointer drag-and-drop between kanban columns |
| …_35_keyboard_focus_1440.png | visible focus outline on rail buttons |
| …_36_rail_folded_1440.png | rail after "Fold the rail" |
| …_m1_productpage_390 / m2_preview_390 | mobile product page; mobile preview (top icon bar, stacked cards) |
| admin-dashboard-v30_01_fullpreview / 02_meta_k / m1_preview_390 | Cove: curved window, Safari toolbar, ⌘K search, mobile |
| glassy-dashboard-v31_01_fullpreview / 02_meta_k / m1_preview_390 | Refract: WebGL refraction glass, ⌘K dialog, mobile |
| glassy-dashboard-v58_01 / 02_meta_k / m1_390 | V58 light warm glass CRM, ⌘K, mobile |
| dashboard-v60_01 / 02_meta_k / m1_390 | Claret burgundy frosted CRM, palette, mobile |
| dashboard-v63_01 / 02_meta_k / m1_390 | V63 studio dashboard with notification popover, ⌘K, mobile |
| dashboard-v64_01 / 02_meta_k / 02_palette_menu / 03_dark_mode / m1_390 | Spectra light (flat), search dialog, palette menu, dark mode, mobile |
| ai-sidebar_01 / 02_meta_k / 02_friday_open / 03_friday_answer / m1_390 | AI Sidebar, palette, Friday chat and scripted answer, mobile |
| topmate_cloudflare_challenge_1440.png | Topmate bot-challenge page (why Topmate wasn't read) |

Observation scripts (no vendor code inside) are in (session scratchpad; not in the repository). Extracted page text (license, source-code, membership, home) is in (session scratchpad; not in the repository).
