import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

/**
 * Premium Glass A-PG3 — the shell's glass surfaces in three states. Nothing is mocked or intercepted.
 *
 * - default: a user who never chose (no `goy.ui.glass` key). Since SINAN-CEVAP #1189 7699096055 md.4 (14 Dec 2026)
 *   Premium Glass is the default look: `data-goy-glass` = `soft`, applied before the first paint; the surfaces are
 *   translucent at the themes/glass.css levels.
 * - off: the saved choice `goy.ui.glass` = `off` (what the A-PG4 "Görünüm: Cam efekti" switch stores when turned
 *   off); no `data-goy-glass`, every glass surface is solid.
 * - reduced transparency: the default (glass on), but prefers-reduced-transparency: reduce; everything is solid.
 *
 * In each state the shell, with the command palette open, is scanned with axe (WCAG 2.0–2.2 A/AA, no rule
 * disabled), and every visible text node on a glass surface is measured against the worst background it can sit over:
 * black for a floating surface (it can float over anything), the shell's own backgrounds for the docked top bar and
 * sidebar (in the page flow; the mobile drawer floats over a scrim darker than white, so white still bounds it).
 */

type GlassState = 'default' | 'off' | 'reduced-transparency'

const STATES: readonly GlassState[] = ['default', 'off', 'reduced-transparency']
const WCAG_TAGS = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']

async function open(page: Page, state: GlassState): Promise<void> {
  if (state === 'reduced-transparency') {
    const cdp = await page.context().newCDPSession(page)
    await cdp.send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-reduced-transparency', value: 'reduce' }] })
  }
  // The saved choice, written before the app starts, exactly as the switch stores it (A-PG4). The default state is a
  // user who never chose: no key at all (#1304 review); glass is on for them (md.4).
  if (state === 'off') await page.addInitScript(() => window.localStorage.setItem('goy.ui.glass', 'off'))
  await page.goto('/')
  await expect(page.locator('header').first()).toBeVisible({ timeout: 30_000 })
  await expect(page.getByRole('navigation', { name: 'Modül navigasyonu' })).toBeVisible({ timeout: 30_000 })
  expect(await page.evaluate(() => document.documentElement.getAttribute('data-goy-glass'))).toBe(state === 'off' ? null : 'soft')
}

/** The surfaces under test, read in the page: background, backdrop filter and every text node's colour. */
async function measure(page: Page) {
  return page.evaluate(() => {
    type Rgba = [number, number, number, number]
    // Only rgb()/rgba() is understood; any other colour format fails loudly rather than being misread (#1302 review).
    const parse = (value: string): Rgba => {
      const match = /^rgba?\(([\d.]+),\s*([\d.]+),\s*([\d.]+)(?:,\s*([\d.]+))?\)$/.exec(value.trim())
      if (match === null) throw new Error(`unsupported colour format: ${value}`)
      return [Number(match[1]), Number(match[2]), Number(match[3]), match[4] === undefined ? 1 : Number(match[4])]
    }
    const lin = (c: number) => { const v = c / 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4 }
    const luminance = ([r, g, b]: Rgba) => 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b)
    const over = (top: Rgba, under: Rgba): Rgba => [0, 1, 2].map((i) => top[3] * top[i] + (1 - top[3]) * under[i]).concat(1) as Rgba
    const ratio = (a: Rgba, b: Rgba) => { const [x, y] = [luminance(a), luminance(b)].sort((m, n) => n - m); return (x + 0.05) / (y + 0.05) }

    const sidebar = document.querySelector('nav[aria-label="Modül navigasyonu"]')?.closest('[class*="sidebar"]') ?? null
    const surfaces: Array<[string, Element | null, readonly Rgba[]]> = [
      ['sidebar', sidebar, [[244, 246, 250, 1], [255, 255, 255, 1]]],
      ['toolbar', document.querySelector('header'), [[244, 246, 250, 1], [255, 255, 255, 1]]],
      ['palette', document.querySelector('[role="dialog"][aria-modal="true"]'), [[0, 0, 0, 1]]],
      ['user menu', document.querySelector('[data-testid="shell-user-menu"] + [role="group"]'), [[0, 0, 0, 1]]],
    ]
    return surfaces.map(([name, element, backdrops]) => {
      if (element === null) return { name, found: false, background: '', backdropFilter: '', worst: 0, failures: [] as string[] }
      const style = getComputedStyle(element)
      const surface = parse(style.backgroundColor)
      const failures: string[] = []
      let worst = Infinity
      const walker = document.createTreeWalker(element, NodeFilter.SHOW_TEXT)
      for (let node = walker.nextNode(); node !== null; node = walker.nextNode()) {
        const holder = node.parentElement
        // Visible text is measured whatever its accessibility role (1.4.3 is about what is seen): hidden-by-layout only.
        if (holder === null || (node.textContent ?? '').trim() === '' || holder.closest('[hidden]')) continue
        const seen = getComputedStyle(holder)
        if (seen.visibility === 'hidden' || seen.display === 'none' || Number(seen.opacity) === 0) continue
        const box = holder.getBoundingClientRect()
        if (box.width === 0 || box.height === 0) continue
        // The nearest own background between the text and the surface (a button's or a field's fill) is what the text
        // sits on; only text sitting directly on the glass is composited.
        let ground: Rgba | null = null
        for (let at: Element | null = holder; at !== null && at !== element; at = at.parentElement) {
          const fill = parse(getComputedStyle(at).backgroundColor)
          if (fill[3] > 0) { ground = fill; break }
        }
        const holderStyle = getComputedStyle(holder)
        const size = Number.parseFloat(holderStyle.fontSize)
        const large = size >= 24 || (size >= 18.66 && Number(holderStyle.fontWeight) >= 700)
        const minimum = large ? 3 : 4.5
        for (const backdrop of backdrops) {
          const base = over(surface, backdrop)
          const under = ground === null || ground[3] === 1 ? (ground ?? base) : over(ground, base)
          const value = ratio(over(parse(holderStyle.color), under), under)
          worst = Math.min(worst, value)
          if (value < minimum) failures.push(`${(node.textContent ?? '').trim().slice(0, 30)}: ${value.toFixed(2)} < ${minimum}`)
        }
      }
      return { name, found: true, background: style.backgroundColor, backdropFilter: style.backdropFilter, worst, failures }
    })
  })
}

