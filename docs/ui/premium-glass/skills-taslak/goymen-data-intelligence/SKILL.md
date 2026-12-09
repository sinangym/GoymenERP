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
