/**
 * A small Apache ECharts wrapper (GOV-D24 / K-3). It loads only the modules the ERP's bar charts need through
 * `echarts/core` (bar chart, grid, tooltip, legend, aria, SVG renderer) so the bundle stays tree-shaken.
 *
 * The picture is never the only carrier of the numbers: `children` (a short summary and a table of the same numbers)
 * is always rendered next to it for screen readers, keyboard users and a browser that cannot draw the chart. The chart
 * itself is `aria-hidden`, and its built-in aria description is still set for tools that read the SVG.
 *
 * Colours come from the design tokens (`--goy-ds-*`) of the active theme, read when the chart is drawn, never
 * hard-coded here.
 */

import { useEffect, useRef, type ReactNode } from 'react'
import * as echarts from 'echarts/core'
import { BarChart } from 'echarts/charts'
import { AriaComponent, GridComponent, LegendComponent, TooltipComponent } from 'echarts/components'
import { SVGRenderer } from 'echarts/renderers'
import { readChartColors, type ChartColors } from './chartColors'
import styles from './EChart.module.css'

echarts.use([BarChart, GridComponent, TooltipComponent, LegendComponent, AriaComponent, SVGRenderer])

export type EChartOption = Parameters<echarts.ECharts['setOption']>[0]

type Axis = Record<string, unknown>

// Axis labels and lines take the theme's secondary text and border tokens (ECharts' defaults are fixed greys).
function axisColours(option: EChartOption, colors: ChartColors): EChartOption {
  // An axis' own line settings win field by field; the theme colour stays unless the axis names its own.
  const line = (own: unknown) => {
    const given = (own ?? {}) as Axis
    return { ...given, lineStyle: { ...(colors.line ? { color: colors.line } : {}), ...(given.lineStyle as Axis | undefined) } }
  }
  const paint = (axis: unknown): unknown => {
    if (axis === null || typeof axis !== 'object' || Array.isArray(axis)) return axis
    const given = axis as Axis
    return {
      ...given,
      axisLabel: { ...(colors.secondaryText ? { color: colors.secondaryText } : {}), ...(given.axisLabel as Axis | undefined) },
      axisLine: line(given.axisLine),
      splitLine: line(given.splitLine),
    }
  }
  const source = option as Record<string, unknown>
  return {
    ...('xAxis' in source ? { xAxis: paint(source.xAxis) } : {}),
    ...('yAxis' in source ? { yAxis: paint(source.yAxis) } : {}),
  } as EChartOption
}

function themed(option: EChartOption, colors: ChartColors, description: string): EChartOption {
  return {
    ...(colors.series.length > 0 ? { color: [...colors.series] } : {}),
    ...(colors.text ? { textStyle: { color: colors.text } } : {}),
    ...option,
    ...axisColours(option, colors),
    aria: { enabled: true, label: { enabled: true, description } },
  }
}

export function EChart({
  option,
  description,
  height = 240,
  testId,
  children,
}: {
  readonly option: EChartOption
  /** A plain-language Turkish description of what the chart shows (set as the chart's aria description). */
  readonly description: string
  readonly height?: number
  readonly testId?: string
  /** The text equivalent: a summary and a table of the same numbers. Always rendered. */
  readonly children: ReactNode
}) {
  const host = useRef<HTMLDivElement | null>(null)
  const chart = useRef<echarts.ECharts | null>(null)

  useEffect(() => {
    const element = host.current
    if (element === null) return undefined
    const instance = echarts.init(element, null, { renderer: 'svg' })
    chart.current = instance
    const observer = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(() => instance.resize())
    observer?.observe(element)
    return () => {
      observer?.disconnect()
      chart.current = null
      instance.dispose()
    }
  }, [])

  useEffect(() => {
    chart.current?.setOption(themed(option, readChartColors(), description), { notMerge: true })
  }, [option, description])

  return (
    <figure className={styles.figure} data-testid={testId}>
      <div ref={host} className={styles.canvas} style={{ height }} aria-hidden="true" data-chart-host="" />
      <figcaption className={styles.textEquivalent}>{children}</figcaption>
    </figure>
  )
}