for (const state of STATES) {
  test(`GLASS-PG3 ${state}: axe finds no WCAG A/AA violation in the shell with the palette and the user menu open`, async ({ page }) => {
    await open(page, state)
    await page.keyboard.press('Control+k')
    await expect(page.getByRole('dialog', { name: /./ })).toBeVisible()
    const withPalette = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze()
    expect(withPalette.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`)).toEqual([])
    // A-PG4: the user menu with the glass switch, scanned open as well.
    await page.keyboard.press('Escape')
    await page.getByTestId('shell-user-menu').click()
    await expect(page.getByRole('switch')).toBeVisible()
    const withUserMenu = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze()
    expect(withUserMenu.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`)).toEqual([])
  })

  test(`GLASS-PG3 ${state}: every text on a glass surface keeps its contrast over the worst background`, async ({ page }) => {
    await open(page, state)
    await page.keyboard.press('Control+k')
    await expect(page.getByRole('dialog', { name: /./ })).toBeVisible()
    const withPalette = await measure(page)
    await page.keyboard.press('Escape')
    await page.getByTestId('shell-user-menu').click()
    await expect(page.getByRole('switch')).toBeVisible()
    const withUserMenu = await measure(page)
    const surfaces = [
      ...withPalette.filter((s) => s.name !== 'user menu'),
      ...withUserMenu.filter((s) => s.name === 'user menu'),
    ]
    for (const surface of surfaces) {
      expect(surface.found, `${surface.name} not found`).toBe(true)
      expect(surface.failures, `${surface.name} (${surface.background})`).toEqual([])
    }
    // The switch tells the truth about the state (A-PG4).
    await expect(page.getByRole('switch')).toHaveAttribute('aria-checked', state === 'off' ? 'false' : 'true')
    // The state really applied: translucent and blurred only in the default (glass) state, solid otherwise.
    const palette = surfaces.find((s) => s.name === 'palette')
    const toolbar = surfaces.find((s) => s.name === 'toolbar')
    const sidebar = surfaces.find((s) => s.name === 'sidebar')
    if (state === 'default') {
      expect(toolbar?.background).toBe('rgba(255, 255, 255, 0.78)')
      expect(sidebar?.background).toBe('rgba(15, 31, 61, 0.88)')
      expect(palette?.backdropFilter).toMatch(/^blur\(14px\)/)
    } else {
      expect(toolbar?.background).toBe('rgb(255, 255, 255)')
      expect(sidebar?.background).toBe('rgb(15, 31, 61)')
      expect(palette?.backdropFilter).toBe('none')
    }
  })
}

test('GLASS-PG3 phone: the user menu panel stays inside a 375 px screen and its switch is reachable (#1304 review)', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 800 })
  await page.goto('/')
  await expect(page.locator('header').first()).toBeVisible({ timeout: 30_000 })
  await page.getByTestId('shell-user-menu').click()
  const glass = page.getByRole('switch')
  await expect(glass).toBeVisible()
  const box = await page.locator('[data-testid="shell-user-menu"] + [role="group"]').boundingBox()
  expect(box, 'panel not laid out').not.toBeNull()
  expect(box!.x).toBeGreaterThanOrEqual(0)
  expect(box!.x + box!.width).toBeLessThanOrEqual(375)
  // Glass is on by default (md.4): the switch starts checked, and the first click turns it off.
  await expect(glass).toHaveAttribute('aria-checked', 'true')
  await glass.click()
  await expect(glass).toHaveAttribute('aria-checked', 'false')
  expect(await page.evaluate(() => document.documentElement.getAttribute('data-goy-glass'))).toBeNull()
})
