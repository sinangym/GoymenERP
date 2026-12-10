// EK-46 LF-07: WCAG 2.2 contrast of the GOY-DS-001 token pairs the primitives and the shell draw. Text needs 4.5:1
// (1.4.3) and the focus indicator 3:1 (1.4.11). Line and dot tokens under 3:1 are listed exactly: they may only be
// decorative (the StatusIndicator dot is aria-hidden; its text carries the meaning) or the edge of a button its text
// already identifies — never an input's only boundary.
import { describe, expect, it } from 'vitest'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
const read = (file: string) => fs.readFileSync(path.resolve(nodeProcess.cwd(), file), 'utf8')

const TEXT_MINIMUM = 4.5
const NON_TEXT_MINIMUM = 3

const tokens = new Map(
  [...read('src/ui/tokens.css').replace(/\/\*[\s\S]*?\*\//g, '').matchAll(/--goy-ds-color-([a-z0-9-]+)\s*:\s*(#[0-9a-f]{6})\s*;/gi)]
    .map((match) => [match[1], match[2]] as const),
)

function colour(name: string): string {
  const value = tokens.get(name)
  if (value === undefined) throw new Error(`--goy-ds-color-${name} is not a six-digit hex token`)
  return value
}

function luminance(hex: string): number {
  const [red, green, blue] = [1, 3, 5].map((offset) => {
    const channel = Number.parseInt(hex.slice(offset, offset + 2), 16) / 255
    return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4
  })
  return 0.2126 * red + 0.7152 * green + 0.0722 * blue
}

function contrast(foreground: string, background: string): number {
  const [light, dark] = [luminance(colour(foreground)), luminance(colour(background))].sort((a, b) => b - a)
  return (light + 0.05) / (dark + 0.05)
}

const TEXT_PAIRS: Array<[string, string]> = [
  ['text', 'surface'],
  ['text', 'surface-muted'],
  ['text', 'surface-pressed'],
  ['text', 'danger-soft'],
  ['text-secondary', 'surface'],
  ['text-secondary', 'surface-muted'],
  ['text-secondary', 'surface-pressed'],
  ['text-secondary', 'danger-soft'],
  ['text-tertiary', 'surface'],
  ['text-tertiary', 'surface-muted'],
  ['accent-text', 'surface'],
  ['accent-text', 'accent-soft'],
  ['on-accent', 'accent'],
  ['on-accent', 'accent-hover'],
  ['on-accent', 'danger-fill'],
  ['on-accent', 'danger-fill-hover'],
  ['danger', 'surface'],
  ['danger', 'danger-soft'],
  ['success', 'surface'],
  ['warning', 'surface'],
]

const FOCUS_PAIRS: Array<[string, string]> = [
  ['accent', 'surface'],
  ['accent', 'surface-muted'],
  ['accent', 'danger-soft'],
]

const LINE_AND_DOT_TOKENS = ['border', 'border-control', 'border-hover', 'success-dot', 'warning-dot', 'danger-dot', 'info-dot', 'neutral-dot']

/** Measured on white: border 1.275, border-control 1.474, border-hover 1.954, warning-dot 2.487, neutral-dot 2.642. */
const KNOWN_BELOW_NON_TEXT_MINIMUM = ['border', 'border-control', 'border-hover', 'warning-dot', 'neutral-dot']

describe('EK-46 LF-07 token contrast', () => {
  it.each(TEXT_PAIRS)('%s on %s reaches 4.5:1', (foreground, background) => {
    expect(contrast(foreground, background)).toBeGreaterThanOrEqual(TEXT_MINIMUM)
  })

  it.each(FOCUS_PAIRS)('the %s focus outline on %s reaches 3:1', (foreground, background) => {
    expect(contrast(foreground, background)).toBeGreaterThanOrEqual(NON_TEXT_MINIMUM)
  })

  it('lists every line or dot token under 3:1 on white, so a new one is a reviewed decision', () => {
    const below = LINE_AND_DOT_TOKENS.filter((name) => contrast(name, 'surface') < NON_TEXT_MINIMUM)
    expect(below).toEqual(KNOWN_BELOW_NON_TEXT_MINIMUM)
  })

  it('keeps the status dot decorative, so its colour is never the only signal', () => {
    expect(read('src/ui/StatusIndicator.tsx')).toMatch(/className=\{styles\.dot\} aria-hidden="true"/)
  })
})

// A-PG3 (docs/ui/premium-glass/05 §7.2): the same minimums on the soft glass surfaces of themes/glass.css, measured
// against the WORST background each surface can sit over, with the glass alpha-composited onto it. A floating surface
// (menu, help bubble, palette, dialog) can float over anything, its scrim included, so its worst background is black
// for dark text. A docked surface (top bar, sidebar, card) is in the page flow and never scrolls over content: its
// background is the shell's own (#f4f6fa or white), and both are measured. No exception list: every pair passes.
type Rgb = readonly [number, number, number]

const glassCss = read('src/ui/themes/glass.css').replace(/\/\*[\s\S]*?\*\//g, '')
const softRule = glassCss.slice(glassCss.indexOf('{') + 1, glassCss.indexOf('}'))

/** A soft glass layer: a level's background (`l2` → --goy-ds-glass-l2-bg) or a named overlay (`nav-active`). */
function glassLayer(level: string): { readonly rgb: Rgb; readonly alpha: number } {
  const name = /^(l\d|nav)$/.test(level) ? `--goy-ds-glass-${level}-bg` : `--goy-ds-glass-${level}`
  const match = new RegExp(`${name}\\s*:\\s*rgb\\((\\d+) (\\d+) (\\d+) / ([\\d.]+)\\)`).exec(softRule)
  if (match === null) throw new Error(`${name} is not an rgb(r g b / a) value in glass.css`)
  return { rgb: [Number(match[1]), Number(match[2]), Number(match[3])], alpha: Number(match[4]) }
}

const hexRgb = (hex: string): Rgb => [1, 3, 5].map((offset) => Number.parseInt(hex.slice(offset, offset + 2), 16)) as unknown as Rgb
const rgbHex = (rgb: Rgb) => `#${rgb.map((channel) => Math.round(channel).toString(16).padStart(2, '0')).join('')}`
const resolveColour = (value: string) => (value.startsWith('#') ? value : colour(value))

/** The layers (`nav` or `nav+nav-active`, bottom first) alpha-composited onto the backdrop. */
function composite(level: string, backdrop: string): string {
  let under = hexRgb(backdrop)
  for (const layer of level.split('+')) {
    const { rgb, alpha } = glassLayer(layer)
    under = rgb.map((channel, index) => alpha * channel + (1 - alpha) * under[index]) as unknown as Rgb
  }
  return rgbHex(under)
}

function hexContrast(foreground: string, background: string): number {
  const [light, dark] = [luminance(foreground), luminance(background)].sort((a, b) => b - a)
  return (light + 0.05) / (dark + 0.05)
}

const FLOATING_WORST = ['#000000']
const DOCKED_BACKDROPS = ['#f4f6fa', '#ffffff']

// [surface, glass level, backdrops, foreground (a token name or the hex the surface's CSS writes), minimum]
const GLASS_PAIRS: ReadonlyArray<readonly [string, string, readonly string[], string, number]> = [
  ['new-record menu item', 'l2', FLOATING_WORST, 'text', TEXT_MINIMUM],
  ['help bubble', 'l2', FLOATING_WORST, 'text', TEXT_MINIMUM],
  ['palette text', 'l2', FLOATING_WORST, 'text', TEXT_MINIMUM],
  ['palette group label, context and footer', 'l2', FLOATING_WORST, 'text-secondary', TEXT_MINIMUM],
  ['palette input focus outline', 'l2', FLOATING_WORST, 'accent', NON_TEXT_MINIMUM],
  ['switch dialog title (the shell text)', 'l3', FLOATING_WORST, '#1a2233', TEXT_MINIMUM],
  ['switch dialog detail', 'l3', FLOATING_WORST, '#35405c', TEXT_MINIMUM],
  ['switch dialog button focus outline', 'l3', FLOATING_WORST, '#0f1f3d', NON_TEXT_MINIMUM],
  ['top bar buttons', 'l2', DOCKED_BACKDROPS, '#1a2233', TEXT_MINIMUM],
  ['top bar company label and user', 'l2', DOCKED_BACKDROPS, '#55607a', TEXT_MINIMUM],
  ['hub card', 'l1', DOCKED_BACKDROPS, 'text', TEXT_MINIMUM],
  ['sidebar text', 'nav', DOCKED_BACKDROPS, '#e8edf7', TEXT_MINIMUM],
  ['sidebar muted text', 'nav', DOCKED_BACKDROPS, '#a9b6d0', TEXT_MINIMUM],
  ['sidebar active marker', 'nav', DOCKED_BACKDROPS, '#8fb4ff', NON_TEXT_MINIMUM],
  ['sidebar link on hover', 'nav+nav-hover', DOCKED_BACKDROPS, '#e8edf7', TEXT_MINIMUM],
  ['sidebar selected link', 'nav+nav-active', DOCKED_BACKDROPS, '#e8edf7', TEXT_MINIMUM],
  ['sidebar selected marker', 'nav+nav-active', DOCKED_BACKDROPS, '#8fb4ff', NON_TEXT_MINIMUM],
]

describe('A-PG3 contrast on the soft glass surfaces (worst background, alpha-composited)', () => {
  it.each(GLASS_PAIRS)('%s (%s) keeps its minimum on every backdrop', (_surface, level, backdrops, foreground, minimum) => {
    for (const backdrop of backdrops) {
      const ground = composite(level, backdrop)
      expect(hexContrast(resolveColour(foreground), ground), `${foreground} on ${ground} (glass ${level} over ${backdrop})`).toBeGreaterThanOrEqual(minimum)
    }
  })

  it('keeps the sidebar hover and selected rows as distinct from the sidebar as the solid ones (#1301 review)', () => {
    // L0: hover #1a2d55 and selected #24396a on navy #0f1f3d measure 1.21 and 1.46.
    for (const backdrop of DOCKED_BACKDROPS) {
      const sidebar = composite('nav', backdrop)
      expect(hexContrast(composite('nav+nav-hover', backdrop), sidebar)).toBeGreaterThanOrEqual(1.15)
      expect(hexContrast(composite('nav+nav-active', backdrop), sidebar)).toBeGreaterThanOrEqual(1.4)
    }
  })

  it('measures every text colour the floating glass surfaces write (or the text sits on its own solid background)', () => {
    const OWN_SOLID_BACKGROUND = ['#fff', '#6b4415', 'var(--goy-ds-color-on-accent)'] // dialog/menu buttons with their own fill
    const measured = new Set(GLASS_PAIRS.map(([, , , foreground]) => (foreground.startsWith('#') ? foreground : `var(--goy-ds-color-${foreground})`)))
    const files = ['src/shell/commandPalette/CommandPalette.module.css', 'src/shell/SwitchConfirmDialog.module.css']
    for (const file of files) {
      const css = read(file).replace(/\/\*[\s\S]*?\*\//g, '')
      for (const match of css.matchAll(/(?:^|[\s;{])color:\s*([^;]+);/g)) {
        const value = match[1].trim()
        expect(measured.has(value) || OWN_SOLID_BACKGROUND.includes(value), `${file}: color ${value} is not measured on glass`).toBe(true)
      }
    }
  })
})
