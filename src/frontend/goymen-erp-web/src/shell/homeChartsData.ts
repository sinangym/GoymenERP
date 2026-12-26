/**
 * Pure helpers of the home charts. Nothing here adds money: the inbox helper counts received records, and a bar length is
 * the server's decimal text drawn as a length (never printed, never summed).
 */
import { DURATION_DEFINED, type WorkInbox } from '../work/workInboxContract'
import type { EChartOption } from '../ui/charts/EChart'

export const RECEIVABLE_AGING_REPORT_ID = 'receivable-aging-summary'
// S-7 (#1189 7697199223 md.2): due today is its own bucket; overdue starts the next day.
export const AGING_BUCKETS = ['notDue', 'dueToday', 'overdue1To30', 'overdue31To60', 'overdue61To90', 'overdue90Plus', 'dueUnknown'] as const
/** Every column the home aging card reads; a table without one of them is a malformed answer, never drawn from blanks. */
export const AGING_CARD_COLUMNS = ['currencyId', ...AGING_BUCKETS, 'total', 'itemCount', 'dishonouredAmount'] as const

export interface KindCounts { readonly kind: string; readonly overdue: number; readonly notOverdue: number; readonly unknown: number }

/** Counts of the received inbox items per kind and due state, in the order the kinds first appear. */
export function countInbox(inbox: WorkInbox): readonly KindCounts[] {
  const counts = new Map<string, { overdue: number; notOverdue: number; unknown: number }>()
  for (const item of inbox.items) {
    const entry = counts.get(item.kind) ?? { overdue: 0, notOverdue: 0, unknown: 0 }
    if (item.duration.state !== DURATION_DEFINED) entry.unknown++
    else if (item.duration.isOverdue) entry.overdue++
    else entry.notOverdue++
    counts.set(item.kind, entry)
  }
  return [...counts.entries()].map(([kind, entry]) => ({ kind, ...entry }))
}

/** A bar's drawn length only: the server's invariant decimal text as a number (null draws nothing). */
export const barLength = (wire: string | null): number => (wire === null ? 0 : Number(wire))

const TR_NUMBER = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 4 })
// Two significant digits: neighbouring ticks of a small total never print alike (0,05 / 0,1), large ones stay short.
const TR_COMPACT = new Intl.NumberFormat('tr-TR', { notation: 'compact', maximumSignificantDigits: 2 })

/**
 * An axis tick or tooltip value in Turkish digits (1.234.567,5). ECharts' own formatter writes "1,234,567.5", which a Turkish
 * reader takes for another number (#1345 review B P2). The exact figures stay the server's text in the card's table.
 */
export function chartNumberTr(value: unknown): string {
  const number = typeof value === 'number' ? value : Number(value)
  return Number.isFinite(number) ? TR_NUMBER.format(number) : '—'
}

/**
 * An axis tick, short (1,5 B / 1,2 Mn) so large amounts fit a 360px phone without the ticks running together (UX measurement
 * on #1345). The tooltip and the card's text keep the whole number.
 */
export function chartAxisTr(value: unknown): string {
  const number = typeof value === 'number' ? value : Number(value)
  return Number.isFinite(number) ? TR_COMPACT.format(number) : '—'
}

/** A bar's printed value: whole below a million (2.000), short above it (1,2 Mn) so it stays beside the bar on a phone. */
export function barValueTr(value: unknown): string {
  const number = typeof value === 'number' ? value : Number(value)
  return Math.abs(number) < 1_000_000 ? chartNumberTr(number) : chartAxisTr(number)
}

export interface BarShape {
  /** Series share one bar per category, each series a segment. */
  readonly stacked: boolean
  /** Whole-number axis (item counts); amounts keep ECharts' own steps. */
  readonly counts: boolean
}

/** Category labels never take more than this from the plot; a longer one wraps onto more lines, never cut (UX: two cut
 * labels read alike on a phone, where the tooltip needs a tap). */
export const CATEGORY_LABEL_WIDTH = 128

// Legend sits under the plot and scrolls on narrow phones, so it never overlaps the category labels (UX 360 px finding).
// Category labels wrap at CATEGORY_LABEL_WIDTH, and single (unstacked) bars print their value at the bar's end, so a
// small bucket next to a large one still reads (UX phone finding on the risk card). The tooltip is confined to the chart:
// its host clips overflow, and a tall tooltip would otherwise lose its top on a phone. A null value draws no bar (a figure the
// server withheld is never drawn as 0).
export function barOption(categories: readonly string[], series: readonly { readonly name: string; readonly data: readonly (number | null)[] }[],
  shape: BarShape): EChartOption {
  const legend = series.length > 1
  return {
    grid: { left: 8, right: shape.stacked ? 8 : 48, top: 8, bottom: legend ? 40 : 8, containLabel: true },
    tooltip: { trigger: 'axis', axisPointer: { type: 'shadow' }, confine: true, valueFormatter: (value: unknown) => chartNumberTr(value) },
    ...(legend ? { legend: { type: 'scroll', bottom: 0 } } : {}),
    xAxis: { type: 'value', axisLabel: { formatter: (value: number) => chartAxisTr(value), hideOverlap: true }, ...(shape.counts ? { minInterval: 1 } : {}) },
    yAxis: { type: 'category', data: [...categories], inverse: true, axisLabel: { width: CATEGORY_LABEL_WIDTH, overflow: 'break' } },
    series: series.map((entry) => ({
      type: 'bar', name: entry.name, data: [...entry.data],
      ...(shape.stacked
        ? { stack: 'total' }
        : { label: { show: true, position: 'right', formatter: (params: { readonly value: unknown }) => barValueTr(params.value) } }),
    })),
  }
}
