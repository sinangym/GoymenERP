import { describe, expect, it } from 'vitest'
import { CATEGORY_LABEL_WIDTH, barOption, chartAxisTr, chartNumberTr } from './homeChartsData'

type Formatted = { tooltip: { valueFormatter: (value: unknown) => string }; xAxis: { axisLabel: { formatter: (value: number) => string; hideOverlap: boolean } } }

describe('home chart numbers', () => {
  it('writes axis ticks and tooltip values in Turkish digits, never ECharts’ English commas', () => {
    expect(chartNumberTr(1234567.5)).toBe('1.234.567,5')
    expect(chartNumberTr('206.5')).toBe('206,5')
    expect(chartNumberTr(0)).toBe('0')
    expect(chartNumberTr(Number.NaN)).toBe('—')
    const option = barOption(['SENTETIK-a'], [{ name: 'SENTETIK', data: [1234567.5] }], { stacked: false, counts: false }) as unknown as Formatted
    expect(option.tooltip.valueFormatter(1234567.5)).toBe('1.234.567,5')
    // Axis ticks are short so they fit a phone; the tooltip keeps the whole number.
    expect(chartAxisTr(950)).toBe('950')
    expect(chartAxisTr(1500)).toBe('1,5\u00a0B')
    expect(chartAxisTr(1234567.5)).toBe('1,2\u00a0Mn')
    expect(option.xAxis.axisLabel.formatter(1234567.5)).toBe('1,2\u00a0Mn')
    expect(option.xAxis.axisLabel.hideOverlap).toBe(true)
    // Neighbouring ticks of a small total stay apart.
    expect([0.05, 0.1, 0.15, 0.2].map(chartAxisTr)).toEqual(['0,05', '0,1', '0,15', '0,2'])
    // The tooltip stays inside the chart, whose host clips overflow.
    expect((option as unknown as { tooltip: { confine: boolean } }).tooltip.confine).toBe(true)
  })

  it('cuts long category labels and prints each single bar\u2019s value so a small bucket still reads on a phone', () => {
    type Shaped = { yAxis: { axisLabel: { width: number; overflow: string } }; grid: { right: number }
      series: { label?: { show: boolean; position: string; formatter: (params: { value: unknown }) => string }; stack?: string }[] }
    const single = barOption(['SENTETIK uzun bir kova adı'], [{ name: 'SENTETIK', data: [700] }], { stacked: false, counts: false }) as unknown as Shaped
    expect(single.yAxis.axisLabel).toEqual({ width: CATEGORY_LABEL_WIDTH, overflow: 'truncate' })
    expect(single.series[0].label?.show).toBe(true)
    expect(single.series[0].label?.formatter({ value: 1234567.5 })).toBe('1,2\u00a0Mn')
    expect(single.series[0].label?.formatter({ value: 700 })).toBe('700')
    expect(single.grid.right).toBeGreaterThan(8)
    const stacked = barOption(['SENTETIK'], [{ name: 'a', data: [1] }, { name: 'b', data: [2] }], { stacked: true, counts: true }) as unknown as Shaped
    expect(stacked.series.map((entry) => [entry.stack, entry.label])).toEqual([['total', undefined], ['total', undefined]])
  })
})
