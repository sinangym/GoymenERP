# Premium Glass A-PG3 browser suite (`browser:glass:ci`)

The shell's glass surfaces in a real Chromium against the disposable stack, in three states. Each state is scanned
with axe (WCAG 2.0–2.2 A/AA, no rule disabled), and every text node on a glass surface is checked for contrast:

| State | How |
|---|---|
| default | a user who never chose (no `goy.ui.glass`): Premium Glass is on (SINAN-CEVAP #1189 7699096055 md.4), applied before the first paint; the surfaces are translucent |
| off | the saved choice `goy.ui.glass` = `off` (what the A-PG4 switch stores when turned off): every surface solid |
| reduced transparency | the default (glass on), `prefers-reduced-transparency: reduce` emulated through CDP: solid again |

A phone check (375 × 800) keeps the user menu panel inside the screen; the switch starts on and the first click turns it off.

The contrast check measures text against the worst background the surface can sit over, with the glass
alpha-composited onto it. That is black for the floating palette and user menu, and the shell's own backgrounds for
the docked sidebar and top bar (the mobile drawer floats over a scrim darker than white, so white still bounds it). Text needs 4.5:1, or 3:1 when large. The token-level counterpart is the unit test
`src/frontend/goymen-erp-web/src/ui/tokenContrast.test.ts`.

- **Dependency:** `@axe-core/playwright` 4.14.1, pinned exactly, test-only, MPL-2.0. It pulls in `axe-core` 4.14.1
  (MPL-2.0). It is decided in SINAN-CEVAP on Issue #1189 (issuecomment-7581201820) and never enters the ERP package.
- **CI:** the selectable workflow `.github/workflows/browser-acceptance.yml` only runs suites on its closed list, and
  each suite needs a profile in `tools/validate_browser_acceptance.py`. Adding `glass` there is a separate
  `.github/**` change (K3, two reviews). Until then this suite runs only where the stack's `BROWSER_E2E_*`
  variables are set by hand.
