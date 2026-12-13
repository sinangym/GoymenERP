import { describe, expect, it } from 'vitest'
import { barOption, chartAxisTr, chartNumberTr } from './homeChartsData'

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
  })
})
