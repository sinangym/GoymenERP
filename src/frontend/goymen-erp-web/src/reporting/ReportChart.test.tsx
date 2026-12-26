import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import type { ReactNode } from 'react'

// The chart picture is the wrapper's business (EChart.test.tsx); here the option it is given and its text equivalent.
vi.mock('../ui/charts/EChart', () => ({
  EChart: ({ option, description, testId, children }: { option: unknown; description: string; testId?: string; children: ReactNode }) =>
    <figure data-testid={testId} data-option={JSON.stringify(option)} data-description={description}>{children}</figure>,
}))

import { ChartPicker, ReportChartFigure, ReportChartPanel, type ReportChartSpec } from './ReportChart'
import { requiredSummary, summaryDecimal } from './reportChartData'
import type { ReportTable } from './reportingContract'
import type { ViewOutcome } from '../shell/uiState'
import { REPORTING_TEXT as T } from './reportingText'

afterEach(() => { cleanup(); vi.restoreAllMocks() })

const COMPANY = 'c0000000-0000-4000-8000-0000000000a1'
const table = (patch: Partial<ReportTable> = {}): ReportTable => ({
  companyId: COMPANY, reportId: 'synthetic', parameters: {}, columns: ['code'], rows: [['SENTETIK-1']], page: 1, pageSize: 50, hasMore: false,
  summary: [{ id: 'lines', value: '7' }, { id: 'kg', value: '12.5' }], sourceStatuses: [], generatedAtUtc: '2026-12-22T09:00:00Z', ...patch,
})
const ok = (data: ReportTable): ViewOutcome<ReportTable> => ({ type: 'ok-single', data })
const spec: ReportChartSpec = {
  readable: (data) => requiredSummary(data, ['lines', 'kg']) !== null,
  Body: ({ table: data }) => <p data-testid="synthetic-body">{summaryDecimal(data, 'kg')}</p>,
}

function mount(outcome: ViewOutcome<ReportTable> | undefined, problem: string | null = null, onRetry = vi.fn()) {
  render(<ReportChartPanel title="SENTETIK rapor" outcome={outcome} problem={problem} onRetry={onRetry} spec={spec} />)
  return onRetry
}

async function openChart() {
  const user = userEvent.setup()
  const button = screen.getByRole('button', { name: T.charts.show })
  expect(button.getAttribute('aria-expanded')).toBe('false')
  // Keyboard reachable: Tab focuses the toggle, Enter opens it.
  await user.tab()
  expect(document.activeElement).toBe(button)
  await user.keyboard('{Enter}')
  expect(screen.getByRole('button', { name: T.charts.hide }).getAttribute('aria-expanded')).toBe('true')
  return screen.getByTestId('report-chart-panel')
}

