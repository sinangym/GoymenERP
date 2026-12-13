import { defineConfig, devices } from '@playwright/test'

/**
 * Premium Glass A-PG3 (`browser:glass:ci`; docs/ui/premium-glass/05 §7; SINAN-CEVAP #1189, 10 Dec 2026).
 *
 * WHAT THIS IS: the shell's glass surfaces in a real Chromium against the disposable stack, in three states:
 * default (solid), glass (`data-goy-glass="soft"`) and glass under prefers-reduced-transparency. Each state is
 * scanned with axe (WCAG 2.x A/AA) and every text colour on a glass surface is measured against the worst
 * background it can sit over, alpha-composited. WHAT THIS IS NOT: acceptance of any feature screen.
 *
 * Same suite contract as every browser suite config (BROWSER_E2E_* variables, no defaults: a run without the
 * stack must fail, never test something else). Wiring the suite into browser-acceptance.yml is a separate
 * `.github/**` change (K3).
 */

function required(name: string): string {
  const value = process.env[name]?.trim()
  if (!value) {
    throw new Error(`${name} is not set; the glass suite runs only inside the disposable stack.`)
  }
  return value
}

const artifactsDir = required('BROWSER_E2E_ARTIFACTS_DIR')

export default defineConfig({
  testDir: './glass-pg3/specs',
  fullyParallel: false,
  workers: 1,
  retries: 0,
  forbidOnly: true,
  timeout: 90_000,
  expect: { timeout: 15_000 },
  outputDir: `${artifactsDir}/browser-glass-playwright-output`,
  reporter: [['list'], ['junit', { outputFile: required('BROWSER_E2E_JUNIT_FILE') }]],
  use: {
    ...devices['Desktop Chrome'],
    browserName: 'chromium',
    baseURL: required('BROWSER_E2E_AUTHORIZED_BASE_URL'),
    viewport: { width: 1400, height: 900 },
    // Same artifact-privacy decision as the C-01 and SAB configs: a trace captures full request
    // URLs and CI uploads artifacts.
    trace: 'off',
    screenshot: 'off',
    video: 'off',
  },
})
