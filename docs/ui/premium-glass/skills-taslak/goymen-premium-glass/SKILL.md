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