describe('report chart panel (AG-032)', () => {
  it('has a heading, stays closed until asked and then draws the body from the same answer', async () => {
    mount(ok(table()))
    expect(screen.getByRole('heading', { level: 2, name: T.charts.heading('SENTETIK rapor') })).toBeTruthy()
    expect(screen.queryByTestId('report-chart-panel')).toBeNull()
    const panel = await openChart()
    expect(within(panel).getByTestId('synthetic-body').textContent).toBe('12.5')
    expect(within(panel).getByText(T.charts.source)).toBeTruthy()
    const button = screen.getByRole('button', { name: T.charts.hide })
    expect(button.getAttribute('aria-controls')).toBe(panel.id)
  })

  it.each([
    ['loading', undefined, 'initial-loading'],
    ['401', { type: 'http', status: 401 }, 'unauthenticated'],
    ['403', { type: 'http', status: 403 }, 'forbidden'],
    ['404', { type: 'http', status: 404 }, 'not-found'],
    ['503', { type: 'http', status: 503 }, 'service-unavailable'],
    ['offline', { type: 'offline' }, 'offline'],
    ['malformed', { type: 'malformed' }, 'malformed-response'],
  ] as const)('shows the table state for %s and draws nothing', async (_name, outcome, kind) => {
    mount(outcome as ViewOutcome<ReportTable> | undefined)
    const panel = await openChart()
    expect(panel.querySelector('[data-state]')?.getAttribute('data-state')).toBe(kind)
    expect(within(panel).queryByTestId('synthetic-body')).toBeNull()
  })

  it('retries the same report query on a 503', async () => {
    const retry = mount({ type: 'http', status: 503 })
    const panel = await openChart()
    await userEvent.setup().click(within(panel).getByRole('button', { name: 'Tekrar dene' }))
    expect(retry).toHaveBeenCalledOnce()
  })

  it('shows the empty result as the table does (filter empty) and draws nothing', async () => {
    mount(ok(table({ rows: [] })))
    const panel = await openChart()
    expect(panel.querySelector('[data-state]')?.getAttribute('data-state')).toBe('empty-filtered')
    expect(within(panel).queryByTestId('synthetic-body')).toBeNull()
  })

  it('names the table refusal in words without a second alert', async () => {
    mount({ type: 'http', status: 503, body: { code: 'synthetic' } }, 'SENTETIK ret')
    const panel = await openChart()
    expect(panel.textContent).toContain('SENTETIK ret')
    expect(panel.textContent).toContain(T.charts.notDrawn)
    expect(within(panel).queryByRole('alert')).toBeNull()
  })

  it.each([
    ['a missing figure', [{ id: 'lines', value: '7' }]],
    ['a figure that is not a decimal', [{ id: 'lines', value: '7' }, { id: 'kg', value: 'SENTETIK' }]],
    ['a figure listed twice', [{ id: 'lines', value: '7' }, { id: 'kg', value: '1' }, { id: 'kg', value: '2' }]],
  ])('never draws from %s (malformed)', async (_name, summary) => {
    mount(ok(table({ summary })))
    const panel = await openChart()
    expect(panel.querySelector('[data-state]')?.getAttribute('data-state')).toBe('malformed-response')
    expect(within(panel).queryByTestId('synthetic-body')).toBeNull()
  })
})

describe('report chart figure and picker', () => {
  it('renders the option with a description and a table of the drawn numbers', () => {
    render(<ReportChartFigure testId="synthetic-chart" option={{ series: [] }} description="SENTETIK açıklama" caption="SENTETIK tablo"
      headers={['Gösterge', 'Değer']} rows={[{ key: 'a', label: 'SENTETIK A', cells: ['12.5'] }]} />)
    const figure = screen.getByTestId('synthetic-chart')
    expect(figure.getAttribute('data-description')).toBe('SENTETIK açıklama')
    const caption = within(figure).getByRole('table', { name: 'SENTETIK tablo' })
    expect(within(caption).getByRole('rowheader', { name: 'SENTETIK A' })).toBeTruthy()
    expect(within(caption).getByRole('cell', { name: '12.5' })).toBeTruthy()
  })

  it('offers a choice only when there is more than one figure to choose', async () => {
    const onChange = vi.fn()
    const view = render(<ChartPicker label="Birim" choices={[{ value: 'kg', text: 'kg' }]} value="kg" onChange={onChange} />)
    expect(screen.queryByRole('combobox')).toBeNull()
    view.rerender(<ChartPicker label="Birim" choices={[{ value: 'kg', text: 'kg' }, { value: 'adet', text: 'adet' }]} value="kg" onChange={onChange} />)
    await userEvent.setup().selectOptions(screen.getByRole('combobox', { name: 'Birim' }), 'adet')
    expect(onChange).toHaveBeenCalledWith('adet')
  })
})

describe('summary helpers', () => {
  it('reads the server text unchanged and fails closed on a missing, malformed or repeated item', () => {
    const data = table({ summary: [{ id: 'a', value: '1.50' }, { id: 'b', value: 'x' }, { id: 'c', value: '1' }, { id: 'c', value: '1' }] })
    expect(summaryDecimal(data, 'a')).toBe('1.50')
    expect(summaryDecimal(data, 'b')).toBeNull()
    expect(summaryDecimal(data, 'c')).toBeNull()
    expect(summaryDecimal(data, 'z')).toBeUndefined()
    expect(requiredSummary(data, ['a'])).toEqual({ a: '1.50' })
    expect(requiredSummary(data, ['a', 'z'])).toBeNull()
  })
})
