# Premium Glass A-PG3 browser suite (`browser:glass:ci`)

The shell's glass surfaces in a real Chromium against the disposable stack, in three states. Each state is scanned
with axe (WCAG 2.0–2.2 A/AA, no rule disabled), and every text node on a glass surface is checked for contrast:

| State | How |
|---|---|
| default | no `data-goy-glass`: every surface solid |
| glass | `data-goy-glass="soft"` on the loaded page (the A-PG4 switch will set it from the saved preference) |
| reduced transparency | glass asked for, `prefers-reduced-transparency: reduce` emulated through CDP: solid again |

The contrast check measures text against the worst background the surface can sit over, with the glass
alpha-composited onto it. That is black for the floating palette, and the shell's own backgrounds for the docked
sidebar and top bar. Text needs 4.5:1, or 3:1 when large. The token-level counterpart is the unit test
`src/frontend/goymen-erp-web/src/ui/tokenContrast.test.ts`.

- **Dependency:** `@axe-core/playwright` 4.14.1, pinned exactly, test-only, MPL-2.0. It pulls in `axe-core` 4.14.1
  (MPL-2.0). It is decided in SINAN-CEVAP on Issue #1189 (issuecomment-7581201820) and never enters the ERP package.
- **CI:** the selectable workflow `.github/workflows/browser-acceptance.yml` only runs suites on its closed list, and
  each suite needs a profile in `tools/validate_browser_acceptance.py`. Adding `glass` there is a separate
  `.github/**` change (K3, two reviews). Until then this suite runs only where the stack's `BROWSER_E2E_*`
  variables are set by hand.
