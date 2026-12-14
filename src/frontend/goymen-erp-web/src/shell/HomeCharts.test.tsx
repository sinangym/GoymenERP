import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { ReactNode } from 'react'

const COMPANY = 'c0000000-0000-4000-8000-0000000000a1'
const TRY = 'e2000000-0000-4000-8000-0000000000a1'
const USD = 'e2000000-0000-4000-8000-0000000000a2'

const fakes = vi.hoisted(() => ({
  capabilities: new Set<string>(),
  report: vi.fn(),
  fetchWorkInbox: vi.fn(),
  fetchReportCatalog: vi.fn(),
  runReport: vi.fn(),
  risk: vi.fn(),
  candidates: vi.fn(),
}))

vi.mock('./shellContext', () => ({
  useShellState: () => ({
    activeContext: { companyId: 'c0000000-0000-4000-8000-0000000000a1', scopeMode: 'single', userId: 'SENTETIK-user' },
    routeEntryGeneration: 1, sessionEpoch: 1,
  }),
}))
vi.mock('./shellState', async (original) => ({
  ...await original<typeof import('./shellState')>(),
  contextKey: () => ({}),
  contextKeyString: () => 'SENTETIK-user:SENTETIK-company',
  capabilityFailClosed: () => false,
  hasCapability: (_state: unknown, capability: string) => fakes.capabilities.has(capability),
}))
vi.mock('./useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({}), report: fakes.report }) }))
vi.mock('../work/workInboxApi', () => ({ fetchWorkInbox: fakes.fetchWorkInbox }))
vi.mock('../reporting/reportingApi', () => ({ fetchReportCatalog: fakes.fetchReportCatalog, runReport: fakes.runReport }))
vi.mock('../finance/httpPort', async (original) => ({
  ...await original<typeof import('../finance/httpPort')>(),
  createHttpFinancePort: () => ({ customerInstrumentRisk: fakes.risk, bankAccountCurrencyCandidates: fakes.candidates }),
}))
// The chart picture is the wrapper's business (EChart.test.tsx); here the option it is given and its text equivalent.
vi.mock('../ui/charts/EChart', () => ({
  EChart: ({ option, description, testId, children }: { option: unknown; description: string; testId?: string; children: ReactNode }) =>
    <figure data-testid={testId} data-option={JSON.stringify(option)} data-description={description}>{children}</figure>,
}))

import { HomeCharts } from './HomeCharts'
import { HOME_CHARTS_TEXT as T } from './homeChartsText'
import { AGING_BUCKETS, countInbox } from './homeChartsData'
import { WORK_INBOX_CAPABILITIES } from '../work/workInboxKinds'
import { inboxKindText } from '../work/workInboxText'
import { FINANCE_CAPABILITY } from '../finance/capabilities'
import { RISK_BUCKETS } from '../finance/customerInstrumentContract'
import { RISK_LABEL, RISK_UNCAPPED_NOTE } from '../finance/customerInstrumentText'
import { istanbulToday } from '../sales/orderDraftForm'
import type { WorkInbox, WorkInboxItem, WorkInboxSource } from '../work/workInboxContract'

let client: QueryClient
beforeEach(() => {
  client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  fakes.capabilities.clear()
  fakes.fetchReportCatalog.mockResolvedValue({ type: 'ok-single', data: { companyId: COMPANY, reports: [], canBuildAuditorPackage: false } })
})
afterEach(() => { cleanup(); client.clear(); vi.clearAllMocks() })

const renderHome = () => render(<QueryClientProvider client={client}><MemoryRouter><HomeCharts /></MemoryRouter></QueryClientProvider>)
/** The shared StateBlock state a card shows (its distinct texts are StateBlock's own tests). */
async function expectState(testId: string, state: string) {
  const card = await screen.findByTestId(testId)
  await waitFor(() => expect(card.querySelector('[data-state]')?.getAttribute('data-state')).toBe(state))
  return card
}
const optionOf = (testId: string) => JSON.parse(screen.getByTestId(testId).getAttribute('data-option')!) as {
  yAxis: { data: string[] }; series: { name: string; data: number[]; stack?: string }[]
  xAxis: { minInterval?: number }; legend?: unknown
}

// ---- Work inbox fixtures -------------------------------------------------------------------------------------------

const KIND_A = 'purchasing.order.v1'
const KIND_B = 'purchasing.goods-receipt-batch.v1'
let next = 0
function item(kind: string, due: 'overdue' | 'on-time' | 'undefined'): WorkInboxItem {
  next++
  const duration = due === 'undefined'
    ? { class: 'Hours', state: 'Undefined', limit: null, dueAtUtc: null, isOverdue: null, policyVersion: null, holidayCalendar: null }
    : { class: 'Hours', state: 'Defined', limit: 24, dueAtUtc: '2026-12-12T09:00:00Z', isOverdue: due === 'overdue', policyVersion: 'SENTETIK-1', holidayCalendar: null }
  return { module: 'purchasing', kind, itemId: `aaaaaaaa-0000-4000-8000-${String(next).padStart(12, '0')}`, documentLabel: `SENTETIK-${next}`,
    link: `/onaylarim/${kind}/x`, waitingSinceUtc: '2026-12-10T09:00:00Z', awaitingPermission: 'purchasing.orders.approve',
    duration, ruleVersion: `work.approval-rule:${kind}:0`, explanation: { rules: [], references: [] } } as WorkInboxItem
}
const source = (kind: string, state: 'Ready' | 'Unavailable', hasMore = false) => ({ module: 'purchasing', kind, awaitingPermission: 'purchasing.orders.approve',
  durationClass: 'Hours', ruleVersion: `work.approval-rule:${kind}:0`, state, hasMore }) as WorkInboxSource
const inbox = (items: WorkInboxItem[], sources: WorkInboxSource[]): WorkInbox =>
  ({ companyId: COMPANY, view: 'awaiting-my-decision', generatedAtUtc: '2026-12-12T09:00:00Z', items, sources })

// ---- Report fixtures -----------------------------------------------------------------------------------------------

const AGING_COLUMNS = ['currencyId', 'notDue', 'dueToday', 'overdue1To30', 'overdue31To60', 'overdue61To90', 'overdue90Plus', 'dueUnknown', 'total', 'itemCount',
  'dishonouredAmount']
const AGING_REPORT = { id: 'receivable-aging-summary', ownerModule: 'finance', canExport: false,
  parameters: [{ id: 'asOf', kind: 'date', required: true, choices: [], minimum: null, maximum: null }],
  columns: AGING_COLUMNS.map((id) => ({ id, kind: id === 'currencyId' ? 'identifier' : 'number' })) }
const withAgingReport = () => fakes.fetchReportCatalog.mockResolvedValue({ type: 'ok-single',
  data: { companyId: COMPANY, reports: [AGING_REPORT], canBuildAuditorPackage: false } })
const agingTable = (rows: (string | null)[][], hasMore = false) => ({ type: 'ok-single', data: { companyId: COMPANY, reportId: AGING_REPORT.id,
  parameters: { asOf: istanbulToday() }, columns: AGING_COLUMNS, rows, page: 1, pageSize: 500, hasMore,
  summary: [{ id: 'currencies', value: String(rows.length) }], sourceStatuses: [], generatedAtUtc: '2026-12-12T09:00:00Z' } })

// ---- Risk fixtures -------------------------------------------------------------------------------------------------

function figures(currencyId: string, counts: Partial<Record<string, [number, string]>>, redacted = false) {
  return Object.fromEntries(RISK_BUCKETS.map((name) => {
    const [count, amount] = counts[name] ?? [0, '0']
    return [name, { count, amount: redacted && count > 0 ? { disclosure: 'Redacted', money: null } : { disclosure: 'Visible', money: { amount, currencyId } } }]
  }))
}
const riskBody = (totals: unknown[]) => ({ kind: 'body', body: { outcome: 'Found', resource: { companyId: COMPANY, asOf: istanbulToday(),
  partyId: null, companyAccountId: null, customers: [], totals, uncappedDishonoured: false } } })

describe('Home charts', () => {
  it('draws nothing at all for an actor without any of the three reads, and never asks the inbox or the risk', async () => {
    renderHome()
    await waitFor(() => expect(fakes.fetchReportCatalog).toHaveBeenCalledTimes(1))
    expect(screen.queryByTestId('home-charts')).toBeNull()
    expect(fakes.fetchWorkInbox).not.toHaveBeenCalled()
    expect(fakes.runReport).not.toHaveBeenCalled()
    expect(fakes.risk).not.toHaveBeenCalled()
  })

  describe('pending approvals', () => {
    beforeEach(() => { fakes.capabilities.add(WORK_INBOX_CAPABILITIES[0]) })

    it('counts the received items per kind into overdue, not overdue and undefined, stacked, with a table of the same counts', async () => {
      fakes.fetchWorkInbox.mockResolvedValue({ type: 'ok-single', data: inbox([
        item(KIND_A, 'overdue'), item(KIND_A, 'overdue'), item(KIND_A, 'on-time'), item(KIND_B, 'undefined'), item(KIND_B, 'on-time'),
      ], [source(KIND_A, 'Ready'), source(KIND_B, 'Ready')]) })
      renderHome()
      const chart = await screen.findByTestId('home-chart-approvals-chart')
      const option = optionOf('home-chart-approvals-chart')
      expect(option.yAxis.data).toEqual([inboxKindText(KIND_A), inboxKindText(KIND_B)])
      expect(option.series.map((series) => [series.name, series.data, series.stack])).toEqual([
        [T.approvals.overdue, [2, 0], 'total'], [T.approvals.notOverdue, [1, 1], 'total'], [T.approvals.unknown, [0, 1], 'total']])
      expect(option.xAxis.minInterval).toBe(1)
      expect(option.legend).toEqual({ type: 'scroll', bottom: 0 })
      const table = within(chart).getByRole('table', { name: T.approvals.tableCaption })
      expect(within(table).getAllByRole('row')[1].textContent).toBe(`${inboxKindText(KIND_A)}210`)
      expect(chart.getAttribute('data-description')).toBe(T.approvals.description(5, 2))
      expect(screen.queryByTestId('home-chart-approvals-partial')).toBeNull()
    })

    it('says which kinds were cut by the server and which could not be read instead of showing the list as whole', async () => {
      fakes.fetchWorkInbox.mockResolvedValue({ type: 'ok-single', data: inbox([item(KIND_A, 'overdue')],
        [source(KIND_A, 'Ready', true), source(KIND_B, 'Unavailable')]) })
      renderHome()
      expect((await screen.findByTestId('home-chart-approvals-partial')).textContent).toBe(T.approvals.partial(50, [inboxKindText(KIND_A)]))
      expect(screen.getByTestId('home-chart-approvals-unavailable').textContent).toBe(T.approvals.unavailable([inboxKindText(KIND_B)]))
    })

    it('shows "Kayıt yok" for an empty inbox, the loading state first, and hides the card on a 403', async () => {
      let resolve: (value: unknown) => void = () => {}
      fakes.fetchWorkInbox.mockReturnValue(new Promise((done) => { resolve = done }))
      renderHome()
      await expectState('home-chart-approvals', 'initial-loading')
      resolve({ type: 'ok-single', data: inbox([], [source(KIND_A, 'Ready')]) })
      await expectState('home-chart-approvals', 'empty-no-data')
      expect(screen.queryByTestId('home-chart-approvals-chart')).toBeNull()

      cleanup(); client.clear()
      fakes.fetchWorkInbox.mockResolvedValue({ type: 'http', status: 403, body: null })
      renderHome()
      await waitFor(() => expect(fakes.report).toHaveBeenCalledWith(403, {}))
      expect(screen.queryByTestId('home-chart-approvals')).toBeNull()
    })

    it.each([
      [{ type: 'http', status: 503, body: null }, 'service-unavailable'],
      [{ type: 'network-error' }, 'network-error'],
      [{ type: 'malformed' }, 'malformed-response'],
    ])('shows the shared state for %o with a retry', async (outcome, state) => {
      fakes.fetchWorkInbox.mockResolvedValue(outcome)
      renderHome()
      const card = await expectState('home-chart-approvals', state)
      expect(within(card).getByRole('button')).toBeTruthy()
    })

    it('counts records only (a pure helper with no money field)', () => {
      expect(countInbox(inbox([item(KIND_B, 'undefined')], []))).toEqual([{ kind: KIND_B, overdue: 0, notOverdue: 0, unknown: 1 }])
    })
  })

  describe('customer receivable aging', () => {
    it('is drawn only when the server catalogue lists the report and runs it as of today for one currency at a time', async () => {
      withAgingReport()
      // The total is the server's text; the screen prints it as given (deliberately not the sum of the shown buckets).
      fakes.runReport.mockResolvedValue(agingTable([
        [TRY, '100.5', '10', '3', '60', '30', '5', '1', '999.25', '8', '40'],
        [USD, '0', '0', '0', '7', '0', '0', '0', '7', '1', '0'],
      ]))
      renderHome()
      const chart = await screen.findByTestId('home-chart-aging-chart')
      expect(fakes.runReport).toHaveBeenCalledWith(COMPANY, 'receivable-aging-summary', AGING_REPORT.columns, { asOf: istanbulToday() }, 1, 500,
        expect.anything())
      expect(optionOf('home-chart-aging-chart').yAxis.data).toHaveLength(1)
      expect(optionOf('home-chart-aging-chart').series.map((series) => series.name)).toEqual(AGING_BUCKETS.map((name) => T.aging.buckets[name]))
      expect(optionOf('home-chart-aging-chart').series.map((series) => [series.data, series.stack])).toEqual([
        [[100.5], 'total'], [[10], 'total'], [[3], 'total'], [[60], 'total'], [[30], 'total'], [[5], 'total'], [[1], 'total']])
      const rows = within(chart).getAllByRole('row')
      expect(rows).toHaveLength(3)
      expect(rows[1].querySelector('[data-total]')?.textContent).toBe('999,25')
      expect(rows[2].querySelector('[data-total]')?.textContent).toBe('7')
      // YOL-D115: the dishonoured part is the server's figure, shown apart (it is already inside the buckets).
      expect(rows[1].querySelector('[data-dishonoured]')?.textContent).toBe('40')
      // The total and its dishonoured part are visible on the card, as the server's text (the table is for screen readers).
      const totalLine = screen.getByTestId('home-chart-aging-total').textContent ?? ''
      expect(totalLine).toContain('999,25')
      expect(totalLine).toContain(': 40.')
      // Another currency replaces the bars; it is never added to the first.
      await userEvent.setup().selectOptions(screen.getByLabelText(T.currency), USD)
      expect(optionOf('home-chart-aging-chart').series.map((series) => series.data)).toEqual([[0], [0], [0], [7], [0], [0], [0]])
      expect(screen.getByText(T.aging.asOf(istanbulToday()))).toBeTruthy()
    })

    it('is not drawn for an actor whose catalogue does not list it, and is hidden on a 403 run', async () => {
      renderHome()
      await waitFor(() => expect(fakes.fetchReportCatalog).toHaveBeenCalled())
      expect(screen.queryByTestId('home-chart-aging')).toBeNull()
      cleanup(); client.clear()
      withAgingReport()
      fakes.runReport.mockResolvedValue({ type: 'http', status: 403, body: null })
      renderHome()
      await waitFor(() => expect(fakes.runReport).toHaveBeenCalled())
      await waitFor(() => expect(screen.queryByTestId('home-chart-aging')).toBeNull())
    })

    it('says a full source window plainly, shows the 503 state otherwise and "Kayıt yok" for no open receivable', async () => {
      withAgingReport()
      fakes.runReport.mockResolvedValue({ type: 'http', status: 503, body: { code: 'reporting_source_window_full' } })
      renderHome()
      expect((await screen.findByTestId('home-chart-aging-window-full')).textContent).toBe(T.aging.windowFull)
      expect(screen.queryByTestId('home-chart-aging-chart')).toBeNull()
      cleanup(); client.clear()
      fakes.runReport.mockResolvedValue({ type: 'http', status: 503, body: { code: 'reporting_source_unavailable' } })
      renderHome()
      await expectState('home-chart-aging', 'service-unavailable')
      cleanup(); client.clear()
      fakes.runReport.mockResolvedValue(agingTable([]))
      renderHome()
      await expectState('home-chart-aging', 'empty-no-data')
      // A table without one of the card's columns is a malformed answer: no chart is drawn from blanks.
      cleanup(); client.clear()
      const table = agingTable([[TRY, '1', '0', '0', '0', '0', '0', '0', '1', '1', '0']])
      fakes.runReport.mockResolvedValue({ ...table, data: { ...table.data, columns: AGING_COLUMNS.filter((name) => name !== 'dishonouredAmount') } })
      renderHome()
      await expectState('home-chart-aging', 'malformed-response')
      expect(screen.queryByTestId('home-chart-aging-chart')).toBeNull()
    })
  })

  describe('customer cheque / note risk', () => {
    beforeEach(() => { fakes.capabilities.add(FINANCE_CAPABILITY.customerInstrumentsList) })

    it('draws the server totals of one currency by amount, prints the open exposure apart and keeps currencies separate', async () => {
      fakes.risk.mockResolvedValue(riskBody([
        { currencyId: TRY, figures: figures(TRY, { inPortfolioNotDue: [2, '1500.50'], dishonoured: [1, '200'], openExposure: [3, '1700.50'] }) },
        { currencyId: USD, figures: figures(USD, { atBankForCollection: [1, '40'], openExposure: [1, '40'] }) },
      ]))
      renderHome()
      const chart = await screen.findByTestId('home-chart-risk-chart')
      expect(fakes.risk.mock.calls[0][1]).toEqual({ asOf: istanbulToday(), partyId: null, companyAccountId: null })
      const option = optionOf('home-chart-risk-chart')
      expect(option.yAxis.data).toEqual(RISK_BUCKETS.filter((name) => name !== 'openExposure').map((name) => RISK_LABEL[name]))
      expect(option.series[0].data).toEqual([1500.5, 0, 0, 200, 0, 0, 0, 0])
      expect(screen.getByTestId('home-chart-risk-exposure').textContent).toBe(T.risk.exposure(3, '1.700,50'))
      expect(within(chart).getAllByRole('row')).toHaveLength(RISK_BUCKETS.length + 1)
      await userEvent.setup().selectOptions(screen.getByLabelText(T.currency), USD)
      expect(optionOf('home-chart-risk-chart').series[0].data).toEqual([0, 0, 40, 0, 0, 0, 0, 0])
      expect(screen.getByTestId('home-chart-risk-exposure').textContent).toBe(T.risk.exposure(1, '40'))
    })

    it('notes the uncapped live dishonoured cheques only when the server flags them (SINAN-CEVAP 7699654748)', async () => {
      const flagged = riskBody([{ currencyId: TRY, figures: figures(TRY, { dishonoured: [1, '200'], openExposure: [1, '200'] }) }])
      ;(flagged.body.resource as Record<string, unknown>).uncappedDishonoured = true
      fakes.risk.mockResolvedValue(flagged)
      renderHome()
      expect((await screen.findByTestId('home-chart-risk-uncapped-note')).textContent).toBe(RISK_UNCAPPED_NOTE)
      cleanup(); client.clear()
      fakes.risk.mockResolvedValue(riskBody([{ currencyId: TRY, figures: figures(TRY, { dishonoured: [1, '200'], openExposure: [1, '200'] }) }]))
      renderHome()
      await screen.findByTestId('home-chart-risk-chart')
      expect(screen.queryByTestId('home-chart-risk-uncapped-note')).toBeNull()
    })

    it('draws counts when an amount is not disclosed, and is hidden when the server denies the read', async () => {
      fakes.risk.mockResolvedValue(riskBody([{ currencyId: TRY, figures: figures(TRY, { inPortfolioOverdue: [4, '10'], openExposure: [4, '10'] }, true) }]))
      renderHome()
      expect((await screen.findByTestId('home-chart-risk-counts-only')).textContent).toBe(T.risk.countsOnly)
      expect(optionOf('home-chart-risk-chart').series[0].data).toEqual([0, 4, 0, 0, 0, 0, 0, 0])
      cleanup(); client.clear()
      fakes.risk.mockResolvedValue({ kind: 'body', body: { outcome: 'Denied', resource: null } })
      renderHome()
      await waitFor(() => expect(fakes.risk).toHaveBeenCalledTimes(2))
      await waitFor(() => expect(screen.queryByTestId('home-chart-risk')).toBeNull())
    })

    it('shows "Kayıt yok" without totals, the 503 state for an unavailable owner and the unreadable state for a malformed body', async () => {
      fakes.risk.mockResolvedValue(riskBody([]))
      renderHome()
      await expectState('home-chart-risk', 'empty-no-data')
      cleanup(); client.clear()
      fakes.risk.mockResolvedValue({ kind: 'body', body: { outcome: 'Unavailable', resource: null } })
      renderHome()
      await expectState('home-chart-risk', 'service-unavailable')
      cleanup(); client.clear()
      fakes.risk.mockResolvedValue({ kind: 'body', body: { outcome: 'Found', resource: { companyId: COMPANY } } })
      renderHome()
      await expectState('home-chart-risk', 'malformed-response')
    })
  })

  it('lays the cards out in one column on a phone and side by side from the shell breakpoint (no card under 20rem), keeping the touch-size rules', () => {
    const fs = (globalThis as unknown as { process: { getBuiltinModule: (name: string) => unknown } }).process
      .getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
    const css = fs.readFileSync('src/shell/ShellHome.module.css', 'utf8')
    expect(css).toMatch(/@media \(max-width: 767px\) \{\s*\.page a \{\s*display: inline-flex;/)
    expect(css).toMatch(/\.chartGrid \{[^}]*grid-template-columns: minmax\(0, 1fr\);/)
    expect(css).toMatch(/\.charts select \{\s*min-height: 44px;/)
    expect(css).toMatch(/@media \(min-width: 768px\) \{\s*\.chartGrid \{\s*grid-template-columns: repeat\(auto-fit, minmax\(min\(100%, 20rem\), 1fr\)\);/)
  })
})
