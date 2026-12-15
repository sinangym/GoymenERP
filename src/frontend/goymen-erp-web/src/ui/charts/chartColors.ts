/** Chart colours from the active theme's design tokens (`--goy-ds-*`); nothing is hard-coded here. */

/** Series colours in token order; a theme that reassigns these tokens recolours every chart. */
export const CHART_SERIES_TOKENS = [
  '--goy-ds-color-accent',
  '--goy-ds-color-warning-dot',
  '--goy-ds-color-danger-dot',
  '--goy-ds-color-success-dot',
  '--goy-ds-color-neutral-dot',
  '--goy-ds-color-info-dot',
  // The aging chart has seven buckets (S-7 due today); a seventh colour keeps the last one from repeating the first.
  '--goy-ds-color-text-tertiary',
] as const

export interface ChartColors {
  readonly series: readonly string[]
  readonly text: string
  readonly secondaryText: string
  readonly line: string
}

/** The active theme's token values; an unset token is left out so ECharts keeps its own default. */
export function readChartColors(element: Element = document.documentElement): ChartColors {
  const style = getComputedStyle(element)
  const token = (name: string) => style.getPropertyValue(name).trim()
  return {
    series: CHART_SERIES_TOKENS.map(token).filter((value) => value.length > 0),
    text: token('--goy-ds-color-text'),
    secondaryText: token('--goy-ds-color-text-secondary'),
    line: token('--goy-ds-color-border'),
  }
}
