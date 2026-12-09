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
