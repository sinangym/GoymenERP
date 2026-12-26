/**
 * AG-032 (Q-05, 22 Dec 2026): report charts on the real report page (the real shell around the reporting routes, `fetch`
 * stubbed with SENTETIK fixtures). For the same answer, every number the chart draws equals the server value the page prints
 * (summary or row); the chart shows the table's state otherwise. Not evidence of the real API.
 */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import type { ReactNode } from 'react'

// The chart picture is the wrapper's business (EChart.test.tsx); here the option it is given and its text equivalent.
vi.mock('../ui/charts/EChart', () => ({
  EChart: ({ option, description, testId, children }: { option: unknown; description: string; testId?: string; children: ReactNode }) =>
    <figure data-testid={testId} data-option={JSON.stringify(option)} data-description={description}>{children}</figure>,
}))

import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A, installFetch, json } from '../settings/testHarness'
import { reportingRoutes } from './reportingRoutes'
import { REPORTING_TEXT as T } from './reportingText'

afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks() })

function mount(path: string) {
  const router = createMemoryRouter([{ path: '/', element: <AppShell />, children: reportingRoutes }], { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(<ShellProvider queryClient={queryClient}><RouterProvider router={router} /></ShellProvider>)
}

const catalog = (reports: unknown[]) => ({ companyId: COMPANY_A, reports, canBuildAuditorPackage: false })
const noViews = (reportId: string) => ({ companyId: COMPANY_A, reportId, items: [] })
const problem = (status: number, code: string) => new Response(JSON.stringify({ status, code }), { status, headers: { 'Content-Type': 'application/problem+json' } })

interface DrawnSeries { readonly name: string; readonly data: readonly (number | null)[] }
interface DrawnOption { readonly yAxis: { readonly data: readonly string[] }; readonly series: readonly DrawnSeries[] }
const drawn = (figure: HTMLElement) => JSON.parse(figure.getAttribute('data-option') ?? '{}') as DrawnOption

/** The value the page's summary list prints for a label (the table's own summary, outside the chart). */
function pageSummary(label: string): string {
  const term = screen.getAllByText(label, { selector: 'dt' })
  expect(term).toHaveLength(1)
  return term[0].nextElementSibling?.textContent ?? ''
}

async function runAndOpen(path: string, title: string) {
  mount(path)
  const user = userEvent.setup()
  await screen.findByRole('heading', { level: 1, name: title })
  await user.click(screen.getByRole('button', { name: T.run }))
  await user.click(await screen.findByRole('button', { name: T.charts.show }))
  return screen.getByTestId('report-chart-panel')
}

// ---- AG-036: shipments ----------------------------------------------------------------------------------------------

const SHIPMENT_IDS = ['orderNumber', 'orderId', 'orderDate', 'requestedDeliveryDate', 'partyCode', 'partyName', 'partyId', 'companyAccountId', 'lineNumber',
  'salesOrderLineId', 'productCode', 'productName', 'productId', 'unitCode', 'orderedQuantity', 'shippedQuantity', 'remainingQuantity', 'readyQuantities',
  'readyAllocationCount', 'readyState', 'awaitingAcceptanceQuantity', 'completedWithinTolerance', 'measureState']
const SHIPMENT_KINDS: Record<string, string> = { orderNumber: 'text', orderId: 'identifier', orderDate: 'date', requestedDeliveryDate: 'date', partyCode: 'text',
  partyName: 'text', partyId: 'identifier', companyAccountId: 'identifier', salesOrderLineId: 'identifier', productCode: 'text', productName: 'text',
  productId: 'identifier', unitCode: 'text', readyQuantities: 'text', readyState: 'text', completedWithinTolerance: 'flag', measureState: 'text' }
const shipmentDefinition = { id: 'shipments', ownerModule: 'sales', canExport: false, parameters: [],
  columns: SHIPMENT_IDS.map((id) => ({ id, kind: SHIPMENT_KINDS[id] ?? 'number' })) }
const shipmentRow = (n: number) => [`SENTETIK-SS-${n}`, `57000000-0000-4000-8000-00000000050${n}`, '2026-12-01', null, 'CAR-SYN', 'SENTETIK Cari',
  '57000000-0000-4000-8000-000000000101', '57000000-0000-4000-8000-000000000201', '1', `57000000-0000-4000-8000-00000000060${n}`, 'SYN-PRD',
  'SENTETIK profil', '57000000-0000-4000-8000-000000000301', 'kg', '40', '10', '30', '125.5 kg', '1', 'Allocated', '0', 'false', 'Measured']
// The page holds 2 lines while the whole report has 31 (paged): the chart must draw the server's whole-report counts, not the page's rows.
const shipmentTable = {
  companyId: COMPANY_A, reportId: 'shipments', parameters: {}, columns: SHIPMENT_IDS, rows: [shipmentRow(1), shipmentRow(2)],
  page: 1, pageSize: 50, hasMore: true,
  summary: [
    { id: 'shipmentOrders', value: '17' }, { id: 'shipmentLines', value: '31' }, { id: 'unmeasuredLines', value: '4' }, { id: 'readyLines', value: '12' },
    { id: 'readyKgTotal', value: '9876.125' }, { id: 'readyUnreadableLines', value: '2' }, { id: 'pageRows', value: '2' },
  ],
  sourceStatuses: [], generatedAtUtc: '2026-12-22T09:00:00Z',
}

function shipments(answer: () => Response) {
  return installFetch({ capabilities: [], respond: (url) => {
    if (url.endsWith('/reporting/reports')) return json(catalog([shipmentDefinition]))
    if (url.includes('/reporting/saved-views?')) return json(noViews('shipments'))
    if (url.includes('/reporting/reports/shipments?')) return answer()
    return undefined
  } })
}

describe('AG-036 shipment report chart', () => {
  it('draws the server whole-report counts exactly as the page prints them, and prints the kg total as the server wrote it', async () => {
    const calls = shipments(() => json(shipmentTable))
    const panel = await runAndOpen('/raporlar/shipments', T.reports.shipments)
    const figure = within(panel).getByTestId('report-chart-shipments')
    const option = drawn(figure)
    const ids = ['shipmentOrders', 'shipmentLines', 'readyLines', 'readyUnreadableLines', 'unmeasuredLines']
    expect(option.yAxis.data).toEqual(ids.map((id) => T.summaryLabels[id]))
    expect(option.series).toHaveLength(1)
    // Chart = table: each bar is the number the page's summary prints for the same answer (never counted from the 2 page rows).
    expect(option.series[0].data).toEqual(ids.map((id) => Number(pageSummary(T.summaryLabels[id]))))
    expect(option.series[0].data).toEqual([17, 31, 12, 2, 4])
    // The text equivalent lists the same server texts.
    const rows = within(within(figure).getByRole('table')).getAllByRole('row').slice(1)
    expect(rows.map((row) => row.querySelector('td')?.textContent)).toEqual(ids.map((id) => pageSummary(T.summaryLabels[id])))
    // The kg total is the server's text, printed (not drawn beside counts, never added to other units).
    expect(within(panel).getByTestId('report-chart-shipments-ready-kg').textContent).toBe(T.charts.shipments.readyKg(pageSummary(T.summaryLabels.readyKgTotal)))
    expect(pageSummary(T.summaryLabels.readyKgTotal)).toBe('9876.125')
    // inceleme: the kg total includes sales allocations on the customer's goods; the label says so in both places.
    expect(T.summaryLabels.readyKgTotal).toBe('Hazır kg (müşteri malı dahil)')
    expect(T.charts.shipments.readyKg('1')).toMatch(/^Hazır kg \(müşteri malı dahil\): 1 kg\./)
    // Same read: one report request, no second fetch for the chart.
    expect(calls.filter((call) => call.url.includes('/reporting/reports/shipments?'))).toHaveLength(1)
  })

  it('shows the table refusal (503, named) and draws nothing', async () => {
    shipments(() => problem(503, 'reporting_source_too_many_lines'))
    const panel = await runAndOpen('/raporlar/shipments', T.reports.shipments)
    expect(panel.textContent).toContain(T.problems.reporting_source_too_many_lines)
    expect(within(panel).queryByRole('figure')).toBeNull()
    // Exactly one alert on the page: the table's.
    expect(screen.getAllByRole('alert')).toHaveLength(1)
  })

  it('shows the table 503 state without a code and draws nothing', async () => {
    shipments(() => new Response('', { status: 503 }))
    const panel = await runAndOpen('/raporlar/shipments', T.reports.shipments)
    expect(panel.querySelector('[data-state]')?.getAttribute('data-state')).toBe('service-unavailable')
    expect(within(panel).queryByRole('figure')).toBeNull()
  })

  it('leaves a 403 to the shell like the table does and draws nothing (the panel forbidden state: ReportChart.test.tsx)', async () => {
    shipments(() => problem(403, 'forbidden'))
    mount('/raporlar/shipments')
    const user = userEvent.setup()
    await screen.findByRole('heading', { level: 1, name: T.reports.shipments })
    await user.click(screen.getByRole('button', { name: T.run }))
    await screen.findAllByRole('alert')
    expect(screen.queryByRole('figure')).toBeNull()
    expect(screen.queryByTestId('report-chart-shipments')).toBeNull()
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('shows the empty result as the table does', async () => {
    shipments(() => json({ ...shipmentTable, rows: [], hasMore: false }))
    const panel = await runAndOpen('/raporlar/shipments', T.reports.shipments)
    expect(panel.querySelector('[data-state]')?.getAttribute('data-state')).toBe('empty-filtered')
    expect(within(panel).queryByRole('figure')).toBeNull()
  })

  it('never draws from an answer missing a counted figure', async () => {
    shipments(() => json({ ...shipmentTable, summary: shipmentTable.summary.filter((item) => item.id !== 'readyUnreadableLines') }))
    const panel = await runAndOpen('/raporlar/shipments', T.reports.shipments)
    expect(panel.querySelector('[data-state]')?.getAttribute('data-state')).toBe('malformed-response')
    expect(within(panel).queryByRole('figure')).toBeNull()
  })
})

// ---- AG-016: FX party balances ---------------------------------------------------------------------------------------

const TRY = '9e60dcf0-f4bd-5bca-b464-f9a2db98e31a'
const USD = '9c000000-0000-4000-8000-000000000102'
const BALANCE_IDS = ['partyCode', 'partyName', 'companyAccountId', 'partyId', 'currencyId', 'debitTotal', 'creditTotal', 'balance', 'balanceSide',
  'tryEquivalent', 'tryEquivalentSide', 'tryEquivalentState', 'tryRateDay', 'calculation']
const BALANCE_KINDS: Record<string, string> = { partyCode: 'text', partyName: 'text', companyAccountId: 'identifier', partyId: 'identifier',
  currencyId: 'identifier', balanceSide: 'text', tryEquivalentSide: 'text', tryEquivalentState: 'text', tryRateDay: 'date', calculation: 'text' }
const balanceDefinition = { id: 'party-balances', ownerModule: 'finance', canExport: false, parameters: [],
  columns: BALANCE_IDS.map((id) => ({ id, kind: BALANCE_KINDS[id] ?? 'number' })) }
const account = (n: number) => `55000000-0000-4000-8000-00000000010${n}`
const party = (n: number) => `53000000-0000-4000-8000-00000000010${n}`
const balanceRow = (n: number, currency: string | null, debit: string, credit: string, balance: string, side: string) => currency === null
  ? [`CAR-00000${n}`, `SENTETIK Cari ${n}`, account(n), party(n), null, null, null, null, null, null, null, null, null, 'TooManyFacts']
  : [`CAR-00000${n}`, `SENTETIK Cari ${n}`, account(n), party(n), currency, debit, credit, balance, side, null, null, 'Unavailable', '2026-12-19', 'Calculated']
const balanceTable = {
  companyId: COMPANY_A, reportId: 'party-balances', parameters: {}, columns: BALANCE_IDS,
  rows: [
    balanceRow(1, TRY, '250.50', '1000', '749.50', 'Credit'),
    balanceRow(1, USD, '100.005', '40', '60.005', 'Debit'),
    balanceRow(2, TRY, '300', '0', '300', 'Debit'),
    balanceRow(3, null, '', '', '', ''),
    balanceRow(4, TRY, '0', '0', '0', 'Zero'),
  ],
  page: 1, pageSize: 5, hasMore: true,
  summary: [{ id: 'accounts', value: '9' }, { id: 'accountsNotCalculated', value: '1' }, { id: 'pageRows', value: '5' }],
  sourceStatuses: [], generatedAtUtc: '2026-12-22T09:00:00Z',
}

function balances(answer: () => Response) {
  return installFetch({ capabilities: [], respond: (url) => {
    if (url.endsWith('/reporting/reports')) return json(catalog([balanceDefinition]))
    if (url.includes('/reporting/saved-views?')) return json(noViews('party-balances'))
    if (url.includes('/reporting/reports/party-balances?')) return answer()
    return undefined
  } })
}

/** The page table's balance and side cells of the rows in one currency, in the page's order. */
function pageBalances(currency: string) {
  const table = screen.getByRole('table', { name: `${T.reports['party-balances']} — ${T.page} 1` })
  const at = (id: string) => BALANCE_IDS.indexOf(id)
  return within(table).getAllByRole('row').slice(1).map((row) => [...row.querySelectorAll('td')].map((cell) => cell.textContent ?? ''))
    .filter((cells) => cells[at('currencyId')] === currency)
    .map((cells) => ({ balance: cells[at('balance')], side: cells[at('balanceSide')] }))
}

describe('AG-016 FX party balance chart', () => {
  it('draws each row of one currency one to one, equal to the page table, one chart per currency and no total', async () => {
    const calls = balances(() => json(balanceTable))
    const panel = await runAndOpen('/raporlar/party-balances', T.reports['party-balances'])
    const sides = T.cellValueLabels['party-balances'].balanceSide
    const check = (currency: string, expected: readonly number[]) => {
      const option = drawn(within(panel).getByTestId('report-chart-party-balances'))
      expect(option.series.map((series) => series.name)).toEqual([sides.Debit, sides.Credit, sides.Zero])
      const page = pageBalances(currency)
      // Each category (row) has its value in exactly its own side's series; every drawn value is that row's page cell.
      const perRow = page.map((_, index) => option.series.map((series) => series.data[index]))
      expect(perRow.map((values) => values.filter((value) => value !== null))).toEqual(page.map((row) => [Number(row.balance)]))
      expect(page.map((row, index) => option.series.find((series) => series.name === row.side)?.data[index])).toEqual(page.map((row) => Number(row.balance)))
      expect(perRow.map((values) => values.find((value) => value !== null))).toEqual(expected)
      // The text equivalent prints the same server texts.
      const rows = within(within(panel).getByRole('table')).getAllByRole('row').slice(1)
      expect(rows.map((row) => row.querySelector('td')?.textContent)).toEqual(page.map((row) => row.balance))
    }
    check(TRY, [749.5, 300, 0])
    // No total is drawn or printed: neither a sum of the TRY rows nor of all rows.
    expect(panel.textContent).not.toContain('1049.5')
    expect(within(panel).getByTestId('report-chart-party-balances-scope').textContent).toBe(T.charts.partyBalances.scope)
    // The list is paged (hasMore): the heading says this page only and names the server's whole-report account count.
    const pageNote = within(panel).getByTestId('report-chart-party-balances-page').textContent ?? ''
    expect(pageNote).toContain('yalnız bu sayfadaki 3 cari')
    expect(pageNote).toContain('raporda toplam 9 cari hesap var')
    expect(within(panel).getByRole('table').querySelector('caption')?.textContent).toBe(pageNote)
    // Another currency is its own chart (never on the TRY axis, never converted).
    await userEvent.setup().selectOptions(within(panel).getByRole('combobox', { name: T.charts.currency }), USD)
    check(USD, [60.005])
    expect(drawn(within(panel).getByTestId('report-chart-party-balances')).yAxis.data).toHaveLength(1)
    expect(calls.filter((call) => call.url.includes('/reporting/reports/party-balances?'))).toHaveLength(1)
  })

  it('an unpaged list says this page only without a whole-report count', async () => {
    balances(() => json({ ...balanceTable, hasMore: false }))
    const panel = await runAndOpen('/raporlar/party-balances', T.reports['party-balances'])
    const pageNote = within(panel).getByTestId('report-chart-party-balances-page').textContent ?? ''
    expect(pageNote).toContain('yalnız bu sayfadaki 3 cari')
    expect(pageNote).not.toContain('raporda toplam')
  })

  it('names a page without a calculated balance instead of drawing an empty chart', async () => {
    balances(() => json({ ...balanceTable, rows: [balanceRow(3, null, '', '', '', '')] }))
    const panel = await runAndOpen('/raporlar/party-balances', T.reports['party-balances'])
    expect(within(panel).getByTestId('report-chart-party-balances-none').textContent).toBe(T.charts.partyBalances.none)
    expect(within(panel).queryByRole('figure')).toBeNull()
  })

  it('never draws a row whose side the chart cannot read (malformed), while the table still shows the server text', async () => {
    balances(() => json({ ...balanceTable, rows: [balanceRow(1, TRY, '1', '0', '1', 'SENTETIK')] }))
    const panel = await runAndOpen('/raporlar/party-balances', T.reports['party-balances'])
    expect(panel.querySelector('[data-state]')?.getAttribute('data-state')).toBe('malformed-response')
    expect(within(panel).queryByRole('figure')).toBeNull()
  })

  it('shows the named refusal of the table and draws nothing', async () => {
    balances(() => problem(503, 'reporting_source_too_many_accounts'))
    const panel = await runAndOpen('/raporlar/party-balances', T.reports['party-balances'])
    expect(panel.textContent).toContain(T.problems.reporting_source_too_many_accounts)
    expect(within(panel).queryByRole('figure')).toBeNull()
  })
})

// ---- AG-038: ready stock -----------------------------------------------------------------------------------------------

const READY_IDS = ['rowKind', 'labelCode', 'labelId', 'productId', 'locationId', 'allocated', 'physicalKg', 'allocatedKg', 'availableKg', 'blockedKg',
  'pieceState', 'physicalPieces', 'allocatedPieces', 'availablePieces', 'blockedPieces', 'unitCode', 'physicalQuantity', 'allocatedQuantity',
  'availableQuantity', 'blockedQuantity', 'demandKind', 'salesOrderId', 'salesOrderLineId', 'allocationId',
  'ownership', 'ownerKind', 'ownerId', 'ownerCode', 'ownerName', 'availableState']
const READY_KINDS: Record<string, string> = { labelId: 'identifier', productId: 'identifier', locationId: 'identifier', allocated: 'flag',
  salesOrderId: 'identifier', salesOrderLineId: 'identifier', allocationId: 'identifier', rowKind: 'text', labelCode: 'text', pieceState: 'text',
  demandKind: 'text', unitCode: 'text', ownership: 'text', ownerKind: 'text', ownerId: 'identifier', ownerCode: 'text', ownerName: 'text', availableState: 'text' }
const readyDefinition = { id: 'ready-stock', ownerModule: 'inventory', canExport: false, parameters: [],
  columns: READY_IDS.map((id) => ({ id, kind: READY_KINDS[id] ?? 'number' })) }
const PRODUCT = '56000000-0000-4000-8000-000000000201'
const LOCATION = '56000000-0000-4000-8000-000000000301'
const none5 = [null, null, null, null, null]
const readyTable = {
  companyId: COMPANY_A, reportId: 'ready-stock', parameters: {}, columns: READY_IDS,
  rows: [
    ['Label', 'SENTETIK-RS-001', '56000000-0000-4000-8000-000000000101', PRODUCT, LOCATION, 'false', '7', '0', '7', '0', 'NotTracked', null, null, null, null,
      ...none5, null, null, null, null, 'Own', 'Company', COMPANY_A, null, null, null],
    ['Label', 'SENTETIK-RS-CUS', '56000000-0000-4000-8000-000000000105', PRODUCT, LOCATION, 'true', '400', '50', null, '0', 'NotTracked', null, null, null, null,
      ...none5, null, null, null, null, 'ThirdParty', 'Counterparty', '56000000-0000-4000-8000-000000000801', 'SYN-C-001', 'SENTETIK Müşteri', 'SalesAllocationOnThirdParty'],
  ],
  page: 1, pageSize: 2, hasMore: true,
  summary: [
    { id: 'readyPhysicalKg', value: '19.125' }, { id: 'readyAllocatedKg', value: '4.5' }, { id: 'readyAvailableKg', value: '12.625' },
    { id: 'readyBlockedKg', value: '2' }, { id: 'readyPhysicalPieces', value: '10' }, { id: 'readyAllocatedPieces', value: '3' },
    { id: 'readyAvailablePieces', value: '5' }, { id: 'readyBlockedPieces', value: '2' },
    { id: 'readyPhysicalBase:m', value: '15' }, { id: 'readyAllocatedBase:m', value: '4' },
    { id: 'readyAvailableBase:m', value: '8.5' }, { id: 'readyBlockedBase:m', value: '2.5' },
    { id: 'readyThirdPartyPhysicalKg', value: '400' }, { id: 'readyThirdPartyAllocatedKg', value: '50' },
    { id: 'readyThirdPartyBlockedKg', value: '0' }, { id: 'readyThirdPartyAvailableIncomplete', value: '1' },
    { id: 'labels', value: '5' }, { id: 'thirdPartyLabels', value: '1' }, { id: 'allocatedLabels', value: '2' }, { id: 'pieceTrackedLabels', value: '1' },
    { id: 'pieceIncompleteLabels', value: '0' }, { id: 'baseUnitLabels', value: '1' }, { id: 'pageRows', value: '2' },
  ],
  sourceStatuses: [], generatedAtUtc: '2026-12-22T09:00:00Z',
}

function readyStock(answer: () => Response) {
  return installFetch({ capabilities: [], respond: (url) => {
    if (url.endsWith('/reporting/reports')) return json(catalog([readyDefinition]))
    if (url.includes('/reporting/saved-views?')) return json(noViews('ready-stock'))
    if (url.includes('/reporting/reports/ready-stock?')) return answer()
    return undefined
  } })
}

/** The page's card values of one titled card list (label → server value), outside the chart. */
function pageCards(title: string): Record<string, string> {
  return Object.fromEntries([...screen.getByRole('list', { name: title }).querySelectorAll('li')]
    .map((item) => [item.querySelector('span')?.textContent ?? '', item.querySelector('strong')?.textContent ?? '']))
}

describe('AG-038 ready stock chart', () => {
  const C = T.charts.readyStock
  const ownTitle = T.summaryCardTitles['ready-stock']
  const thirdTitle = T.summaryCardGroups['ready-stock'][0].title

  it('draws own and customer goods as two separate series equal to the page cards, withholds the incomplete free bar and never totals', async () => {
    const calls = readyStock(() => json(readyTable))
    const panel = await runAndOpen('/raporlar/ready-stock', T.reports['ready-stock'])
    const own = pageCards(ownTitle)
    const third = pageCards(thirdTitle)
    const kgLabels = ['Fiziksel (kg)', 'Tahsisli (kg)', 'Kullanılabilir (kg)', 'Bloklu (kg)']
    const fromCard = (cards: Record<string, string>, label: string) => (cards[label] === undefined ? null : Number(cards[label]))
    let option = drawn(within(panel).getByTestId('report-chart-ready-stock'))
    expect(option.yAxis.data).toEqual([C.measures.Physical, C.measures.Allocated, C.measures.Available, C.measures.Blocked])
    expect(option.series.map((series) => series.name)).toEqual([C.series.ready, C.series.readyThirdParty])
    // Chart = cards: every drawn kg bar is the page's card value for the same answer.
    expect(option.series[0].data).toEqual(kgLabels.map((label) => fromCard(own, label)))
    expect(option.series[1].data).toEqual(kgLabels.map((label) => fromCard(third, label)))
    expect(option.series[0].data).toEqual([19.125, 4.5, 12.625, 2])
    // The customer's free card is withheld by the server: no bar (never 0) and an incomplete note with the server's count.
    expect(option.series[1].data).toEqual([400, 50, null, 0])
    expect(within(panel).getByTestId('report-chart-ready-stock-incomplete-readyThirdParty').textContent)
      .toBe(C.incomplete(C.series.readyThirdParty, third[T.summaryLabels.readyThirdPartyAvailableIncomplete]))
    expect(within(panel).queryByTestId('report-chart-ready-stock-incomplete-ready')).toBeNull()
    const textRows = within(within(panel).getByRole('table')).getAllByRole('row').slice(1)
    expect(textRows.map((row) => [...row.querySelectorAll('td')].map((cell) => cell.textContent)))
      .toEqual([['19.125', '400'], ['4.5', '50'], ['12.625', C.withheld], ['2', '0']])
    // Own and customer goods are never added into one figure (19.125 + 400, 4.5 + 50).
    expect(panel.textContent).not.toContain('419.125')
    expect(panel.textContent).not.toContain('54.5')
    // Each unit is its own chart, in the server's order; customer goods have no metre cards, so no customer series there.
    const picker = within(panel).getByRole('combobox', { name: T.charts.unit })
    expect([...picker.querySelectorAll('option')].map((item) => item.textContent)).toEqual([C.kg, C.pieces, C.baseUnit('m')])
    await userEvent.setup().selectOptions(picker, 'Base:m')
    option = drawn(within(panel).getByTestId('report-chart-ready-stock'))
    expect(option.series.map((series) => series.name)).toEqual([C.series.ready])
    expect(option.series[0].data).toEqual(['Fiziksel', 'Tahsisli', 'Kullanılabilir', 'Bloklu']
      .map((measure) => Number(own[`${measure} (m, temel birimli)`])))
    await userEvent.setup().selectOptions(picker, 'Pieces')
    option = drawn(within(panel).getByTestId('report-chart-ready-stock'))
    expect(option.series[0].data).toEqual(['Fiziksel', 'Tahsisli', 'Kullanılabilir', 'Bloklu'].map((measure) => Number(own[`${measure} (adet)`])))
    expect(calls.filter((call) => call.url.includes('/reporting/reports/ready-stock?'))).toHaveLength(1)
  })

  it('never draws when an own card is missing without its incomplete count, or a card is not a number', async () => {
    readyStock(() => json({ ...readyTable, summary: readyTable.summary.filter((item) => item.id !== 'readyAvailableKg') }))
    let panel = await runAndOpen('/raporlar/ready-stock', T.reports['ready-stock'])
    expect(panel.querySelector('[data-state]')?.getAttribute('data-state')).toBe('malformed-response')
    expect(within(panel).queryByRole('figure')).toBeNull()
    cleanup()
    readyStock(() => json({ ...readyTable, summary: readyTable.summary.map((item) => item.id === 'readyThirdPartyBlockedKg' ? { ...item, value: 'SENTETIK' } : item) }))
    panel = await runAndOpen('/raporlar/ready-stock', T.reports['ready-stock'])
    expect(panel.querySelector('[data-state]')?.getAttribute('data-state')).toBe('malformed-response')
    expect(within(panel).queryByRole('figure')).toBeNull()
  })

  it('shows the named refusal of the table and draws nothing', async () => {
    readyStock(() => problem(503, 'reporting_source_too_many_labels'))
    const panel = await runAndOpen('/raporlar/ready-stock', T.reports['ready-stock'])
    expect(panel.textContent).toContain(T.problems.reporting_source_too_many_labels)
    expect(within(panel).queryByRole('figure')).toBeNull()
  })
})

// ---- AG-032: dispatch-note difference (YOL-D143 / S-22) ----------------------------------------------------------------

const DISPATCH_IDS = ['unitKind', 'unitCode', 'unitId', 'salesQuantity', 'customerReturnQuantity', 'salesNetQuantity', 'purchaseAcceptedQuantity',
  'purchaseCorrectedQuantity', 'supplierReturnQuantity', 'purchaseNetQuantity', 'differenceQuantity', 'salesLines', 'customerReturnLines',
  'purchaseReceiptLines', 'purchaseCorrectionLines', 'supplierReturnLines', 'salesRecordedKg', 'salesKgMissingLines', 'purchaseRecordedKg',
  'purchaseKgMissingLines']
const DISPATCH_KINDS: Record<string, string> = { unitKind: 'text', unitCode: 'text', unitId: 'identifier' }
const dispatchDefinition = { id: 'dispatch-difference', ownerModule: 'logistics', canExport: false, parameters: [],
  columns: DISPATCH_IDS.map((id) => ({ id, kind: DISPATCH_KINDS[id] ?? 'number' })) }
const KG_UNIT = '58000000-0000-4000-8000-000000000101'
const PIECE_UNIT = '58000000-0000-4000-8000-000000000102'
const METRE_UNIT = '58000000-0000-4000-8000-000000000103'
const DRAWN_IDS = ['salesQuantity', 'customerReturnQuantity', 'salesNetQuantity', 'purchaseAcceptedQuantity', 'purchaseCorrectedQuantity',
  'supplierReturnQuantity', 'purchaseNetQuantity', 'differenceQuantity']
const dispatchTable = {
  companyId: COMPANY_A, reportId: 'dispatch-difference', parameters: {}, columns: DISPATCH_IDS,
  rows: [
    ['Kilogram', 'kg', KG_UNIT, '1250.5', '50.5', '1200', '1500', '100', '150', '1250', '50', '1', '1', '2', '1', '1', '1250.5', '0', '1500', '0'],
    ['Piece', 'adet', PIECE_UNIT, '50', '4', '46', '30', '0', '5', '25', '-21', '2', '1', '1', '0', '1', '812.25', '1', '600', '0'],
    ['Metre', 'm', METRE_UNIT, '7.5', '0', '7.5', '3', '0', '0', '3', '-4.5', '1', '0', '1', '0', '0', '0', '1', '0', '1'],
    ['UnmeasuredSupplierReturn', 'kg', KG_UNIT, null, null, null, null, null, '12.5', null, null, null, null, null, null, '1', null, null, null, null],
  ],
  page: 1, pageSize: 4, hasMore: true,
  summary: [
    { id: 'salesNotes', value: '2' }, { id: 'salesLines', value: '4' }, { id: 'purchaseReceiptLines', value: '4' },
    { id: 'purchaseCorrectionLines', value: '1' }, { id: 'customerReturnLines', value: '2' }, { id: 'supplierReturnLines', value: '3' },
    { id: 'supplierReturnUnmeasuredLines', value: '1' }, { id: 'salesRecordedKgTotal', value: '2062.75' }, { id: 'salesKgMissingLines', value: '2' },
    { id: 'purchaseRecordedKgTotal', value: '2100' }, { id: 'purchaseKgMissingLines', value: '1' }, { id: 'pageRows', value: '4' },
  ],
  sourceStatuses: [], generatedAtUtc: '2026-12-22T09:00:00Z',
}

function dispatch(answer: () => Response) {
  return installFetch({ capabilities: [], respond: (url) => {
    if (url.endsWith('/reporting/reports')) return json(catalog([dispatchDefinition]))
    if (url.includes('/reporting/saved-views?')) return json(noViews('dispatch-difference'))
    if (url.includes('/reporting/reports/dispatch-difference?')) return answer()
    return undefined
  } })
}

/** The page table's cells of the row whose unit-kind cell prints `kindText` (the page's own table, outside the chart). */
function pageDispatchRow(kindText: string): Record<string, string> {
  const table = screen.getByRole('table', { name: `${T.reports['dispatch-difference']} — ${T.page} 1` })
  const rows = within(table).getAllByRole('row').slice(1).map((row) => [...row.querySelectorAll('td')].map((cell) => cell.textContent ?? ''))
  const found = rows.filter((cells) => cells[0] === kindText)
  expect(found).toHaveLength(1)
  return Object.fromEntries(DISPATCH_IDS.map((id, index) => [id, found[0][index]]))
}

describe('AG-032 dispatch-note difference chart', () => {
  const C = T.charts.dispatchDifference
  const kinds = T.cellValueLabels['dispatch-difference'].unitKind

  it('draws each unit row of this page one to one, equal to the page table, one chart per unit, the kg-only row apart and no cross-unit total', async () => {
    const calls = dispatch(() => json(dispatchTable))
    const panel = await runAndOpen('/raporlar/dispatch-difference', T.reports['dispatch-difference'])
    // The heading says it is only this page's rows (the server's own page count), never a report total; more pages are named.
    expect(within(panel).getByRole('heading', { level: 3 }).textContent).toBe(C.heading('4'))
    expect(C.heading('4')).toContain('Yalnız bu sayfadaki 4 satır')
    expect(within(panel).getByTestId('report-chart-dispatch-difference-more').textContent).toBe(C.more)
    const check = (kind: string, expected: readonly number[]) => {
      const page = pageDispatchRow(kinds[kind])
      const option = drawn(within(panel).getByTestId('report-chart-dispatch-difference'))
      expect(option.yAxis.data).toEqual(DRAWN_IDS.map((id) => T.columnLabels[id]))
      expect(option.series).toHaveLength(1)
      // Chart = table: each bar is the page table's cell of the same row and column, for the same answer.
      expect(option.series[0].data).toEqual(DRAWN_IDS.map((id) => Number(page[id])))
      expect(option.series[0].data).toEqual(expected)
      const rows = within(within(panel).getByRole('table')).getAllByRole('row').slice(1)
      expect(rows.map((row) => row.querySelector('td')?.textContent)).toEqual(DRAWN_IDS.map((id) => page[id]))
    }
    check('Kilogram', [1250.5, 50.5, 1200, 1500, 100, 150, 1250, 50])
    // Each unit is its own chart (never on the kg axis, never converted); the kg-only returns row is no unit choice.
    const picker = within(panel).getByRole('combobox', { name: T.charts.unit })
    expect([...picker.querySelectorAll('option')].map((item) => item.textContent))
      .toEqual([C.unit(kinds.Kilogram, 'kg'), C.unit(kinds.Piece, 'adet'), C.unit(kinds.Metre, 'm')])
    await userEvent.setup().selectOptions(picker, '1')
    check('Piece', [50, 4, 46, 30, 0, 5, 25, -21])
    await userEvent.setup().selectOptions(picker, '2')
    check('Metre', [7.5, 0, 7.5, 3, 0, 0, 3, -4.5])
    // The supplier returns without a unit quantity: the server's kg and line count, printed apart, never drawn on a unit chart.
    const unmeasured = pageDispatchRow(kinds.UnmeasuredSupplierReturn)
    expect(within(panel).getByTestId('report-chart-dispatch-difference-unmeasured').textContent)
      .toBe(C.unmeasured(unmeasured.supplierReturnQuantity, unmeasured.supplierReturnLines))
    expect(unmeasured.supplierReturnQuantity).toBe('12.5')
    // No total across units or rows: sales 1250.5 + 50 + 7.5, supplier returns 150 + 5 + 12.5, net receipts 1250 + 25 + 3.
    for (const total of ['1308', '167.5', '162.5', '1278', '1275']) expect(panel.textContent).not.toContain(total)
    expect(calls.filter((call) => call.url.includes('/reporting/reports/dispatch-difference?'))).toHaveLength(1)
  })

  it('names a single-page answer without the more-pages note', async () => {
    dispatch(() => json({ ...dispatchTable, hasMore: false }))
    const panel = await runAndOpen('/raporlar/dispatch-difference', T.reports['dispatch-difference'])
    expect(within(panel).getByRole('heading', { level: 3 }).textContent).toBe(C.heading('4'))
    expect(within(panel).queryByTestId('report-chart-dispatch-difference-more')).toBeNull()
  })

  it('a page holding only the kg-only returns row draws no unit chart and still prints that row apart', async () => {
    dispatch(() => json({ ...dispatchTable, page: 2, rows: [dispatchTable.rows[3]], hasMore: false,
      summary: dispatchTable.summary.map((item) => item.id === 'pageRows' ? { ...item, value: '1' } : item) }))
    mount('/raporlar/dispatch-difference?page=2')
    const user = userEvent.setup()
    await screen.findByRole('heading', { level: 1, name: T.reports['dispatch-difference'] })
    await user.click(screen.getByRole('button', { name: T.run }))
    await user.click(await screen.findByRole('button', { name: T.charts.show }))
    const panel = screen.getByTestId('report-chart-panel')
    expect(within(panel).getByRole('heading', { level: 3 }).textContent).toBe(C.heading('1'))
    expect(within(panel).getByTestId('report-chart-dispatch-difference-none').textContent).toBe(C.none)
    expect(within(panel).queryByRole('figure')).toBeNull()
    expect(within(panel).getByTestId('report-chart-dispatch-difference-unmeasured').textContent).toBe(C.unmeasured('12.5', '1'))
  })

  it('shows the empty result as the table does', async () => {
    dispatch(() => json({ ...dispatchTable, rows: [], hasMore: false, summary: dispatchTable.summary.map((item) => item.id === 'pageRows' ? { ...item, value: '0' } : item) }))
    const panel = await runAndOpen('/raporlar/dispatch-difference', T.reports['dispatch-difference'])
    expect(panel.querySelector('[data-state]')?.getAttribute('data-state')).toBe('empty-filtered')
    expect(within(panel).queryByRole('figure')).toBeNull()
  })

  it('shows the named refusal of the table (503) and draws nothing', async () => {
    dispatch(() => problem(503, 'reporting_source_too_many_lines'))
    const panel = await runAndOpen('/raporlar/dispatch-difference', T.reports['dispatch-difference'])
    expect(panel.textContent).toContain(T.problems.reporting_source_too_many_lines)
    expect(within(panel).queryByRole('figure')).toBeNull()
    expect(screen.getAllByRole('alert')).toHaveLength(1)
  })

  it.each([
    ['a figure that is not a number', { rows: [['Kilogram', 'kg', KG_UNIT, 'SENTETIK', ...dispatchTable.rows[0].slice(4)], ...dispatchTable.rows.slice(1)] }],
    ['an unknown unit kind', { rows: [['SENTETIK', ...dispatchTable.rows[0].slice(1)], ...dispatchTable.rows.slice(1)] }],
    ['a unit figure on the kg-only returns row', { rows: [...dispatchTable.rows.slice(0, 3), ['UnmeasuredSupplierReturn', 'kg', KG_UNIT, '1', ...dispatchTable.rows[3].slice(4)]] }],
    ['a page count that is not the rows read', { summary: dispatchTable.summary.map((item) => item.id === 'pageRows' ? { ...item, value: '9' } : item) }],
    ['no page count', { summary: dispatchTable.summary.filter((item) => item.id !== 'pageRows') }],
  ])('never draws from %s (malformed)', async (_name, patch) => {
    dispatch(() => json({ ...dispatchTable, ...patch }))
    const panel = await runAndOpen('/raporlar/dispatch-difference', T.reports['dispatch-difference'])
    expect(panel.querySelector('[data-state]')?.getAttribute('data-state')).toBe('malformed-response')
    expect(within(panel).queryByRole('figure')).toBeNull()
  })
})
