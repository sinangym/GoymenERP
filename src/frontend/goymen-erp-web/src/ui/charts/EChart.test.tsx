import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

const fakes = vi.hoisted(() => {
  const instance = { setOption: vi.fn(), resize: vi.fn(), dispose: vi.fn() }
  return { instance, init: vi.fn(() => instance), use: vi.fn(), observe: vi.fn(), disconnect: vi.fn(), callbacks: [] as (() => void)[] }
})
vi.mock('echarts/core', () => ({ init: fakes.init, use: fakes.use }))
vi.mock('echarts/charts', () => ({ BarChart: 'BarChart' }))
vi.mock('echarts/components', () => ({
  AriaComponent: 'AriaComponent', GridComponent: 'GridComponent', LegendComponent: 'LegendComponent', TooltipComponent: 'TooltipComponent',
}))
vi.mock('echarts/renderers', () => ({ SVGRenderer: 'SVGRenderer' }))

import { EChart } from './EChart'
import { CHART_SERIES_TOKENS, readChartColors } from './chartColors'

class FakeResizeObserver {
  constructor(callback: () => void) { fakes.callbacks.push(callback) }
  observe = fakes.observe
  disconnect = fakes.disconnect
}

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', FakeResizeObserver)
  fakes.callbacks.length = 0
})
afterEach(() => {
  cleanup()
  vi.clearAllMocks()
  vi.unstubAllGlobals()
  document.documentElement.removeAttribute('style')
})

const OPTION = { xAxis: { type: 'value' }, yAxis: { type: 'category', data: ['SENTETIK-a'] }, series: [{ type: 'bar', data: [3] }] }

describe('EChart wrapper', () => {
  it('registers only the bar chart, grid, tooltip, legend, aria and the SVG renderer (tree-shaken core)', () => {
    expect(fakes.use).toHaveBeenCalledWith(['BarChart', 'GridComponent', 'TooltipComponent', 'LegendComponent', 'AriaComponent', 'SVGRenderer'])
  })

  it('inits once on mount, sets the option with aria enabled and the Turkish description, and always renders the text equivalent', () => {
    render(<EChart option={OPTION} description="SENTETIK açıklama" testId="chart"><table><caption>SENTETIK tablo</caption></table></EChart>)
    expect(fakes.init).toHaveBeenCalledTimes(1)
    expect((fakes.init.mock.calls[0] as unknown[])[2]).toEqual({ renderer: 'svg' })
    const option = fakes.instance.setOption.mock.calls[0][0]
    expect(option.aria).toEqual({ enabled: true, label: { enabled: true, description: 'SENTETIK açıklama' } })
    expect(option.series).toEqual(OPTION.series)
    expect(screen.getByRole('table', { name: 'SENTETIK tablo' })).toBeTruthy()
    expect(screen.getByTestId('chart').querySelector('[data-chart-host]')?.getAttribute('aria-hidden')).toBe('true')
  })

  it('sets a changed option again without a second init, resizes with its box and disposes on unmount', () => {
    const view = render(<EChart option={OPTION} description="SENTETIK bir">{null}</EChart>)
    view.rerender(<EChart option={{ ...OPTION, series: [{ type: 'bar', data: [5] }] }} description="SENTETIK iki">{null}</EChart>)
    expect(fakes.init).toHaveBeenCalledTimes(1)
    expect(fakes.instance.setOption).toHaveBeenCalledTimes(2)
    expect(fakes.instance.setOption.mock.calls[1][0].aria.label.description).toBe('SENTETIK iki')
    expect(fakes.observe).toHaveBeenCalledTimes(1)
    fakes.callbacks[0]()
    expect(fakes.instance.resize).toHaveBeenCalledTimes(1)
    view.unmount()
    expect(fakes.disconnect).toHaveBeenCalledTimes(1)
    expect(fakes.instance.dispose).toHaveBeenCalledTimes(1)
  })

  it('takes series and text colours from the theme tokens and leaves ECharts defaults when a token is unset', () => {
    expect(readChartColors().series).toEqual([])
    document.documentElement.style.setProperty(CHART_SERIES_TOKENS[0], '#123456')
    document.documentElement.style.setProperty('--goy-ds-color-text', '#654321')
    const colors = readChartColors()
    expect(colors.series).toEqual(['#123456'])
    expect(colors.text).toBe('#654321')
    render(<EChart option={OPTION} description="SENTETIK">{null}</EChart>)
    const option = fakes.instance.setOption.mock.calls[0][0]
    expect(option.color).toEqual(['#123456'])
    expect(option.textStyle).toEqual({ color: '#654321' })
  })

  it('still draws where ResizeObserver does not exist', () => {
    vi.stubGlobal('ResizeObserver', undefined)
    const view = render(<EChart option={OPTION} description="SENTETIK">{null}</EChart>)
    expect(fakes.instance.setOption).toHaveBeenCalledTimes(1)
    view.unmount()
    expect(fakes.instance.dispose).toHaveBeenCalledTimes(1)
  })

  it('paints axis labels and lines with the theme\u2019s secondary text and border tokens, keeping an axis\u2019 own settings', () => {
    document.documentElement.style.setProperty('--goy-ds-color-text-secondary', '#222222')
    document.documentElement.style.setProperty('--goy-ds-color-border', '#333333')
    render(<EChart option={{ ...OPTION, xAxis: { type: 'value', axisLabel: { fontSize: 11 } } }} description="SENTETIK">{null}</EChart>)
    const option = fakes.instance.setOption.mock.calls[0][0]
    expect(option.xAxis.axisLabel).toEqual({ color: '#222222', fontSize: 11 })
    expect(option.yAxis.axisLine).toEqual({ lineStyle: { color: '#333333' } })
    expect(option.yAxis.data).toEqual(['SENTETIK-a'])
  })

  it('keeps the theme line colour when an axis sets other line fields, and the axis\u2019 own colour when it names one', () => {
    document.documentElement.style.setProperty('--goy-ds-color-border', '#333333')
    render(<EChart option={{ ...OPTION, xAxis: { type: 'value', splitLine: { lineStyle: { type: 'dashed' } }, axisLine: { lineStyle: { color: '#999999' } } } }}
      description="SENTETIK">{null}</EChart>)
    const option = fakes.instance.setOption.mock.calls[0][0]
    expect(option.xAxis.splitLine).toEqual({ lineStyle: { color: '#333333', type: 'dashed' } })
    expect(option.xAxis.axisLine).toEqual({ lineStyle: { color: '#999999' } })
  })
})
